using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using AudioWavePlayer.Controls;
using AudioWavePlayer.Models;
using AudioWavePlayer.Services;
using Microsoft.Win32;
using NAudio.Wave;

namespace AudioWavePlayer;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private const int WmDropFiles = 0x0233;
    private const uint DragQueryAllFiles = 0xFFFFFFFF;
    private const double VolumeBarWidth = 96;
    private const double RmsFloorDb = -60;
    private const double PeakHoldSeconds = 0.85;
    private const double PeakHoldDecayDbPerSecond = 20.0;

    private readonly MetadataCacheService _metadataCache = new();
    private readonly MarkerStoreService _markerStore = new();
    private readonly AppStateService _appState = new();

    private FfmpegService? _ffmpeg;
    private HwndSource? _hwndSource;
    private ThumbButtonInfo? _taskbarPlayPauseButton;
    private PlaybackOrderMode _playbackOrderMode = PlaybackOrderMode.PlayOnce;
    private readonly Stopwatch _playbackClock = new();
    private IWavePlayer? _output;
    private WaveStream? _reader;
    private AsyncReadAheadSampleProvider? _readAhead;
    private VarispeedSampleProvider? _varispeed;
    private TempoLockPitchSampleProvider? _tempoLockPitch;
    private SpectrumTapSampleProvider? _spectrumTap;
    private BandIsolationSampleProvider? _bandIsolation;
    private MonitorAndGainSampleProvider? _monitorGain;
    private IWaveProvider? _playbackProvider;
    private IDisposable? _playbackProviderDisposable;
    private CancellationTokenSource? _loadCancellation;
    private CancellationTokenSource? _folderScanCancellation;
    private CancellationTokenSource? _spectrogramCancellation;
    private CancellationTokenSource? _spectrogramDetailCancellation;
    private string? _decodedPath;
    private string? _activeArchivePath;
    private string? _spectrogramSourcePath;
    private bool _spectrogramBuiltLinear = true;
    private BitmapSource? _spectrogramBitmap;
    private BitmapSource? _detailSpectrogramBitmap;
    private double _detailSpectrogramStart;
    private double _detailSpectrogramEnd = 1.0;
    private string? _detailSpectrogramSourcePath;
    private bool _detailSpectrogramBuiltLinear = true;
    private double _spectrogramBlend = 0.5;
    private bool _isLinearSpectrogram = true;
    private int _trackSampleRate = 44100;
    private int _trackChannelCount = 2;
    private bool _isSpectrogramLoading;
    private string? _currentAudioPath;
    private string? _compareSlotAPath;
    private string? _compareSlotBPath;
    private char? _activeCompareSlot;
    private char? _compareDropHoverSlot;
    private string? _currentFolderPath;
    private TimeSpan _clockAnchorTime = TimeSpan.Zero;
    private TimeSpan _trackDuration = TimeSpan.Zero;
    private bool _isPlaying;
    private bool _isDarkTheme = true;
    private bool _showSilence = true;
    private bool _includeSubfolders;
    private double _volume = 0.80;
    private double _previousVolume = 0.80;
    private double _pitchSemitones;
    private double _pitchCents;
    private double _playbackRate = 1.0;
    private bool _tempoLock;
    private bool _preserveFormants;
    private MonitorMode _monitorMode = MonitorMode.Stereo;
    private bool _dimEnabled;
    private bool _autoNormalizeEnabled;
    private string _audioOutputDeviceId = "";
    private AudioOutputMode _audioOutputMode = AudioOutputMode.WasapiShared;
    private AudioOutputDeviceOption? _selectedAudioOutputDevice;
    private string _activeAudioOutputText = "WASAPI Shared · System Default";
    private bool _suppressOutputDeviceChange;
    private readonly ConcurrentDictionary<string, LoudnessAnalysis> _loudnessCache = new(StringComparer.OrdinalIgnoreCase);
    private LoudnessAnalysis? _trackLoudness;
    private double _currentAutoGainDb;
    private string _liveLufsReadoutText = "";

    private float[] _peaks = [];
    private int _waveformChannelCount = 1;
    private float[] _rmsLevels = [];
    private float[] _peakLevels = [];
    private readonly float[] _liveChRmsBuf = new float[8];
    private readonly float[] _liveChPeakBuf = new float[8];
    private readonly double[] _chRmsDb = [RmsFloorDb, RmsFloorDb, RmsFloorDb, RmsFloorDb, RmsFloorDb, RmsFloorDb, RmsFloorDb, RmsFloorDb];
    private readonly double[] _chPeakDb = [RmsFloorDb, RmsFloorDb, RmsFloorDb, RmsFloorDb, RmsFloorDb, RmsFloorDb, RmsFloorDb, RmsFloorDb];
    private readonly double[] _chPeakHoldDb = [RmsFloorDb, RmsFloorDb, RmsFloorDb, RmsFloorDb, RmsFloorDb, RmsFloorDb, RmsFloorDb, RmsFloorDb];
    private readonly DateTime[] _chPeakHoldUntilUtc = new DateTime[8];
    private readonly bool[] _chClipped = new bool[8];
    private double _leftRmsDb = RmsFloorDb;
    private double _rightRmsDb = RmsFloorDb;
    private double _leftPeakDb = RmsFloorDb;
    private double _rightPeakDb = RmsFloorDb;
    private double _leftPeakHoldDb = RmsFloorDb;
    private double _rightPeakHoldDb = RmsFloorDb;
    private DateTime _leftPeakHoldUntilUtc = DateTime.MinValue;
    private DateTime _rightPeakHoldUntilUtc = DateTime.MinValue;
    private DateTime _lastMeterUpdateUtc = DateTime.UtcNow;
    private bool _leftClipped;
    private bool _rightClipped;
    private double? _trackPeakDb;
    private double? _trackRmsDb;
    private long _trackClipSamples;

    private double _playbackProgress;
    private int _loadVersion;
    private bool _suppressRecentSelection;
    private string _trackFileName = "Open an audio file";
    private string _trackDurationText = "";
    private string _trackFormat = "WAV · MP3 · M4A · FLAC · OGG via FFmpeg";
    private string _trackFormatBadge = "";
    private string _currentTime = "0:00.000";
    private string _totalTime = "0:00.000";
    private string _statusMessage = "";
    private string _searchQuery = "";
    private string _browserStatusText = "0 files";
    private string _batchStatusText = "Ready — drag files or use Copy / Move";
    private double _selectionStart;
    private double _selectionEnd;
    private bool _loopSelection;
    private int _activeSidebarTab; // 0 = Inspector, 1 = Markers, 2 = Batch
    private AnalyzerDisplayMode _analyzerMode = AnalyzerDisplayMode.Off;
    private bool _hasBandSelection;
    private bool _isBandIsolationEnabled;
    private double _bandLowHz;
    private double _bandHighHz;
    private double _bandIsolationBoostDb;

    private readonly List<AudioFileItem> _allBrowserFiles = [];
    private readonly HashSet<string> _hiddenColumns = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _columnOrder = [];
    private readonly Dictionary<string, double> _columnWidths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _discoveredTagCounts = new(StringComparer.OrdinalIgnoreCase);
    private string _lastColumnSignature = "";
    private bool _isRebuildingColumns;
    private string? _rightClickedColumnHeader;
    private string _sortColumn = "Name";
    private bool _sortDescending;

    private static readonly (string Key, string Property, double Width)[] BuiltInColumnsBeforeTags =
    [
        ("Ext", nameof(AudioFileItem.Format), 48),
        ("Parent", nameof(AudioFileItem.ParentFolder), 105),
        ("Duration", nameof(AudioFileItem.Duration), 66),
        ("Bits", nameof(AudioFileItem.Bits), 42),
        ("Hz", nameof(AudioFileItem.SampleRate), 58),
        ("Chn", nameof(AudioFileItem.Channels), 38)
    ];

    private static readonly (string Key, string Property, double Width)[] BuiltInColumnsAfterTags =
    [
        ("Size", nameof(AudioFileItem.Size), 74),
        ("Modified", nameof(AudioFileItem.Modified), 116)
    ];

    private static readonly HashSet<string> CompactModeVisibleColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        "Ext", "Duration", "Bits", "Hz", "Chn", "Artist", "Title", "SDR", "Compression", "BPM", "Key", "Genre", "Source", "Size", "Modified"
    };

    private Point _sliceDragStartPoint;
    private bool _sliceDragArmed;
    private Point _listDragStartPoint;
    private bool _listDragArmed;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<FolderNode> FolderNodes { get; } = [];
    public BulkObservableCollection<AudioFileItem> BrowserFiles { get; } = [];
    public ObservableCollection<MetadataField> TrackDetails { get; } = [];
    public ObservableCollection<WaveformMarker> Markers { get; } = [];
    public ObservableCollection<FavoriteEntry> FavoriteFolders { get; } = [];
    public ObservableCollection<FavoriteEntry> FavoriteFiles { get; } = [];
    public ObservableCollection<BatchTarget> BatchTargets { get; } = [];
    public ObservableCollection<string> RecentLocations { get; } = [];
    public ObservableCollection<AudioOutputDeviceOption> AudioOutputDevices { get; } = [];
    public ObservableCollection<FileAssociationOption> FileAssociationOptions { get; } = [];
    public IReadOnlyList<ShortcutGroup> ShortcutGroups { get; } =
    [
        new("PLAYBACK & COMPARE",
        [
            new("Space", "Play / Pause (loops active selection)"),
            new("Enter / 2×Click", "Load & play track / open ZIP·RAR"),
            new("L", "Toggle loop on active selection"),
            new("B", "Switch seamlessly between A ↔ B"),
            new("N", "Toggle Auto-Normalize (-14 LUFS)"),
            new("Alt + M", "Toggle Mono monitoring"),
            new("Drag → A / B", "Drop file onto Compare Slot A or B")
        ]),
        new("WAVEFORM & SPECTROGRAM",
        [
            new("+ / - / Wheel", "Horizontal zoom in / out (up to 128×)"),
            new("0", "Reset horizontal zoom to 100%"),
            new("Shift + Wheel", "Pan zoomed waveform / spectrogram"),
            new("Middle-drag", "Pan zoomed waveform / spectrogram"),
            new("Left-drag", "Select region (auto-loops on play)"),
            new("Right-click", "Clear waveform selection"),
            new("Wheel on Pitch", "Fine-tune pitch by ±1 ct (Shift: ±10)")
        ]),
        new("ANALYZER, METERS & SOUND FIELD",
        [
            new("F12", "Cycle: Wave → Log → Lin → Sound Field"),
            new("Left-drag", "Isolate & solo frequency band (48 dB/oct)"),
            new("Click / R-Click", "Clear frequency band isolation"),
            new("Click VU Top", "Reset peak hold & clip indicators"),
            new("5.1/7.1 Click", "Mute channel (Right-click: Solo)"),
            new("F1", "Show / hide this shortcuts overview")
        ]),
        new("MARKERS & BROWSER",
        [
            new("M", "Add cue marker at playhead"),
            new("[ / ] · Alt+←/→", "Jump to previous / next marker"),
            new("1 – 9", "Jump directly to marker #1–9"),
            new("Ctrl + F / Esc", "Focus / exit tag & filename filter"),
            new("Delete", "Move selected track(s) to Recycle Bin"),
            new("R-Click Header", "Choose columns & Auto-size")
        ])
    ];

    private bool _registerFolderContextMenu = true;
    private string _fileAssocStatusText = "";

    public bool RegisterFolderContextMenu
    {
        get => _registerFolderContextMenu;
        set => SetField(ref _registerFolderContextMenu, value);
    }

    public string FileAssocStatusText
    {
        get => _fileAssocStatusText;
        set => SetField(ref _fileAssocStatusText, value);
    }

    public MainWindow(string? startupFilePath = null, string? startupFolderPath = null)
    {
        InitializeComponent();
        DataContext = this;
        BrowserGridView.Columns.CollectionChanged += BrowserGridView_ColumnsCollectionChanged;
        BrowserFileList.AddHandler(
            System.Windows.Controls.Primitives.Thumb.DragCompletedEvent,
            new System.Windows.Controls.Primitives.DragCompletedEventHandler(BrowserColumnGripper_DragCompleted));
        LoadPersistedState();
        RebuildBrowserColumns();
        InitializeTaskbarControls();
        ApplyTheme();
        PreviewKeyDown += MainWindow_PreviewKeyDown;
        StateChanged += (_, _) => Waveform.SuppressSeekFor(TimeSpan.FromMilliseconds(650));
        Activated += (_, _) => UpdateTaskbarPlaybackState();
        Deactivated += (_, _) => UpdateTaskbarPlaybackState();

        // Defer all disk/drive I/O until after the window is shown so startup is near-instant.
        ContentRendered += async (_, _) =>
        {
            UpdateBrowserRowLimit();
            if (!string.IsNullOrWhiteSpace(startupFilePath))
            {
                _ = InitializeBrowserRootsAsync();
                await LoadFileAsync(startupFilePath);
            }
            else if (!string.IsNullOrWhiteSpace(startupFolderPath) && Directory.Exists(startupFolderPath))
            {
                await InitializeBrowserRootsAsync();
                var node = EnsureFolderPathVisible(startupFolderPath);
                await LoadBrowserFilesAsync(startupFolderPath, null);
                if (node is not null)
                {
                    _ = Dispatcher.BeginInvoke(() => SelectFolderNode(node), DispatcherPriority.Loaded);
                }
            }
            else
            {
                _ = InitializeBrowserRootsAsync();
            }

            UpdateCheckerService.RunBackgroundCheck(this, () => IsDarkTheme);
        };

        SizeChanged += (_, _) => Dispatcher.BeginInvoke(UpdateBrowserRowLimit, DispatcherPriority.Render);
    }

    public async void HandleExternalActivation(string payload)
    {
        RestoreForExternalDrop();

        if (payload == "__ACTIVATE__")
        {
            return;
        }

        if (File.Exists(payload) && FfmpegService.IsSupported(payload))
        {
            await LoadFileAsync(payload);
        }
        else if (Directory.Exists(payload))
        {
            await InitializeBrowserRootsAsync();
            var node = EnsureFolderPathVisible(payload);
            await LoadBrowserFilesAsync(payload, _currentAudioPath);
            if (node is not null)
            {
                _ = Dispatcher.BeginInvoke(() => SelectFolderNode(node), DispatcherPriority.Loaded);
            }
        }
    }

    private void LoadPersistedState()
    {
        var state = _appState.State;
        _isDarkTheme = state.IsDarkTheme;
        _showSilence = state.ShowSilence;
        _includeSubfolders = state.IncludeSubfolders;
        _spectrogramBlend = Math.Clamp(state.SpectrogramBlend, 0, 1);
        _isLinearSpectrogram = state.IsLinearSpectrogram;
        _tempoLock = state.TempoLock;
        _preserveFormants = state.PreserveFormants;
        _playbackOrderMode = Enum.IsDefined(typeof(PlaybackOrderMode), state.PlaybackOrder)
            ? (PlaybackOrderMode)state.PlaybackOrder
            : PlaybackOrderMode.PlayOnce;
        _monitorMode = Enum.IsDefined(typeof(MonitorMode), state.MonitorMode)
            ? (MonitorMode)state.MonitorMode
            : MonitorMode.Stereo;
        _autoNormalizeEnabled = state.AutoNormalize;
        _audioOutputDeviceId = state.AudioOutputDeviceId ?? "";
        _audioOutputMode = Enum.IsDefined(typeof(AudioOutputMode), state.AudioOutputMode)
            ? (AudioOutputMode)state.AudioOutputMode
            : AudioOutputMode.WasapiShared;

        RecentLocations.Clear();
        foreach (var loc in state.RecentLocations)
        {
            RecentLocations.Add(loc);
        }

        BatchTargets.Clear();
        foreach (var target in state.BatchTargets)
        {
            BatchTargets.Add(BatchTarget.FromPath(target));
        }

        RefreshFavoritesCollections();
        RefreshAudioOutputDevices();

        _hiddenColumns.Clear();
        foreach (var col in state.HiddenColumns)
        {
            _hiddenColumns.Add(col);
        }

        _columnOrder.Clear();
        var seenOrder = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var col in state.ColumnOrder)
        {
            if (!string.IsNullOrWhiteSpace(col) && seenOrder.Add(col))
            {
                _columnOrder.Add(col);
            }
        }

        _columnWidths.Clear();
        foreach (var kv in state.ColumnWidths)
        {
            if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value >= 24 && kv.Value <= 1200)
            {
                _columnWidths[kv.Key] = kv.Value;
            }
        }

        NotifyBatchProperties();
    }

    public float[] Peaks
    {
        get => _peaks;
        set => SetField(ref _peaks, value);
    }

    public int WaveformChannelCount
    {
        get => _waveformChannelCount;
        set => SetField(ref _waveformChannelCount, Math.Max(1, value));
    }

    public int TrackSampleRate
    {
        get => _trackSampleRate;
        private set => SetField(ref _trackSampleRate, Math.Max(8000, value));
    }

    public BitmapSource? SpectrogramBitmap
    {
        get => _spectrogramBitmap;
        private set => SetField(ref _spectrogramBitmap, value);
    }

    public BitmapSource? DetailSpectrogramBitmap
    {
        get => _detailSpectrogramBitmap;
        private set => SetField(ref _detailSpectrogramBitmap, value);
    }

    public double DetailSpectrogramStart
    {
        get => _detailSpectrogramStart;
        private set => SetField(ref _detailSpectrogramStart, value);
    }

    public double DetailSpectrogramEnd
    {
        get => _detailSpectrogramEnd;
        private set => SetField(ref _detailSpectrogramEnd, value);
    }

    public double SpectrogramBlend
    {
        get => _spectrogramBlend;
        set
        {
            var clamped = Math.Clamp(value, 0, 1);
            if (SetField(ref _spectrogramBlend, clamped))
            {
                _appState.State.SpectrogramBlend = clamped;
                _appState.Save();
                OnPropertyChanged(nameof(SpectrogramBlendLabel));
                if (clamped > 0.001)
                {
                    _ = EnsureSpectrogramLoadedAsync();
                    ScheduleDetailSpectrogramRender();
                }
                else
                {
                    ClearDetailSpectrogram();
                }
            }
        }
    }

    public bool IsLinearSpectrogram
    {
        get => _isLinearSpectrogram;
        set
        {
            if (SetField(ref _isLinearSpectrogram, value))
            {
                _appState.State.IsLinearSpectrogram = value;
                _appState.Save();
                OnPropertyChanged(nameof(SpectrogramScaleLabel));
                ClearDetailSpectrogram();
                if (_spectrogramBlend > 0.001)
                {
                    _ = EnsureSpectrogramLoadedAsync();
                }
            }
        }
    }

    public string SpectrogramScaleLabel => IsLinearSpectrogram ? "Lin" : "Log";

    public string SpectrogramBlendLabel
    {
        get
        {
            if (_isSpectrogramLoading && _spectrogramBlend > 0.001)
            {
                return "FFT…";
            }

            if (_spectrogramBlend <= 0.02 || _spectrogramBlend >= 0.98)
            {
                return "50/50";
            }

            return $"Both {(int)Math.Round(_spectrogramBlend * 100)}%";
        }
    }

    public string ZoomPercentText => $"{(int)Math.Round((Waveform?.ZoomFactor ?? 1.0) * 100)}%";
    public Visibility WaveformPanVisibility => (Waveform?.ViewSpan ?? 1.0) < 0.999 ? Visibility.Visible : Visibility.Collapsed;
    public double WaveformPanViewport => Waveform?.ViewSpan ?? 1.0;
    public double WaveformPanMax => Math.Max(0.0, 1.0 - (Waveform?.ViewSpan ?? 1.0));
    public double WaveformPanValue
    {
        get => Waveform?.ViewStart ?? 0.0;
        set
        {
            if (Waveform is not null && Math.Abs(Waveform.ViewStart - value) > 0.00001)
            {
                Waveform.PanTo(value);
            }
        }
    }

    public double PlaybackProgress
    {
        get => _playbackProgress;
        set => SetField(ref _playbackProgress, Math.Clamp(value, 0, 1));
    }

    public double Volume
    {
        get => _volume;
        set
        {
            if (SetField(ref _volume, Math.Clamp(value, 0, 1)))
            {
                if (_monitorGain is not null)
                {
                    _monitorGain.UserVolume = (float)_volume;
                }
                else if (_output is WaveOutEvent waveOut)
                {
                    waveOut.Volume = (float)_volume;
                }

                OnPropertyChanged(nameof(VolumePercentText));
                OnPropertyChanged(nameof(VolumeFillWidth));
                OnPropertyChanged(nameof(VolumeIcon));
                OnPropertyChanged(nameof(VolumeToolTip));
            }
        }
    }

    private double EffectiveTempoRate => _tempoLock ? 1.0 : _playbackRate;

    public bool TempoLock
    {
        get => _tempoLock;
        set
        {
            if (_tempoLock == value)
            {
                return;
            }

            // Anchor visual clock before changing effective tempo rate.
            var wasPlaying = _isPlaying;
            var currentPos = GetCurrentVisualTime();
            _tempoLock = value;
            _appState.State.TempoLock = value;
            _appState.Save();

            ApplyPitchAndTempoToPlayback();

            _clockAnchorTime = currentPos;
            if (wasPlaying)
            {
                _playbackClock.Restart();
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(PitchDisplayText));
            OnPropertyChanged(nameof(FormantToggleVisibility));
        }
    }

    public Visibility FormantToggleVisibility => _tempoLock ? Visibility.Visible : Visibility.Collapsed;

    public bool PreserveFormants
    {
        get => _preserveFormants;
        set
        {
            if (SetField(ref _preserveFormants, value))
            {
                _appState.State.PreserveFormants = value;
                _appState.Save();
                ApplyPitchAndTempoToPlayback();
            }
        }
    }

    public double PitchSemitones
    {
        get => _pitchSemitones;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 2), -12.0, 12.0);
            if (Math.Abs(_pitchSemitones - clamped) < 0.001)
            {
                return;
            }

            UpdatePitchAndRate(clamped, _pitchCents);
        }
    }

    public double PitchCents
    {
        get => _pitchCents;
        set
        {
            var clamped = Math.Clamp(Math.Round(value), -50.0, 50.0);
            if (Math.Abs(_pitchCents - clamped) < 0.1)
            {
                return;
            }

            UpdatePitchAndRate(_pitchSemitones, clamped);
        }
    }

    private void UpdatePitchAndRate(double semitones, double cents)
    {
        var wasPlaying = _isPlaying;
        var currentPos = GetCurrentVisualTime();
        _pitchSemitones = semitones;
        _pitchCents = cents;
        var totalSemitones = _pitchSemitones + _pitchCents / 100.0;
        _playbackRate = Math.Pow(2.0, totalSemitones / 12.0);

        ApplyPitchAndTempoToPlayback();

        _clockAnchorTime = currentPos;
        if (wasPlaying)
        {
            _playbackClock.Restart();
        }

        OnPropertyChanged(nameof(PitchSemitones));
        OnPropertyChanged(nameof(PitchCents));
        OnPropertyChanged(nameof(PitchDisplayText));
        OnPropertyChanged(nameof(PitchCentsText));
        OnPropertyChanged(nameof(PitchCentsBrush));
    }

    public Brush PitchCentsBrush => Math.Abs(_pitchCents) >= 0.5 ? Brush("#ff7a3d") : SecondaryText;

    public string PitchCentsText
    {
        get
        {
            var c = (int)Math.Round(_pitchCents);
            if (c == 0) return "0ct";
            return c > 0 ? $"+{c}ct" : $"{c}ct";
        }
    }

    private void ApplyPitchAndTempoToPlayback()
    {
        if (_varispeed is not null)
        {
            _varispeed.PlaybackRate = _tempoLock ? 1.0 : _playbackRate;
        }

        if (_tempoLockPitch is not null)
        {
            _tempoLockPitch.Configure(_tempoLock, _playbackRate, _preserveFormants);
        }
    }

    public string PitchDisplayText
    {
        get
        {
            var sign = _pitchSemitones > 0.05 ? "+" : "";
            var tempo = EffectiveTempoRate;
            return $"{tempo:0.00}x ({sign}{_pitchSemitones:0.#}st)";
        }
    }

    // Monitoring, Loudness-Matched Auto-Normalize & Audio Output Device properties
    public GridLength MeterColumnWidth => new(_trackChannelCount <= 2 ? 96.0 : Math.Min(256.0, 26.0 + _trackChannelCount * 26.0));
    public string LiveLufsReadoutText { get => _liveLufsReadoutText; private set => SetField(ref _liveLufsReadoutText, value); }

    public bool DimEnabled
    {
        get => _dimEnabled;
        set
        {
            if (SetField(ref _dimEnabled, value))
            {
                if (_monitorGain is not null) _monitorGain.DimEnabled = value;
                NotifyMonitorProperties();
            }
        }
    }

    public bool AutoNormalizeEnabled
    {
        get => _autoNormalizeEnabled;
        set
        {
            if (SetField(ref _autoNormalizeEnabled, value))
            {
                _appState.State.AutoNormalize = value;
                _appState.Save();
                if (_monitorGain is not null)
                {
                    _monitorGain.SetAutoGainDb(_currentAutoGainDb);
                    _monitorGain.AutoNormalizeEnabled = value;
                }

                OnPropertyChanged(nameof(AutoNormalizeButtonText));
                OnPropertyChanged(nameof(AutoNormalizeBorder));
            }
        }
    }

    public string AutoNormalizeButtonText => _autoNormalizeEnabled
        ? (_trackLoudness is not null ? $"Norm {_currentAutoGainDb:+0.0;-0.0;0.0}dB" : "Norm ON")
        : "Norm";
    public Brush AutoNormalizeBorder => _autoNormalizeEnabled ? AccentSolidBrush : BrowserDividerBrush;

    public MonitorMode CurrentMonitorMode => _monitorMode;

    public Visibility MonitorIconVisibility =>
        (_monitorMode == MonitorMode.LeftOnly || _monitorMode == MonitorMode.RightOnly)
            ? Visibility.Collapsed
            : Visibility.Visible;

    public string MonitorShortText => _monitorMode switch
    {
        MonitorMode.LeftOnly => "L",
        MonitorMode.RightOnly => "R",
        _ => ""
    };

    public Visibility MonitorShortTextVisibility =>
        (_monitorMode == MonitorMode.LeftOnly || _monitorMode == MonitorMode.RightOnly)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public Visibility DimBadgeVisibility => _dimEnabled ? Visibility.Visible : Visibility.Collapsed;

    public string MonitorButtonToolTip
    {
        get
        {
            var modeName = _monitorMode switch
            {
                MonitorMode.Mono => "Mono (L+R)",
                MonitorMode.Mid => "Mid (Center)",
                MonitorMode.Side => "Side (L-R)",
                MonitorMode.LeftOnly => "Left Only",
                MonitorMode.RightOnly => "Right Only",
                MonitorMode.SwapLR => "Swap L/R",
                _ => "Stereo"
            };
            var dimPart = _dimEnabled ? " · Dim (-12 dB)" : "";
            return $"Monitoring: {modeName}{dimPart} · Click for Stereo/Mono/Mid/Side/Dim & WASAPI Output Device";
        }
    }

    public Brush MonitorButtonBorder => (_monitorMode != MonitorMode.Stereo || _dimEnabled) ? AccentSolidBrush : BrowserDividerBrush;

    private void NotifyMonitorProperties()
    {
        OnPropertyChanged(nameof(CurrentMonitorMode));
        OnPropertyChanged(nameof(MonitorIconVisibility));
        OnPropertyChanged(nameof(MonitorShortText));
        OnPropertyChanged(nameof(MonitorShortTextVisibility));
        OnPropertyChanged(nameof(DimBadgeVisibility));
        OnPropertyChanged(nameof(MonitorButtonToolTip));
        OnPropertyChanged(nameof(MonitorButtonBorder));
    }

    public AudioOutputDeviceOption? SelectedAudioOutputDevice
    {
        get => _selectedAudioOutputDevice;
        set
        {
            if (SetField(ref _selectedAudioOutputDevice, value) && !_suppressOutputDeviceChange && value is not null)
            {
                _audioOutputDeviceId = value.Id;
                _appState.State.AudioOutputDeviceId = _audioOutputDeviceId;
                _appState.Save();
                SwitchAudioOutputLive();
            }
        }
    }

    public string ActiveAudioOutputText
    {
        get => _activeAudioOutputText;
        private set => SetField(ref _activeAudioOutputText, value);
    }

    // Archive banner properties
    public Visibility ArchiveBannerVisibility => string.IsNullOrWhiteSpace(_activeArchivePath) ? Visibility.Collapsed : Visibility.Visible;
    public string ArchiveBannerText => string.IsNullOrWhiteSpace(_activeArchivePath)
        ? ""
        : $"Archive: {Path.GetFileName(_activeArchivePath)}";

    // Favorites properties
    public string CurrentTrackFavoriteIcon => _appState.IsFavoriteFile(_currentAudioPath) ? "★" : "☆";
    public Brush CurrentTrackFavoriteBrush => _appState.IsFavoriteFile(_currentAudioPath) ? AccentSolidBrush : SecondaryText;
    public Brush CurrentTrackFavoriteBorder => _appState.IsFavoriteFile(_currentAudioPath) ? AccentSolidBrush : BrowserDividerBrush;
    public string CurrentFolderFavoriteIcon => _appState.IsFavoriteFolder(_currentFolderPath) ? "★" : "☆";
    public Brush CurrentFolderFavoriteBrush => _appState.IsFavoriteFolder(_currentFolderPath) ? AccentSolidBrush : SecondaryText;
    public Visibility FavoritesEmptyVisibility => (FavoriteFolders.Count == 0 && FavoriteFiles.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
    public Visibility FavoriteFoldersHeaderVisibility => FavoriteFolders.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility FavoriteFilesHeaderVisibility => FavoriteFiles.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string FavoritesTabHeader => (FavoriteFolders.Count + FavoriteFiles.Count) > 0 ? $"FAV ({FavoriteFolders.Count + FavoriteFiles.Count})" : "FAV";

    public string VolumePercentText => $"{(int)Math.Round(Volume * 100)}";
    public double VolumeFillWidth => (VolumeBarWidth - 2) * Volume;
    public string VolumeIcon => Volume <= 0 ? "\uE74F" : "\uE767";
    public string VolumeToolTip => Volume <= 0 ? "Restore volume" : "Mute";
    public TimeSpan TrackDuration => _trackDuration;

    public bool IsDarkTheme
    {
        get => _isDarkTheme;
        set
        {
            if (SetField(ref _isDarkTheme, value))
            {
                _appState.State.IsDarkTheme = value;
                _appState.Save();
                ApplyTheme();
                OnPropertyChanged(nameof(ThemeButtonIcon));
            }
        }
    }

    public bool ShowSilence
    {
        get => _showSilence;
        set
        {
            if (SetField(ref _showSilence, value))
            {
                _appState.State.ShowSilence = value;
                _appState.Save();
            }
        }
    }

    public bool IncludeSubfolders
    {
        get => _includeSubfolders;
        set
        {
            if (SetField(ref _includeSubfolders, value))
            {
                _appState.State.IncludeSubfolders = value;
                _appState.Save();
                if (!string.IsNullOrWhiteSpace(_currentFolderPath))
                {
                    _ = LoadBrowserFilesAsync(_currentFolderPath, _currentAudioPath);
                }
            }
        }
    }

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetField(ref _searchQuery, value))
            {
                OnPropertyChanged(nameof(SearchPlaceholderVisibility));
                OnPropertyChanged(nameof(ClearSearchVisibility));
                ApplyBrowserFilter();
            }
        }
    }

    public Visibility SearchPlaceholderVisibility => string.IsNullOrEmpty(SearchQuery) ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ClearSearchVisibility => string.IsNullOrEmpty(SearchQuery) ? Visibility.Collapsed : Visibility.Visible;

    public string BrowserStatusText
    {
        get => _browserStatusText;
        set => SetField(ref _browserStatusText, value);
    }

    public string BatchStatusText
    {
        get => _batchStatusText;
        set => SetField(ref _batchStatusText, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set
        {
            if (SetField(ref _statusMessage, value))
            {
                OnPropertyChanged(nameof(StatusMessageVisibility));
            }
        }
    }

    public Visibility StatusMessageVisibility => string.IsNullOrWhiteSpace(StatusMessage) ? Visibility.Collapsed : Visibility.Visible;

    public string TrackFileName
    {
        get => _trackFileName;
        set => SetField(ref _trackFileName, value);
    }

    public string TrackDurationText
    {
        get => _trackDurationText;
        set => SetField(ref _trackDurationText, value);
    }

    public string TrackFormat
    {
        get => _trackFormat;
        set => SetField(ref _trackFormat, value);
    }

    public string TrackFormatBadge
    {
        get => _trackFormatBadge;
        set
        {
            if (SetField(ref _trackFormatBadge, value))
            {
                OnPropertyChanged(nameof(TrackFormatBadgeVisibility));
                OnPropertyChanged(nameof(TrackFormatBadgeBrush));
            }
        }
    }

    public Brush TrackFormatBadgeBrush => AudioFileItem.GetFormatBrush(TrackFormatBadge);

    public Visibility TrackFormatBadgeVisibility => string.IsNullOrWhiteSpace(TrackFormatBadge) ? Visibility.Collapsed : Visibility.Visible;

    public string CurrentTime
    {
        get => _currentTime;
        set => SetField(ref _currentTime, value);
    }

    public string TotalTime
    {
        get => _totalTime;
        set => SetField(ref _totalTime, value);
    }

    public string PlayButtonIcon => _isPlaying ? "\uE769" : "\uE768";
    public bool IsPlaybackActive => _isPlaying;
    public string PlaybackStateText => _isPlaying ? "PLAYING" : "PAUSED";
    public string PlaybackOrderIcon => _playbackOrderMode switch
    {
        PlaybackOrderMode.PlayOnce => "\uE72A",
        PlaybackOrderMode.RepeatOne => "\uE8ED",
        PlaybackOrderMode.Shuffle => "\uE8B1",
        _ => "\uE8EE"
    };
    public string PlaybackOrderToolTip => _playbackOrderMode switch
    {
        PlaybackOrderMode.PlayOnce => "Play once (stop after current track)",
        PlaybackOrderMode.RepeatOne => "Repeat one file",
        PlaybackOrderMode.Shuffle => "Random order",
        _ => "Sequential order (auto-play next)"
    };
    public string ThemeButtonIcon => IsDarkTheme ? "\uE708" : "\uE706";
    public Visibility RmsVisibility => _currentAudioPath is null ? Visibility.Collapsed : Visibility.Visible;

    public double LeftRmsDb { get => _leftRmsDb; private set => SetField(ref _leftRmsDb, value); }
    public double RightRmsDb { get => _rightRmsDb; private set => SetField(ref _rightRmsDb, value); }
    public double LeftPeakDb { get => _leftPeakDb; private set => SetField(ref _leftPeakDb, value); }
    public double RightPeakDb { get => _rightPeakDb; private set => SetField(ref _rightPeakDb, value); }
    public double LeftPeakHoldDb { get => _leftPeakHoldDb; private set => SetField(ref _leftPeakHoldDb, value); }
    public double RightPeakHoldDb { get => _rightPeakHoldDb; private set => SetField(ref _rightPeakHoldDb, value); }
    public bool LeftClipped { get => _leftClipped; private set => SetField(ref _leftClipped, value); }
    public bool RightClipped { get => _rightClipped; private set => SetField(ref _rightClipped, value); }

    public bool IsFrequencyAnalyzerActive => _analyzerMode is AnalyzerDisplayMode.Logarithmic or AnalyzerDisplayMode.Linear;
    public bool IsSoundFieldActive => _analyzerMode == AnalyzerDisplayMode.SoundField;
    public bool IsAnalyzerActive => _analyzerMode != AnalyzerDisplayMode.Off;
    public bool IsAnalyzerLinear => _analyzerMode == AnalyzerDisplayMode.Linear;
    public Visibility WaveformViewVisibility => _analyzerMode == AnalyzerDisplayMode.Off ? Visibility.Visible : Visibility.Collapsed;
    public Visibility AnalyzerViewVisibility => IsFrequencyAnalyzerActive ? Visibility.Visible : Visibility.Collapsed;
    public Visibility SoundFieldViewVisibility => IsSoundFieldActive ? Visibility.Visible : Visibility.Collapsed;
    public string AnalyzerButtonText => _analyzerMode switch
    {
        AnalyzerDisplayMode.Logarithmic => "Freq: Log",
        AnalyzerDisplayMode.Linear => "Freq: Lin",
        AnalyzerDisplayMode.SoundField => "Sound Field",
        _ => "Analyzer"
    };
    public Brush AnalyzerButtonBorder => IsAnalyzerActive ? AccentSolidBrush : BrowserDividerBrush;

    // A/B Track Comparison properties
    private static readonly SolidColorBrush CompareDropHighlightBrush = Brush("#D0E078");
    private static readonly SolidColorBrush CompareDropBgDark = Brush("#364026");
    private static readonly SolidColorBrush CompareDropBgLight = Brush("#E9F2C6");
    public string CompareSlotALabel => _compareSlotAPath is null ? "A" : "A ●";
    public string CompareSlotBLabel => _compareSlotBPath is null ? "B" : "B ●";
    public Brush CompareSlotABorder => _compareDropHoverSlot == 'A'
        ? CompareDropHighlightBrush
        : (_activeCompareSlot == 'A' ? AccentSolidBrush : BrowserDividerBrush);
    public Brush CompareSlotBBorder => _compareDropHoverSlot == 'B'
        ? CompareDropHighlightBrush
        : (_activeCompareSlot == 'B' ? AccentSolidBrush : BrowserDividerBrush);
    public Brush CompareSlotABackground => _compareDropHoverSlot == 'A'
        ? (IsDarkTheme ? CompareDropBgDark : CompareDropBgLight)
        : ControlBackground;
    public Brush CompareSlotBBackground => _compareDropHoverSlot == 'B'
        ? (IsDarkTheme ? CompareDropBgDark : CompareDropBgLight)
        : ControlBackground;
    public bool CanToggleCompareAB => _compareSlotAPath is not null && _compareSlotBPath is not null;
    public Visibility CompareClearVisibility => (_compareSlotAPath is not null || _compareSlotBPath is not null) ? Visibility.Visible : Visibility.Collapsed;
    public string CompareSlotAToolTip => _compareSlotAPath is null
        ? "Click to assign current track to Slot A, or drag & drop an audio file here"
        : $"Slot A: {Path.GetFileName(_compareSlotAPath)} (Click to switch · Right-click or drag & drop to replace)";
    public string CompareSlotBToolTip => _compareSlotBPath is null
        ? "Click to assign current track to Slot B, or drag & drop an audio file here"
        : $"Slot B: {Path.GetFileName(_compareSlotBPath)} (Click to switch · Right-click or drag & drop to replace)";

    public bool HasSelection => _selectionEnd - _selectionStart > 0.00001;
    public Visibility SelectionBarVisibility => HasSelection && !IsAnalyzerActive ? Visibility.Visible : Visibility.Collapsed;

    public Visibility BandIsolationBarVisibility => _hasBandSelection ? Visibility.Visible : Visibility.Collapsed;
    public string BandIsolationRangeText => _hasBandSelection
        ? $"{FormatHz(_bandLowHz)} – {FormatHz(_bandHighHz)}"
        : "";
    public bool IsBandIsolationEnabled
    {
        get => _isBandIsolationEnabled;
        set
        {
            if (SetField(ref _isBandIsolationEnabled, value))
            {
                ApplyBandIsolationToPlayback();
            }
        }
    }
    public double BandIsolationBoostDb
    {
        get => _bandIsolationBoostDb;
        set
        {
            var clamped = Math.Clamp(Math.Round(value), 0, 36);
            if (SetField(ref _bandIsolationBoostDb, clamped))
            {
                OnPropertyChanged(nameof(BandIsolationBoostText));
                ApplyBandIsolationToPlayback();
            }
        }
    }
    public string BandIsolationBoostText => $"+{(int)Math.Round(_bandIsolationBoostDb)}dB";
    public string SelectionText => HasSelection
        ? $"{FormatTime(SelectionStartTime)} - {FormatTime(SelectionEndTime)} ({FormatTime(SelectionEndTime - SelectionStartTime)})"
        : "";
    private TimeSpan SelectionStartTime => _trackDuration > TimeSpan.Zero
        ? TimeSpan.FromTicks((long)(_trackDuration.Ticks * _selectionStart))
        : TimeSpan.Zero;
    private TimeSpan SelectionEndTime => _trackDuration > TimeSpan.Zero
        ? TimeSpan.FromTicks((long)(_trackDuration.Ticks * _selectionEnd))
        : TimeSpan.Zero;

    public bool LoopSelection
    {
        get => _loopSelection;
        set => SetField(ref _loopSelection, value);
    }

    public Visibility InspectorItemsVisibility => TrackDetails.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility InspectorEmptyVisibility => TrackDetails.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
    public Visibility MarkersEmptyVisibility => Markers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility BatchEmptyVisibility => BatchTargets.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public string MarkersTabHeader => Markers.Count > 0 ? $"MARKERS ({Markers.Count})" : "MARKERS";
    public string BatchTabHeader => BatchTargets.Count > 0 ? $"BATCH ({BatchTargets.Count})" : "BATCH";

    public Visibility InspectorTabVisibility => _activeSidebarTab == 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility MarkersTabVisibility => _activeSidebarTab == 1 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility FavoritesTabVisibility => _activeSidebarTab == 2 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility BatchTabVisibility => _activeSidebarTab == 3 ? Visibility.Visible : Visibility.Collapsed;

    public Brush InspectorTabForeground => _activeSidebarTab == 0 ? PrimaryText : SecondaryText;
    public Brush MarkersTabForeground => _activeSidebarTab == 1 ? PrimaryText : SecondaryText;
    public Brush FavoritesTabForeground => _activeSidebarTab == 2 ? PrimaryText : SecondaryText;
    public Brush BatchTabForeground => _activeSidebarTab == 3 ? PrimaryText : SecondaryText;
    public Brush InspectorTabBorder => _activeSidebarTab == 0 ? AccentSolidBrush : Brushes.Transparent;
    public Brush MarkersTabBorder => _activeSidebarTab == 1 ? AccentSolidBrush : Brushes.Transparent;
    public Brush FavoritesTabBorder => _activeSidebarTab == 2 ? AccentSolidBrush : Brushes.Transparent;
    public Brush BatchTabBorder => _activeSidebarTab == 3 ? AccentSolidBrush : Brushes.Transparent;
    private static readonly SolidColorBrush AccentSolidBrush = Brush("#ff7a3d");

    public Brush WindowBackground { get; private set; } = Brushes.Black;
    public Brush TopBarBackground { get; private set; } = Brushes.Black;
    public Brush BottomBarBackground { get; private set; } = Brushes.Black;
    public Brush WaveShellBackground { get; private set; } = Brushes.Black;
    public Brush ControlBackground { get; private set; } = Brushes.Black;
    public Brush PrimaryText { get; private set; } = Brushes.White;
    public Brush SecondaryText { get; private set; } = Brushes.LightGray;
    public Brush BrowserHoverBackground { get; private set; } = Brushes.Black;
    public Brush BrowserHeaderHoverBackground { get; private set; } = Brushes.Black;
    public Brush BrowserSelectionBackground { get; private set; } = Brushes.Black;
    public Brush BrowserSelectionForeground { get; private set; } = Brushes.White;
    public Brush BrowserSelectionBorderBrush { get; private set; } = Brushes.Gray;
    public Brush BrowserDividerBrush { get; private set; } = Brushes.Gray;
    public Brush ScrollThumbBackground { get; private set; } = Brushes.Gray;
    public Brush ScrollThumbHoverBackground { get; private set; } = Brushes.Gray;
    public Brush ScrollButtonForeground { get; private set; } = Brushes.Gray;
    private static readonly LinearGradientBrush VolumeGradient = CreateVolumeGradient();

    private static LinearGradientBrush CreateVolumeGradient()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
            GradientStops =
            [
                new GradientStop(Color.FromArgb(185, 56, 73, 86), 0.00),
                new GradientStop(Color.FromArgb(205, 64, 88, 99), 0.25),
                new GradientStop(Color.FromArgb(225, 70, 118, 104), 0.50),
                new GradientStop(Color.FromArgb(240, 78, 161, 105), 0.78),
                new GradientStop(Color.FromArgb(250, 88, 184, 112), 1.00)
            ]
        };
        brush.Freeze();
        return brush;
    }

    public Brush VolumeFillBrush { get; private set; } = VolumeGradient;

    private void SelectInspectorTab_Click(object sender, RoutedEventArgs e) => SetActiveSidebarTab(0);
    private void SelectMarkersTab_Click(object sender, RoutedEventArgs e) => SetActiveSidebarTab(1);
    private void SelectFavoritesTab_Click(object sender, RoutedEventArgs e) => SetActiveSidebarTab(2);
    private void SelectBatchTab_Click(object sender, RoutedEventArgs e) => SetActiveSidebarTab(3);

    private void SetActiveSidebarTab(int tab)
    {
        if (_activeSidebarTab == tab)
        {
            return;
        }

        _activeSidebarTab = tab;
        NotifySidebarTabs();
    }

    private void NotifySidebarTabs()
    {
        OnPropertyChanged(nameof(InspectorTabVisibility));
        OnPropertyChanged(nameof(MarkersTabVisibility));
        OnPropertyChanged(nameof(FavoritesTabVisibility));
        OnPropertyChanged(nameof(BatchTabVisibility));
        OnPropertyChanged(nameof(InspectorTabForeground));
        OnPropertyChanged(nameof(MarkersTabForeground));
        OnPropertyChanged(nameof(FavoritesTabForeground));
        OnPropertyChanged(nameof(BatchTabForeground));
        OnPropertyChanged(nameof(InspectorTabBorder));
        OnPropertyChanged(nameof(MarkersTabBorder));
        OnPropertyChanged(nameof(FavoritesTabBorder));
        OnPropertyChanged(nameof(BatchTabBorder));
    }

    private async void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Supported media & archives|*.wav;*.flac;*.mp3;*.m4a;*.ogg;*.opus;*.aac;*.aif;*.aiff;*.wma;*.mp4;*.mkv;*.mov;*.webm;*.avi;*.m4v;*.mid;*.midi;*.zip;*.rar;*.7z|Audio files|*.wav;*.flac;*.mp3;*.m4a;*.ogg;*.opus;*.aac;*.aif;*.aiff;*.wma|Video & MIDI|*.mp4;*.mkv;*.mov;*.webm;*.avi;*.m4v;*.mid;*.midi|Archives (ZIP/RAR/7z)|*.zip;*.rar;*.7z|All files|*.*",
            Title = "Open audio, video, MIDI, or archive"
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        if (ArchiveAudioService.IsArchive(dialog.FileName))
        {
            await OpenArchiveInBrowserAsync(dialog.FileName, autoPlayFirst: true);
            return;
        }

        await LoadFileAsync(dialog.FileName);
    }

    private void ToggleShortcutsPopup_Click(object sender, RoutedEventArgs e)
    {
        ShortcutsPopup.IsOpen = !ShortcutsPopup.IsOpen;
    }

    private void CloseShortcutsPopup_Click(object sender, RoutedEventArgs e)
    {
        ShortcutsPopup.IsOpen = false;
    }

    private void ToggleFileAssocPopup_Click(object sender, RoutedEventArgs e)
    {
        if (!FileAssocPopup.IsOpen)
        {
            RefreshFileAssociationOptions();
        }

        FileAssocPopup.IsOpen = !FileAssocPopup.IsOpen;
    }

    private void RefreshFileAssociationOptions()
    {
        var registered = FileAssociationService.GetRegisteredExtensions();
        var isRegistered = FileAssociationService.IsRegistered(out var exePath);

        FileAssociationOptions.Clear();
        foreach (var (ext, _, colorHex) in FileAssociationService.SupportedFormats)
        {
            var isSelected = registered.Count > 0 ? registered.Contains(ext) : true;
            FileAssociationOptions.Add(new FileAssociationOption(
                ext,
                ext.ToUpperInvariant(),
                isSelected,
                Brush(colorHex),
                AudioFileItem.GetFormatIcon(ext)));
        }

        FileAssocStatusText = isRegistered
            ? $"Registered ({registered.Count} formats) → {Path.GetFileName(exePath ?? "AudioWavePlayer.exe")}"
            : "Not registered yet. Click Register to enable 'Open with' & Default Apps.";
    }

    private void RegisterAssociations_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var selected = FileAssociationOptions.Where(o => o.IsSelected).Select(o => o.Extension).ToList();
            if (selected.Count == 0)
            {
                FileAssocStatusText = "Select at least one format first.";
                return;
            }

            FileAssociationService.RegisterAssociations(selected, RegisterFolderContextMenu);
            ShellIconService.ClearFileIconCache();
            BrowserFileList?.Items.Refresh();
            FileAssocStatusText = $"Registered {selected.Count} formats! Use 'Default Apps...' or right-click → Open with.";
            StatusMessage = $"Registered {selected.Count} Windows file associations";
        }
        catch (Exception ex)
        {
            FileAssocStatusText = $"Error: {ex.Message}";
        }
    }

    private void UnregisterAssociations_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            FileAssociationService.UnregisterAssociations();
            ShellIconService.ClearFileIconCache();
            BrowserFileList?.Items.Refresh();
            FileAssocStatusText = "Unregistered AudioWave Player file associations.";
            StatusMessage = "Removed Windows file associations";
        }
        catch (Exception ex)
        {
            FileAssocStatusText = $"Error: {ex.Message}";
        }
    }

    private void OpenDefaultApps_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!FileAssociationService.IsRegistered(out _))
            {
                var selected = FileAssociationOptions.Where(o => o.IsSelected).Select(o => o.Extension).ToList();
                if (selected.Count > 0)
                {
                    FileAssociationService.RegisterAssociations(selected, RegisterFolderContextMenu);
            ShellIconService.ClearFileIconCache();
            BrowserFileList?.Items.Refresh();
                }
            }

            FileAssociationService.OpenWindowsDefaultAppsSettings();
        }
        catch (Exception ex)
        {
            FileAssocStatusText = $"Error: {ex.Message}";
        }
    }

    private async Task LoadFileAsync(string path, CompareSwitchState? compareSwitch = null)
    {
        var loadVersion = ++_loadVersion;
        _loadCancellation?.Cancel();
        var loadCancellation = new CancellationTokenSource();
        _loadCancellation = loadCancellation;
        var cancellationToken = loadCancellation.Token;

        if (ArchiveAudioService.IsArchive(path))
        {
            await OpenArchiveInBrowserAsync(path, autoPlayFirst: true);
            return;
        }

        if (!FfmpegService.IsSupported(path))
        {
            MessageBox.Show(this, "Supported formats: WAV, FLAC, MP3, M4A, OGG, OPUS, AAC, AIFF, WMA, MP4/MKV/MOV/WebM, MIDI (.mid), and ZIP/RAR/7z archives.", "Unsupported file", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var hadActivePlayback = _output is not null;
        var startPosition = compareSwitch?.Position ?? TimeSpan.Zero;
        var shouldAutoPlay = compareSwitch?.WasPlaying ?? true;

        _decodedPath = null;
        _trackLoudness = _loudnessCache.TryGetValue(path, out var cachedLoudness) ? cachedLoudness : null;
        _currentAutoGainDb = _trackLoudness is not null
            ? LoudnessService.ComputeNormalizeGainDb(_trackLoudness.IntegratedLufs)
            : 0.0;
        LiveLufsReadoutText = _trackLoudness is not null
            ? $"{_trackLoudness.IntegratedLufs:0.0} LUFS"
            : "";
        OnPropertyChanged(nameof(AutoNormalizeButtonText));
        _spectrogramCancellation?.Cancel();
        _spectrogramSourcePath = null;
        SpectrogramBitmap = null;
        ClearDetailSpectrogram();
        _trackPeakDb = null;
        _trackRmsDb = null;
        _trackClipSamples = 0;
        if (compareSwitch is null)
        {
            StatusMessage = "";
            Waveform.ResetZoom();
            ClearSelection();
        }
        TrackFileName = $"Loading: {Path.GetFileName(path)}";
        TrackDurationText = "";
        TrackFormat = "Decoding and building waveform...";
        TrackFormatBadge = "";
        Peaks = [];
        WaveformChannelCount = 1;
        Markers.Clear();
        NotifyMarkerProperties();
        _rmsLevels = [];
        _peakLevels = [];
        ResetMeters();
        PlaybackProgress = 0;
        CurrentTime = FormatTime(startPosition);
        TotalTime = "0:00.000";
        if (!hadActivePlayback)
        {
            StopPlayback();
        }

        var playbackStarted = false;

        try
        {
            // Only use direct playback for formats with rock-solid native NAudio readers (.wav / .mp3).
            // FLAC/M4A/OGG/OPUS decode via FFmpeg (~90ms) to native PCM WAV, avoiding Windows MSFlacDecoder.dll seek hangs.
            var ext = Path.GetExtension(path);
            var canUseDirectPlayback =
                ext.Equals(".wav", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase);

            var directPlayback = canUseDirectPlayback
                ? await Task.Run(() => TryCreatePlaybackContext(path), cancellationToken)
                : null;
            if (directPlayback is not null && loadVersion == _loadVersion && !cancellationToken.IsCancellationRequested)
            {
                ActivatePlayback(directPlayback, startPosition, shouldAutoPlay);
                playbackStarted = true;
                TrackFileName = Path.GetFileNameWithoutExtension(path);
                TrackDurationText = FormatTime(_trackDuration);
                TrackFormat = "Preparing waveform...";
                TrackFormatBadge = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
                TotalTime = FormatTime(_trackDuration);
                SetCurrentAudioPath(path);
                LoadMarkersForCurrentTrack();
                if (compareSwitch is null)
                {
                    _ = Dispatcher.BeginInvoke(() => UpdateBrowserForFile(path), DispatcherPriority.ContextIdle);
                }
                await Task.Yield();
            }

            _ffmpeg ??= new FfmpegService();
            var decodedPathForLoad = await _ffmpeg.DecodeToPortableWavAsync(path, cancellationToken);
            if (loadVersion != _loadVersion || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            _decodedPath = decodedPathForLoad;
            var info = _ffmpeg.ReadTrackInfo(path, _decodedPath);
            UpdateInspector(info, path);

            TrackFileName = Path.GetFileNameWithoutExtension(info.FileName);
            TrackDurationText = FormatTime(info.Duration);
            TrackFormat = info.FormatLine;
            TrackFormatBadge = info.FormatName;
            TotalTime = FormatTime(info.Duration);
            if (!playbackStarted)
            {
                var decodedPlayback = await Task.Run(() => TryCreatePlaybackContext(_decodedPath), cancellationToken);
                if (decodedPlayback is null)
                {
                    throw new InvalidOperationException("Could not initialize audio playback.");
                }

                ActivatePlayback(decodedPlayback, startPosition, shouldAutoPlay);
                SetCurrentAudioPath(path);
                LoadMarkersForCurrentTrack();
                if (compareSwitch is null)
                {
                    UpdateBrowserForFile(path);
                }
                playbackStarted = true;
            }

            if (compareSwitch is not null)
            {
                RefreshPlaybackPosition();
            }

            var decodedPath = _decodedPath;
            var waveformData = await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return _ffmpeg.GetOrBuildWaveformData(path, decodedPath, cancellationToken);
            }, cancellationToken);

            if (loadVersion != _loadVersion || decodedPath != _decodedPath || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            Peaks = waveformData.Peaks;
            WaveformChannelCount = waveformData.PeakChannels;
            TrackSampleRate = info.SampleRate;
            _trackChannelCount = Math.Clamp(info.Channels, 1, 8);
            LevelMeter.SetChannelCount(_trackChannelCount);
            OnPropertyChanged(nameof(MeterColumnWidth));
            _rmsLevels = waveformData.RmsLevels;
            _peakLevels = waveformData.PeakLevels;
            _trackPeakDb = waveformData.TrackPeakDb;
            _trackRmsDb = waveformData.TrackRmsDb;
            _trackClipSamples = waveformData.ClipSampleCount;
            UpdateInspector(info, path);
            UpdateMeters(PlaybackProgress);

            if (SpectrogramBlend > 0.001)
            {
                _ = EnsureSpectrogramLoadedAsync();
            }

            // Compute EBU R128 Loudness (Integrated LUFS, Short-Term LUFS, True Peak dBTP) in background
            _ = AnalyzeTrackLoudnessAsync(path, decodedPath, info, loadVersion, cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (loadVersion != _loadVersion)
            {
                return;
            }

            if (playbackStarted)
            {
                TrackFormat = $"Playback started. Waveform unavailable: {ex.Message}";
                return;
            }

            MessageBox.Show(this, ex.Message, "Could not load audio", MessageBoxButton.OK, MessageBoxImage.Error);
            TrackFileName = "Open an audio file";
            TrackDurationText = "";
            TrackFormat = "Put ffmpeg.exe in ./ffmpeg/ffmpeg.exe or add FFmpeg to PATH";
            TrackFormatBadge = "";
        }
    }

    #region Transport & Pitch/Speed

    private void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (_reader is null && _decodedPath is null)
        {
            return;
        }

        if (_output is null && _decodedPath is not null)
        {
            var context = TryCreatePlaybackContext(_decodedPath);
            if (context is not null)
            {
                ActivatePlayback(context, GetCurrentVisualTime());
                PausePlayback();
            }
        }

        if (_output is null)
        {
            return;
        }

        if (_isPlaying)
        {
            PausePlayback();
            return;
        }

        // If a waveform selection is active, ensure it loops and jump to selection start when outside it.
        if (HasSelection)
        {
            LoopSelection = true;
            if (PlaybackProgress < _selectionStart - 0.0005 || PlaybackProgress >= _selectionEnd - 0.0005)
            {
                SeekTo(_selectionStart);
                return;
            }
        }

        StartPlayback();
    }

    private void StartPlayback()
    {
        if (_output is null)
        {
            return;
        }

        var resumeTime = GetCurrentVisualTime();
        _output.Play();
        SetPlaying(true);
        StartVisualClock(resumeTime);
    }

    private void PausePlayback()
    {
        if (_output is null)
        {
            return;
        }

        _output.Pause();
        SyncClockToVisualPosition();
        SetPlaying(false);
        if (IsFrequencyAnalyzerActive)
        {
            FrequencyAnalyzer.Reset();
        }

        if (IsSoundFieldActive)
        {
            SoundField.Reset();
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => StopPlayback();

    private async void PreviousTrack_Click(object sender, RoutedEventArgs e) => await PlayAdjacentTrackAsync(-1);

    private async void NextTrack_Click(object sender, RoutedEventArgs e) => await PlayNextTrackAsync();

    private void Restart_Click(object sender, RoutedEventArgs e)
    {
        SeekTo(HasSelection ? _selectionStart : 0);
        if (_output is not null && !_isPlaying)
        {
            RefreshPlaybackPosition();
        }
    }

    private void TogglePlaybackOrder_Click(object sender, RoutedEventArgs e)
    {
        _playbackOrderMode = _playbackOrderMode switch
        {
            PlaybackOrderMode.PlayOnce => PlaybackOrderMode.Sequential,
            PlaybackOrderMode.Sequential => PlaybackOrderMode.RepeatOne,
            PlaybackOrderMode.RepeatOne => PlaybackOrderMode.Shuffle,
            _ => PlaybackOrderMode.PlayOnce
        };

        _appState.State.PlaybackOrder = (int)_playbackOrderMode;
        _appState.Save();
        OnPropertyChanged(nameof(PlaybackOrderIcon));
        OnPropertyChanged(nameof(PlaybackOrderToolTip));
        StatusMessage = $"Playback mode: {PlaybackOrderToolTip}";
    }

    private void PitchDown_Click(object sender, RoutedEventArgs e) => PitchSemitones = Math.Max(-12, Math.Floor(PitchSemitones) - 1);
    private void PitchUp_Click(object sender, RoutedEventArgs e) => PitchSemitones = Math.Min(12, Math.Ceiling(PitchSemitones) + 1);
    private void ResetPitch_Click(object sender, RoutedEventArgs e) => UpdatePitchAndRate(0, 0);
    private void ResetCents_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        PitchCents = 0;
        e.Handled = true;
    }

    private void PitchCents_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 5 : 1;
        PitchCents += e.Delta > 0 ? step : -step;
        e.Handled = true;
    }

    private void ToggleAutoNormalize_Click(object sender, RoutedEventArgs e) => AutoNormalizeEnabled = !AutoNormalizeEnabled;

    private void ToggleAudioMonitorPopup_Click(object sender, RoutedEventArgs e)
    {
        if (!AudioMonitorPopup.IsOpen)
        {
            RefreshAudioOutputDevices();
        }

        AudioMonitorPopup.IsOpen = !AudioMonitorPopup.IsOpen;
    }

    private void SetMonitorMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && Enum.TryParse<MonitorMode>(tag, out var mode))
        {
            SetMonitorMode(mode);
        }
    }

    private void SetMonitorMode(MonitorMode mode)
    {
        _monitorMode = mode;
        _appState.State.MonitorMode = (int)mode;
        _appState.Save();
        if (_monitorGain is not null) _monitorGain.Mode = mode;
        NotifyMonitorProperties();
        StatusMessage = $"Monitor: {mode}";
    }

    private void ResetChannelMask_Click(object sender, RoutedEventArgs e)
    {
        LevelMeter.ClearChannelMask();
        StatusMessage = "Reset multichannel mute/solo";
    }

    private void LevelMeter_ChannelMaskChanged(object? sender, EventArgs e)
    {
        _monitorGain?.SetChannelMask(LevelMeter.ChannelMuted, LevelMeter.ChannelSolo);
    }

    private void SetOutputMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && Enum.TryParse<AudioOutputMode>(tag, out var mode))
        {
            _audioOutputMode = mode;
            _appState.State.AudioOutputMode = (int)mode;
            _appState.Save();
            SwitchAudioOutputLive();
        }
    }

    private void RefreshAudioDevices_Click(object sender, RoutedEventArgs e) => RefreshAudioOutputDevices();

    private void RefreshAudioOutputDevices()
    {
        _suppressOutputDeviceChange = true;
        try
        {
            var devices = AudioOutputService.GetOutputDevices();
            AudioOutputDevices.Clear();
            foreach (var d in devices)
            {
                AudioOutputDevices.Add(d);
            }

            SelectedAudioOutputDevice =
                AudioOutputDevices.FirstOrDefault(d => d.Id.Equals(_audioOutputDeviceId, StringComparison.OrdinalIgnoreCase))
                ?? AudioOutputDevices.FirstOrDefault();
        }
        finally
        {
            _suppressOutputDeviceChange = false;
        }
    }

    private void SwitchAudioOutputLive()
    {
        var sourcePath = _decodedPath ?? _currentAudioPath;
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            ActiveAudioOutputText = $"{_audioOutputMode} · {SelectedAudioOutputDevice?.DisplayName ?? "System Default"}";
            return;
        }

        var pos = GetCurrentVisualTime();
        var wasPlaying = _isPlaying;
        var ctx = TryCreatePlaybackContext(sourcePath);
        if (ctx is not null)
        {
            ActivatePlayback(ctx, pos, autoPlay: wasPlaying);
            StatusMessage = $"Audio output → {ActiveAudioOutputText}";
        }
    }

    private async Task AnalyzeTrackLoudnessAsync(string path, string decodedPath, AudioTrackInfo info, int loadVersion, CancellationToken ct)
    {
        try
        {
            LoudnessAnalysis analysis;
            if (!_loudnessCache.TryGetValue(path, out analysis!))
            {
                analysis = await Task.Run(() =>
                {
                    var prev = Thread.CurrentThread.Priority;
                    try
                    {
                        Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                        return LoudnessService.AnalyzeWav(decodedPath, ct);
                    }
                    finally
                    {
                        Thread.CurrentThread.Priority = prev;
                    }
                }, ct);
                _loudnessCache[path] = analysis;
            }

            if (loadVersion != _loadVersion || ct.IsCancellationRequested)
            {
                return;
            }

            _trackLoudness = analysis;
            _currentAutoGainDb = LoudnessService.ComputeNormalizeGainDb(analysis.IntegratedLufs);
            _monitorGain?.SetAutoGainDb(_currentAutoGainDb);
            LiveLufsReadoutText = analysis.IntegratedLufs <= LoudnessService.FloorLufs + 0.5
                ? ""
                : $"{analysis.IntegratedLufs:0.0} LUFS";
            OnPropertyChanged(nameof(AutoNormalizeButtonText));
            UpdateInspector(info, path);
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            // Loudness analysis is optional and must not interrupt playback.
        }
    }

    private async void ExportAllMarkerSlices_Click(object sender, RoutedEventArgs e)
    {
        if (_currentAudioPath is null || _trackDuration <= TimeSpan.Zero || Markers.Count == 0)
        {
            StatusMessage = "Add at least 1 marker first to export slices";
            return;
        }

        var parentDir = PickFolder("Select output folder for marker slices");
        if (parentDir is null)
        {
            return;
        }

        var trackBase = Path.GetFileNameWithoutExtension(_currentAudioPath);
        foreach (var bad in Path.GetInvalidFileNameChars()) trackBase = trackBase.Replace(bad, '_');
        var outDir = Path.Combine(parentDir, $"{trackBase}_slices");

        var ordered = Markers.OrderBy(m => m.Position).ToList();
        var slices = new List<(string Label, TimeSpan Start, TimeSpan End)>();
        if (ordered[0].Time > TimeSpan.FromMilliseconds(150))
        {
            slices.Add(("Intro", TimeSpan.Zero, ordered[0].Time));
        }

        for (var i = 0; i < ordered.Count; i++)
        {
            var start = ordered[i].Time;
            var end = i + 1 < ordered.Count ? ordered[i + 1].Time : _trackDuration;
            slices.Add((ordered[i].Name, start, end));
        }

        try
        {
            StatusMessage = $"Exporting {slices.Count} marker slice(s)...";
            _ffmpeg ??= new FfmpegService();
            var src = _decodedPath is not null && File.Exists(_decodedPath) ? _decodedPath : _currentAudioPath;
            var created = await _ffmpeg.ExtractMultiSlicesToWavAsync(src, slices, outDir, CancellationToken.None);
            StatusMessage = $"Exported {created.Count} WAV slices → {Path.GetFileName(outDir)}";
            FileOperationsService.RevealInExplorer(outDir);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Multi-slice export failed: {ex.Message}";
        }
    }

    #region Favorites / Bookmarks

    private void RefreshFavoritesCollections()
    {
        FavoriteFolders.Clear();
        foreach (var dir in _appState.State.FavoriteFolders)
        {
            var name = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrWhiteSpace(name)) name = dir;
            FavoriteFolders.Add(new FavoriteEntry(name, dir, true));
        }

        FavoriteFiles.Clear();
        foreach (var file in _appState.State.FavoriteFiles)
        {
            FavoriteFiles.Add(new FavoriteEntry(Path.GetFileName(file), file, false));
        }

        NotifyFavoritesProperties();
    }

    private void NotifyFavoritesProperties()
    {
        OnPropertyChanged(nameof(CurrentTrackFavoriteIcon));
        OnPropertyChanged(nameof(CurrentTrackFavoriteBrush));
        OnPropertyChanged(nameof(CurrentTrackFavoriteBorder));
        OnPropertyChanged(nameof(CurrentFolderFavoriteIcon));
        OnPropertyChanged(nameof(CurrentFolderFavoriteBrush));
        OnPropertyChanged(nameof(FavoritesEmptyVisibility));
        OnPropertyChanged(nameof(FavoriteFoldersHeaderVisibility));
        OnPropertyChanged(nameof(FavoriteFilesHeaderVisibility));
        OnPropertyChanged(nameof(FavoritesTabHeader));
    }

    private void ToggleFavoriteCurrentTrack_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_currentAudioPath) || !File.Exists(_currentAudioPath))
        {
            StatusMessage = "Open a track first to bookmark it";
            return;
        }

        var added = _appState.ToggleFavoriteFile(_currentAudioPath);
        RefreshFavoritesCollections();
        StatusMessage = added
            ? $"Bookmarked track: {Path.GetFileName(_currentAudioPath)}"
            : $"Removed track bookmark: {Path.GetFileName(_currentAudioPath)}";
    }

    private void ToggleFavoriteCurrentFolder_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_currentFolderPath) || !Directory.Exists(_currentFolderPath))
        {
            StatusMessage = "Select a folder first to bookmark it";
            return;
        }

        var added = _appState.ToggleFavoriteFolder(_currentFolderPath);
        RefreshFavoritesCollections();
        StatusMessage = added
            ? $"Bookmarked folder: {Path.GetFileName(_currentFolderPath.TrimEnd(Path.DirectorySeparatorChar))}"
            : "Removed folder bookmark";
    }

    private void ContextToggleFavorite_Click(object sender, RoutedEventArgs e)
    {
        var item = BrowserFileList.SelectedItem as AudioFileItem;
        var path = item?.FullPath ?? _currentAudioPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
        var added = _appState.ToggleFavoriteFile(path);
        RefreshFavoritesCollections();
        StatusMessage = added ? $"Bookmarked: {Path.GetFileName(path)}" : $"Removed bookmark: {Path.GetFileName(path)}";
    }

    private async void FavoriteFolderOpen_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FavoriteEntry entry } && Directory.Exists(entry.FullPath))
        {
            var node = EnsureFolderPathVisible(entry.FullPath);
            await LoadBrowserFilesAsync(entry.FullPath, _currentAudioPath);
            if (node is not null)
            {
                _ = Dispatcher.BeginInvoke(() => SelectFolderNode(node), DispatcherPriority.Loaded);
            }
        }
    }

    private async void FavoriteFilePlay_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FavoriteEntry entry } && File.Exists(entry.FullPath))
        {
            await LoadFileAsync(entry.FullPath);
        }
    }

    private void RemoveFavoriteFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FavoriteEntry entry })
        {
            _appState.RemoveFavoriteFolder(entry.FullPath);
            RefreshFavoritesCollections();
            StatusMessage = $"Removed folder bookmark: {entry.Name}";
            e.Handled = true;
        }
    }

    private void RemoveFavoriteFile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FavoriteEntry entry })
        {
            _appState.RemoveFavoriteFile(entry.FullPath);
            RefreshFavoritesCollections();
            StatusMessage = $"Removed bookmark: {entry.Name}";
            e.Handled = true;
        }
    }

    #endregion

    private void ToggleTheme_Click(object sender, RoutedEventArgs e) => IsDarkTheme = !IsDarkTheme;

    private void ToggleMute_Click(object sender, RoutedEventArgs e)
    {
        if (Volume > 0)
        {
            _previousVolume = Volume;
            Volume = 0;
            return;
        }

        Volume = _previousVolume > 0 ? _previousVolume : 0.80;
    }

    #endregion

    #region Waveform, Selection, Markers & Slicing

    private void Waveform_SeekRequested(object? sender, double progress) => SeekTo(progress);

    private void Waveform_SelectionChanged(object? sender, WaveformSelectionEventArgs e)
    {
        var hadSelection = HasSelection;
        _selectionStart = Math.Clamp(Math.Min(e.Start, e.End), 0, 1);
        _selectionEnd = Math.Clamp(Math.Max(e.Start, e.End), 0, 1);

        // Automatically enable looping whenever a deliberate selection (>= 50 ms) is drawn.
        var selectionDurationMs = _trackDuration > TimeSpan.Zero
            ? (_selectionEnd - _selectionStart) * _trackDuration.TotalMilliseconds
            : 0;
        if (HasSelection && selectionDurationMs >= 50 && (!hadSelection || e.IsFinal))
        {
            LoopSelection = true;
        }
        else if (!HasSelection)
        {
            LoopSelection = false;
        }

        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectionBarVisibility));
        OnPropertyChanged(nameof(SelectionText));
    }

    private void Waveform_ViewportChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(ZoomPercentText));
        OnPropertyChanged(nameof(WaveformPanVisibility));
        OnPropertyChanged(nameof(WaveformPanViewport));
        OnPropertyChanged(nameof(WaveformPanMax));
        OnPropertyChanged(nameof(WaveformPanValue));
        ScheduleDetailSpectrogramRender();
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => Waveform.ZoomIn();
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => Waveform.ZoomOut();
    private void ResetZoom_Click(object sender, RoutedEventArgs e) => Waveform.ResetZoom();

    private void BlendWaveOnly_Click(object sender, RoutedEventArgs e)
    {
        SetAnalyzerMode(AnalyzerDisplayMode.Off);
        SpectrogramBlend = 0.0;
    }

    private void BlendBoth_Click(object sender, RoutedEventArgs e)
    {
        SetAnalyzerMode(AnalyzerDisplayMode.Off);
        SpectrogramBlend = 0.5;
    }

    private void BlendSpecOnly_Click(object sender, RoutedEventArgs e)
    {
        SetAnalyzerMode(AnalyzerDisplayMode.Off);
        SpectrogramBlend = 1.0;
    }

    private void ToggleSpectrogramScale_Click(object sender, RoutedEventArgs e) => IsLinearSpectrogram = !IsLinearSpectrogram;

    private void FrequencyAnalyzer_BandSelectionChanged(object? sender, FrequencyBandSelectionEventArgs e)
    {
        _hasBandSelection = e.IsActive && e.HighHz > e.LowHz + 5.0;
        _bandLowHz = _hasBandSelection ? e.LowHz : 0;
        _bandHighHz = _hasBandSelection ? e.HighHz : 0;
        _isBandIsolationEnabled = _hasBandSelection;

        OnPropertyChanged(nameof(BandIsolationBarVisibility));
        OnPropertyChanged(nameof(BandIsolationRangeText));
        OnPropertyChanged(nameof(IsBandIsolationEnabled));
        ApplyBandIsolationToPlayback();
    }

    private void ClearBandIsolation_Click(object sender, RoutedEventArgs e)
    {
        FrequencyAnalyzer.ClearBandSelection();
        _hasBandSelection = false;
        _isBandIsolationEnabled = false;
        _bandLowHz = 0;
        _bandHighHz = 0;
        OnPropertyChanged(nameof(BandIsolationBarVisibility));
        OnPropertyChanged(nameof(BandIsolationRangeText));
        OnPropertyChanged(nameof(IsBandIsolationEnabled));
        ApplyBandIsolationToPlayback();
    }

    private void ApplyBandIsolationToPlayback()
    {
        _bandIsolation?.SetBand(_hasBandSelection && _isBandIsolationEnabled, _bandLowHz, _bandHighHz, _bandIsolationBoostDb);
    }

    private static string FormatHz(double hz) =>
        hz >= 1000 ? $"{hz / 1000:0.00} kHz" : $"{hz:0} Hz";

    private void CycleAnalyzerMode_Click(object sender, RoutedEventArgs e)
    {
        var next = _analyzerMode switch
        {
            AnalyzerDisplayMode.Off => AnalyzerDisplayMode.Logarithmic,
            AnalyzerDisplayMode.Logarithmic => AnalyzerDisplayMode.Linear,
            AnalyzerDisplayMode.Linear => AnalyzerDisplayMode.SoundField,
            _ => AnalyzerDisplayMode.Off
        };
        SetAnalyzerMode(next);
    }

    private void SetAnalyzerMode(AnalyzerDisplayMode mode)
    {
        if (_analyzerMode == mode)
        {
            return;
        }

        _analyzerMode = mode;
        OnPropertyChanged(nameof(IsFrequencyAnalyzerActive));
        OnPropertyChanged(nameof(IsSoundFieldActive));
        OnPropertyChanged(nameof(IsAnalyzerActive));
        OnPropertyChanged(nameof(IsAnalyzerLinear));
        OnPropertyChanged(nameof(WaveformViewVisibility));
        OnPropertyChanged(nameof(AnalyzerViewVisibility));
        OnPropertyChanged(nameof(SoundFieldViewVisibility));
        OnPropertyChanged(nameof(AnalyzerButtonText));
        OnPropertyChanged(nameof(AnalyzerButtonBorder));
        OnPropertyChanged(nameof(SelectionBarVisibility));

        if (!IsFrequencyAnalyzerActive || !_isPlaying)
        {
            FrequencyAnalyzer.Reset();
        }

        if (!IsSoundFieldActive || !_isPlaying)
        {
            SoundField.Reset();
        }
    }

    private async Task EnsureSpectrogramLoadedAsync()
    {
        var decodedPath = _decodedPath;
        if (string.IsNullOrWhiteSpace(decodedPath) || !File.Exists(decodedPath))
        {
            return;
        }

        var linear = IsLinearSpectrogram;
        if (_spectrogramSourcePath == decodedPath && _spectrogramBuiltLinear == linear && SpectrogramBitmap is not null)
        {
            ScheduleDetailSpectrogramRender();
            return;
        }

        _spectrogramCancellation?.Cancel();
        var cts = new CancellationTokenSource();
        _spectrogramCancellation = cts;
        var ct = cts.Token;

        _isSpectrogramLoading = true;
        OnPropertyChanged(nameof(SpectrogramBlendLabel));

        try
        {
            var data = await Task.Run(() => SpectrogramService.BuildSpectrogram(decodedPath, linear, ct), ct);
            if (!ct.IsCancellationRequested && decodedPath == _decodedPath && linear == IsLinearSpectrogram)
            {
                _spectrogramSourcePath = decodedPath;
                _spectrogramBuiltLinear = linear;
                TrackSampleRate = data.SampleRate;
                SpectrogramBitmap = data.Bitmap;
                ScheduleDetailSpectrogramRender();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            // Spectrogram is optional visual analysis; playback must not be affected.
        }
        finally
        {
            if (ReferenceEquals(_spectrogramCancellation, cts))
            {
                _isSpectrogramLoading = false;
                OnPropertyChanged(nameof(SpectrogramBlendLabel));
            }
        }
    }

    private void ClearDetailSpectrogram()
    {
        _spectrogramDetailCancellation?.Cancel();
        _detailSpectrogramSourcePath = null;
        DetailSpectrogramBitmap = null;
        DetailSpectrogramStart = 0;
        DetailSpectrogramEnd = 1;
    }

    private void ScheduleDetailSpectrogramRender()
    {
        if (Waveform is null)
        {
            return;
        }

        var viewStart = Waveform.ViewStart;
        var viewEnd = Waveform.ViewEnd;
        var viewSpan = Waveform.ViewSpan;

        if (viewSpan >= 0.99 || _spectrogramBlend <= 0.001)
        {
            ClearDetailSpectrogram();
            return;
        }

        var decodedPath = _decodedPath;
        if (string.IsNullOrWhiteSpace(decodedPath) || !File.Exists(decodedPath) || viewSpan >= 0.90)
        {
            return;
        }

        var linear = IsLinearSpectrogram;

        // Skip re-render if existing detail bitmap already covers the viewport at high enough resolution
        if (DetailSpectrogramBitmap is not null &&
            _detailSpectrogramSourcePath == decodedPath &&
            _detailSpectrogramBuiltLinear == linear)
        {
            var cachedSpan = DetailSpectrogramEnd - DetailSpectrogramStart;
            if (viewStart >= DetailSpectrogramStart - 0.0001 &&
                viewEnd <= DetailSpectrogramEnd + 0.0001 &&
                cachedSpan <= viewSpan * 1.65)
            {
                return;
            }
        }

        _spectrogramDetailCancellation?.Cancel();
        var cts = new CancellationTokenSource();
        _spectrogramDetailCancellation = cts;
        var ct = cts.Token;

        // Add small horizontal margin around the visible window so gentle panning stays crisp without re-rendering
        var margin = viewSpan * 0.15;
        var reqStart = Math.Max(0.0, viewStart - margin);
        var reqEnd = Math.Min(1.0, viewEnd + margin);
        var targetColumns = (int)Math.Clamp(Math.Ceiling(Waveform.ActualWidth * 1.25), 600, 1400);

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(110, ct);
                var prevPriority = Thread.CurrentThread.Priority;
                try
                {
                    Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                    var region = SpectrogramService.BuildSpectrogramRegion(decodedPath, linear, reqStart, reqEnd, targetColumns, ct);
                    if (ct.IsCancellationRequested || region.Bitmap is null)
                    {
                        return;
                    }

                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (!ct.IsCancellationRequested && decodedPath == _decodedPath && linear == IsLinearSpectrogram && Waveform.ViewSpan < 0.98)
                        {
                            _detailSpectrogramSourcePath = decodedPath;
                            _detailSpectrogramBuiltLinear = linear;
                            DetailSpectrogramStart = region.ViewStart;
                            DetailSpectrogramEnd = region.ViewEnd;
                            DetailSpectrogramBitmap = region.Bitmap;
                        }
                    }, DispatcherPriority.Background, ct);
                }
                finally
                {
                    Thread.CurrentThread.Priority = prevPriority;
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
                // Detail spectrogram is optional; overview spectrogram remains visible.
            }
        }, CancellationToken.None);
    }

    #region A/B Track Comparison

    private async void CompareSlotA_Click(object sender, RoutedEventArgs e)
    {
        if (_compareSlotAPath is null || Keyboard.Modifiers == ModifierKeys.Shift)
        {
            AssignCompareSlot('A', _currentAudioPath);
            return;
        }

        if (_activeCompareSlot == 'A')
        {
            StatusMessage = $"Slot A active: {Path.GetFileName(_compareSlotAPath)} (Right-click A to replace)";
            return;
        }

        await SwitchCompareSlotAsync('A');
    }

    private void CompareSlotA_RightClick(object sender, MouseButtonEventArgs e)
    {
        AssignCompareSlot('A', _currentAudioPath);
        e.Handled = true;
    }

    private async void CompareSlotB_Click(object sender, RoutedEventArgs e)
    {
        if (_compareSlotBPath is null || Keyboard.Modifiers == ModifierKeys.Shift)
        {
            AssignCompareSlot('B', _currentAudioPath);
            return;
        }

        if (_activeCompareSlot == 'B')
        {
            StatusMessage = $"Slot B active: {Path.GetFileName(_compareSlotBPath)} (Right-click B to replace)";
            return;
        }

        await SwitchCompareSlotAsync('B');
    }

    private void CompareSlotB_RightClick(object sender, MouseButtonEventArgs e)
    {
        AssignCompareSlot('B', _currentAudioPath);
        e.Handled = true;
    }

    private void CompareSlotA_DragOver(object sender, DragEventArgs e) => HandleCompareSlotDragOver('A', e);
    private void CompareSlotB_DragOver(object sender, DragEventArgs e) => HandleCompareSlotDragOver('B', e);

    private void HandleCompareSlotDragOver(char slot, DragEventArgs e)
    {
        var path = GetFirstSupportedDropFile(e);
        if (path is not null)
        {
            DragDropOverlay.Visibility = Visibility.Collapsed;
            if (_compareDropHoverSlot != slot)
            {
                _compareDropHoverSlot = slot;
                NotifyCompareProperties();
            }

            e.Effects = DragDropEffects.Copy;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }

        e.Handled = true;
    }

    private void CompareSlot_DragLeave(object sender, DragEventArgs e)
    {
        if (_compareDropHoverSlot is not null)
        {
            _compareDropHoverSlot = null;
            NotifyCompareProperties();
        }
    }

    private async void CompareSlotA_Drop(object sender, DragEventArgs e) => await HandleCompareSlotDropAsync('A', e);
    private async void CompareSlotB_Drop(object sender, DragEventArgs e) => await HandleCompareSlotDropAsync('B', e);

    private async Task HandleCompareSlotDropAsync(char slot, DragEventArgs e)
    {
        _compareDropHoverSlot = null;
        DragDropOverlay.Visibility = Visibility.Collapsed;
        var path = GetFirstSupportedDropFile(e);
        e.Effects = path is not null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;

        if (path is null)
        {
            NotifyCompareProperties();
            return;
        }

        var wasActiveSlot = _activeCompareSlot == slot;

        // If another track is already loaded and the opposite compare slot is still empty,
        // auto-assign the currently loaded track to the opposite slot so A↔B works immediately.
        if (!string.IsNullOrWhiteSpace(_currentAudioPath) &&
            !_currentAudioPath.Equals(path, StringComparison.OrdinalIgnoreCase))
        {
            if (slot == 'A' && _compareSlotBPath is null)
            {
                _compareSlotBPath = _currentAudioPath;
                _ = PreDecodeForCompareAsync(_currentAudioPath);
            }
            else if (slot == 'B' && _compareSlotAPath is null)
            {
                _compareSlotAPath = _currentAudioPath;
                _ = PreDecodeForCompareAsync(_currentAudioPath);
            }
        }

        AssignCompareSlot(slot, path);

        if (_currentAudioPath is null)
        {
            await LoadFileAsync(path);
        }
        else if (wasActiveSlot)
        {
            await SwitchCompareSlotAsync(slot);
        }
        else if (CanToggleCompareAB)
        {
            StatusMessage = $"Slot {slot} ← {Path.GetFileName(path)} (press B or A↔B to compare)";
        }
    }

    private async void ToggleCompareAB_Click(object sender, RoutedEventArgs e) => await ToggleCompareABAsync();

    private void ClearCompareSlots_Click(object sender, RoutedEventArgs e)
    {
        _compareSlotAPath = null;
        _compareSlotBPath = null;
        _activeCompareSlot = null;
        NotifyCompareProperties();
        StatusMessage = "Cleared A/B comparison slots";
    }

    private void ContextLoadSlotA_Click(object sender, RoutedEventArgs e)
    {
        var path = (BrowserFileList.SelectedItem as AudioFileItem)?.FullPath ?? _currentAudioPath;
        AssignCompareSlot('A', path);
    }

    private void ContextLoadSlotB_Click(object sender, RoutedEventArgs e)
    {
        var path = (BrowserFileList.SelectedItem as AudioFileItem)?.FullPath ?? _currentAudioPath;
        AssignCompareSlot('B', path);
    }

    private void AssignCompareSlot(char slot, string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path) || !FfmpegService.IsSupported(path))
        {
            StatusMessage = $"Open or select an audio track first to assign Compare Slot {slot}";
            return;
        }

        if (slot == 'A')
        {
            _compareSlotAPath = path;
        }
        else
        {
            _compareSlotBPath = path;
        }

        UpdateActiveCompareSlot();
        NotifyCompareProperties();
        StatusMessage = $"Slot {slot} ← {Path.GetFileName(path)}";

        // Warm FFmpeg portable WAV cache in background so A↔B flips are near-instant
        _ = PreDecodeForCompareAsync(path);
    }

    private async Task PreDecodeForCompareAsync(string path)
    {
        try
        {
            _ffmpeg ??= new FfmpegService();
            var decoded = await _ffmpeg.DecodeToPortableWavAsync(path, CancellationToken.None);
            _ = Task.Run(() => _ffmpeg.GetOrBuildWaveformData(path, decoded, CancellationToken.None));
        }
        catch
        {
            // Pre-decode is purely an optimization.
        }
    }

    private async Task ToggleCompareABAsync()
    {
        if (!CanToggleCompareAB)
        {
            return;
        }

        var nextSlot = _activeCompareSlot == 'A' ? 'B' : 'A';
        await SwitchCompareSlotAsync(nextSlot);
    }

    private async Task SwitchCompareSlotAsync(char targetSlot)
    {
        var targetPath = targetSlot == 'A' ? _compareSlotAPath : _compareSlotBPath;
        if (string.IsNullOrWhiteSpace(targetPath) || !File.Exists(targetPath))
        {
            StatusMessage = $"Compare Slot {targetSlot} is empty or file was moved";
            return;
        }

        var switchState = new CompareSwitchState(
            GetCurrentVisualTime(),
            _isPlaying,
            _selectionStart,
            _selectionEnd,
            _loopSelection,
            Waveform.ViewStart,
            Waveform.ViewEnd);

        StatusMessage = $"A/B Compare → Slot {targetSlot}: {Path.GetFileName(targetPath)}";
        await LoadFileAsync(targetPath, switchState);
    }

    private void UpdateActiveCompareSlot()
    {
        if (_currentAudioPath is not null && _compareSlotAPath is not null &&
            _currentAudioPath.Equals(_compareSlotAPath, StringComparison.OrdinalIgnoreCase))
        {
            _activeCompareSlot = 'A';
        }
        else if (_currentAudioPath is not null && _compareSlotBPath is not null &&
                 _currentAudioPath.Equals(_compareSlotBPath, StringComparison.OrdinalIgnoreCase))
        {
            _activeCompareSlot = 'B';
        }
        else
        {
            _activeCompareSlot = null;
        }

        NotifyCompareProperties();
    }

    private void NotifyCompareProperties()
    {
        OnPropertyChanged(nameof(CompareSlotALabel));
        OnPropertyChanged(nameof(CompareSlotBLabel));
        OnPropertyChanged(nameof(CompareSlotABorder));
        OnPropertyChanged(nameof(CompareSlotBBorder));
        OnPropertyChanged(nameof(CompareSlotABackground));
        OnPropertyChanged(nameof(CompareSlotBBackground));
        OnPropertyChanged(nameof(CanToggleCompareAB));
        OnPropertyChanged(nameof(CompareClearVisibility));
        OnPropertyChanged(nameof(CompareSlotAToolTip));
        OnPropertyChanged(nameof(CompareSlotBToolTip));
    }

    #endregion

    private void Waveform_MarkerClicked(object? sender, WaveformMarker marker)
    {
        StatusMessage = $"Jumped to marker {marker.Index}: {marker.Name} ({marker.TimeText})";
    }

    private void ClearSelection_Click(object sender, RoutedEventArgs e) => ClearSelection();

    private void ClearSelection()
    {
        Waveform.ClearSelection();
        _selectionStart = 0;
        _selectionEnd = 0;
        LoopSelection = false;
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectionBarVisibility));
        OnPropertyChanged(nameof(SelectionText));
    }

    private void LoadMarkersForCurrentTrack()
    {
        Markers.Clear();
        if (_currentAudioPath is not null && _trackDuration > TimeSpan.Zero)
        {
            foreach (var marker in _markerStore.LoadMarkersForFile(_currentAudioPath, _trackDuration))
            {
                Markers.Add(marker);
            }
        }

        NotifyMarkerProperties();
        Waveform.RefreshMarkers();
    }

    private void AddMarker_Click(object sender, RoutedEventArgs e) => AddMarkerAt(PlaybackProgress);

    private void AddMarkerAtSelection_Click(object sender, RoutedEventArgs e)
    {
        if (HasSelection)
        {
            AddMarkerAt(_selectionStart);
        }
    }

    private void AddMarkerAt(double progress)
    {
        if (_currentAudioPath is null || _trackDuration <= TimeSpan.Zero)
        {
            return;
        }

        var clamped = Math.Clamp(progress, 0, 1);
        var time = TimeSpan.FromTicks((long)(_trackDuration.Ticks * clamped));
        var name = $"Cue {Markers.Count + 1}";
        var marker = new WaveformMarker(Guid.NewGuid(), name, clamped, time);

        var sorted = Markers.Append(marker).OrderBy(m => m.Position).ToList();
        MarkerStoreService.Reindex(sorted);
        Markers.Clear();
        foreach (var item in sorted)
        {
            Markers.Add(item);
        }

        _markerStore.SaveMarkersForFile(_currentAudioPath, Markers);
        NotifyMarkerProperties();
        Waveform.RefreshMarkers();
        StatusMessage = $"Added marker at {marker.TimeText}";
    }

    private void PrevMarker_Click(object sender, RoutedEventArgs e) => JumpRelativeMarker(-1);
    private void NextMarker_Click(object sender, RoutedEventArgs e) => JumpRelativeMarker(1);

    private void JumpRelativeMarker(int direction)
    {
        if (Markers.Count == 0)
        {
            return;
        }

        const double eps = 0.002;
        WaveformMarker? target;
        if (direction < 0)
        {
            target = Markers.LastOrDefault(m => m.Position < PlaybackProgress - eps) ?? Markers.Last();
        }
        else
        {
            target = Markers.FirstOrDefault(m => m.Position > PlaybackProgress + eps) ?? Markers.First();
        }

        SeekTo(target.Position);
        StatusMessage = $"Marker {target.Index}: {target.Name} ({target.TimeText})";
    }

    private void JumpToMarkerNumber(int oneBasedIndex)
    {
        if (oneBasedIndex < 1 || oneBasedIndex > Markers.Count)
        {
            return;
        }

        var marker = Markers[oneBasedIndex - 1];
        SeekTo(marker.Position);
        StatusMessage = $"Marker {marker.Index}: {marker.Name} ({marker.TimeText})";
    }

    private void MarkerItemJump_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: WaveformMarker marker })
        {
            SeekTo(marker.Position);
            StatusMessage = $"Marker {marker.Index}: {marker.Name} ({marker.TimeText})";
        }
    }

    private void MarkerName_LostFocus(object sender, RoutedEventArgs e) => PersistMarkers();

    private void MarkerName_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            PersistMarkers();
            Keyboard.ClearFocus();
            e.Handled = true;
        }
    }

    private void SelectMarkerSpan_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: WaveformMarker marker })
        {
            return;
        }

        var idx = Markers.IndexOf(marker);
        if (idx < 0)
        {
            return;
        }

        var start = marker.Position;
        var end = idx + 1 < Markers.Count ? Markers[idx + 1].Position : 1.0;
        if (end <= start + 0.0005)
        {
            return;
        }

        Waveform.SelectionStart = start;
        Waveform.SelectionEnd = end;
        Waveform_SelectionChanged(Waveform, new WaveformSelectionEventArgs(start, end));
        SeekTo(start);
    }

    private void DeleteMarker_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: WaveformMarker marker })
        {
            return;
        }

        Markers.Remove(marker);
        MarkerStoreService.Reindex(Markers);
        PersistMarkers();
    }

    private void ClearMarkers_Click(object sender, RoutedEventArgs e)
    {
        if (Markers.Count == 0)
        {
            return;
        }

        Markers.Clear();
        PersistMarkers();
    }

    private void PersistMarkers()
    {
        if (_currentAudioPath is not null)
        {
            _markerStore.SaveMarkersForFile(_currentAudioPath, Markers);
        }

        NotifyMarkerProperties();
        Waveform.RefreshMarkers();
    }

    private void NotifyMarkerProperties()
    {
        OnPropertyChanged(nameof(MarkersTabHeader));
        OnPropertyChanged(nameof(MarkersEmptyVisibility));
    }

    private async void ExportSelection_Click(object sender, RoutedEventArgs e)
    {
        if (!HasSelection || _currentAudioPath is null || _trackDuration <= TimeSpan.Zero)
        {
            return;
        }

        var start = SelectionStartTime;
        var end = SelectionEndTime;
        var dialog = new SaveFileDialog
        {
            Title = "Export audio selection as WAV",
            Filter = "WAV audio (*.wav)|*.wav",
            FileName = FfmpegService.GenerateSliceFileName(_currentAudioPath, start, end),
            InitialDirectory = Path.GetDirectoryName(_currentAudioPath) ?? ""
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            StatusMessage = "Exporting WAV slice...";
            _ffmpeg ??= new FfmpegService();
            var sourceForSlice = _decodedPath is not null && File.Exists(_decodedPath) ? _decodedPath : _currentAudioPath;
            await _ffmpeg.ExtractSliceToWavAsync(sourceForSlice, start, end, dialog.FileName, CancellationToken.None);
            StatusMessage = $"Exported: {Path.GetFileName(dialog.FileName)}";

            var outDir = Path.GetDirectoryName(dialog.FileName);
            if (!string.IsNullOrWhiteSpace(_currentFolderPath) &&
                outDir is not null &&
                outDir.Equals(_currentFolderPath, StringComparison.OrdinalIgnoreCase))
            {
                await LoadBrowserFilesAsync(_currentFolderPath, _currentAudioPath);
            }
        }
        catch (Exception ex)
        {
            StatusMessage = "";
            MessageBox.Show(this, ex.Message, "Export failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void DragSlice_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _sliceDragStartPoint = e.GetPosition(this);
        _sliceDragArmed = HasSelection && _currentAudioPath is not null;
    }

    private async void DragSlice_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_sliceDragArmed || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var current = e.GetPosition(this);
        if (Math.Abs(current.X - _sliceDragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(current.Y - _sliceDragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _sliceDragArmed = false;
        if (!HasSelection || _currentAudioPath is null || _trackDuration <= TimeSpan.Zero)
        {
            return;
        }

        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            _ffmpeg ??= new FfmpegService();
            var start = SelectionStartTime;
            var end = SelectionEndTime;
            var tempPath = FfmpegService.GetTempSlicePath(_currentAudioPath, start, end);
            var sourceForSlice = _decodedPath is not null && File.Exists(_decodedPath) ? _decodedPath : _currentAudioPath;
            if (!File.Exists(tempPath))
            {
                await _ffmpeg.ExtractSliceToWavAsync(sourceForSlice, start, end, tempPath, CancellationToken.None);
            }

            Mouse.OverrideCursor = null;

            if (Mouse.LeftButton != MouseButtonState.Pressed)
            {
                StatusMessage = $"Slice ready: {Path.GetFileName(tempPath)} (drag again to drop)";
                return;
            }

            StatusMessage = $"Dragging slice: {Path.GetFileName(tempPath)}";
            var data = new DataObject(DataFormats.FileDrop, new[] { tempPath });
            DragDrop.DoDragDrop(DragSliceHandle, data, DragDropEffects.Copy);
        }
        catch (Exception ex)
        {
            Mouse.OverrideCursor = null;
            StatusMessage = $"Slice drag failed: {ex.Message}";
        }
    }

    #endregion

    #region Drag & Drop

    private void Window_DragEnter(object sender, DragEventArgs e) => UpdateDragDropEffect(e);

    private void Window_DragOver(object sender, DragEventArgs e) => UpdateDragDropEffect(e);

    private void Window_DragLeave(object sender, DragEventArgs e)
    {
        DragDropOverlay.Visibility = Visibility.Collapsed;
        e.Handled = true;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        var path = GetFirstSupportedDropFile(e);
        if (path is null)
        {
            e.Effects = DragDropEffects.None;
            DragDropOverlay.Visibility = Visibility.Collapsed;
            e.Handled = true;
            return;
        }

        e.Effects = DragDropEffects.Copy;
        DragDropOverlay.Visibility = Visibility.Collapsed;
        e.Handled = true;
        await LoadFileAsync(path);
    }

    private void UpdateDragDropEffect(DragEventArgs e)
    {
        var hasSupportedFile = GetFirstSupportedDropFile(e) is not null;
        e.Effects = hasSupportedFile ? DragDropEffects.Copy : DragDropEffects.None;
        DragDropOverlay.Visibility = hasSupportedFile ? Visibility.Visible : Visibility.Collapsed;
        e.Handled = true;
    }

    private static string? GetFirstSupportedDropFile(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return null;
        }

        return ((string[])e.Data.GetData(DataFormats.FileDrop)!)
            .FirstOrDefault(path => File.Exists(path) && FfmpegService.IsBrowsableFile(path));
    }

    #endregion

    #region Browser, Metadata Hydration, Sorting, Filter & File Ops

    private void BrowserFileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Single-click only selects items (for drag-and-drop, A/B compare, context menu, batch ops).
        // Playback starts on double-click, Enter, or right-click -> Play.
    }

    private async void BrowserFileList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FindVisualParent<ListViewItem>(e.OriginalSource as DependencyObject) is { DataContext: AudioFileItem item })
        {
            await OpenBrowserItemAsync(item);
        }
    }

    private async Task OpenBrowserItemAsync(AudioFileItem item)
    {
        if (item.IsArchiveContainer)
        {
            await OpenArchiveInBrowserAsync(item.FullPath, autoPlayFirst: false);
            return;
        }

        if (item.IsArchiveEntry)
        {
            try
            {
                StatusMessage = $"Extracting {item.Name} from archive...";
                var extracted = await ArchiveAudioService.ExtractEntryToCacheAsync(item.ArchivePath!, item.ArchiveEntryKey!, CancellationToken.None);
                await LoadFileAsync(extracted);
            }
            catch (Exception ex)
            {
                StatusMessage = $"Archive extract error: {ex.Message}";
            }

            return;
        }

        await LoadFileAsync(item.FullPath);
    }

    private async Task OpenArchiveInBrowserAsync(string archivePath, bool autoPlayFirst)
    {
        try
        {
            StatusMessage = $"Reading archive {Path.GetFileName(archivePath)}...";
            var entries = await Task.Run(() => ArchiveAudioService.ListAudioEntries(archivePath));
            _activeArchivePath = archivePath;
            OnPropertyChanged(nameof(ArchiveBannerVisibility));
            OnPropertyChanged(nameof(ArchiveBannerText));

            var archiveName = Path.GetFileName(archivePath);
            var items = entries.Select(e => new AudioFileItem(
                e.FileName,
                $"{archivePath}|{e.EntryKey}",
                archiveName,
                e.Extension,
                FormatFileSize(e.SizeBytes),
                e.SizeBytes,
                e.LastModified.ToString("dd.MM.yyyy HH:mm"),
                e.LastModified.Ticks,
                "\uE8A5",
                archivePath: archivePath,
                archiveEntryKey: e.EntryKey)).ToList();

            _allBrowserFiles.Clear();
            _allBrowserFiles.AddRange(items);
            ApplyBrowserFilter();
            BrowserStatusText = $"{items.Count:N0} track(s) in {archiveName}";
            StatusMessage = $"Opened archive: {archiveName} ({items.Count} playable files)";

            if (autoPlayFirst && items.Count > 0)
            {
                await OpenBrowserItemAsync(items[0]);
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not read archive: {ex.Message}";
        }
    }

    private async void ExitArchiveView_Click(object sender, RoutedEventArgs e)
    {
        var fallbackDir = _currentFolderPath ?? Path.GetDirectoryName(_activeArchivePath ?? "");
        _activeArchivePath = null;
        OnPropertyChanged(nameof(ArchiveBannerVisibility));
        OnPropertyChanged(nameof(ArchiveBannerText));
        if (!string.IsNullOrWhiteSpace(fallbackDir) && Directory.Exists(fallbackDir))
        {
            await LoadBrowserFilesAsync(fallbackDir, _currentAudioPath);
        }
    }

    private void BrowserFileList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _listDragStartPoint = e.GetPosition(this);
        _listDragArmed = FindVisualParent<ListViewItem>(e.OriginalSource as DependencyObject) is not null;
    }

    private void BrowserFileList_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var header = FindVisualParent<GridViewColumnHeader>(e.OriginalSource as DependencyObject);
        _rightClickedColumnHeader = header?.Column?.Header?.ToString();
    }

    private static T? FindVisualParent<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child is not null)
        {
            if (child is T match)
            {
                return match;
            }

            child = VisualTreeHelper.GetParent(child);
        }

        return null;
    }

    private void BrowserFileList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_listDragArmed || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _listDragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _listDragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _listDragArmed = false;
        var paths = BrowserFileList.SelectedItems
            .OfType<AudioFileItem>()
            .Select(i => i.FullPath)
            .Where(File.Exists)
            .ToArray();

        if (paths.Length > 0)
        {
            DragDrop.DoDragDrop(BrowserFileList, new DataObject(DataFormats.FileDrop, paths), DragDropEffects.Copy);
        }
    }

    private void BrowserFileList_ColumnHeaderClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader { Column: not null } header)
        {
            return;
        }

        var headerName = header.Column.Header?.ToString();
        if (string.IsNullOrWhiteSpace(headerName))
        {
            return;
        }

        if (_sortColumn.Equals(headerName, StringComparison.OrdinalIgnoreCase))
        {
            _sortDescending = !_sortDescending;
        }
        else
        {
            _sortColumn = headerName;
            _sortDescending = false;
        }

        ApplyBrowserFilter();
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e) => SearchQuery = "";

    private async void RefreshBrowser_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_currentFolderPath))
        {
            await LoadBrowserFilesAsync(_currentFolderPath, _currentAudioPath);
        }
    }

    private async void FolderTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is FolderNode { IsPlaceholder: false } node)
        {
            await LoadBrowserFilesAsync(node.FullPath, _currentAudioPath);
        }
    }

    private void FolderTreeItem_Expanded(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is TreeViewItem { DataContext: FolderNode node })
        {
            EnsureFolderChildrenLoaded(node);
        }
    }

    private async void RecentLocationsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressRecentSelection || RecentLocationsCombo.SelectedItem is not string folder)
        {
            return;
        }

        if (!Directory.Exists(folder))
        {
            return;
        }

        var node = EnsureFolderPathVisible(folder);
        await LoadBrowserFilesAsync(folder, _currentAudioPath);
        if (node is not null)
        {
            _ = Dispatcher.BeginInvoke(() => SelectFolderNode(node), DispatcherPriority.Loaded);
        }
    }

    private void RecordRecentLocation(string folderPath)
    {
        _appState.AddRecentLocation(folderPath);
        _suppressRecentSelection = true;
        RecentLocations.Clear();
        foreach (var loc in _appState.State.RecentLocations)
        {
            RecentLocations.Add(loc);
        }

        RecentLocationsCombo.SelectedItem = RecentLocations.FirstOrDefault();
        _suppressRecentSelection = false;
    }

    private async Task LoadBrowserFilesAsync(string folderPath, string? selectedPath)
    {
        _folderScanCancellation?.Cancel();
        var cts = new CancellationTokenSource();
        _folderScanCancellation = cts;
        var ct = cts.Token;

        _currentFolderPath = folderPath;
        _activeArchivePath = null;
        OnPropertyChanged(nameof(ArchiveBannerVisibility));
        OnPropertyChanged(nameof(ArchiveBannerText));
        NotifyFavoritesProperties();
        if (!Directory.Exists(folderPath))
        {
            _allBrowserFiles.Clear();
            BrowserFiles.Clear();
            BrowserStatusText = "0 files";
            return;
        }

        RecordRecentLocation(folderPath);
        var recursive = IncludeSubfolders;
        BrowserStatusText = recursive ? "Scanning subfolders..." : "Scanning...";

        try
        {
            var items = await Task.Run(async () =>
            {
                var prevPriority = Thread.CurrentThread.Priority;
                try
                {
                    Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                    await _metadataCache.EnsureLoadedAsync();
                    var result = new List<AudioFileItem>();
                    var options = new EnumerationOptions
                    {
                        IgnoreInaccessible = true,
                        RecurseSubdirectories = recursive,
                        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System
                    };

                    foreach (var filePath in Directory.EnumerateFiles(folderPath, "*", options))
                    {
                        ct.ThrowIfCancellationRequested();
                        if (!FfmpegService.IsBrowsableFile(filePath))
                        {
                            continue;
                        }

                        try
                        {
                            var fileInfo = new FileInfo(filePath);
                            var dirName = Path.GetDirectoryName(filePath) ?? "";
                            var parentLabel = recursive
                                ? Path.GetRelativePath(folderPath, dirName)
                                : Path.GetFileName(dirName);
                            if (parentLabel == "." || string.IsNullOrWhiteSpace(parentLabel))
                            {
                                parentLabel = Path.GetFileName(folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                            }

                            var item = new AudioFileItem(
                                fileInfo.Name,
                                filePath,
                                parentLabel,
                                fileInfo.Extension.TrimStart('.').ToUpperInvariant(),
                                FormatFileSize(fileInfo.Length),
                                fileInfo.Length,
                                fileInfo.LastWriteTime.ToString("dd.MM.yyyy HH:mm"),
                                fileInfo.LastWriteTime.Ticks,
                                "\uE8A5");

                            if (_metadataCache.TryGetCached(filePath, fileInfo.Length, fileInfo.LastWriteTimeUtc.Ticks, out var cached))
                            {
                                item.ApplyMetadata(cached);
                            }

                            result.Add(item);
                        }
                        catch
                        {
                            // Ignore inaccessible entries.
                        }
                    }

                    return result;
                }
                finally
                {
                    Thread.CurrentThread.Priority = prevPriority;
                }
            }, ct);

            if (ct.IsCancellationRequested)
            {
                return;
            }

            _allBrowserFiles.Clear();
            _allBrowserFiles.AddRange(items);
            RefreshDiscoveredTagsAndColumns();
            ApplyBrowserFilter(selectedPath);

            // Lazy-load uncached metadata in background without blocking the UI.
            var uncached = items.Where(i => !i.MetadataLoaded).ToList();
            if (uncached.Count > 0)
            {
                _ = HydrateMetadataAsync(uncached, ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            BrowserStatusText = $"Error: {ex.Message}";
        }
    }

    private async Task HydrateMetadataAsync(List<AudioFileItem> items, CancellationToken ct)
    {
        // Keep background metadata reads gentle (max 2 BelowNormal threads) so audio playback never stutters.
        var parallelism = Math.Clamp(Environment.ProcessorCount / 4, 1, 2);
        var queue = new ConcurrentQueue<(AudioFileItem Item, AudioFileMetadata Meta)>();
        var totalToRead = items.Count;
        var completed = 0;
        var earlyColumnsBuilt = false;

        using var flushCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var flushTask = Task.Run(async () =>
        {
            try
            {
                while (!flushCts.Token.IsCancellationRequested)
                {
                    await Task.Delay(160, flushCts.Token);
                    var batch = DrainQueue(queue, 120);
                    if (batch.Count == 0)
                    {
                        continue;
                    }

                    var doneSoFar = Volatile.Read(ref completed);
                    var shouldRefreshColumns = !earlyColumnsBuilt && doneSoFar >= Math.Min(80, totalToRead);
                    if (shouldRefreshColumns)
                    {
                        earlyColumnsBuilt = true;
                    }

                    await Dispatcher.InvokeAsync(() =>
                    {
                        foreach (var (item, meta) in batch)
                        {
                            item.ApplyMetadata(meta);
                        }

                        if (shouldRefreshColumns)
                        {
                            RefreshDiscoveredTagsAndColumns();
                        }

                        BrowserStatusText = $"{_allBrowserFiles.Count:N0} files · tags {doneSoFar:N0}/{totalToRead:N0}";
                    }, DispatcherPriority.Background, ct);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);

        try
        {
            await Parallel.ForEachAsync(items, new ParallelOptions
            {
                MaxDegreeOfParallelism = parallelism,
                CancellationToken = ct
            }, (item, token) =>
            {
                var prevPriority = Thread.CurrentThread.Priority;
                try
                {
                    Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                    var fi = new FileInfo(item.FullPath);
                    var meta = _metadataCache.GetOrReadMetadata(item.FullPath, fi.Length, fi.LastWriteTimeUtc.Ticks);
                    if (!token.IsCancellationRequested)
                    {
                        queue.Enqueue((item, meta));
                    }
                }
                catch
                {
                    // Skip unreadable file.
                }
                finally
                {
                    Thread.CurrentThread.Priority = prevPriority;
                }

                Interlocked.Increment(ref completed);
                return ValueTask.CompletedTask;
            });

            flushCts.Cancel();
            await flushTask;

            if (!ct.IsCancellationRequested)
            {
                var remaining = DrainQueue(queue, int.MaxValue);
                _ = Task.Run(() => _metadataCache.SaveIfDirty());

                await Dispatcher.InvokeAsync(() =>
                {
                    foreach (var (item, meta) in remaining)
                    {
                        item.ApplyMetadata(meta);
                    }

                    RefreshDiscoveredTagsAndColumns();
                    var needsRefilter = !string.IsNullOrWhiteSpace(SearchQuery) ||
                                        !_sortColumn.Equals("Name", StringComparison.OrdinalIgnoreCase);
                    if (needsRefilter)
                    {
                        ApplyBrowserFilter(_currentAudioPath);
                    }
                    else
                    {
                        var suffix = IncludeSubfolders ? " (subfolders)" : "";
                        BrowserStatusText = $"{_allBrowserFiles.Count:N0} files{suffix}";
                    }
                }, DispatcherPriority.Background, ct);
            }
        }
        catch (OperationCanceledException)
        {
            flushCts.Cancel();
        }
    }

    private static List<(AudioFileItem Item, AudioFileMetadata Meta)> DrainQueue(
        ConcurrentQueue<(AudioFileItem Item, AudioFileMetadata Meta)> queue,
        int maxCount)
    {
        var list = new List<(AudioFileItem, AudioFileMetadata)>();
        while (list.Count < maxCount && queue.TryDequeue(out var entry))
        {
            list.Add(entry);
        }

        return list;
    }

    private void BrowserGridView_ColumnsCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (_isRebuildingColumns || e.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Move)
        {
            return;
        }

        var visibleOrder = BrowserGridView.Columns
            .Select(c => c.Header?.ToString())
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .Select(h => h!)
            .ToList();

        MergeVisibleOrderIntoPersistedOrder(visibleOrder);
        _lastColumnSignature = string.Join("|", visibleOrder);
        SaveColumnSettings();
    }

    private void BrowserColumnGripper_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement { Name: "PART_HeaderGripper" })
        {
            CaptureCurrentColumnWidths(save: true);
        }
    }

    private void CaptureCurrentColumnWidths(bool save)
    {
        if (BrowserGridView is null)
        {
            return;
        }

        var changed = false;
        foreach (var col in BrowserGridView.Columns)
        {
            var key = col.Header?.ToString();
            if (string.IsNullOrWhiteSpace(key))
            {
                continue;
            }

            var w = !double.IsNaN(col.Width) && col.Width > 0 ? col.Width : col.ActualWidth;
            if (w >= 24 && w <= 1200)
            {
                var rounded = Math.Round(w);
                if (!_columnWidths.TryGetValue(key, out var prev) || Math.Abs(prev - rounded) >= 1.0)
                {
                    _columnWidths[key] = rounded;
                    changed = true;
                }
            }
        }

        if (changed && save)
        {
            SaveColumnSettings();
        }
    }

    private void MergeVisibleOrderIntoPersistedOrder(List<string> visibleOrder)
    {
        var visibleSet = new HashSet<string>(visibleOrder, StringComparer.OrdinalIgnoreCase);

        // Preserve positions of hidden / currently-undiscovered columns while replacing the visible slots in their new order
        var merged = new List<string>();
        var visIdx = 0;
        foreach (var existing in _columnOrder)
        {
            if (visibleSet.Contains(existing))
            {
                if (visIdx < visibleOrder.Count)
                {
                    merged.Add(visibleOrder[visIdx++]);
                }
            }
            else
            {
                merged.Add(existing);
            }
        }

        while (visIdx < visibleOrder.Count)
        {
            merged.Add(visibleOrder[visIdx++]);
        }

        _columnOrder.Clear();
        var dedup = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in merged)
        {
            if (dedup.Add(key))
            {
                _columnOrder.Add(key);
            }
        }
    }

    private void ColumnHeaderMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu)
        {
            return;
        }

        menu.Items.Clear();

        // 1. Auto-size actions
        var clickedKey = _rightClickedColumnHeader;
        if (!string.IsNullOrWhiteSpace(clickedKey))
        {
            var clickedCol = BrowserGridView.Columns.FirstOrDefault(c =>
                string.Equals(c.Header?.ToString(), clickedKey, StringComparison.OrdinalIgnoreCase));
            if (clickedCol is not null)
            {
                var autoOne = new MenuItem { Header = $"Auto-size \"{clickedKey}\"" };
                autoOne.Click += (_, _) => AutoSizeSingleColumn(clickedCol);
                menu.Items.Add(autoOne);
            }
        }

        var autoAll = new MenuItem { Header = "Auto-size all columns" };
        autoAll.Click += (_, _) => AutoSizeAllColumns();
        menu.Items.Add(autoAll);

        menu.Items.Add(new Separator());

        // 2. Presets & reset
        var showAll = new MenuItem { Header = "Show all columns" };
        showAll.Click += (_, _) =>
        {
            _hiddenColumns.Clear();
            SaveColumnSettings();
            RebuildBrowserColumns(force: true);
        };
        menu.Items.Add(showAll);

        var compact = new MenuItem { Header = "Compact preset" };
        compact.Click += (_, _) =>
        {
            _hiddenColumns.Clear();
            foreach (var key in GetAllOrderedColumnKeys())
            {
                if (!key.Equals("Name", StringComparison.OrdinalIgnoreCase) && !CompactModeVisibleColumns.Contains(key))
                {
                    _hiddenColumns.Add(key);
                }
            }

            SaveColumnSettings();
            RebuildBrowserColumns(force: true);
        };
        menu.Items.Add(compact);

        var resetLayout = new MenuItem { Header = "Reset column order & widths" };
        resetLayout.Click += (_, _) =>
        {
            _columnOrder.Clear();
            _columnWidths.Clear();
            SaveColumnSettings();
            RebuildBrowserColumns(force: true);
            StatusMessage = "Reset column order and widths";
        };
        menu.Items.Add(resetLayout);

        menu.Items.Add(new Separator());

        // 3. Checkable column toggles (StaysOpenOnClick so multiple columns can be toggled in one go)
        foreach (var key in GetAllOrderedColumnKeys())
        {
            var isName = key.Equals("Name", StringComparison.OrdinalIgnoreCase);
            var count = _discoveredTagCounts.TryGetValue(key, out var c) ? c : 0;
            var label = count > 0 ? $"{key} ({count:N0})" : key;

            var item = new MenuItem
            {
                Header = label,
                IsCheckable = true,
                IsChecked = isName || !_hiddenColumns.Contains(key),
                IsEnabled = !isName,
                StaysOpenOnClick = true
            };

            if (!isName)
            {
                var capturedKey = key;
                item.Click += (_, _) =>
                {
                    if (item.IsChecked)
                    {
                        _hiddenColumns.Remove(capturedKey);
                    }
                    else
                    {
                        _hiddenColumns.Add(capturedKey);
                    }

                    SaveColumnSettings();
                    RebuildBrowserColumns(force: true);
                };
            }

            menu.Items.Add(item);
        }
    }

    private void AutoSizeSingleColumn(GridViewColumn column)
    {
        var key = column.Header?.ToString();
        if (string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        var optimal = ComputeOptimalColumnWidth(key);
        column.Width = optimal;
        _columnWidths[key] = optimal;
        SaveColumnSettings();
        StatusMessage = $"Auto-sized column \"{key}\" ({optimal:0} px)";
    }

    private void AutoSizeAllColumns()
    {
        if (BrowserGridView is null || BrowserGridView.Columns.Count == 0)
        {
            return;
        }

        var count = 0;
        foreach (var col in BrowserGridView.Columns)
        {
            var key = col.Header?.ToString();
            if (string.IsNullOrWhiteSpace(key))
            {
                continue;
            }

            var optimal = ComputeOptimalColumnWidth(key);
            col.Width = optimal;
            _columnWidths[key] = optimal;
            count++;
        }

        SaveColumnSettings();
        StatusMessage = $"Auto-sized {count} columns";
    }

    private double ComputeOptimalColumnWidth(string key)
    {
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface(BrowserFileList.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        double Measure(string text, double fontSize)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, fontSize, Brushes.White, dpi);
            return ft.WidthIncludingTrailingWhitespace;
        }

        var headerWidth = Measure(key, 11.0) + 24.0;
        var maxCellWidth = 0.0;

        var total = BrowserFiles.Count;
        if (total > 0)
        {
            // Sample up to 500 rows evenly across the list for instant (<5ms) yet accurate auto-sizing even on 30,000+ tracks
            var step = total <= 500 ? 1 : Math.Max(1, total / 500);
            for (var i = 0; i < total; i += step)
            {
                var text = GetColumnCellText(BrowserFiles[i], key);
                if (string.IsNullOrEmpty(text))
                {
                    continue;
                }

                // Avoid measuring massive multi-line lyrics/comments beyond the cap
                var sample = text.Length > 72 ? text[..72] : text;
                var w = Measure(sample, 12.0);
                if (w > maxCellWidth)
                {
                    maxCellWidth = w;
                }
            }
        }

        var isName = key.Equals("Name", StringComparison.OrdinalIgnoreCase);
        var cellPadding = isName ? 42.0 : 20.0;
        var raw = Math.Max(headerWidth, maxCellWidth + cellPadding);

        var (minW, maxW) = key.ToLowerInvariant() switch
        {
            "name" => (110.0, 440.0),
            "ext" or "bits" or "chn" => (42.0, 90.0),
            "hz" or "duration" or "sdr" or "bpm" or "key" or "energy" or "track" or "disc" => (46.0, 120.0),
            "size" or "modified" or "compression" or "date" => (64.0, 180.0),
            _ => (52.0, 300.0)
        };

        return Math.Round(Math.Clamp(raw, minW, maxW));
    }

    private static string GetColumnCellText(AudioFileItem item, string key)
    {
        return key switch
        {
            "Name" => item.Name,
            "Ext" => item.Format,
            "Parent" => item.ParentFolder,
            "Duration" => item.Duration,
            "Bits" => item.Bits,
            "Hz" => item.SampleRate,
            "Chn" => item.Channels,
            "Size" => item.Size,
            "Modified" => item.Modified,
            _ => item.GetTag(key)
        };
    }

    private void SaveColumnSettings()
    {
        _appState.State.HiddenColumns = _hiddenColumns.OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
        _appState.State.ColumnOrder = [.. _columnOrder];
        _appState.State.ColumnWidths = new Dictionary<string, double>(_columnWidths, StringComparer.OrdinalIgnoreCase);
        _appState.Save();
    }

    private void RefreshDiscoveredTagsAndColumns()
    {
        _discoveredTagCounts.Clear();
        foreach (var item in _allBrowserFiles)
        {
            foreach (var kv in item.AllTags)
            {
                if (string.IsNullOrWhiteSpace(kv.Value))
                {
                    continue;
                }

                _discoveredTagCounts[kv.Key] = _discoveredTagCounts.TryGetValue(kv.Key, out var count)
                    ? count + 1
                    : 1;
            }
        }

        RebuildBrowserColumns();
    }

    private List<string> GetOrderedDiscoveredTagKeys()
    {
        var ordered = new List<string>();
        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (_discoveredTagCounts.Count == 0)
        {
            // Default starter tag columns before a folder with custom tags is loaded.
            foreach (var starter in new[] { "Artist", "Title", "Album", "Genre", "BPM", "Key", "SDR", "Compression", "Source", "Comment" })
            {
                ordered.Add(starter);
                added.Add(starter);
            }

            return ordered;
        }

        foreach (var preferred in MetadataCacheService.PreferredTagOrder)
        {
            if (_discoveredTagCounts.ContainsKey(preferred) && added.Add(preferred))
            {
                ordered.Add(preferred);
            }
        }

        var extras = _discoveredTagCounts
            .Where(kv => !added.Contains(kv.Key))
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => kv.Key);

        foreach (var extra in extras)
        {
            ordered.Add(extra);
        }

        return ordered;
    }

    private List<string> GetAllOrderedColumnKeys()
    {
        // Build the default sequence of all currently available columns
        var defaultKeys = new List<string> { "Name" };
        foreach (var (key, _, _) in BuiltInColumnsBeforeTags) defaultKeys.Add(key);
        foreach (var tagKey in GetOrderedDiscoveredTagKeys()) defaultKeys.Add(tagKey);
        foreach (var (key, _, _) in BuiltInColumnsAfterTags) defaultKeys.Add(key);

        if (_columnOrder.Count == 0)
        {
            return defaultKeys;
        }

        var availableSet = new HashSet<string>(defaultKeys, StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // First place all available columns in the user's saved order
        foreach (var saved in _columnOrder)
        {
            if (availableSet.Contains(saved) && added.Add(saved))
            {
                result.Add(saved);
            }
        }

        // Append any newly discovered columns that weren't in the saved order yet
        foreach (var key in defaultKeys)
        {
            if (added.Add(key))
            {
                result.Add(key);
            }
        }

        return result;
    }

    private void RebuildBrowserColumns(bool force = false)
    {
        if (BrowserGridView is null)
        {
            return;
        }

        var allOrderedKeys = GetAllOrderedColumnKeys();
        var visibleKeys = allOrderedKeys
            .Where(k => k.Equals("Name", StringComparison.OrdinalIgnoreCase) || !_hiddenColumns.Contains(k))
            .ToList();

        // Skip tearing down & rebuilding GridViewColumns if the exact visible column sequence hasn't changed.
        var signature = string.Join("|", visibleKeys);
        if (!force && signature == _lastColumnSignature && BrowserGridView.Columns.Count == visibleKeys.Count)
        {
            return;
        }

        // Preserve any current user-dragged widths before rebuilding
        CaptureCurrentColumnWidths(save: false);

        _lastColumnSignature = signature;
        _isRebuildingColumns = true;
        try
        {
            var builtInLookup = new Dictionary<string, (string Property, double DefaultWidth)>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, prop, w) in BuiltInColumnsBeforeTags) builtInLookup[key] = (prop, w);
            foreach (var (key, prop, w) in BuiltInColumnsAfterTags) builtInLookup[key] = (prop, w);

            BrowserGridView.Columns.Clear();

            foreach (var key in visibleKeys)
            {
                if (key.Equals("Name", StringComparison.OrdinalIgnoreCase))
                {
                    NameColumn.Width = _columnWidths.TryGetValue("Name", out var nw) ? nw : 220;
                    BrowserGridView.Columns.Add(NameColumn);
                    continue;
                }

                if (builtInLookup.TryGetValue(key, out var builtIn))
                {
                    BrowserGridView.Columns.Add(new GridViewColumn
                    {
                        Header = key,
                        Width = _columnWidths.TryGetValue(key, out var bw) ? bw : builtIn.DefaultWidth,
                        DisplayMemberBinding = new Binding(builtIn.Property)
                    });
                    continue;
                }

                BrowserGridView.Columns.Add(new GridViewColumn
                {
                    Header = key,
                    Width = _columnWidths.TryGetValue(key, out var tw) ? tw : GetDefaultTagColumnWidth(key),
                    DisplayMemberBinding = new Binding(nameof(AudioFileItem.TagLookup))
                    {
                        Converter = TagColumnConverter.Instance,
                        ConverterParameter = key
                    }
                });
            }
        }
        finally
        {
            _isRebuildingColumns = false;
        }
    }

    private static double GetDefaultTagColumnWidth(string tagKey)
    {
        return tagKey.ToLowerInvariant() switch
        {
            "sdr" or "bpm" or "key" or "energy" or "track" or "disc" or "track total" or "disc total" or "compilation" => 64,
            "rating" or "gender" or "reverb" or "serato plays" => 78,
            "compression" or "date" or "vocal type" or "release type" or "media" or "source id" => 102,
            "isrc" or "barcode" => 118,
            "artist" or "title" or "album" or "source" or "comment" or "lyrics" => 165,
            _ => 125
        };
    }

    private void ApplyBrowserFilter(string? selectedPath = null)
    {
        var terms = SearchQuery
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        IEnumerable<AudioFileItem> query = terms.Length == 0
            ? _allBrowserFiles
            : _allBrowserFiles.Where(item => item.MatchesQuery(terms));

        var filteredList = SortBrowserItems(query, _sortColumn, _sortDescending).ToList();

        BrowserFiles.ReplaceAll(filteredList);

        var targetSelectPath = selectedPath ?? _currentAudioPath;
        AudioFileItem? toSelect = targetSelectPath is null
            ? null
            : filteredList.FirstOrDefault(item => item.FullPath.Equals(targetSelectPath, StringComparison.OrdinalIgnoreCase));

        if (toSelect is not null)
        {
            BrowserFileList.SelectedItem = toSelect;
            BrowserFileList.ScrollIntoView(toSelect);
        }

        var total = _allBrowserFiles.Count;
        var shown = BrowserFiles.Count;
        var suffix = IncludeSubfolders ? " (subfolders)" : "";
        BrowserStatusText = terms.Length > 0
            ? $"{shown:N0} / {total:N0} files{suffix}"
            : $"{total:N0} files{suffix}";
    }

    private static IEnumerable<AudioFileItem> SortBrowserItems(IEnumerable<AudioFileItem> items, string column, bool descending)
    {
        return (column, descending) switch
        {
            ("Name", false) => items.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase),
            ("Name", true) => items.OrderByDescending(i => i.Name, StringComparer.OrdinalIgnoreCase),
            ("Ext", false) => items.OrderBy(i => i.Format, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase),
            ("Ext", true) => items.OrderByDescending(i => i.Format, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase),
            ("Parent", false) => items.OrderBy(i => i.ParentFolder, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase),
            ("Parent", true) => items.OrderByDescending(i => i.ParentFolder, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase),
            ("Duration", false) => items.OrderBy(i => i.DurationSeconds),
            ("Duration", true) => items.OrderByDescending(i => i.DurationSeconds),
            ("Bits", false) => items.OrderBy(i => i.BitsValue),
            ("Bits", true) => items.OrderByDescending(i => i.BitsValue),
            ("Hz", false) => items.OrderBy(i => i.SampleRateValue),
            ("Hz", true) => items.OrderByDescending(i => i.SampleRateValue),
            ("Chn", false) => items.OrderBy(i => i.ChannelsValue),
            ("Chn", true) => items.OrderByDescending(i => i.ChannelsValue),
            ("Size", false) => items.OrderBy(i => i.SizeBytes),
            ("Size", true) => items.OrderByDescending(i => i.SizeBytes),
            ("Modified", false) => items.OrderBy(i => i.ModifiedTicks),
            ("Modified", true) => items.OrderByDescending(i => i.ModifiedTicks),
            _ => SortByTagColumn(items, column, descending)
        };
    }

    private static IEnumerable<AudioFileItem> SortByTagColumn(IEnumerable<AudioFileItem> items, string tagKey, bool descending)
    {
        var comparer = new TagSortComparer(descending);
        return items
            .OrderBy(i => i.GetTag(tagKey), comparer)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase);
    }

    private sealed class TagSortComparer(bool descending) : IComparer<string>
    {
        public int Compare(string? x, string? y)
        {
            var xEmpty = string.IsNullOrWhiteSpace(x);
            var yEmpty = string.IsNullOrWhiteSpace(y);
            if (xEmpty && yEmpty) return 0;
            if (xEmpty) return 1;  // Always push empty values to bottom.
            if (yEmpty) return -1;

            int cmp;
            if (double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var nx) &&
                double.TryParse(y, NumberStyles.Float, CultureInfo.InvariantCulture, out var ny))
            {
                cmp = nx.CompareTo(ny);
            }
            else
            {
                cmp = StringComparer.OrdinalIgnoreCase.Compare(x, y);
            }

            return descending ? -cmp : cmp;
        }
    }

    private List<string> GetTargetActionPaths()
    {
        var selected = BrowserFileList.SelectedItems
            .OfType<AudioFileItem>()
            .Select(i => i.FullPath)
            .Where(File.Exists)
            .ToList();

        if (selected.Count > 0)
        {
            return selected;
        }

        if (_currentAudioPath is not null && File.Exists(_currentAudioPath))
        {
            return [_currentAudioPath];
        }

        return [];
    }

    private async void ContextPlay_Click(object sender, RoutedEventArgs e)
    {
        if (BrowserFileList.SelectedItem is AudioFileItem item)
        {
            await OpenBrowserItemAsync(item);
        }
    }

    private async void ContextCopyToFolder_Click(object sender, RoutedEventArgs e)
    {
        var folder = PickFolder("Copy selected file(s) to folder");
        if (folder is not null)
        {
            await ExecuteBatchOperationAsync(GetTargetActionPaths(), folder, move: false);
        }
    }

    private async void ContextMoveToFolder_Click(object sender, RoutedEventArgs e)
    {
        var folder = PickFolder("Move selected file(s) to folder");
        if (folder is not null)
        {
            await ExecuteBatchOperationAsync(GetTargetActionPaths(), folder, move: true);
        }
    }

    private async void ContextDelete_Click(object sender, RoutedEventArgs e) => await DeleteSelectedBrowserFilesAsync();

    private void ContextRevealInExplorer_Click(object sender, RoutedEventArgs e)
    {
        var path = GetTargetActionPaths().FirstOrDefault();
        if (path is not null)
        {
            FileOperationsService.RevealInExplorer(path);
        }
    }

    private void ContextCopyPath_Click(object sender, RoutedEventArgs e)
    {
        var paths = GetTargetActionPaths();
        if (paths.Count > 0)
        {
            Clipboard.SetText(string.Join(Environment.NewLine, paths));
            StatusMessage = $"Copied {paths.Count} path(s) to clipboard";
        }
    }

    private void ContextOpenOnYouTube_Click(object sender, RoutedEventArgs e)
    {
        var item = BrowserFileList.SelectedItem as AudioFileItem;
        var path = item?.FullPath ?? _currentAudioPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            // 1. If metadata already contains a direct YouTube link, open it directly.
            string? directUrl = null;
            if (item?.AllTags is { Count: > 0 })
            {
                foreach (var val in item.AllTags.Values)
                {
                    if (string.IsNullOrWhiteSpace(val))
                    {
                        continue;
                    }

                    var match = System.Text.RegularExpressions.Regex.Match(
                        val,
                        @"https?://(?:(?:www|m|music)\.)?(?:youtube\.com/watch\?[^\s""<>]+|youtu\.be/[A-Za-z0-9_-]{11}[^\s""<>]*)",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (match.Success)
                    {
                        directUrl = match.Value;
                        break;
                    }
                }
            }

            if (directUrl is not null)
            {
                Process.Start(new ProcessStartInfo(directUrl) { UseShellExecute = true });
                StatusMessage = $"Opened YouTube link: {directUrl}";
                return;
            }

            // 2. Otherwise build a clean Artist - Title (or filename) YouTube search query.
            var artist = item?.GetTag("Artist")?.Trim();
            var title = item?.GetTag("Title")?.Trim();
            string rawQuery;
            if (!string.IsNullOrWhiteSpace(artist) && !string.IsNullOrWhiteSpace(title))
            {
                rawQuery = title.Contains(artist, StringComparison.OrdinalIgnoreCase)
                    ? title
                    : $"{artist} - {title}";
            }
            else
            {
                rawQuery = Path.GetFileNameWithoutExtension(path);
            }

            // Strip common stem/acapella/instrumental tags in parentheses or brackets for cleaner YouTube hits.
            var cleanQuery = System.Text.RegularExpressions.Regex.Replace(
                rawQuery,
                @"\s*[\(\[]\s*(?:[^)\]]*\b(?:acapella|a\s*cappella|instrumental|karaoke|dirty|clean|explicit|diy|studio|vocal|vocals|stem|stems|dry|wet)\b[^)\]]*)\s*[\)\]]",
                "",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
            if (string.IsNullOrWhiteSpace(cleanQuery))
            {
                cleanQuery = rawQuery.Trim();
            }

            var searchUrl = $"https://www.youtube.com/results?search_query={Uri.EscapeDataString(cleanQuery)}";
            Process.Start(new ProcessStartInfo(searchUrl) { UseShellExecute = true });
            StatusMessage = $"Opened on YouTube: {cleanQuery}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not open YouTube: {ex.Message}";
        }
    }

    private async Task DeleteSelectedBrowserFilesAsync()
    {
        var paths = GetTargetActionPaths();
        if (paths.Count == 0)
        {
            return;
        }

        var prompt = paths.Count == 1
            ? $"Move \"{Path.GetFileName(paths[0])}\" to the Recycle Bin?"
            : $"Move {paths.Count} selected audio files to the Recycle Bin?";

        if (MessageBox.Show(this, prompt, "Confirm Delete", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        if (_currentAudioPath is not null && paths.Any(p => p.Equals(_currentAudioPath, StringComparison.OrdinalIgnoreCase)))
        {
            StopPlayback();
            SetCurrentAudioPath(null);
        }

        var deleted = 0;
        foreach (var path in paths)
        {
            if (FileOperationsService.MoveToRecycleBin(path))
            {
                deleted++;
            }
        }

        StatusMessage = $"Deleted {deleted} file(s) to Recycle Bin";
        if (!string.IsNullOrWhiteSpace(_currentFolderPath))
        {
            await LoadBrowserFilesAsync(_currentFolderPath, _currentAudioPath);
        }
    }

    #endregion

    #region Batch Targets Sidebar

    private void AddBatchTarget_Click(object sender, RoutedEventArgs e)
    {
        var folder = PickFolder("Select Batch Target Folder");
        if (folder is not null)
        {
            AddBatchTargetFolder(folder);
        }
    }

    private void AddCurrentFolderAsBatchTarget_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_currentFolderPath) && Directory.Exists(_currentFolderPath))
        {
            AddBatchTargetFolder(_currentFolderPath);
        }
    }

    private void AddBatchTargetFolder(string folder)
    {
        if (_appState.AddBatchTarget(folder))
        {
            BatchTargets.Add(BatchTarget.FromPath(folder));
            NotifyBatchProperties();
            BatchStatusText = $"Pinned target: {Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar))}";
        }
    }

    private void RemoveBatchTarget_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: BatchTarget target })
        {
            return;
        }

        BatchTargets.Remove(target);
        _appState.RemoveBatchTarget(target.FolderPath);
        NotifyBatchProperties();
    }

    private async void BatchCopy_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: BatchTarget target })
        {
            await ExecuteBatchOperationAsync(GetTargetActionPaths(), target.FolderPath, move: false);
        }
    }

    private async void BatchMove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: BatchTarget target })
        {
            await ExecuteBatchOperationAsync(GetTargetActionPaths(), target.FolderPath, move: true);
        }
    }

    private void BatchOpen_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: BatchTarget target })
        {
            FileOperationsService.RevealInExplorer(target.FolderPath);
        }
    }

    private void BatchPanel_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            var items = (string[])e.Data.GetData(DataFormats.FileDrop)!;
            if (items.Any(Directory.Exists))
            {
                e.Effects = DragDropEffects.Link;
                e.Handled = true;
                return;
            }
        }

        e.Effects = DragDropEffects.None;
    }

    private void BatchPanel_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        var items = (string[])e.Data.GetData(DataFormats.FileDrop)!;
        var addedAny = false;
        foreach (var dir in items.Where(Directory.Exists))
        {
            AddBatchTargetFolder(dir);
            addedAny = true;
        }

        if (addedAny)
        {
            e.Handled = true;
        }
    }

    private void BatchTargetCard_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            var items = (string[])e.Data.GetData(DataFormats.FileDrop)!;
            if (items.Any(File.Exists))
            {
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
                return;
            }
        }

        e.Effects = DragDropEffects.None;
    }

    private async void BatchTargetCard_Drop(object sender, DragEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: BatchTarget target } ||
            !e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        var files = ((string[])e.Data.GetData(DataFormats.FileDrop)!)
            .Where(File.Exists)
            .ToList();

        if (files.Count > 0)
        {
            e.Handled = true;
            await ExecuteBatchOperationAsync(files, target.FolderPath, move: false);
        }
    }

    private async Task ExecuteBatchOperationAsync(IReadOnlyList<string> sourceFiles, string targetFolder, bool move)
    {
        if (sourceFiles.Count == 0)
        {
            BatchStatusText = "Select one or more audio files first.";
            return;
        }

        if (move && _currentAudioPath is not null &&
            sourceFiles.Any(p => p.Equals(_currentAudioPath, StringComparison.OrdinalIgnoreCase)))
        {
            StopPlayback();
            SetCurrentAudioPath(null);
        }

        var succeeded = 0;
        var errors = new List<string>();
        foreach (var file in sourceFiles)
        {
            try
            {
                if (move)
                {
                    FileOperationsService.MoveFileToDirectory(file, targetFolder);
                }
                else
                {
                    FileOperationsService.CopyFileToDirectory(file, targetFolder);
                }

                succeeded++;
            }
            catch (Exception ex)
            {
                errors.Add($"{Path.GetFileName(file)}: {ex.Message}");
            }
        }

        var verb = move ? "Moved" : "Copied";
        var targetName = BatchTarget.FromPath(targetFolder).Name;
        var summary = $"{verb} {succeeded}/{sourceFiles.Count} file(s) → {targetName}";
        BatchStatusText = summary;
        StatusMessage = summary;

        if (errors.Count > 0)
        {
            MessageBox.Show(this, string.Join(Environment.NewLine, errors), $"{verb} with errors", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        if (move && !string.IsNullOrWhiteSpace(_currentFolderPath))
        {
            await LoadBrowserFilesAsync(_currentFolderPath, _currentAudioPath);
        }
    }

    private void NotifyBatchProperties()
    {
        OnPropertyChanged(nameof(BatchTabHeader));
        OnPropertyChanged(nameof(BatchEmptyVisibility));
    }

    private string? PickFolder(string title)
    {
        var dialog = new OpenFolderDialog
        {
            Title = title,
            InitialDirectory = _currentFolderPath ?? Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)
        };

        return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
    }

    #endregion

    #region Playback Engine & Meters

    private void BrowserSplitter_DragDelta(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e) =>
        UpdateBrowserRowLimit();

    private PlaybackContext? TryCreatePlaybackContext(string path)
    {
        try
        {
            var reader = CreatePlaybackReader(path);
            IDisposable? providerDisposable = null;
            AsyncReadAheadSampleProvider? readAhead = null;
            VarispeedSampleProvider varispeed;
            TempoLockPitchSampleProvider? tempoLockPitch = null;
            SpectrumTapSampleProvider spectrumTap;
            BandIsolationSampleProvider bandIsolation;
            MonitorAndGainSampleProvider monitorGain;
            IWaveProvider waveProvider;
            IWavePlayer? output = null;
            string activeLabel;

            var sourceChannels = Math.Clamp(reader.WaveFormat.Channels, 1, 8);
            var endpointChannels = AudioOutputService.GetEndpointChannelCount(_audioOutputDeviceId, _audioOutputMode);
            var targetOutputChannels = _audioOutputMode != AudioOutputMode.WaveOut && sourceChannels > 2 && endpointChannels >= sourceChannels
                ? sourceChannels
                : 2;

            try
            {
                readAhead = new AsyncReadAheadSampleProvider(reader, reader.ToSampleProvider(), bufferSeconds: 1.0);
                varispeed = new VarispeedSampleProvider(readAhead)
                {
                    PlaybackRate = _tempoLock ? 1.0 : _playbackRate
                };
                tempoLockPitch = new TempoLockPitchSampleProvider(varispeed);
                tempoLockPitch.Configure(_tempoLock, _playbackRate, _preserveFormants);
                // SpectrumTap sits BEFORE BandIsolation & Monitor so analyzers always show full signal!
                spectrumTap = new SpectrumTapSampleProvider(tempoLockPitch);
                bandIsolation = new BandIsolationSampleProvider(spectrumTap);
                bandIsolation.SetBand(_hasBandSelection && _isBandIsolationEnabled, _bandLowHz, _bandHighHz, _bandIsolationBoostDb);
                monitorGain = new MonitorAndGainSampleProvider(bandIsolation, targetOutputChannels)
                {
                    Mode = _monitorMode,
                    DimEnabled = _dimEnabled,
                    AutoNormalizeEnabled = _autoNormalizeEnabled,
                    UserVolume = (float)Volume
                };
                monitorGain.SetAutoGainDb(_currentAutoGainDb);
                monitorGain.SetChannelMask(LevelMeter.ChannelMuted, LevelMeter.ChannelSolo);
                waveProvider = monitorGain.ToWaveProvider();
                output = AudioOutputService.CreateAndInitOutput(waveProvider, _audioOutputDeviceId, _audioOutputMode, out activeLabel);
            }
            catch
            {
                output?.Dispose();
                tempoLockPitch?.Dispose();
                readAhead?.Dispose();
                var resampled = CreateResampledPlaybackProvider(reader, out providerDisposable);
                readAhead = new AsyncReadAheadSampleProvider(reader, resampled.ToSampleProvider(), bufferSeconds: 1.0);
                varispeed = new VarispeedSampleProvider(readAhead)
                {
                    PlaybackRate = _tempoLock ? 1.0 : _playbackRate
                };
                tempoLockPitch = new TempoLockPitchSampleProvider(varispeed);
                tempoLockPitch.Configure(_tempoLock, _playbackRate, _preserveFormants);
                spectrumTap = new SpectrumTapSampleProvider(tempoLockPitch);
                bandIsolation = new BandIsolationSampleProvider(spectrumTap);
                bandIsolation.SetBand(_hasBandSelection && _isBandIsolationEnabled, _bandLowHz, _bandHighHz, _bandIsolationBoostDb);
                monitorGain = new MonitorAndGainSampleProvider(bandIsolation, 2)
                {
                    Mode = _monitorMode,
                    DimEnabled = _dimEnabled,
                    AutoNormalizeEnabled = _autoNormalizeEnabled,
                    UserVolume = (float)Volume
                };
                monitorGain.SetAutoGainDb(_currentAutoGainDb);
                monitorGain.SetChannelMask(LevelMeter.ChannelMuted, LevelMeter.ChannelSolo);
                waveProvider = monitorGain.ToWaveProvider();
                output = AudioOutputService.CreateAndInitOutput(waveProvider, _audioOutputDeviceId, AudioOutputMode.WaveOut, out activeLabel);
            }

            output.PlaybackStopped += (sender, _) =>
            {
                if (!ReferenceEquals(sender, _output))
                {
                    return;
                }

                if (_readAhead is not null && _readAhead.ReachedEndOfStream)
                {
                    Dispatcher.BeginInvoke(HandlePlaybackCompleted, DispatcherPriority.Normal);
                }
            };
            return new PlaybackContext(reader, readAhead, varispeed, tempoLockPitch, spectrumTap, bandIsolation, monitorGain, waveProvider, providerDisposable, output, reader.TotalTime, activeLabel);
        }
        catch
        {
            return null;
        }
    }

    private void ActivatePlayback(PlaybackContext context, TimeSpan startTime, bool autoPlay = true)
    {
        var oldContext = CaptureCurrentPlaybackContext();

        _reader = context.Reader;
        _readAhead = context.ReadAhead;
        _varispeed = context.Varispeed;
        _tempoLockPitch = context.TempoLockPitch;
        _spectrumTap = context.SpectrumTap;
        _bandIsolation = context.BandIsolation;
        _monitorGain = context.MonitorGain;
        _playbackProvider = context.Provider;
        _playbackProviderDisposable = context.ProviderDisposable;
        _output = context.Output;
        _trackDuration = context.Duration;
        ActiveAudioOutputText = context.ActiveOutputLabel;
        OnPropertyChanged(nameof(TrackDuration));

        var clampedStart = ClampTime(startTime);
        _readAhead.Seek(clampedStart);
        _varispeed.Reset();
        _tempoLockPitch.Reset();
        _spectrumTap.Clear();
        _monitorGain.Mode = _monitorMode;
        _monitorGain.DimEnabled = _dimEnabled;
        _monitorGain.AutoNormalizeEnabled = _autoNormalizeEnabled;
        _monitorGain.SetAutoGainDb(_currentAutoGainDb);
        _monitorGain.UserVolume = (float)Volume;
        _monitorGain.SetChannelMask(LevelMeter.ChannelMuted, LevelMeter.ChannelSolo);
        ApplyPitchAndTempoToPlayback();
        ApplyBandIsolationToPlayback();

        if (autoPlay)
        {
            _output.Play();
            SetPlaying(true);
            StartVisualClock(clampedStart);
        }
        else
        {
            SetPlaying(false);
            StartVisualClock(clampedStart);
            PlaybackProgress = _trackDuration > TimeSpan.Zero ? clampedStart.TotalSeconds / _trackDuration.TotalSeconds : 0;
            CurrentTime = FormatTime(clampedStart);
        }

        oldContext?.Dispose();
    }

    private PlaybackContext? CaptureCurrentPlaybackContext()
    {
        if (_reader is null || _readAhead is null || _output is null || _varispeed is null || _tempoLockPitch is null || _spectrumTap is null || _bandIsolation is null || _monitorGain is null)
        {
            return null;
        }

        return new PlaybackContext(_reader, _readAhead, _varispeed, _tempoLockPitch, _spectrumTap, _bandIsolation, _monitorGain, _playbackProvider ?? _reader, _playbackProviderDisposable, _output, _trackDuration, ActiveAudioOutputText);
    }

    private async Task HandlePlaybackCompleted()
    {
        SetPlaying(false);

        if (LoopSelection && HasSelection)
        {
            SeekTo(_selectionStart);
            return;
        }

        var nextPath = GetNextPlaybackPath();
        if (nextPath is null)
        {
            ResetPlaybackToStart();
            return;
        }

        await LoadFileAsync(nextPath);
    }

    private async Task PlayNextTrackAsync()
    {
        var nextPath = GetNextPlaybackPath() ?? GetAdjacentPlaybackPath(1);
        if (nextPath is not null)
        {
            await LoadFileAsync(nextPath);
        }
    }

    private async Task PlayAdjacentTrackAsync(int direction)
    {
        var path = GetAdjacentPlaybackPath(direction);
        if (path is not null)
        {
            await LoadFileAsync(path);
        }
    }

    private void ResetPlaybackToStart()
    {
        _clockAnchorTime = TimeSpan.Zero;
        _playbackClock.Reset();
        PlaybackProgress = 0;
        CurrentTime = "0:00.000";
        UpdateMeters(0);

        if (_readAhead is not null)
        {
            _readAhead.Seek(TimeSpan.Zero);
            _varispeed?.Reset();
            _tempoLockPitch?.Reset();
        }
    }

    private string? GetNextPlaybackPath()
    {
        if (_currentAudioPath is null || _playbackOrderMode == PlaybackOrderMode.PlayOnce)
        {
            return null;
        }

        if (_playbackOrderMode == PlaybackOrderMode.RepeatOne)
        {
            return _currentAudioPath;
        }

        if (BrowserFiles.Count == 0)
        {
            return null;
        }

        var currentIndex = BrowserFiles
            .Select((item, index) => new { item, index })
            .FirstOrDefault(entry => entry.item.FullPath.Equals(_currentAudioPath, StringComparison.OrdinalIgnoreCase))
            ?.index ?? -1;

        if (_playbackOrderMode == PlaybackOrderMode.Shuffle)
        {
            if (BrowserFiles.Count == 1)
            {
                return BrowserFiles[0].FullPath;
            }

            int nextIndex;
            do
            {
                nextIndex = Random.Shared.Next(BrowserFiles.Count);
            }
            while (nextIndex == currentIndex);

            return BrowserFiles[nextIndex].FullPath;
        }

        var sequentialIndex = currentIndex + 1;
        return sequentialIndex >= 0 && sequentialIndex < BrowserFiles.Count
            ? BrowserFiles[sequentialIndex].FullPath
            : null;
    }

    private string? GetAdjacentPlaybackPath(int direction)
    {
        if (BrowserFiles.Count == 0)
        {
            return null;
        }

        var currentIndex = _currentAudioPath is null
            ? -1
            : BrowserFiles
                .Select((item, index) => new { item, index })
                .FirstOrDefault(entry => entry.item.FullPath.Equals(_currentAudioPath, StringComparison.OrdinalIgnoreCase))
                ?.index ?? -1;

        var nextIndex = currentIndex < 0
            ? 0
            : (currentIndex + direction + BrowserFiles.Count) % BrowserFiles.Count;
        return BrowserFiles[nextIndex].FullPath;
    }

    private void SeekTo(double progress)
    {
        PlaybackProgress = progress;
        UpdateTaskbarPlaybackState();
        if (_trackDuration <= TimeSpan.Zero)
        {
            return;
        }

        var target = TimeSpan.FromTicks((long)(_trackDuration.Ticks * progress));
        StartVisualClock(target);
        CurrentTime = FormatTime(target);
        UpdateMeters(progress);
        ApplyAudioSeek(target);
    }

    private void VolumeBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount > 1)
        {
            Volume = 0.80;
            e.Handled = true;
            return;
        }

        SetVolumeFromPoint(e.GetPosition((IInputElement)sender).X);
    }

    private void VolumeBar_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            SetVolumeFromPoint(e.GetPosition((IInputElement)sender).X);
        }
    }

    private void VolumeBar_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        var step = e.Delta > 0 ? 0.05 : -0.05;
        Volume += step;
        if (Volume > 0)
        {
            _previousVolume = Volume;
        }

        e.Handled = true;
    }

    private void SetVolumeFromPoint(double x)
    {
        Volume = Math.Clamp(x / VolumeBarWidth, 0, 1);
        if (Volume > 0)
        {
            _previousVolume = Volume;
        }
    }

    private void ApplyAudioSeek(TimeSpan target)
    {
        if (_reader is null || _output is null)
        {
            return;
        }

        if (_monitorGain is not null) _monitorGain.UserVolume = 0f;
        if (_readAhead is not null)
        {
            _readAhead.Seek(ClampTime(target));
        }
        else
        {
            _reader.CurrentTime = ClampTime(target);
        }

        _varispeed?.Reset();
        _tempoLockPitch?.Reset();
        _bandIsolation?.Reset();
        if (_monitorGain is not null) _monitorGain.UserVolume = (float)Volume;

        if (!_isPlaying)
        {
            _output.Play();
            SetPlaying(true);
            StartVisualClock(target);
        }
    }

    private void RefreshPlaybackPosition()
    {
        if (_trackDuration <= TimeSpan.Zero)
        {
            return;
        }

        var currentTime = GetCurrentVisualTime();
        PlaybackProgress = currentTime.TotalSeconds / _trackDuration.TotalSeconds;
        CurrentTime = FormatTime(currentTime);
        UpdateMeters(PlaybackProgress);
        UpdateTaskbarPlaybackState();

        // Update live Short-Term LUFS readout from EBU R128 timeline
        if (_trackLoudness is { ShortTermTimeline.Length: > 0 })
        {
            var hopIdx = Math.Clamp((int)(currentTime.TotalSeconds * 10.0), 0, _trackLoudness.ShortTermTimeline.Length - 1);
            var stLufs = _trackLoudness.ShortTermTimeline[hopIdx];
            LiveLufsReadoutText = stLufs <= LoudnessService.FloorLufs + 0.5
                ? $"{_trackLoudness.IntegratedLufs:0.0} LUFS"
                : $"{stLufs:0.0} LUFS";
        }

        if (IsFrequencyAnalyzerActive && _spectrumTap is not null)
        {
            var buf = FrequencyAnalyzer.SampleScratchBuffer;
            _spectrumTap.CopyLatestSamples(buf);
            FrequencyAnalyzer.UpdateFromSamples(buf, _spectrumTap.WaveFormat.SampleRate, _isPlaying);
        }
        else if (IsSoundFieldActive && _spectrumTap is not null)
        {
            _spectrumTap.CopyLatestStereoSamples(SoundField.LeftScratchBuffer, SoundField.RightScratchBuffer);
            SoundField.UpdateFromStereoSamples(SoundField.LeftScratchBuffer, SoundField.RightScratchBuffer, _isPlaying);
        }

        if (_isPlaying && LoopSelection && HasSelection && PlaybackProgress >= _selectionEnd - 0.00001)
        {
            SeekTo(_selectionStart);
            return;
        }

        if (_isPlaying && Waveform.ViewSpan < 0.999)
        {
            Waveform.EnsureProgressVisible(PlaybackProgress);
        }
    }

    private void LevelMeter_ResetRequested(object? sender, EventArgs e) => ResetMeters();

    private void ResetMeters()
    {
        LeftRmsDb = RmsFloorDb;
        RightRmsDb = RmsFloorDb;
        LeftPeakDb = RmsFloorDb;
        RightPeakDb = RmsFloorDb;
        LeftPeakHoldDb = RmsFloorDb;
        RightPeakHoldDb = RmsFloorDb;
        LeftClipped = false;
        RightClipped = false;
        _leftPeakHoldUntilUtc = DateTime.MinValue;
        _rightPeakHoldUntilUtc = DateTime.MinValue;
        for (var ch = 0; ch < 8; ch++)
        {
            _chRmsDb[ch] = RmsFloorDb;
            _chPeakDb[ch] = RmsFloorDb;
            _chPeakHoldDb[ch] = RmsFloorDb;
            _chClipped[ch] = false;
            _chPeakHoldUntilUtc[ch] = DateTime.MinValue;
        }

        if (_trackChannelCount > 2)
        {
            LevelMeter.UpdateMultichannelLevels(_trackChannelCount, _chRmsDb, _chPeakDb, _chPeakHoldDb, _chClipped);
        }
    }

    private void UpdateMeters(double progress)
    {
        var now = DateTime.UtcNow;
        var dt = Math.Clamp((now - _lastMeterUpdateUtc).TotalSeconds, 0.0, 0.2);
        _lastMeterUpdateUtc = now;

        // Multichannel (>2 ch) live per-channel metering from MonitorAndGainSampleProvider
        if (_trackChannelCount > 2 && _monitorGain is not null)
        {
            if (_isPlaying)
            {
                _monitorGain.CopyLiveChannelLevels(_liveChRmsBuf, _liveChPeakBuf);
            }
            else
            {
                Array.Clear(_liveChRmsBuf);
                Array.Clear(_liveChPeakBuf);
            }

            for (var ch = 0; ch < _trackChannelCount; ch++)
            {
                _chRmsDb[ch] = LinearToDb(_liveChRmsBuf[ch]);
                _chPeakDb[ch] = LinearToDb(_liveChPeakBuf[ch]);
                if (_liveChPeakBuf[ch] >= 0.999f) _chClipped[ch] = true;

                if (_chPeakDb[ch] >= _chPeakHoldDb[ch])
                {
                    _chPeakHoldDb[ch] = _chPeakDb[ch];
                    _chPeakHoldUntilUtc[ch] = now.AddSeconds(PeakHoldSeconds);
                }
                else if (now > _chPeakHoldUntilUtc[ch])
                {
                    _chPeakHoldDb[ch] = Math.Max(_chPeakDb[ch], _chPeakHoldDb[ch] - PeakHoldDecayDbPerSecond * dt);
                }
            }

            LevelMeter.UpdateMultichannelLevels(_trackChannelCount, _chRmsDb, _chPeakDb, _chPeakHoldDb, _chClipped);
            return;
        }

        if (_rmsLevels.Length < 2)
        {
            LeftRmsDb = RmsFloorDb;
            RightRmsDb = RmsFloorDb;
            LeftPeakDb = RmsFloorDb;
            RightPeakDb = RmsFloorDb;
            return;
        }

        var frames = _rmsLevels.Length / 2;
        var index = Math.Clamp((int)Math.Round(Math.Clamp(progress, 0, 1) * (frames - 1)), 0, frames - 1);

        var leftRms = _rmsLevels[index * 2];
        var rightRms = _rmsLevels[index * 2 + 1];
        var leftPeak = _peakLevels.Length == _rmsLevels.Length ? _peakLevels[index * 2] : leftRms;
        var rightPeak = _peakLevels.Length == _rmsLevels.Length ? _peakLevels[index * 2 + 1] : rightRms;

        LeftRmsDb = LinearToDb(leftRms);
        RightRmsDb = LinearToDb(rightRms);
        LeftPeakDb = LinearToDb(leftPeak);
        RightPeakDb = LinearToDb(rightPeak);

        if (leftPeak >= 0.999f) LeftClipped = true;
        if (rightPeak >= 0.999f) RightClipped = true;

        if (LeftPeakDb >= LeftPeakHoldDb)
        {
            LeftPeakHoldDb = LeftPeakDb;
            _leftPeakHoldUntilUtc = now.AddSeconds(PeakHoldSeconds);
        }
        else if (now > _leftPeakHoldUntilUtc)
        {
            LeftPeakHoldDb = Math.Max(LeftPeakDb, LeftPeakHoldDb - PeakHoldDecayDbPerSecond * dt);
        }

        if (RightPeakDb >= RightPeakHoldDb)
        {
            RightPeakHoldDb = RightPeakDb;
            _rightPeakHoldUntilUtc = now.AddSeconds(PeakHoldSeconds);
        }
        else if (now > _rightPeakHoldUntilUtc)
        {
            RightPeakHoldDb = Math.Max(RightPeakDb, RightPeakHoldDb - PeakHoldDecayDbPerSecond * dt);
        }
    }

    private void SetCurrentAudioPath(string? path)
    {
        if (_currentAudioPath == path)
        {
            UpdateActiveCompareSlot();
            NotifyFavoritesProperties();
            return;
        }

        _currentAudioPath = path;
        OnPropertyChanged(nameof(RmsVisibility));
        UpdateActiveCompareSlot();
        NotifyFavoritesProperties();
    }

    private void UpdateInspector(AudioTrackInfo info, string path)
    {
        TrackDetails.Clear();
        AddDetail("File name", info.FileName);
        AddDetail("Format", info.FormatName);
        AddDetail("Duration", FormatTime(info.Duration));
        AddDetail("Sample rate", $"{info.SampleRate:N0} Hz");
        AddDetail("Channels", info.Channels switch
        {
            1 => "1 (mono)",
            2 => "2 (stereo)",
            6 => "6 (5.1 surround)",
            8 => "8 (7.1 surround)",
            _ => $"{info.Channels} channels"
        });
        if (info.BitsPerSample > 0)
        {
            AddDetail("Bit depth", $"{info.BitsPerSample}-bit");
        }
        AddDetail("Bitrate", info.IsVariableBitrate ? "VBR" : $"{info.ApproxBitrateKbps} kbps");

        if (_trackLoudness is not null)
        {
            var intText = _trackLoudness.IntegratedLufs <= LoudnessService.FloorLufs + 0.5
                ? "-∞ LUFS"
                : $"{_trackLoudness.IntegratedLufs:0.0} LUFS";
            var stText = _trackLoudness.MaxShortTermLufs <= LoudnessService.FloorLufs + 0.5
                ? "-∞ LUFS"
                : $"{_trackLoudness.MaxShortTermLufs:0.0} LUFS";
            var tpText = _trackLoudness.TruePeakDb <= -90
                ? "-∞ dBTP"
                : $"{_trackLoudness.TruePeakDb:0.00} dBTP";
            AddDetail("Integrated", intText);
            AddDetail("Short-Term Max", stText);
            AddDetail("True Peak", tpText);
        }

        if (_trackPeakDb.HasValue)
        {
            AddDetail("Peak level", _trackPeakDb.Value <= -90 ? "-∞ dBFS" : $"{_trackPeakDb.Value:0.00} dBFS");
        }

        if (_trackRmsDb.HasValue)
        {
            AddDetail("Integrated RMS", _trackRmsDb.Value <= -90 ? "-∞ dBFS" : $"{_trackRmsDb.Value:0.00} dBFS");
        }

        if (_trackPeakDb.HasValue)
        {
            AddDetail("Clipping", _trackClipSamples == 0 ? "None" : $"{_trackClipSamples:N0} samples");
        }

        AddDetail("File size", FormatFileSize(info.SizeBytes));
        AddDetail("Folder", Path.GetDirectoryName(path));
        try
        {
            var fileInfo = new FileInfo(path);
            AddDetail("Modified", fileInfo.LastWriteTime.ToString("yyyy-MM-dd HH:mm"));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        try
        {
            var fi = new FileInfo(path);
            var meta = _metadataCache.GetOrReadMetadata(path, fi.Length, fi.LastWriteTimeUtc.Ticks);
            if (meta.AllTags is { Count: > 0 })
            {
                var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var preferred in MetadataCacheService.PreferredTagOrder)
                {
                    if (meta.AllTags.TryGetValue(preferred, out var val) && added.Add(preferred))
                    {
                        AddDetail(preferred, val);
                    }
                }

                foreach (var kv in meta.AllTags
                             .Where(kv => !added.Contains(kv.Key))
                             .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
                {
                    AddDetail(kv.Key, kv.Value);
                }
            }
        }
        catch
        {
            // Not all audio files have readable tags.
        }

        OnPropertyChanged(nameof(InspectorItemsVisibility));
        OnPropertyChanged(nameof(InspectorEmptyVisibility));
    }

    private void AddDetail(string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            TrackDetails.Add(new MetadataField(label, value));
        }
    }

    private static double LinearToDb(double linear) => linear <= 0.000001 ? RmsFloorDb : Math.Max(RmsFloorDb, 20 * Math.Log10(linear));

    #endregion

    #region Folder Tree

    private void UpdateBrowserForFile(string filePath)
    {
        var folder = Path.GetDirectoryName(filePath);
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            return;
        }

        if (FolderNodes.Count == 0)
        {
            _ = InitializeBrowserRootsAndSelectAsync(folder, filePath);
            return;
        }

        var folderNode = EnsureFolderPathVisible(folder);
        _ = LoadBrowserFilesAsync(folder, filePath);
        if (folderNode is not null)
        {
            Dispatcher.BeginInvoke(() => SelectFolderNode(folderNode), DispatcherPriority.Loaded);
        }
    }

    private async Task InitializeBrowserRootsAndSelectAsync(string folder, string filePath)
    {
        await InitializeBrowserRootsAsync();
        var folderNode = EnsureFolderPathVisible(folder);
        _ = LoadBrowserFilesAsync(folder, filePath);
        if (folderNode is not null)
        {
            _ = Dispatcher.BeginInvoke(() => SelectFolderNode(folderNode), DispatcherPriority.Loaded);
        }
    }

    private FolderNode? EnsureFolderPathVisible(string folderPath)
    {
        var fullPath = Path.GetFullPath(folderPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var rootPath = Path.GetPathRoot(fullPath);
        if (string.IsNullOrWhiteSpace(rootPath))
        {
            return null;
        }

        var root = FolderNodes.FirstOrDefault(node =>
            node.FullPath.Equals(rootPath, StringComparison.OrdinalIgnoreCase));
        if (root is null)
        {
            root = new FolderNode(FormatDriveLabel(rootPath), rootPath, isDrive: true);
            FolderNodes.Add(root);
        }

        var current = root;
        LoadFolderChildren(current, 1);

        var relative = Path.GetRelativePath(rootPath, fullPath);
        if (relative == "." || string.IsNullOrWhiteSpace(relative))
        {
            current.IsExpanded = true;
            return current;
        }

        foreach (var segment in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                     .Where(part => !string.IsNullOrWhiteSpace(part)))
        {
            current.IsExpanded = true;
            LoadFolderChildren(current, 1);

            var nextPath = Path.Combine(current.FullPath, segment);
            var next = current.Children.FirstOrDefault(node =>
                node.FullPath.Equals(nextPath, StringComparison.OrdinalIgnoreCase));
            if (next is null && Directory.Exists(nextPath) && IsVisibleFileSystemEntry(new DirectoryInfo(nextPath)))
            {
                next = CreateFolderNode(nextPath, 0);
                current.Children.Add(next);
            }

            if (next is null)
            {
                return current;
            }

            current = next;
        }

        current.IsExpanded = true;
        LoadFolderChildren(current, 1);
        return current;
    }

    private void SelectFolderNode(FolderNode node)
    {
        var container = FindTreeViewItem(FolderTree, node);
        if (container is null)
        {
            FolderTree.UpdateLayout();
            container = FindTreeViewItem(FolderTree, node);
        }

        if (container is null)
        {
            return;
        }

        container.IsSelected = true;
        container.BringIntoView();
    }

    private static TreeViewItem? FindTreeViewItem(ItemsControl parent, FolderNode node)
    {
        parent.UpdateLayout();
        foreach (var item in parent.Items)
        {
            var container = parent.ItemContainerGenerator.ContainerFromItem(item) as TreeViewItem;
            if (container is null)
            {
                continue;
            }

            if (ReferenceEquals(item, node))
            {
                return container;
            }

            var child = FindTreeViewItem(container, node);
            if (child is not null)
            {
                return child;
            }
        }

        return null;
    }

    private Task? _rootsInitTask;

    private Task InitializeBrowserRootsAsync()
    {
        if (FolderNodes.Count > 0)
        {
            return Task.CompletedTask;
        }

        if (_rootsInitTask is not null)
        {
            return _rootsInitTask;
        }

        _rootsInitTask = Task.Run(() =>
        {
            var drives = new List<(string Name, string Root)>();
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.IsReady)
                    {
                        var letter = drive.Name.TrimEnd('\\');
                        var label = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                            ? drive.Name
                            : $"{drive.VolumeLabel} ({letter})";
                        drives.Add((label, drive.RootDirectory.FullName));
                    }
                }
                catch
                {
                    // Skip inaccessible drives.
                }
            }

            return drives;
        }).ContinueWith(t =>
        {
            if (t.Status != TaskStatus.RanToCompletion)
            {
                return;
            }

            Dispatcher.Invoke(() =>
            {
                if (FolderNodes.Count > 0)
                {
                    return;
                }

                foreach (var (name, root) in t.Result)
                {
                    var node = new FolderNode(name, root, isDrive: true);
                    node.Children.Add(FolderNode.CreatePlaceholder());
                    FolderNodes.Add(node);
                }
            });
        }, TaskScheduler.Default);

        return _rootsInitTask;
    }

    private FolderNode CreateFolderNode(string folderPath, int depth)
    {
        var name = Path.GetFileName(folderPath);
        if (string.IsNullOrWhiteSpace(name))
        {
            name = folderPath;
        }

        var node = new FolderNode(name, folderPath);
        if (depth > 0)
        {
            LoadFolderChildren(node, depth);
        }
        else
        {
            node.Children.Add(FolderNode.CreatePlaceholder());
        }

        return node;
    }

    private void EnsureFolderChildrenLoaded(FolderNode node)
    {
        if (node.IsLoaded)
        {
            return;
        }

        LoadFolderChildren(node, 1);
    }

    private void LoadFolderChildren(FolderNode node, int depth)
    {
        if (node.IsLoaded || depth <= 0)
        {
            return;
        }

        node.Children.Clear();
        try
        {
            foreach (var childPath in Directory.EnumerateDirectories(node.FullPath)
                         .Where(path => IsVisibleFileSystemEntry(new DirectoryInfo(path)))
                         .OrderBy(path => Path.GetFileName(path)))
            {
                node.Children.Add(CreateFolderNode(childPath, depth - 1));
            }

            node.IsLoaded = true;
        }
        catch (UnauthorizedAccessException)
        {
            node.IsLoaded = true;
        }
        catch (IOException)
        {
            node.IsLoaded = true;
        }
    }

    #endregion

    #region Helpers, Lifecycle, Theme & Shortcuts

    private static string FormatFileSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        var size = (double)bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return unit == 0 ? $"{size:0} {units[unit]}" : $"{size:0.##} {units[unit]}";
    }

    private static bool IsVisibleFileSystemEntry(FileSystemInfo entry) =>
        (entry.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0;

    private static WaveStream CreatePlaybackReader(string path)
    {
        var extension = Path.GetExtension(path);
        if (extension.Equals(".wav", StringComparison.OrdinalIgnoreCase))
        {
            return new WaveFileReader(path);
        }

        if (extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase))
        {
            return new Mp3FileReader(path);
        }

        return new MediaFoundationReader(path);
    }

    private static IWaveProvider CreateResampledPlaybackProvider(WaveStream source, out IDisposable providerDisposable)
    {
        var targetFormat = new WaveFormat(44100, 16, 2);
        var resampler = new MediaFoundationResampler(source, targetFormat)
        {
            ResamplerQuality = 60
        };
        providerDisposable = resampler;
        return resampler;
    }

    private void UpdateBrowserRowLimit()
    {
        const double reserve = 10;
        var available = RootLayout.ActualHeight
            - TopHeaderBar.ActualHeight
            - BottomControlsBar.ActualHeight
            - SplitterRow.ActualHeight
            - WaveRow.MinHeight
            - reserve;

        var maxHeight = Math.Max(BrowserRow.MinHeight, available);
        BrowserRow.MaxHeight = maxHeight;

        if (BrowserRow.ActualHeight > maxHeight)
        {
            BrowserRow.Height = new GridLength(maxHeight);
        }
    }

    private void StopPlayback()
    {
        SetPlaying(false);
        DisposePlayback();
        _trackDuration = TimeSpan.Zero;
        OnPropertyChanged(nameof(TrackDuration));
        _clockAnchorTime = TimeSpan.Zero;
        _playbackClock.Reset();
        PlaybackProgress = 0;
        CurrentTime = "0:00.000";
        _rmsLevels = [];
        _peakLevels = [];
        ResetMeters();
        UpdateTaskbarPlaybackState();
    }

    private void DisposePlayback()
    {
        CaptureCurrentPlaybackContext()?.Dispose();
        _output = null;
        _readAhead = null;
        _varispeed = null;
        _tempoLockPitch = null;
        _spectrumTap = null;
        _bandIsolation = null;
        _monitorGain = null;
        _playbackProvider = null;
        _playbackProviderDisposable = null;
        _reader = null;
        FrequencyAnalyzer?.Reset();
        SoundField?.Reset();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
            DragAcceptFiles(handle, false);
        }

        _hwndSource?.RemoveHook(WndProc);
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _folderScanCancellation?.Cancel();
        _folderScanCancellation?.Dispose();
        _spectrogramCancellation?.Cancel();
        _spectrogramCancellation?.Dispose();
        _spectrogramDetailCancellation?.Cancel();
        _spectrogramDetailCancellation?.Dispose();
        CaptureCurrentColumnWidths(save: false);
        _appState.State.HiddenColumns = _hiddenColumns.OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
        _appState.State.ColumnOrder = [.. _columnOrder];
        _appState.State.ColumnWidths = new Dictionary<string, double>(_columnWidths, StringComparer.OrdinalIgnoreCase);
        _metadataCache.SaveIfDirty();
        _appState.SaveSync();
        _ffmpeg?.ClearWaveformCache();
        StopPlayback();
        base.OnClosing(e);
    }

    private void SetPlaying(bool value)
    {
        if (_isPlaying == value)
        {
            return;
        }

        _isPlaying = value;
        if (_isPlaying)
        {
            CompositionTarget.Rendering += OnRendering;
        }
        else
        {
            CompositionTarget.Rendering -= OnRendering;
        }

        OnPropertyChanged(nameof(PlayButtonIcon));
        OnPropertyChanged(nameof(IsPlaybackActive));
        OnPropertyChanged(nameof(PlaybackStateText));
        UpdateTaskbarPlayPauseButton();
        UpdateTaskbarPlaybackState();
    }

    private void UpdateTaskbarPlaybackState()
    {
        if (TaskbarItemInfo is null)
        {
            return;
        }

        TaskbarItemInfo.ProgressState = _isPlaying && !IsActive
            ? TaskbarItemProgressState.Normal
            : TaskbarItemProgressState.None;
        TaskbarItemInfo.ProgressValue = Math.Clamp(PlaybackProgress, 0, 1);
    }

    private void OnRendering(object? sender, EventArgs e) => RefreshPlaybackPosition();

    private void StartVisualClock(TimeSpan anchorTime)
    {
        _clockAnchorTime = ClampTime(anchorTime);

        if (_isPlaying)
        {
            _playbackClock.Restart();
        }
        else
        {
            _playbackClock.Reset();
        }
    }

    private void SyncClockToVisualPosition()
    {
        _clockAnchorTime = GetCurrentVisualTime();
        _playbackClock.Reset();
    }

    private TimeSpan GetCurrentVisualTime()
    {
        var time = _clockAnchorTime;
        if (_isPlaying)
        {
            time += TimeSpan.FromTicks((long)(_playbackClock.Elapsed.Ticks * EffectiveTempoRate));
        }

        return ClampTime(time);
    }

    private TimeSpan ClampTime(TimeSpan time)
    {
        if (time < TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        return _trackDuration > TimeSpan.Zero && time > _trackDuration
            ? _trackDuration
            : time;
    }

    private void ApplyTheme()
    {
        if (IsDarkTheme)
        {
            // Resonic Pro-inspired charcoal palette (#181B21, #1D2026, #22252C, #262A32, #313747)
            WindowBackground = Brush("#14171C");
            TopBarBackground = Brush("#1D2026");
            BottomBarBackground = Brush("#1D2026");
            WaveShellBackground = Brush("#181B21");
            ControlBackground = Brush("#262A32");
            PrimaryText = Brush("#EEF2F6");
            SecondaryText = Brush("#98A4B3");
            BrowserHoverBackground = Brush("#262A32");
            BrowserHeaderHoverBackground = Brush("#22252C");
            BrowserSelectionBackground = Brush("#313747");
            BrowserSelectionForeground = Brush("#EEF2F6");
            BrowserSelectionBorderBrush = Brush("#3C68A0");
            BrowserDividerBrush = Brush("#2E333E");
            ScrollThumbBackground = Brush("#667385");
            ScrollThumbHoverBackground = Brush("#8897AD");
            ScrollButtonForeground = Brush("#8D9BAD");
            VolumeFillBrush = VolumeGradient;
        }
        else
        {
            WindowBackground = Brush("#f4f6f8");
            TopBarBackground = Brush("#ffffff");
            BottomBarBackground = Brush("#ffffff");
            WaveShellBackground = Brush("#eef1f5");
            ControlBackground = Brush("#f2f4f7");
            PrimaryText = Brush("#18202a");
            SecondaryText = Brush("#657181");
            BrowserHoverBackground = Brush("#edf2f7");
            BrowserHeaderHoverBackground = Brush("#e7edf3");
            BrowserSelectionBackground = Brush("#d9e0e8");
            BrowserSelectionForeground = Brush("#18202a");
            BrowserSelectionBorderBrush = Brush("#aeb9c6");
            BrowserDividerBrush = Brush("#c8d1dc");
            ScrollThumbBackground = Brush("#aeb9c6");
            ScrollThumbHoverBackground = Brush("#8895a3");
            ScrollButtonForeground = Brush("#7d8a98");
            VolumeFillBrush = VolumeGradient;
        }

        if (Application.Current is not null)
        {
            var appRes = Application.Current.Resources;
            appRes["ThemeWindowBg"] = WindowBackground;
            appRes["ThemeTopBarBg"] = TopBarBackground;
            appRes["ThemeWaveShellBg"] = WaveShellBackground;
            appRes["ThemeControlBg"] = ControlBackground;
            appRes["ThemePrimaryText"] = PrimaryText;
            appRes["ThemeSecondaryText"] = SecondaryText;
            appRes["ThemeHoverBg"] = BrowserHoverBackground;
            appRes["ThemeSelectionBg"] = BrowserSelectionBackground;
            appRes["ThemeDividerBrush"] = BrowserDividerBrush;
            appRes["ThemeToolTipBg"] = IsDarkTheme ? Brush("#16191E") : Brush("#DCE2EA");
            appRes["ThemeContextMenuBg"] = IsDarkTheme ? Brush("#121418") : Brush("#EAEEF3");
        }

        OnPropertyChanged(nameof(WindowBackground));
        OnPropertyChanged(nameof(TopBarBackground));
        OnPropertyChanged(nameof(BottomBarBackground));
        OnPropertyChanged(nameof(WaveShellBackground));
        OnPropertyChanged(nameof(ControlBackground));
        OnPropertyChanged(nameof(PrimaryText));
        OnPropertyChanged(nameof(SecondaryText));
        OnPropertyChanged(nameof(BrowserHoverBackground));
        OnPropertyChanged(nameof(BrowserHeaderHoverBackground));
        OnPropertyChanged(nameof(BrowserSelectionBackground));
        OnPropertyChanged(nameof(BrowserSelectionForeground));
        OnPropertyChanged(nameof(BrowserSelectionBorderBrush));
        OnPropertyChanged(nameof(BrowserDividerBrush));
        OnPropertyChanged(nameof(ScrollThumbBackground));
        OnPropertyChanged(nameof(ScrollThumbHoverBackground));
        OnPropertyChanged(nameof(ScrollButtonForeground));
        OnPropertyChanged(nameof(VolumeFillBrush));
        OnPropertyChanged(nameof(PitchCentsBrush));
        OnPropertyChanged(nameof(AnalyzerButtonBorder));
        OnPropertyChanged(nameof(MonitorButtonBorder));
        OnPropertyChanged(nameof(AutoNormalizeBorder));
        NotifyFavoritesProperties();
        NotifyCompareProperties();
        NotifySidebarTabs();
        ApplyWindowCaptionTheme();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
            DragAcceptFiles(handle, true);
            _hwndSource = HwndSource.FromHwnd(handle);
            _hwndSource?.AddHook(WndProc);
            UpdateTaskbarPlaybackState();
        }

        ApplyWindowCaptionTheme();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmDropFiles)
        {
            return IntPtr.Zero;
        }

        var path = GetFirstSupportedShellDropFile(wParam);
        DragFinish(wParam);
        handled = true;

        if (path is not null)
        {
            _ = Dispatcher.BeginInvoke(async () =>
            {
                RestoreForExternalDrop();
                await LoadFileAsync(path);
            }, DispatcherPriority.Normal);
        }

        return IntPtr.Zero;
    }

    private void RestoreForExternalDrop()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Show();
        Activate();
    }

    private static string? GetFirstSupportedShellDropFile(IntPtr dropHandle)
    {
        var fileCount = DragQueryFile(dropHandle, DragQueryAllFiles, null, 0);
        for (uint i = 0; i < fileCount; i++)
        {
            var length = DragQueryFile(dropHandle, i, null, 0);
            if (length == 0)
            {
                continue;
            }

            var path = new StringBuilder((int)length + 1);
            DragQueryFile(dropHandle, i, path, (uint)path.Capacity);
            var filePath = path.ToString();
            if (File.Exists(filePath) && FfmpegService.IsSupported(filePath))
            {
                return filePath;
            }
        }

        return null;
    }

    private async void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var isTyping = Keyboard.FocusedElement is TextBox;

        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            BrowserSearchBox.Focus();
            BrowserSearchBox.SelectAll();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && isTyping)
        {
            Keyboard.ClearFocus();
            e.Handled = true;
            return;
        }

        if (isTyping)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Space:
                PlayPause_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;

            case Key.M when Keyboard.Modifiers == ModifierKeys.Alt:
                SetMonitorMode(_monitorMode == MonitorMode.Mono ? MonitorMode.Stereo : MonitorMode.Mono);
                e.Handled = true;
                break;

            case Key.M:
                AddMarkerAt(PlaybackProgress);
                e.Handled = true;
                break;

            case Key.N when Keyboard.Modifiers == ModifierKeys.None:
                AutoNormalizeEnabled = !AutoNormalizeEnabled;
                StatusMessage = AutoNormalizeEnabled ? "Auto-Normalize (-14 LUFS): ON" : "Auto-Normalize: OFF";
                e.Handled = true;
                break;

            case Key.OemOpenBrackets:
                JumpRelativeMarker(-1);
                e.Handled = true;
                break;

            case Key.OemCloseBrackets:
                JumpRelativeMarker(1);
                e.Handled = true;
                break;

            case Key.Left when Keyboard.Modifiers == ModifierKeys.Alt:
                JumpRelativeMarker(-1);
                e.Handled = true;
                break;

            case Key.Right when Keyboard.Modifiers == ModifierKeys.Alt:
                JumpRelativeMarker(1);
                e.Handled = true;
                break;

            case Key.F1:
                ShortcutsPopup.IsOpen = !ShortcutsPopup.IsOpen;
                e.Handled = true;
                break;

            case Key.F12:
                CycleAnalyzerMode_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;

            case Key.B when Keyboard.Modifiers == ModifierKeys.None && CanToggleCompareAB:
                e.Handled = true;
                await ToggleCompareABAsync();
                break;

            case Key.L when HasSelection:
                LoopSelection = !LoopSelection;
                e.Handled = true;
                break;

            case Key.OemPlus or Key.Add:
                Waveform.ZoomIn();
                e.Handled = true;
                break;

            case Key.OemMinus or Key.Subtract:
                Waveform.ZoomOut();
                e.Handled = true;
                break;

            case Key.D0 or Key.NumPad0 when Keyboard.Modifiers == ModifierKeys.None:
                Waveform.ResetZoom();
                e.Handled = true;
                break;

            case Key.Enter when BrowserFileList.IsKeyboardFocusWithin && BrowserFileList.SelectedItem is AudioFileItem selectedItem:
                e.Handled = true;
                await OpenBrowserItemAsync(selectedItem);
                break;

            case Key.Delete when BrowserFileList.IsKeyboardFocusWithin:
                e.Handled = true;
                await DeleteSelectedBrowserFilesAsync();
                break;

            case >= Key.D1 and <= Key.D9 when Keyboard.Modifiers == ModifierKeys.None:
                JumpToMarkerNumber((int)(e.Key - Key.D0));
                e.Handled = true;
                break;
        }
    }

    private void ApplyWindowCaptionTheme()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var darkMode = IsDarkTheme ? 1 : 0;
        DwmSetWindowAttribute(handle, DwmWindowAttribute.UseImmersiveDarkMode, ref darkMode, sizeof(int));

        var captionColor = IsDarkTheme ? 0x0026201D : 0x00ffffff;
        var textColor = IsDarkTheme ? 0x00f6f2ee : 0x002a2018;
        DwmSetWindowAttribute(handle, DwmWindowAttribute.CaptionColor, ref captionColor, sizeof(int));
        DwmSetWindowAttribute(handle, DwmWindowAttribute.TextColor, ref textColor, sizeof(int));
    }

    private void InitializeTaskbarControls()
    {
        var previousButton = new ThumbButtonInfo
        {
            Description = "Previous track",
            ImageSource = CreateTaskbarIcon(TaskbarIconKind.Previous)
        };
        previousButton.Click += async (_, _) => await PlayAdjacentTrackAsync(-1);

        _taskbarPlayPauseButton = new ThumbButtonInfo
        {
            Description = "Play",
            ImageSource = CreateTaskbarIcon(TaskbarIconKind.Play)
        };
        _taskbarPlayPauseButton.Click += (_, _) => PlayPause_Click(this, new RoutedEventArgs());

        var nextButton = new ThumbButtonInfo
        {
            Description = "Next track",
            ImageSource = CreateTaskbarIcon(TaskbarIconKind.Next)
        };
        nextButton.Click += async (_, _) => await PlayNextTrackAsync();

        TaskbarItemInfo = new TaskbarItemInfo();
        TaskbarItemInfo.ThumbButtonInfos.Add(previousButton);
        TaskbarItemInfo.ThumbButtonInfos.Add(_taskbarPlayPauseButton);
        TaskbarItemInfo.ThumbButtonInfos.Add(nextButton);
        UpdateTaskbarPlayPauseButton();
    }

    private void UpdateTaskbarPlayPauseButton()
    {
        if (_taskbarPlayPauseButton is null)
        {
            return;
        }

        _taskbarPlayPauseButton.Description = _isPlaying ? "Pause" : "Play";
        _taskbarPlayPauseButton.ImageSource = CreateTaskbarIcon(_isPlaying ? TaskbarIconKind.Pause : TaskbarIconKind.Play);
    }

    private static DrawingImage CreateTaskbarIcon(TaskbarIconKind kind)
    {
        var group = new DrawingGroup();
        using (var context = group.Open())
        {
            var brush = Brushes.White;
            switch (kind)
            {
                case TaskbarIconKind.Previous:
                    context.DrawRectangle(brush, null, new Rect(7, 7, 3, 18));
                    context.DrawGeometry(brush, null, Geometry.Parse("M 24 7 L 11 16 L 24 25 Z"));
                    break;
                case TaskbarIconKind.Pause:
                    context.DrawRectangle(brush, null, new Rect(10, 7, 4, 18));
                    context.DrawRectangle(brush, null, new Rect(18, 7, 4, 18));
                    break;
                case TaskbarIconKind.Next:
                    context.DrawGeometry(brush, null, Geometry.Parse("M 8 7 L 21 16 L 8 25 Z"));
                    context.DrawRectangle(brush, null, new Rect(22, 7, 3, 18));
                    break;
                default:
                    context.DrawGeometry(brush, null, Geometry.Parse("M 11 7 L 24 16 L 11 25 Z"));
                    break;
            }
        }

        group.Freeze();
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    private static SolidColorBrush Brush(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    private static string FormatTime(TimeSpan value) => $"{(int)value.TotalMinutes}:{value.Seconds:00}.{value.Milliseconds:000}";

    public sealed record ShortcutEntry(string Keys, string Description);
    public sealed record ShortcutGroup(string Category, IReadOnlyList<ShortcutEntry> Items);
    public sealed record FavoriteEntry(string Name, string FullPath, bool IsFolder);

    public sealed class FileAssociationOption(string extension, string label, bool isSelected, SolidColorBrush colorBrush, ImageSource? iconImage)
    {
        public string Extension { get; } = extension;
        public string Label { get; } = label;
        public bool IsSelected { get; set; } = isSelected;
        public SolidColorBrush ColorBrush { get; } = colorBrush;
        public ImageSource? IconImage { get; } = iconImage;
    }

    private static string FormatDriveLabel(string rootPath)
    {
        try
        {
            var drive = new DriveInfo(rootPath);
            if (drive.IsReady && !string.IsNullOrWhiteSpace(drive.VolumeLabel))
            {
                return $"{drive.VolumeLabel} ({drive.Name.TrimEnd('\\')})";
            }
        }
        catch
        {
            // Ignore drive label errors.
        }

        return rootPath;
    }

    public sealed class FolderNode(string name, string fullPath, bool isPlaceholder = false, bool isDrive = false) : INotifyPropertyChanged
    {
        private bool _isExpanded;

        public event PropertyChangedEventHandler? PropertyChanged;
        public string Name { get; } = name;
        public string FullPath { get; } = fullPath;
        public bool IsPlaceholder { get; } = isPlaceholder;
        public ImageSource? IconImage { get; } = isPlaceholder
            ? null
            : (isDrive ? ShellIconService.GetDriveIcon(fullPath) : ShellIconService.GetFolderIcon());
        public ObservableCollection<FolderNode> Children { get; } = [];
        public bool IsLoaded { get; set; }
        public bool IsExpanded
        {
            get => _isExpanded;
            set
            {
                if (_isExpanded == value)
                {
                    return;
                }

                _isExpanded = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
            }
        }

        public static FolderNode CreatePlaceholder() => new("", "", isPlaceholder: true);
    }

    private enum AnalyzerDisplayMode
    {
        Off,
        Logarithmic,
        Linear,
        SoundField
    }

    private sealed record CompareSwitchState(
        TimeSpan Position,
        bool WasPlaying,
        double SelectionStart,
        double SelectionEnd,
        bool LoopSelection,
        double ViewStart,
        double ViewEnd);

    private enum PlaybackOrderMode
    {
        PlayOnce,
        Sequential,
        RepeatOne,
        Shuffle
    }

    private enum TaskbarIconKind
    {
        Previous,
        Play,
        Pause,
        Next
    }

    private sealed class PlaybackContext(
        WaveStream reader,
        AsyncReadAheadSampleProvider readAhead,
        VarispeedSampleProvider varispeed,
        TempoLockPitchSampleProvider tempoLockPitch,
        SpectrumTapSampleProvider spectrumTap,
        BandIsolationSampleProvider bandIsolation,
        MonitorAndGainSampleProvider monitorGain,
        IWaveProvider provider,
        IDisposable? providerDisposable,
        IWavePlayer output,
        TimeSpan duration,
        string activeOutputLabel) : IDisposable
    {
        public WaveStream Reader { get; } = reader;
        public AsyncReadAheadSampleProvider ReadAhead { get; } = readAhead;
        public VarispeedSampleProvider Varispeed { get; } = varispeed;
        public TempoLockPitchSampleProvider TempoLockPitch { get; } = tempoLockPitch;
        public SpectrumTapSampleProvider SpectrumTap { get; } = spectrumTap;
        public BandIsolationSampleProvider BandIsolation { get; } = bandIsolation;
        public MonitorAndGainSampleProvider MonitorGain { get; } = monitorGain;
        public IWaveProvider Provider { get; } = provider;
        public IDisposable? ProviderDisposable { get; } = providerDisposable;
        public IWavePlayer Output { get; } = output;
        public TimeSpan Duration { get; } = duration;
        public string ActiveOutputLabel { get; } = activeOutputLabel;

        public void Dispose()
        {
            Output.Stop();
            Output.Dispose();
            TempoLockPitch.Dispose();
            ReadAhead.Dispose();
            ProviderDisposable?.Dispose();
            Reader.Dispose();
        }
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, DwmWindowAttribute attribute, ref int attributeValue, int attributeSize);

    [DllImport("shell32.dll")]
    private static extern void DragAcceptFiles(IntPtr hwnd, bool accept);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFile(IntPtr hDrop, uint iFile, StringBuilder? lpszFile, uint cch);

    [DllImport("shell32.dll")]
    private static extern void DragFinish(IntPtr hDrop);

    private enum DwmWindowAttribute
    {
        UseImmersiveDarkMode = 20,
        CaptionColor = 35,
        TextColor = 36
    }

    #endregion
}

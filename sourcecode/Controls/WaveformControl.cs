using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AudioWavePlayer.Models;

namespace AudioWavePlayer.Controls;

public sealed class WaveformControl : FrameworkElement
{
    private const double MinChannelHeight = 96;
    private const double RulerHeight = 20;
    private const double MinViewSpan = 1.0 / 128.0; // Up to 128x horizontal zoom
    private const float SilencePeakThreshold = 0.0045f; // ~ -47 dBFS

    private BitmapSource? _baseBitmap;
    private BitmapSource? _playedBitmap;
    private Size _bitmapSize;
    private bool _bitmapTheme;
    private bool _bitmapShowSilence;
    private bool _bitmapOverlayMode;
    private bool _bitmapLightWaveOverSpec;
    private double _bitmapViewStart;
    private double _bitmapViewEnd;
    private float[]? _bitmapPeaks;
    private int _bitmapChannelCount;

    private double _hoverProgress;
    private bool _isHovering;
    private bool _isPointerDown;
    private bool _isPanning;
    private bool _dragMoved;
    private double _dragStartX;
    private double _dragAnchorProgress;
    private double _panStartViewStart;
    private DateTime _ignoreSeekUntilUtc = DateTime.MinValue;
    private readonly List<(Rect Bounds, WaveformMarker Marker)> _markerHitTargets = [];

    private readonly Typeface _labelTypeface = new("Consolas");
    private readonly SolidColorBrush _darkBackground = FrozenBrush(18, 20, 24);         // #121418
    private readonly SolidColorBrush _lightBackground = FrozenBrush(246, 247, 249);
    private readonly SolidColorBrush _darkRulerBg = FrozenBrush(29, 32, 38);            // #1D2026
    private readonly SolidColorBrush _lightRulerBg = FrozenBrush(234, 238, 243);
    private readonly SolidColorBrush _darkRulerText = FrozenBrush(138, 150, 166);
    private readonly SolidColorBrush _lightRulerText = FrozenBrush(96, 108, 122);
    private readonly SolidColorBrush _darkGrid = FrozenBrush(42, 47, 56);
    private readonly SolidColorBrush _lightGrid = FrozenBrush(220, 224, 230);
    private readonly SolidColorBrush _darkWave = FrozenBrush(120, 144, 168);
    private readonly SolidColorBrush _lightWave = FrozenBrush(95, 109, 125);
    private readonly SolidColorBrush _darkPlayed = FrozenBrush(206, 229, 250);          // #CEE5FA
    private readonly SolidColorBrush _lightPlayed = FrozenBrush(60, 76, 94);
    private readonly SolidColorBrush _darkSilenceTint = FrozenAlphaBrush(72, 16, 36, 68);
    private readonly SolidColorBrush _lightSilenceTint = FrozenAlphaBrush(42, 60, 104, 160);
    private readonly SolidColorBrush _silenceBar = FrozenBrush(60, 104, 160);
    private readonly SolidColorBrush _accent = FrozenBrush(255, 122, 61);
    private readonly SolidColorBrush _selectionFill = FrozenAlphaBrush(52, 208, 224, 120);
    private readonly SolidColorBrush _selectionEdge = FrozenBrush(208, 224, 120);
    private readonly SolidColorBrush _darkMarkerBrush = FrozenBrush(208, 224, 120);
    private readonly SolidColorBrush _lightMarkerBrush = FrozenBrush(68, 118, 42);
    private readonly SolidColorBrush _darkMarkerText = FrozenBrush(18, 22, 26);
    private readonly SolidColorBrush _hover = FrozenBrush(86, 168, 255);
    private readonly SolidColorBrush _labelText = FrozenBrush(255, 255, 255);
    private readonly SolidColorBrush _freqLabelBg = FrozenAlphaBrush(150, 10, 12, 16);
    private readonly SolidColorBrush _freqLabelText = FrozenBrush(218, 226, 236);

    public static readonly DependencyProperty PeaksProperty =
        DependencyProperty.Register(nameof(Peaks), typeof(float[]), typeof(WaveformControl),
            new FrameworkPropertyMetadata(Array.Empty<float>(), FrameworkPropertyMetadataOptions.AffectsRender, OnRenderCacheInvalidated));

    public static readonly DependencyProperty ProgressProperty =
        DependencyProperty.Register(nameof(Progress), typeof(double), typeof(WaveformControl),
            new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ChannelCountProperty =
        DependencyProperty.Register(nameof(ChannelCount), typeof(int), typeof(WaveformControl),
            new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.AffectsRender, OnRenderCacheInvalidated));

    public static readonly DependencyProperty SampleRateProperty =
        DependencyProperty.Register(nameof(SampleRate), typeof(int), typeof(WaveformControl),
            new FrameworkPropertyMetadata(44100, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsDarkThemeProperty =
        DependencyProperty.Register(nameof(IsDarkTheme), typeof(bool), typeof(WaveformControl),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, OnRenderCacheInvalidated));

    public static readonly DependencyProperty ShowSilenceProperty =
        DependencyProperty.Register(nameof(ShowSilence), typeof(bool), typeof(WaveformControl),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, OnRenderCacheInvalidated));

    public static readonly DependencyProperty DurationProperty =
        DependencyProperty.Register(nameof(Duration), typeof(TimeSpan), typeof(WaveformControl),
            new FrameworkPropertyMetadata(TimeSpan.Zero, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsPlayingProperty =
        DependencyProperty.Register(nameof(IsPlaying), typeof(bool), typeof(WaveformControl),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SelectionStartProperty =
        DependencyProperty.Register(nameof(SelectionStart), typeof(double), typeof(WaveformControl),
            new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SelectionEndProperty =
        DependencyProperty.Register(nameof(SelectionEnd), typeof(double), typeof(WaveformControl),
            new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MarkersProperty =
        DependencyProperty.Register(nameof(Markers), typeof(IReadOnlyList<WaveformMarker>), typeof(WaveformControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SpectrogramBitmapProperty =
        DependencyProperty.Register(nameof(SpectrogramBitmap), typeof(BitmapSource), typeof(WaveformControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DetailSpectrogramBitmapProperty =
        DependencyProperty.Register(nameof(DetailSpectrogramBitmap), typeof(BitmapSource), typeof(WaveformControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DetailSpectrogramStartProperty =
        DependencyProperty.Register(nameof(DetailSpectrogramStart), typeof(double), typeof(WaveformControl),
            new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DetailSpectrogramEndProperty =
        DependencyProperty.Register(nameof(DetailSpectrogramEnd), typeof(double), typeof(WaveformControl),
            new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SpectrogramBlendProperty =
        DependencyProperty.Register(nameof(SpectrogramBlend), typeof(double), typeof(WaveformControl),
            new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsLinearSpectrogramProperty =
        DependencyProperty.Register(nameof(IsLinearSpectrogram), typeof(bool), typeof(WaveformControl),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ViewStartProperty =
        DependencyProperty.Register(nameof(ViewStart), typeof(double), typeof(WaveformControl),
            new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender, OnRenderCacheInvalidated));

    public static readonly DependencyProperty ViewEndProperty =
        DependencyProperty.Register(nameof(ViewEnd), typeof(double), typeof(WaveformControl),
            new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender, OnRenderCacheInvalidated));

    public float[] Peaks
    {
        get => (float[])GetValue(PeaksProperty);
        set => SetValue(PeaksProperty, value);
    }

    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, Math.Clamp(value, 0, 1));
    }

    public int ChannelCount
    {
        get => (int)GetValue(ChannelCountProperty);
        set => SetValue(ChannelCountProperty, Math.Max(1, value));
    }

    public int SampleRate
    {
        get => (int)GetValue(SampleRateProperty);
        set => SetValue(SampleRateProperty, Math.Max(8000, value));
    }

    public bool IsDarkTheme
    {
        get => (bool)GetValue(IsDarkThemeProperty);
        set => SetValue(IsDarkThemeProperty, value);
    }

    public bool ShowSilence
    {
        get => (bool)GetValue(ShowSilenceProperty);
        set => SetValue(ShowSilenceProperty, value);
    }

    public TimeSpan Duration
    {
        get => (TimeSpan)GetValue(DurationProperty);
        set => SetValue(DurationProperty, value);
    }

    public bool IsPlaying
    {
        get => (bool)GetValue(IsPlayingProperty);
        set => SetValue(IsPlayingProperty, value);
    }

    public double SelectionStart
    {
        get => (double)GetValue(SelectionStartProperty);
        set => SetValue(SelectionStartProperty, Math.Clamp(value, 0, 1));
    }

    public double SelectionEnd
    {
        get => (double)GetValue(SelectionEndProperty);
        set => SetValue(SelectionEndProperty, Math.Clamp(value, 0, 1));
    }

    public IReadOnlyList<WaveformMarker>? Markers
    {
        get => (IReadOnlyList<WaveformMarker>?)GetValue(MarkersProperty);
        set => SetValue(MarkersProperty, value);
    }

    public BitmapSource? SpectrogramBitmap
    {
        get => (BitmapSource?)GetValue(SpectrogramBitmapProperty);
        set => SetValue(SpectrogramBitmapProperty, value);
    }

    public BitmapSource? DetailSpectrogramBitmap
    {
        get => (BitmapSource?)GetValue(DetailSpectrogramBitmapProperty);
        set => SetValue(DetailSpectrogramBitmapProperty, value);
    }

    public double DetailSpectrogramStart
    {
        get => (double)GetValue(DetailSpectrogramStartProperty);
        set => SetValue(DetailSpectrogramStartProperty, Math.Clamp(value, 0, 1));
    }

    public double DetailSpectrogramEnd
    {
        get => (double)GetValue(DetailSpectrogramEndProperty);
        set => SetValue(DetailSpectrogramEndProperty, Math.Clamp(value, 0, 1));
    }

    public double SpectrogramBlend
    {
        get => (double)GetValue(SpectrogramBlendProperty);
        set => SetValue(SpectrogramBlendProperty, Math.Clamp(value, 0, 1));
    }

    public bool IsLinearSpectrogram
    {
        get => (bool)GetValue(IsLinearSpectrogramProperty);
        set => SetValue(IsLinearSpectrogramProperty, value);
    }

    public double ViewStart
    {
        get => (double)GetValue(ViewStartProperty);
        set => SetValue(ViewStartProperty, Math.Clamp(value, 0, 1));
    }

    public double ViewEnd
    {
        get => (double)GetValue(ViewEndProperty);
        set => SetValue(ViewEndProperty, Math.Clamp(value, 0, 1));
    }

    public double ViewSpan => Math.Max(MinViewSpan, ViewEnd - ViewStart);
    public double ZoomFactor => 1.0 / ViewSpan;

    public event EventHandler<double>? SeekRequested;
    public event EventHandler<WaveformSelectionEventArgs>? SelectionChanged;
    public event EventHandler<WaveformMarker>? MarkerClicked;
    public event EventHandler? ViewportChanged;

    public WaveformControl()
    {
        Focusable = true;
        Cursor = Cursors.Hand;
        SnapsToDevicePixels = true;
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        MouseDown += OnMouseSeek;
        MouseMove += OnMouseMove;
        MouseLeave += OnMouseLeave;
        MouseWheel += OnMouseWheelZoom;
    }

    public void RefreshMarkers() => InvalidateVisual();

    public void ZoomIn(double? anchorProgress = null) =>
        ZoomByFactor(1.4, anchorProgress ?? (_isHovering ? _hoverProgress : Progress));

    public void ZoomOut(double? anchorProgress = null) =>
        ZoomByFactor(1.0 / 1.4, anchorProgress ?? (_isHovering ? _hoverProgress : Progress));

    public void ResetZoom() => SetViewport(0.0, 1.0);

    public void PanTo(double newStart)
    {
        var span = ViewSpan;
        var start = Math.Clamp(newStart, 0.0, Math.Max(0.0, 1.0 - span));
        SetViewport(start, start + span);
    }

    public void EnsureProgressVisible(double progress)
    {
        if (ViewSpan >= 0.999)
        {
            return;
        }

        if (progress < ViewStart || progress > ViewEnd)
        {
            var span = ViewSpan;
            var newStart = Math.Clamp(progress - span * 0.15, 0.0, Math.Max(0.0, 1.0 - span));
            SetViewport(newStart, newStart + span);
        }
    }

    private void ZoomByFactor(double factor, double anchorProgress)
    {
        var currentSpan = ViewSpan;
        var newSpan = Math.Clamp(currentSpan / factor, MinViewSpan, 1.0);
        if (Math.Abs(newSpan - currentSpan) < 0.00001)
        {
            return;
        }

        var anchor = Math.Clamp(anchorProgress, 0.0, 1.0);
        var rel = Math.Clamp((anchor - ViewStart) / currentSpan, 0.0, 1.0);
        var newStart = Math.Clamp(anchor - rel * newSpan, 0.0, Math.Max(0.0, 1.0 - newSpan));
        SetViewport(newStart, newStart + newSpan);
    }

    private void SetViewport(double start, double end)
    {
        start = Math.Clamp(start, 0.0, 1.0 - MinViewSpan);
        end = Math.Clamp(end, start + MinViewSpan, 1.0);
        if (Math.Abs(start - ViewStart) < 0.000001 && Math.Abs(end - ViewEnd) < 0.000001)
        {
            return;
        }

        ViewStart = start;
        ViewEnd = end;
        ViewportChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SuppressSeekFor(TimeSpan duration)
    {
        _ignoreSeekUntilUtc = DateTime.UtcNow + duration;
        _isPointerDown = false;
        _isPanning = false;
        _dragMoved = false;
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        ClearRenderCache();
        base.OnRenderSizeChanged(sizeInfo);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var rect = new Rect(0, 0, ActualWidth, ActualHeight);
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        _markerHitTargets.Clear();
        var waveRect = GetWaveRect(rect);

        if (Peaks.Length < 2)
        {
            drawingContext.DrawRectangle(IsDarkTheme ? _darkBackground : _lightBackground, null, rect);
            DrawRuler(drawingContext, rect);
            DrawGrid(drawingContext, waveRect);
            DrawEmptyState(drawingContext, waveRect);
            return;
        }

        DrawRuler(drawingContext, rect);

        var blend = Math.Clamp(SpectrogramBlend, 0, 1);
        var hasSpectrogram = SpectrogramBitmap is not null && blend > 0.001;
        var specOpacity = hasSpectrogram
            ? (IsDarkTheme ? Math.Clamp(blend * 1.25, 0, 1) : Math.Clamp(Math.Pow(blend, 0.55) * 1.15, 0, 1))
            : 0.0;

        // 1. Background + RX11 Spectrogram layer (if active)
        if (hasSpectrogram)
        {
            drawingContext.DrawRectangle(IsDarkTheme ? _darkBackground : _lightBackground, null, waveRect);

            var activeBitmap = SpectrogramBitmap!;
            var viewbox = new Rect(ViewStart, 0, ViewSpan, 1.0);

            // Use the adaptive high-res zoomed spectrogram slice whenever it covers the active viewport
            if (DetailSpectrogramBitmap is not null)
            {
                var dStart = DetailSpectrogramStart;
                var dEnd = DetailSpectrogramEnd;
                var dSpan = dEnd - dStart;
                if (dSpan > 0.00001 && dSpan < 0.98 &&
                    ViewStart >= dStart - 0.0001 && ViewEnd <= dEnd + 0.0001)
                {
                    activeBitmap = DetailSpectrogramBitmap;
                    var vbX = Math.Clamp((ViewStart - dStart) / dSpan, 0.0, 1.0);
                    var vbW = Math.Clamp(ViewSpan / dSpan, 0.00001, 1.0 - vbX);
                    viewbox = new Rect(vbX, 0, vbW, 1.0);
                }
            }

            var specBrush = new ImageBrush(activeBitmap)
            {
                Viewbox = viewbox,
                ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
                Stretch = Stretch.Fill,
                Opacity = specOpacity
            };
            RenderOptions.SetBitmapScalingMode(specBrush, BitmapScalingMode.Linear);
            drawingContext.DrawRectangle(specBrush, null, waveRect);
        }

        // 2. Waveform layer (opaque when pure waveform, high-contrast overlay when blended with spectrogram)
        if (blend < 0.999 || !hasSpectrogram)
        {
            var overlayMode = hasSpectrogram;
            var useLightWaveOverSpec = overlayMode && !IsDarkTheme && specOpacity >= 0.45;
            EnsureBitmaps(waveRect, overlayMode, useLightWaveOverSpec);
            if (_baseBitmap is not null)
            {
                var waveOpacity = overlayMode
                    ? Math.Clamp((1.0 - blend) * 1.45, 0.0, 1.0)
                    : 1.0;

                if (waveOpacity < 0.999)
                {
                    drawingContext.PushOpacity(waveOpacity);
                }

                var playedX = ProgressToX(Progress, waveRect);
                var clipW = Math.Clamp(playedX, 0, waveRect.Width);

                if (clipW > 0 && _playedBitmap is not null)
                {
                    drawingContext.PushClip(new RectangleGeometry(new Rect(waveRect.Left, waveRect.Top, clipW, waveRect.Height)));
                    drawingContext.DrawImage(_playedBitmap, waveRect);
                    drawingContext.Pop();
                }

                if (clipW < waveRect.Width)
                {
                    drawingContext.PushClip(new RectangleGeometry(new Rect(waveRect.Left + clipW, waveRect.Top, waveRect.Width - clipW, waveRect.Height)));
                    drawingContext.DrawImage(_baseBitmap, waveRect);
                    drawingContext.Pop();
                }

                if (waveOpacity < 0.999)
                {
                    drawingContext.Pop();
                }
            }
        }

        // 3. Frequency axis labels when spectrogram is visible
        if (hasSpectrogram && blend >= 0.15)
        {
            DrawSpectrogramFrequencyTicks(drawingContext, waveRect);
        }

        // 4. Selection, Markers, Playhead, Hover
        DrawSelection(drawingContext, waveRect);
        DrawMarkers(drawingContext, rect, waveRect);

        if (Progress >= ViewStart - 0.001 && Progress <= ViewEnd + 0.001)
        {
            DrawSeeker(drawingContext, waveRect, Progress, _accent, true);
        }

        if (_isHovering && _hoverProgress >= ViewStart && _hoverProgress <= ViewEnd)
        {
            DrawSeeker(drawingContext, waveRect, _hoverProgress, _hover, false);
        }
    }

    private double ProgressToX(double progress, Rect waveRect) =>
        waveRect.Width * ((progress - ViewStart) / ViewSpan);

    private double XToProgress(double x)
    {
        if (ActualWidth <= 0)
        {
            return ViewStart;
        }

        var ratio = Math.Clamp(x / ActualWidth, 0.0, 1.0);
        return Math.Clamp(ViewStart + ratio * ViewSpan, 0.0, 1.0);
    }

    private static Rect GetWaveRect(Rect fullRect)
    {
        var top = Math.Min(RulerHeight, fullRect.Height * 0.25);
        return new Rect(0, top, fullRect.Width, Math.Max(1, fullRect.Height - top));
    }

    private void EnsureBitmaps(Rect waveRect, bool overlayMode, bool useLightWaveOverSpec)
    {
        var currentSize = new Size(Math.Max(1, Math.Round(waveRect.Width)), Math.Max(1, Math.Round(waveRect.Height)));
        if (_baseBitmap is not null &&
            _playedBitmap is not null &&
            _bitmapSize == currentSize &&
            _bitmapTheme == IsDarkTheme &&
            _bitmapShowSilence == ShowSilence &&
            _bitmapOverlayMode == overlayMode &&
            _bitmapLightWaveOverSpec == useLightWaveOverSpec &&
            Math.Abs(_bitmapViewStart - ViewStart) < 0.000001 &&
            Math.Abs(_bitmapViewEnd - ViewEnd) < 0.000001 &&
            _bitmapChannelCount == ChannelCount &&
            ReferenceEquals(_bitmapPeaks, Peaks))
        {
            return;
        }

        _bitmapSize = currentSize;
        _bitmapTheme = IsDarkTheme;
        _bitmapShowSilence = ShowSilence;
        _bitmapOverlayMode = overlayMode;
        _bitmapLightWaveOverSpec = useLightWaveOverSpec;
        _bitmapViewStart = ViewStart;
        _bitmapViewEnd = ViewEnd;
        _bitmapChannelCount = ChannelCount;
        _bitmapPeaks = Peaks;

        uint baseWaveColor;
        uint playedWaveColor;
        if (IsDarkTheme)
        {
            baseWaveColor = PackBgra(255, 120, 144, 168);
            playedWaveColor = PackBgra(255, 206, 229, 250); // #CEE5FA
        }
        else if (useLightWaveOverSpec)
        {
            // High-contrast light off-white waveform over the dark spectrogram backdrop
            baseWaveColor = PackBgra(255, 178, 192, 208);
            playedWaveColor = PackBgra(255, 245, 249, 253);
        }
        else if (overlayMode)
        {
            // Slightly deeper slate when spectrogram is very faint on light background
            baseWaveColor = PackBgra(255, 68, 82, 98);
            playedWaveColor = PackBgra(255, 32, 46, 64);
        }
        else
        {
            baseWaveColor = PackBgra(255, 95, 109, 125);
            playedWaveColor = PackBgra(255, 60, 76, 94);
        }

        RenderWaveBitmapsFast(currentSize, baseWaveColor, playedWaveColor, overlayMode);
    }

    /// <summary>
    /// Fast direct-pixel waveform renderer (~1-2ms vs ~60-120ms for thousands of DrawingContext rectangles).
    /// Computes peak envelopes once and writes both base and played bitmaps in a single pass.
    /// </summary>
    private void RenderWaveBitmapsFast(Size size, uint baseWaveColor, uint playedWaveColor, bool transparentBackground)
    {
        var width = Math.Max(1, (int)size.Width);
        var height = Math.Max(1, (int)size.Height);
        var totalPixels = width * height;
        var basePixels = new uint[totalPixels];
        var playedPixels = new uint[totalPixels];

        var rect = new Rect(0, 0, width, height);
        var channelCount = GetVisibleChannelCount(rect);
        var storedChannels = Math.Max(1, ChannelCount);
        var valuesPerPoint = storedChannels * 2;

        if (!transparentBackground)
        {
            var bg = IsDarkTheme ? PackBgra(255, 18, 20, 24) : PackBgra(255, 246, 247, 249);
            Array.Fill(basePixels, bg);

            // Silence region shading (blended directly into background color)
            if (ShowSilence && Peaks.Length >= valuesPerPoint)
            {
                var totalPoints = Peaks.Length / valuesPerPoint;
                var viewStartPoint = ViewStart * totalPoints;
                var viewPointSpan = ViewSpan * totalPoints;
                var silenceBg = IsDarkTheme
                    ? BlendOver(bg, 72, 16, 36, 68)
                    : BlendOver(bg, 42, 60, 104, 160);
                var silenceBarColor = PackBgra(255, 60, 104, 160);

                var runStart = -1;
                for (var x = 0; x <= width; x++)
                {
                    var isSilent = false;
                    if (x < width)
                    {
                        var startIndex = Math.Clamp((int)Math.Floor(viewStartPoint + x * viewPointSpan / width), 0, totalPoints - 1);
                        var endIndex = Math.Clamp((int)Math.Ceiling(viewStartPoint + (x + 1) * viewPointSpan / width), startIndex + 1, totalPoints);
                        var maxAbs = 0f;
                        for (var i = startIndex; i < endIndex; i++)
                        {
                            var baseOffset = i * valuesPerPoint;
                            for (var ch = 0; ch < storedChannels; ch++)
                            {
                                var minVal = Math.Abs(Peaks[baseOffset + ch * 2]);
                                var maxVal = Math.Abs(Peaks[baseOffset + ch * 2 + 1]);
                                if (minVal > maxAbs) maxAbs = minVal;
                                if (maxVal > maxAbs) maxAbs = maxVal;
                            }
                        }

                        isSilent = maxAbs < SilencePeakThreshold;
                    }

                    if (isSilent)
                    {
                        if (runStart < 0) runStart = x;
                    }
                    else if (runStart >= 0)
                    {
                        if (x - runStart >= 3)
                        {
                            var barTop = Math.Max(0, height - 3);
                            for (var y = 0; y < barTop; y++)
                            {
                                var rowOff = y * width;
                                for (var sx = runStart; sx < x; sx++)
                                {
                                    basePixels[rowOff + sx] = silenceBg;
                                }
                            }

                            for (var y = barTop; y < height; y++)
                            {
                                var rowOff = y * width;
                                for (var sx = runStart; sx < x; sx++)
                                {
                                    basePixels[rowOff + sx] = silenceBarColor;
                                }
                            }
                        }

                        runStart = -1;
                    }
                }
            }

            // Grid lines
            var gridColor = IsDarkTheme ? PackBgra(255, 42, 47, 56) : PackBgra(255, 220, 224, 230);
            for (var i = 1; i < 8; i++)
            {
                var gx = Math.Clamp((int)Math.Round(width * i / 8.0), 0, width - 1);
                for (var y = 0; y < height; y++)
                {
                    basePixels[y * width + gx] = gridColor;
                }
            }

            for (var ch = 0; ch < channelCount; ch++)
            {
                var chRect = GetChannelRect(rect, ch, channelCount);
                var cy = Math.Clamp((int)Math.Round(chRect.Top + chRect.Height / 2.0), 0, height - 1);
                var rowOff = cy * width;
                for (var x = 0; x < width; x++)
                {
                    basePixels[rowOff + x] = gridColor;
                }
            }

            for (var ch = 1; ch < channelCount; ch++)
            {
                var dy = Math.Clamp((int)Math.Round(height * ch / (double)channelCount), 0, height - 1);
                var rowOff = dy * width;
                for (var x = 0; x < width; x++)
                {
                    basePixels[rowOff + x] = gridColor;
                }
            }

            Array.Copy(basePixels, playedPixels, totalPixels);
        }

        // Draw waveform columns once for both base & played pixel buffers
        if (Peaks.Length >= valuesPerPoint)
        {
            var totalPoints = Peaks.Length / valuesPerPoint;
            var viewStartPoint = ViewStart * totalPoints;
            var viewPointSpan = ViewSpan * totalPoints;
            var tops = new double[width];
            var bottoms = new double[width];

            for (var channel = 0; channel < channelCount; channel++)
            {
                var channelRect = GetChannelRect(rect, channel, channelCount);
                var centerY = Math.Round(channelRect.Top + channelRect.Height / 2.0);
                var amplitude = channelRect.Height * 0.44;

                for (var x = 0; x < width; x++)
                {
                    var startIndex = Math.Clamp((int)Math.Floor(viewStartPoint + x * viewPointSpan / width), 0, totalPoints - 1);
                    var endIndex = Math.Clamp((int)Math.Ceiling(viewStartPoint + (x + 1) * viewPointSpan / width), startIndex + 1, totalPoints);

                    var min = 0f;
                    var max = 0f;
                    for (var i = startIndex; i < endIndex; i++)
                    {
                        var offset = i * valuesPerPoint + channel * 2;
                        var vMin = Peaks[offset];
                        var vMax = Peaks[offset + 1];
                        if (vMin < min) min = vMin;
                        if (vMax > max) max = vMax;
                    }

                    tops[x] = centerY - max * amplitude;
                    bottoms[x] = centerY - min * amplitude;
                }

                SmoothEnvelope(tops);
                SmoothEnvelope(bottoms);

                for (var x = 0; x < width; x++)
                {
                    var yTop = Math.Clamp((int)Math.Round(tops[x]), 0, height - 1);
                    var yBot = Math.Clamp((int)Math.Round(bottoms[x]), yTop, height - 1);
                    for (var y = yTop; y <= yBot; y++)
                    {
                        var idx = y * width + x;
                        basePixels[idx] = baseWaveColor;
                        playedPixels[idx] = playedWaveColor;
                    }
                }
            }
        }

        var stride = width * 4;
        var baseBmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, basePixels, stride);
        baseBmp.Freeze();
        var playedBmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, playedPixels, stride);
        playedBmp.Freeze();

        _baseBitmap = baseBmp;
        _playedBitmap = playedBmp;
    }

    private static uint PackBgra(byte a, byte r, byte g, byte b) =>
        ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;

    private static uint BlendOver(uint dstBgra, byte a, byte sr, byte sg, byte sb)
    {
        var dr = (dstBgra >> 16) & 0xFF;
        var dg = (dstBgra >> 8) & 0xFF;
        var db = dstBgra & 0xFF;
        var invA = 255 - a;
        var r = (byte)((sr * a + dr * invA) / 255);
        var g = (byte)((sg * a + dg * invA) / 255);
        var b = (byte)((sb * a + db * invA) / 255);
        return PackBgra(255, r, g, b);
    }

    private void DrawSpectrogramFrequencyTicks(DrawingContext drawingContext, Rect waveRect)
    {
        var channelCount = Math.Min(2, GetVisibleChannelCount(waveRect));
        var nyquist = Math.Max(4000.0, SampleRate / 2.0);
        const double minLogFreq = 35.0;
        var logMin = Math.Log(minLogFreq);
        var logMax = Math.Log(nyquist);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // Build dynamic tick list adapted to the loaded track's Nyquist frequency (e.g. 22k, 24k, 48k, 96k)
        var ticks = new List<double>();
        if (IsLinearSpectrogram)
        {
            ticks.Add(nyquist);
            double step = nyquist switch
            {
                <= 12500 => 2000,
                <= 26000 => 5000,
                <= 52000 => 10000,
                _ => 20000
            };
            for (var f = Math.Floor(nyquist / step) * step; f >= 0; f -= step)
            {
                if (Math.Abs(f - nyquist) >= step * 0.25)
                {
                    ticks.Add(f);
                }
            }
        }
        else
        {
            ticks.Add(nyquist);
            double[] logCandidates = [40000, 30000, 20000, 15000, 10000, 5000, 2000, 1000, 500, 200, 100];
            foreach (var f in logCandidates)
            {
                if (f < nyquist * 0.92 && f > minLogFreq)
                {
                    ticks.Add(f);
                }
            }
        }

        for (var ch = 0; ch < channelCount; ch++)
        {
            var chRect = GetChannelRect(waveRect, ch, channelCount);
            if (chRect.Height < 50)
            {
                continue;
            }

            var lastLabelBottom = double.NegativeInfinity;
            foreach (var f in ticks)
            {
                var norm = IsLinearSpectrogram
                    ? Math.Clamp(f / nyquist, 0.0, 1.0)
                    : Math.Clamp((Math.Log(Math.Max(minLogFreq, f)) - logMin) / (logMax - logMin), 0.0, 1.0);

                var y = Math.Round(chRect.Bottom - chRect.Height * norm);
                var label = FormatFrequencyLabel(f);
                var ft = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _labelTypeface, 9, _freqLabelText, dpi);
                var ly = Math.Clamp(y - ft.Height / 2.0, chRect.Top + 1, Math.Max(chRect.Top + 1, chRect.Bottom - ft.Height - 1));

                if (ly < lastLabelBottom + 2)
                {
                    continue;
                }

                lastLabelBottom = ly + ft.Height;
                var lx = Math.Max(2, chRect.Right - ft.Width - 6);
                drawingContext.DrawRectangle(_freqLabelBg, null, new Rect(lx - 2, ly, ft.Width + 4, ft.Height));
                drawingContext.DrawText(ft, new Point(lx, ly));
            }
        }
    }

    private static string FormatFrequencyLabel(double hz)
    {
        if (hz <= 1) return "0";
        if (hz >= 1000)
        {
            var khz = hz / 1000.0;
            return Math.Abs(khz - Math.Round(khz)) < 0.08
                ? $"{Math.Round(khz):0}k"
                : $"{khz:0.0}k";
        }

        return $"{hz:0}";
    }

    private void DrawRuler(DrawingContext drawingContext, Rect fullRect)
    {
        var rulerRect = new Rect(0, 0, fullRect.Width, RulerHeight);
        drawingContext.DrawRectangle(IsDarkTheme ? _darkRulerBg : _lightRulerBg, null, rulerRect);

        var borderPen = new Pen(IsDarkTheme ? _darkGrid : _lightGrid, 1);
        drawingContext.DrawLine(borderPen, new Point(0, RulerHeight - 0.5), new Point(fullRect.Width, RulerHeight - 0.5));

        if (Duration <= TimeSpan.Zero || fullRect.Width < 60)
        {
            return;
        }

        var totalSeconds = Duration.TotalSeconds;
        var visibleStartSec = ViewStart * totalSeconds;
        var visibleEndSec = ViewEnd * totalSeconds;
        var visibleSpanSec = Math.Max(0.001, visibleEndSec - visibleStartSec);

        var targetTicks = Math.Max(2, (int)(fullRect.Width / 95));
        var rawStep = visibleSpanSec / targetTicks;
        double[] niceSteps = [0.01, 0.02, 0.05, 0.1, 0.25, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800, 3600];
        var step = niceSteps.FirstOrDefault(s => s >= rawStep);
        if (step <= 0)
        {
            step = Math.Ceiling(rawStep / 600) * 600;
        }

        var firstTick = Math.Ceiling(visibleStartSec / step) * step;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var textBrush = IsDarkTheme ? _darkRulerText : _lightRulerText;

        for (var sec = firstTick; sec <= visibleEndSec + 0.00001; sec += step)
        {
            var progress = sec / totalSeconds;
            var x = Math.Round(fullRect.Width * ((progress - ViewStart) / ViewSpan)) + 0.5;
            if (x < 0 || x > fullRect.Width)
            {
                continue;
            }

            drawingContext.DrawLine(borderPen, new Point(x, RulerHeight - 6), new Point(x, RulerHeight));

            var label = FormatRulerTime(TimeSpan.FromSeconds(sec), step < 1, step < 0.1);
            var ft = new FormattedText(
                label,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                _labelTypeface,
                10,
                textBrush,
                dpi);

            if (x + ft.Width + 6 < fullRect.Width)
            {
                drawingContext.DrawText(ft, new Point(x + 3, 3));
            }
        }
    }

    private void DrawMarkers(DrawingContext drawingContext, Rect fullRect, Rect waveRect)
    {
        var markers = Markers;
        if (markers is null || markers.Count == 0)
        {
            return;
        }

        var markerBrush = IsDarkTheme ? _darkMarkerBrush : _lightMarkerBrush;
        var textBrush = IsDarkTheme ? _darkMarkerText : _labelText;
        var pen = new Pen(markerBrush, 1);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        foreach (var marker in markers)
        {
            if (marker.Position < ViewStart - 0.0005 || marker.Position > ViewEnd + 0.0005)
            {
                continue;
            }

            var x = Math.Round(ProgressToX(marker.Position, waveRect)) + 0.5;
            drawingContext.DrawLine(pen, new Point(x, 0), new Point(x, fullRect.Height));

            var caption = marker.Index > 0 ? $"{marker.Index}: {marker.Name}" : marker.Name;
            if (caption.Length > 18)
            {
                caption = caption[..17] + "…";
            }

            var ft = new FormattedText(
                caption,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                _labelTypeface,
                10,
                textBrush,
                dpi);

            var pillWidth = Math.Ceiling(ft.Width + 10);
            var pillHeight = 16d;
            var pillX = Math.Clamp(x, 1, Math.Max(1, fullRect.Width - pillWidth - 1));
            var pillRect = new Rect(pillX, 2, pillWidth, pillHeight);

            drawingContext.DrawRectangle(markerBrush, null, pillRect);
            drawingContext.DrawText(ft, new Point(pillX + 5, 3));
            _markerHitTargets.Add((pillRect, marker));
        }
    }

    private void DrawWaveColumns(DrawingContext drawingContext, Rect rect, Brush waveBrush)
    {
        var channelCount = GetVisibleChannelCount(rect);
        var storedChannels = Math.Max(1, ChannelCount);
        var valuesPerPoint = storedChannels * 2;
        if (Peaks.Length < valuesPerPoint)
        {
            return;
        }

        var totalPoints = Peaks.Length / valuesPerPoint;
        var viewStartPoint = ViewStart * totalPoints;
        var viewPointSpan = ViewSpan * totalPoints;
        var width = Math.Max(1, (int)Math.Round(rect.Width));

        for (var channel = 0; channel < channelCount; channel++)
        {
            var channelRect = GetChannelRect(rect, channel, channelCount);
            var centerY = Math.Round(channelRect.Top + channelRect.Height / 2);
            var amplitude = channelRect.Height * 0.44;
            var tops = new double[width];
            var bottoms = new double[width];

            for (var x = 0; x < width; x++)
            {
                var startIndex = (int)Math.Floor(viewStartPoint + x * viewPointSpan / rect.Width);
                var endIndex = (int)Math.Ceiling(viewStartPoint + (x + 1) * viewPointSpan / rect.Width);
                startIndex = Math.Clamp(startIndex, 0, totalPoints - 1);
                endIndex = Math.Clamp(endIndex, startIndex + 1, totalPoints);

                var min = 0f;
                var max = 0f;
                for (var i = startIndex; i < endIndex; i++)
                {
                    var offset = i * valuesPerPoint + channel * 2;
                    min = Math.Min(min, Peaks[offset]);
                    max = Math.Max(max, Peaks[offset + 1]);
                }

                tops[x] = centerY - max * amplitude;
                bottoms[x] = centerY - min * amplitude;
            }

            SmoothEnvelope(tops);
            SmoothEnvelope(bottoms);

            for (var x = 0; x < width; x++)
            {
                var top = Math.Round(tops[x]);
                var bottom = Math.Round(bottoms[x]);
                var height = Math.Max(1, bottom - top);
                drawingContext.DrawRectangle(waveBrush, null, new Rect(x, top, 1, height));
            }
        }
    }

    private int GetVisibleChannelCount(Rect rect)
    {
        var channelCount = Math.Max(1, ChannelCount);
        return channelCount > 1 && rect.Height / channelCount < MinChannelHeight
            ? 1
            : channelCount;
    }

    private static Rect GetChannelRect(Rect rect, int channel, int channelCount)
    {
        if (channelCount <= 1)
        {
            return rect;
        }

        var gap = 5d;
        var channelHeight = (rect.Height - gap * (channelCount - 1)) / channelCount;
        return new Rect(rect.Left, rect.Top + channel * (channelHeight + gap), rect.Width, channelHeight);
    }

    private static void SmoothEnvelope(double[] values)
    {
        if (values.Length < 3)
        {
            return;
        }

        var copy = (double[])values.Clone();
        for (var i = 0; i < values.Length; i++)
        {
            var sum = 0d;
            var weight = 0d;
            for (var offset = -1; offset <= 1; offset++)
            {
                var index = Math.Clamp(i + offset, 0, values.Length - 1);
                var currentWeight = offset == 0 ? 2 : 1;
                sum += copy[index] * currentWeight;
                weight += currentWeight;
            }

            values[i] = sum / weight;
        }
    }

    private void DrawGrid(DrawingContext drawingContext, Rect rect)
    {
        var gridPen = new Pen(IsDarkTheme ? _darkGrid : _lightGrid, 1);
        for (var i = 1; i < 8; i++)
        {
            var x = Math.Round(rect.Width * i / 8) + 0.5;
            drawingContext.DrawLine(gridPen, new Point(x, rect.Top), new Point(x, rect.Bottom));
        }

        var channelCount = GetVisibleChannelCount(rect);
        for (var channel = 0; channel < channelCount; channel++)
        {
            var channelRect = GetChannelRect(rect, channel, channelCount);
            var centerY = Math.Round(channelRect.Top + channelRect.Height / 2) + 0.5;
            drawingContext.DrawLine(gridPen, new Point(0, centerY), new Point(rect.Width, centerY));
        }

        for (var channel = 1; channel < channelCount; channel++)
        {
            var y = Math.Round(rect.Top + rect.Height * channel / channelCount) + 0.5;
            drawingContext.DrawLine(gridPen, new Point(0, y), new Point(rect.Width, y));
        }
    }

    private void DrawSeeker(DrawingContext drawingContext, Rect rect, double progress, Brush brush, bool labelBelow)
    {
        var x = Math.Round(ProgressToX(progress, rect)) + 0.5;
        if (x < -1 || x > rect.Width + 1)
        {
            return;
        }

        drawingContext.DrawLine(new Pen(brush, 1), new Point(x, rect.Top), new Point(x, rect.Bottom));

        if (Duration <= TimeSpan.Zero)
        {
            return;
        }

        var text = labelBelow && !IsPlaying
            ? "Paused"
            : FormatTime(TimeSpan.FromTicks((long)(Duration.Ticks * Math.Clamp(progress, 0, 1))));
        var formatted = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            _labelTypeface,
            12,
            _labelText,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

        var paddingX = 6d;
        var paddingY = 2d;
        var labelWidth = Math.Ceiling(formatted.Width + paddingX * 2);
        var labelHeight = Math.Ceiling(formatted.Height + paddingY * 2);
        var labelX = Math.Clamp(x - labelWidth / 2, 4, Math.Max(4, rect.Width - labelWidth - 4));
        var labelY = labelBelow ? rect.Bottom - labelHeight - 6 : rect.Top + 6;
        var labelRect = new Rect(labelX, labelY, labelWidth, labelHeight);

        drawingContext.DrawRectangle(brush, null, labelRect);
        drawingContext.DrawText(formatted, new Point(labelX + paddingX, labelY + paddingY - 1));
    }

    private void DrawSelection(DrawingContext drawingContext, Rect rect)
    {
        var start = Math.Clamp(SelectionStart, 0, 1);
        var end = Math.Clamp(SelectionEnd, 0, 1);
        if (end <= start + 0.00005 || end < ViewStart || start > ViewEnd)
        {
            return;
        }

        var x1 = Math.Clamp(Math.Round(ProgressToX(start, rect)), 0, rect.Width);
        var x2 = Math.Clamp(Math.Round(ProgressToX(end, rect)), 0, rect.Width);
        if (x2 <= x1)
        {
            return;
        }

        drawingContext.DrawRectangle(_selectionFill, null, new Rect(x1, rect.Top, x2 - x1, rect.Height));
        var edgeBrush = IsDarkTheme ? _selectionEdge : _accent;
        var pen = new Pen(edgeBrush, 1);
        if (start >= ViewStart && start <= ViewEnd)
        {
            drawingContext.DrawLine(pen, new Point(x1 + 0.5, rect.Top), new Point(x1 + 0.5, rect.Bottom));
        }

        if (end >= ViewStart && end <= ViewEnd)
        {
            drawingContext.DrawLine(pen, new Point(x2 - 0.5, rect.Top), new Point(x2 - 0.5, rect.Bottom));
        }
    }

    private void DrawEmptyState(DrawingContext drawingContext, Rect rect)
    {
        var pen = new Pen(IsDarkTheme ? FrozenBrush(58, 63, 72) : FrozenBrush(200, 206, 214), 1);
        var centerY = rect.Top + rect.Height / 2;
        for (var x = 24d; x < rect.Width - 24; x += 22)
        {
            var height = 10 + 24 * Math.Abs(Math.Sin(x * 0.04));
            drawingContext.DrawLine(pen, new Point(Math.Round(x) + 0.5, Math.Round(centerY - height)), new Point(Math.Round(x) + 0.5, Math.Round(centerY + height)));
        }
    }

    private void OnMouseWheelZoom(object sender, MouseWheelEventArgs e)
    {
        if (Peaks.Length < 2 || ActualWidth <= 0)
        {
            return;
        }

        var x = e.GetPosition(this).X;
        var anchorProgress = XToProgress(x);

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            // Horizontal pan when holding Shift + Mouse Wheel
            if (ViewSpan < 0.999)
            {
                var panDelta = (e.Delta > 0 ? -0.18 : 0.18) * ViewSpan;
                PanTo(ViewStart + panDelta);
            }
        }
        else
        {
            // Horizontal zoom anchored at mouse cursor
            var factor = e.Delta > 0 ? 1.32 : 1.0 / 1.32;
            ZoomByFactor(factor, anchorProgress);
        }

        UpdateHover(x);
        e.Handled = true;
    }

    private void OnMouseSeek(object sender, MouseButtonEventArgs e)
    {
        if (IsSeekSuppressed)
        {
            return;
        }

        if (e.ChangedButton == MouseButton.Right)
        {
            ClearSelection();
            SelectionChanged?.Invoke(this, new WaveformSelectionEventArgs(0, 0));
            e.Handled = true;
            return;
        }

        var pos = e.GetPosition(this);

        // Middle-click drag or Alt+Left-drag pans when zoomed in
        if (e.ChangedButton == MouseButton.Middle ||
            (e.ChangedButton == MouseButton.Left && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)))
        {
            if (ViewSpan < 0.999)
            {
                CaptureMouse();
                _isPanning = true;
                _dragStartX = pos.X;
                _panStartViewStart = ViewStart;
                Cursor = Cursors.ScrollWE;
                e.Handled = true;
            }
            return;
        }

        if (e.ChangedButton != MouseButton.Left || e.ClickCount > 1)
        {
            return;
        }

        foreach (var (bounds, marker) in _markerHitTargets)
        {
            if (bounds.Contains(pos))
            {
                MarkerClicked?.Invoke(this, marker);
                RaiseSeek(marker.Position);
                e.Handled = true;
                return;
            }
        }

        CaptureMouse();
        _isPointerDown = true;
        _dragMoved = false;
        _dragStartX = pos.X;
        _dragAnchorProgress = XToProgress(_dragStartX);
        UpdateHover(_dragStartX);
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        var x = e.GetPosition(this).X;
        UpdateHover(x);

        if (_isPanning)
        {
            if (e.MiddleButton != MouseButtonState.Pressed && e.LeftButton != MouseButtonState.Pressed)
            {
                _isPanning = false;
                Cursor = Cursors.Hand;
                if (IsMouseCaptured) ReleaseMouseCapture();
                return;
            }

            if (ActualWidth > 0)
            {
                var deltaProgress = ((_dragStartX - x) / ActualWidth) * ViewSpan;
                PanTo(_panStartViewStart + deltaProgress);
            }
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed && IsMouseCaptured)
        {
            ReleaseMouseCapture();
            _isPointerDown = false;
            _dragMoved = false;
        }

        if (_isPointerDown && e.LeftButton == MouseButtonState.Pressed &&
            Math.Abs(x - _dragStartX) >= 6)
        {
            _dragMoved = true;
        }

        if (_isPointerDown && _dragMoved)
        {
            var progress = XToProgress(x);
            var start = Math.Min(_dragAnchorProgress, progress);
            var end = Math.Max(_dragAnchorProgress, progress);
            if (Math.Abs(start - SelectionStart) > 0.00001 || Math.Abs(end - SelectionEnd) > 0.00001)
            {
                SelectionStart = start;
                SelectionEnd = end;
                SelectionChanged?.Invoke(this, new WaveformSelectionEventArgs(start, end));
            }
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        _isPointerDown = false;
        _isPanning = false;
        _dragMoved = false;
        Cursor = Cursors.Hand;
        base.OnLostMouseCapture(e);
    }

    private void OnMouseLeave(object sender, MouseEventArgs e)
    {
        _isHovering = false;
        InvalidateVisual();
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (_isPanning)
        {
            _isPanning = false;
            Cursor = Cursors.Hand;
            if (IsMouseCaptured)
            {
                ReleaseMouseCapture();
            }
            base.OnMouseUp(e);
            return;
        }

        if (_isPointerDown && !IsSeekSuppressed)
        {
            if (_dragMoved)
            {
                SelectionChanged?.Invoke(this, new WaveformSelectionEventArgs(SelectionStart, SelectionEnd, isFinal: true));
            }
            else
            {
                UpdateHover(e.GetPosition(this).X);
                RaiseSeek(_hoverProgress);
            }
        }

        _isPointerDown = false;
        _dragMoved = false;
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        base.OnMouseUp(e);
    }

    private void UpdateHover(double x)
    {
        if (ActualWidth <= 0)
        {
            return;
        }

        _isHovering = true;
        _hoverProgress = XToProgress(x);
        InvalidateVisual();
    }

    public void ClearSelection()
    {
        SelectionStart = 0;
        SelectionEnd = 0;
    }

    private void RaiseSeek(double progress) => SeekRequested?.Invoke(this, Math.Clamp(progress, 0, 1));

    private bool IsSeekSuppressed => DateTime.UtcNow < _ignoreSeekUntilUtc;

    private static void OnRenderCacheInvalidated(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs eventArgs)
    {
        var control = (WaveformControl)dependencyObject;
        control.ClearRenderCache();
    }

    private void ClearRenderCache()
    {
        _baseBitmap = null;
        _playedBitmap = null;
        _bitmapPeaks = null;
        _bitmapChannelCount = 0;
    }

    private static string FormatTime(TimeSpan value) => $"{(int)value.TotalMinutes}:{value.Seconds:00}.{value.Milliseconds:000}";

    private static string FormatRulerTime(TimeSpan value, bool showTenths, bool showHundredths)
    {
        if (showHundredths)
        {
            return $"{(int)value.TotalMinutes}:{value.Seconds:00}.{value.Milliseconds / 10:00}";
        }

        if (showTenths)
        {
            return $"{(int)value.TotalMinutes}:{value.Seconds:00}.{value.Milliseconds / 100}";
        }

        return $"{(int)value.TotalMinutes}:{value.Seconds:00}";
    }

    private static SolidColorBrush FrozenAlphaBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush FrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

public sealed class WaveformSelectionEventArgs(double start, double end, bool isFinal = false) : EventArgs
{
    public double Start { get; } = start;
    public double End { get; } = end;
    public bool IsFinal { get; } = isFinal;
}

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AudioWavePlayer.Services;

namespace AudioWavePlayer.Models;

public sealed class AudioFileItem : INotifyPropertyChanged
{
    private static readonly IReadOnlyDictionary<string, string> EmptyTags =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, SolidColorBrush> FormatBrushes =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, ImageSource?> FormatIcons =
        new(StringComparer.OrdinalIgnoreCase);

    private string _duration = "";
    private double _durationSeconds;
    private string _bits = "";
    private int _bitsValue;
    private string _sampleRate = "";
    private int _sampleRateValue;
    private string _channels = "";
    private int _channelsValue;
    private string _artist = "";
    private string _title = "";
    private string _tags = "";
    private IReadOnlyDictionary<string, string> _allTags = EmptyTags;
    private bool _metadataLoaded;

    public AudioFileItem(
        string name,
        string fullPath,
        string parentFolder,
        string format,
        string size,
        long sizeBytes,
        string modified,
        long modifiedTicks,
        string icon,
        string? archivePath = null,
        string? archiveEntryKey = null)
    {
        Name = name;
        FullPath = fullPath;
        ParentFolder = parentFolder;
        Format = format;
        Size = size;
        SizeBytes = sizeBytes;
        Modified = modified;
        ModifiedTicks = modifiedTicks;
        Icon = icon;
        ArchivePath = archivePath;
        ArchiveEntryKey = archiveEntryKey;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; }
    public string FullPath { get; }
    public string ParentFolder { get; }
    public string Format { get; }
    public string Size { get; }
    public long SizeBytes { get; }
    public string Modified { get; }
    public long ModifiedTicks { get; }
    public string Icon { get; }
    public string? ArchivePath { get; }
    public string? ArchiveEntryKey { get; }
    public bool IsArchiveContainer => ArchivePath is null && ArchiveAudioService.IsArchive(FullPath);
    public bool IsArchiveEntry => ArchivePath is not null && ArchiveEntryKey is not null;
    public SolidColorBrush FormatBrush => GetFormatBrush(Format);

    /// <summary>
    /// Uses AudioWave Player's bundled color-coded Assets\FileIcons\*.ico icons (64x64 high-DPI frame)
    /// for audio formats, falling back to native Windows Explorer Shell icons for archives, video, and other files.
    /// </summary>
    public ImageSource? FormatIcon => GetFormatIcon(Format) ?? ShellIconService.GetFileIconForExtension(Format);

    public static ImageSource? GetFormatIcon(string formatOrExt) =>
        FormatIcons.GetOrAdd(formatOrExt ?? "", static key =>
        {
            var ext = key.Trim().TrimStart('.').ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(ext))
            {
                return null;
            }

            var icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "FileIcons", $"{ext}.ico");
            if (!File.Exists(icoPath))
            {
                return null;
            }

            try
            {
                using var stream = File.OpenRead(icoPath);
                var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                // Prefer the crisp 64x64 frame (dark charcoal + glowing waveform + format label) so high-quality
                // downscaling stays razor-sharp across 100%-200% Windows DPI scaling.
                var bestFrame = decoder.Frames
                    .OrderBy(f => Math.Abs(f.PixelWidth - 64))
                    .FirstOrDefault();
                if (bestFrame is null)
                {
                    return null;
                }

                var frozen = BitmapFrame.Create(bestFrame);
                frozen.Freeze();
                return frozen;
            }
            catch
            {
                return null;
            }
        });

    public static SolidColorBrush GetFormatBrush(string formatOrExt) =>
        FormatBrushes.GetOrAdd(formatOrExt ?? "", static key =>
        {
            var hex = FileAssociationService.GetFormatColorHex(key);
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        });

    public AudioFileItem TagLookup => this;

    public IReadOnlyDictionary<string, string> AllTags => _allTags;

    public string Duration
    {
        get => _duration;
        private set => SetField(ref _duration, value);
    }

    public double DurationSeconds
    {
        get => _durationSeconds;
        private set => SetField(ref _durationSeconds, value);
    }

    public string Bits
    {
        get => _bits;
        private set => SetField(ref _bits, value);
    }

    public int BitsValue
    {
        get => _bitsValue;
        private set => SetField(ref _bitsValue, value);
    }

    public string SampleRate
    {
        get => _sampleRate;
        private set => SetField(ref _sampleRate, value);
    }

    public int SampleRateValue
    {
        get => _sampleRateValue;
        private set => SetField(ref _sampleRateValue, value);
    }

    public string Channels
    {
        get => _channels;
        private set => SetField(ref _channels, value);
    }

    public int ChannelsValue
    {
        get => _channelsValue;
        private set => SetField(ref _channelsValue, value);
    }

    public string Artist
    {
        get => _artist;
        private set => SetField(ref _artist, value);
    }

    public string Title
    {
        get => _title;
        private set => SetField(ref _title, value);
    }

    public string Tags
    {
        get => _tags;
        private set => SetField(ref _tags, value);
    }

    public bool MetadataLoaded
    {
        get => _metadataLoaded;
        private set => SetField(ref _metadataLoaded, value);
    }

    public string GetTag(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return "";
        }

        return _allTags.TryGetValue(key, out var val) ? val : "";
    }

    public string GetSingleLineTag(string key)
    {
        var value = GetTag(key);
        if (string.IsNullOrEmpty(value))
        {
            return "";
        }

        if (value.IndexOfAny(['\r', '\n']) >= 0)
        {
            value = value.Replace('\r', ' ').Replace('\n', ' ');
        }

        return value.Length > 120 ? value[..120] + "…" : value;
    }

    public void ApplyMetadata(AudioFileMetadata metadata)
    {
        DurationSeconds = metadata.DurationSeconds;
        Duration = metadata.DurationSeconds > 0
            ? FormatShortDuration(TimeSpan.FromSeconds(metadata.DurationSeconds))
            : "";
        BitsValue = metadata.BitsPerSample;
        Bits = metadata.BitsPerSample > 0 ? $"{metadata.BitsPerSample}" : "";
        SampleRateValue = metadata.SampleRate;
        SampleRate = metadata.SampleRate > 0 ? $"{metadata.SampleRate}" : "";
        ChannelsValue = metadata.Channels;
        Channels = metadata.Channels > 0 ? $"{metadata.Channels}" : "";
        Artist = metadata.Artist;
        Title = metadata.Title;
        Tags = metadata.TagsSummary;
        _allTags = metadata.AllTags is { Count: > 0 }
            ? new Dictionary<string, string>(metadata.AllTags, StringComparer.OrdinalIgnoreCase)
            : EmptyTags;
        MetadataLoaded = true;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AllTags)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TagLookup)));
    }

    public bool MatchesQuery(string[] terms)
    {
        if (terms.Length == 0)
        {
            return true;
        }

        foreach (var term in terms)
        {
            var colonIdx = term.IndexOf(':');
            if (colonIdx > 0 && colonIdx < term.Length - 1)
            {
                var keyPart = term[..colonIdx];
                var valPart = term[(colonIdx + 1)..];
                var tagMatched = _allTags.Any(kv =>
                    kv.Key.Contains(keyPart, StringComparison.OrdinalIgnoreCase) &&
                    kv.Value.Contains(valPart, StringComparison.OrdinalIgnoreCase));
                if (tagMatched)
                {
                    continue;
                }
            }

            var matched =
                Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                ParentFolder.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                Format.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                Artist.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                Tags.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                SampleRate.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                Bits.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                _allTags.Values.Any(v => v.Contains(term, StringComparison.OrdinalIgnoreCase));

            if (!matched)
            {
                return false;
            }
        }

        return true;
    }

    private static string FormatShortDuration(TimeSpan value)
    {
        if (value.TotalHours >= 1)
        {
            return $"{(int)value.TotalHours}:{value.Minutes:00}:{value.Seconds:00}";
        }

        return $"{(int)value.TotalMinutes}:{value.Seconds:00}.{value.Milliseconds / 100}";
    }

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

public sealed class TagColumnConverter : IValueConverter
{
    public static readonly TagColumnConverter Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is AudioFileItem item && parameter is string tagKey)
        {
            return item.GetSingleLineTag(tagKey);
        }

        return "";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed record AudioFileMetadata(
    double DurationSeconds,
    int BitsPerSample,
    int SampleRate,
    int Channels,
    string Artist,
    string Title,
    string TagsSummary,
    Dictionary<string, string>? AllTags = null);

using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Json;
using AudioWavePlayer.Models;
using NAudio.Wave;

namespace AudioWavePlayer.Services;

public sealed class MetadataCacheService
{
    private const string CacheVersion = "v2";
    private const int MaxDiskEntries = 50_000;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private readonly ConcurrentDictionary<string, AudioFileMetadata> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _cacheFilePath;
    private readonly object _saveLock = new();
    private readonly Task _initialLoadTask;
    private volatile bool _dirty;

    // Canonical display priority order for tag columns and Inspector.
    public static readonly string[] PreferredTagOrder =
    [
        "Artist",
        "Title",
        "SDR",
        "Compression",
        "BPM",
        "Key",
        "Genre",
        "Album",
        "Source",
        "Vocal Type",
        "Reverb",
        "Gender",
        "Energy",
        "Rating",
        "Label",
        "Publisher",
        "Date",
        "Comment",
        "Album Artist",
        "Track",
        "Track Total",
        "Disc",
        "Disc Total",
        "Release Type",
        "ISRC",
        "Barcode",
        "Source ID",
        "Media",
        "Composer",
        "Performer",
        "Conductor",
        "Copyright",
        "Grouping",
        "Encoder",
        "Originator",
        "Compilation",
        "Serato Plays",
        "Track URL",
        "Spotify Track ID",
        "Spotify Release ID",
        "Lyrics"
    ];

    private static readonly HashSet<string> IgnoredTechnicalKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "iTunSMPB",
        "iTunNORM",
        "iTunPGAP",
        "major_brand",
        "minor_version",
        "compatible_brands",
        "TLEN",
        "LENGTH",
        "APIC",
        "PIC",
        "PRIV",
        "GEOB",
        "MCDI",
        "UFID"
    };

    private static readonly Dictionary<string, string> Id3FrameNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TIT2"] = "Title",
        ["TPE1"] = "Artist",
        ["TPE2"] = "Album Artist",
        ["TALB"] = "Album",
        ["TCON"] = "Genre",
        ["TDRC"] = "Date",
        ["TYER"] = "Date",
        ["TRCK"] = "Track",
        ["TPOS"] = "Disc",
        ["TBPM"] = "BPM",
        ["TKEY"] = "Key",
        ["TPUB"] = "Publisher",
        ["TCOM"] = "Composer",
        ["TPE3"] = "Conductor",
        ["TPE4"] = "Remixer",
        ["TCOP"] = "Copyright",
        ["TSRC"] = "ISRC",
        ["TIT1"] = "Grouping",
        ["TIT3"] = "Subtitle",
        ["TENC"] = "Encoder",
        ["TSSE"] = "Encoder",
        ["TMED"] = "Media",
        ["TOPE"] = "Performer",
        ["TOAL"] = "Original Album",
        ["TOLY"] = "Lyricist",
        ["TEXT"] = "Lyricist",
        ["TLAN"] = "Language",
        ["TMOO"] = "Mood",
        ["TCMP"] = "Compilation",
        ["WOAR"] = "Artist URL",
        ["WOAS"] = "Source URL",
        ["WPUB"] = "Publisher URL",
        ["WCOM"] = "Commercial URL"
    };

    private static readonly Dictionary<string, string> CanonicalNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["title"] = "Title",
        ["artist"] = "Artist",
        ["albumartist"] = "Album Artist",
        ["album_artist"] = "Album Artist",
        ["album artist"] = "Album Artist",
        ["album"] = "Album",
        ["genre"] = "Genre",
        ["date"] = "Date",
        ["year"] = "Date",
        ["track"] = "Track",
        ["tracknumber"] = "Track",
        ["tracktotal"] = "Track Total",
        ["totaltracks"] = "Track Total",
        ["disc"] = "Disc",
        ["discnumber"] = "Disc",
        ["disctotal"] = "Disc Total",
        ["totaldiscs"] = "Disc Total",
        ["bpm"] = "BPM",
        ["tbpm"] = "BPM",
        ["tempo"] = "BPM",
        ["key"] = "Key",
        ["tkey"] = "Key",
        ["initialkey"] = "Key",
        ["initial key"] = "Key",
        ["sdr"] = "SDR",
        ["compression"] = "Compression",
        ["source"] = "Source",
        ["sourceid"] = "Source ID",
        ["vocal_type"] = "Vocal Type",
        ["vocaltype"] = "Vocal Type",
        ["reverb"] = "Reverb",
        ["gender"] = "Gender",
        ["energylevel"] = "Energy",
        ["energy"] = "Energy",
        ["rating"] = "Rating",
        ["label"] = "Label",
        ["organization"] = "Label",
        ["publisher"] = "Publisher",
        ["isrc"] = "ISRC",
        ["tsrc"] = "ISRC",
        ["barcode"] = "Barcode",
        ["upc"] = "Barcode",
        ["releasetype"] = "Release Type",
        ["compilation"] = "Compilation",
        ["media"] = "Media",
        ["tmed"] = "Media",
        ["composer"] = "Composer",
        ["performer"] = "Performer",
        ["conductor"] = "Conductor",
        ["copyright"] = "Copyright",
        ["encoder"] = "Encoder",
        ["encoded_by"] = "Encoder",
        ["encoded by"] = "Encoder",
        ["grouping"] = "Grouping",
        ["content group"] = "Grouping",
        ["comment"] = "Comment",
        ["description"] = "Comment",
        ["lyrics"] = "Lyrics",
        ["lyrics-eng"] = "Lyrics",
        ["unsyncedlyrics"] = "Lyrics",
        ["originator"] = "Originator",
        ["track_url"] = "Track URL",
        ["spotify_track_id"] = "Spotify Track ID",
        ["spotify_release_id"] = "Spotify Release ID",
        ["serato_playcount"] = "Serato Plays",
        ["author"] = "Author",
        ["mood"] = "Mood",
        ["language"] = "Language",
        ["official artist/performer webpage"] = "Artist URL"
    };

    public MetadataCacheService()
    {
        _cacheFilePath = ResolveCacheFilePath();
        // Load disk cache asynchronously off the UI thread so window startup is never blocked.
        _initialLoadTask = Task.Run(LoadFromDisk);
    }

    public Task EnsureLoadedAsync() => _initialLoadTask;

    public bool TryGetCached(string fullPath, long sizeBytes, long modifiedTicks, out AudioFileMetadata metadata)
    {
        var key = BuildKey(fullPath, sizeBytes, modifiedTicks);
        return _cache.TryGetValue(key, out metadata!);
    }

    public AudioFileMetadata GetOrReadMetadata(string fullPath, long sizeBytes, long modifiedTicks)
    {
        var key = BuildKey(fullPath, sizeBytes, modifiedTicks);
        if (_cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var read = ReadMetadataFromFile(fullPath);
        _cache[key] = read;
        _dirty = true;
        return read;
    }

    public static AudioFileMetadata ReadFreshMetadata(string fullPath) => ReadMetadataFromFile(fullPath);

    public void SaveIfDirty()
    {
        if (!_dirty)
        {
            return;
        }

        lock (_saveLock)
        {
            if (!_dirty)
            {
                return;
            }

            try
            {
                var dir = Path.GetDirectoryName(_cacheFilePath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                Dictionary<string, AudioFileMetadata> snapshot;
                if (_cache.Count > MaxDiskEntries)
                {
                    snapshot = _cache.Take(MaxDiskEntries).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
                }
                else
                {
                    snapshot = new Dictionary<string, AudioFileMetadata>(_cache, StringComparer.OrdinalIgnoreCase);
                }

                var json = JsonSerializer.Serialize(snapshot, JsonOptions);
                File.WriteAllText(_cacheFilePath, json);
                _dirty = false;
            }
            catch
            {
                // Best-effort cache persistence.
            }
        }
    }

    private void LoadFromDisk()
    {
        try
        {
            if (!File.Exists(_cacheFilePath))
            {
                return;
            }

            var json = File.ReadAllText(_cacheFilePath);
            var loaded = JsonSerializer.Deserialize<Dictionary<string, AudioFileMetadata>>(json, JsonOptions);
            if (loaded is null)
            {
                return;
            }

            foreach (var pair in loaded)
            {
                if (pair.Key.StartsWith(CacheVersion + "|", StringComparison.Ordinal))
                {
                    _cache[pair.Key] = pair.Value;
                }
            }
        }
        catch
        {
            // Ignore corrupt cache file.
        }
    }

    private static AudioFileMetadata ReadMetadataFromFile(string path)
    {
        double durationSeconds = 0;
        int bits = 0;
        int sampleRate = 0;
        int channels = 0;
        var allTags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var isWav = Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase);
        if (isWav)
        {
            try
            {
                using var reader = new WaveFileReader(path);
                durationSeconds = reader.TotalTime.TotalSeconds;
                bits = reader.WaveFormat.BitsPerSample;
                sampleRate = reader.WaveFormat.SampleRate;
                channels = reader.WaveFormat.Channels;
            }
            catch
            {
                // Fall back to TagLib.
            }

            TryReadWavBextTags(path, allTags);
        }

        try
        {
            using var tagFile = TagLib.File.Create(path);
            var props = tagFile.Properties;
            if (props is not null)
            {
                if (durationSeconds <= 0 && props.Duration > TimeSpan.Zero)
                {
                    durationSeconds = props.Duration.TotalSeconds;
                }

                if (sampleRate <= 0 && props.AudioSampleRate > 0)
                {
                    sampleRate = props.AudioSampleRate;
                }

                if (channels <= 0 && props.AudioChannels > 0)
                {
                    channels = props.AudioChannels;
                }

                if (bits <= 0 && props.BitsPerSample > 0)
                {
                    bits = props.BitsPerSample;
                }
            }

            ExtractAllTags(tagFile, allTags);
        }
        catch
        {
            // Ignore unreadable tags.
        }

        allTags.TryGetValue("Artist", out var artist);
        allTags.TryGetValue("Title", out var title);
        artist ??= "";
        title ??= "";

        var summaryParts = new List<string>(4);
        foreach (var k in new[] { "SDR", "Compression", "BPM", "Key", "Genre", "Source" })
        {
            if (allTags.TryGetValue(k, out var val) && !string.IsNullOrWhiteSpace(val))
            {
                summaryParts.Add(k is "SDR" or "BPM" ? $"{k}:{val}" : val);
            }
        }

        var tagsSummary = string.Join(" · ", summaryParts);
        return new AudioFileMetadata(durationSeconds, bits, sampleRate, channels, artist, title, tagsSummary, allTags);
    }

    private static void ExtractAllTags(TagLib.File tagFile, Dictionary<string, string> target)
    {
        // 1. Format-specific full tag containers (captures custom TXXX, Vorbis comments, Apple freeform, etc.)
        if (tagFile.GetTag(TagLib.TagTypes.Xiph) is TagLib.Ogg.XiphComment xiph)
        {
            foreach (var field in xiph)
            {
                if (string.IsNullOrWhiteSpace(field))
                {
                    continue;
                }

                var values = xiph.GetField(field);
                if (values is { Length: > 0 })
                {
                    var joined = string.Join("; ", values.Select(v => v?.Trim()).Where(v => !string.IsNullOrWhiteSpace(v)));
                    AddNormalizedTag(target, field, joined);
                }
            }
        }

        if (tagFile.GetTag(TagLib.TagTypes.Id3v2) is TagLib.Id3v2.Tag id3v2)
        {
            foreach (var frame in id3v2.GetFrames())
            {
                var frameId = frame.FrameId?.ToString() ?? "";
                if (IgnoredTechnicalKeys.Contains(frameId))
                {
                    continue;
                }

                switch (frame)
                {
                    case TagLib.Id3v2.UserTextInformationFrame txxx:
                        var desc = txxx.Description?.Trim();
                        var textVal = string.Join("; ", txxx.Text.Select(t => t?.Trim()).Where(t => !string.IsNullOrWhiteSpace(t)));
                        if (!string.IsNullOrWhiteSpace(desc))
                        {
                            AddNormalizedTag(target, desc, textVal);
                        }
                        break;

                    case TagLib.Id3v2.TextInformationFrame textFrame:
                        var key = Id3FrameNames.TryGetValue(frameId, out var mapped) ? mapped : frameId;
                        var val = string.Join("; ", textFrame.Text.Select(t => t?.Trim()).Where(t => !string.IsNullOrWhiteSpace(t)));
                        AddNormalizedTag(target, key, val);
                        break;

                    case TagLib.Id3v2.CommentsFrame comm:
                        var commDesc = comm.Description?.Trim() ?? "";
                        var commText = comm.Text?.Trim() ?? "";
                        if (!string.IsNullOrWhiteSpace(commText))
                        {
                            if (string.IsNullOrEmpty(commDesc) ||
                                commDesc.Equals("ID3v1 Comment", StringComparison.OrdinalIgnoreCase))
                            {
                                AddNormalizedTag(target, "Comment", commText);
                            }
                            else if (!IgnoredTechnicalKeys.Contains(commDesc))
                            {
                                AddNormalizedTag(target, commDesc, commText);
                            }
                        }
                        break;

                    case TagLib.Id3v2.UnsynchronisedLyricsFrame uslt:
                        AddNormalizedTag(target, "Lyrics", uslt.Text?.Trim());
                        break;

                    case TagLib.Id3v2.UserUrlLinkFrame wxxx:
                        var wDesc = wxxx.Description?.Trim() ?? "";
                        var wVal = string.Join("; ", wxxx.Text.Select(t => t?.Trim()).Where(t => !string.IsNullOrWhiteSpace(t)));
                        if (string.IsNullOrWhiteSpace(wVal) && wDesc.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                        {
                            AddNormalizedTag(target, "URL", wDesc);
                        }
                        else if (!string.IsNullOrWhiteSpace(wVal))
                        {
                            AddNormalizedTag(target, string.IsNullOrWhiteSpace(wDesc) ? "URL" : wDesc, wVal);
                        }
                        break;

                    case TagLib.Id3v2.UrlLinkFrame urlFrame:
                        var uKey = Id3FrameNames.TryGetValue(frameId, out var uMapped) ? uMapped : frameId;
                        var uVal = string.Join("; ", urlFrame.Text.Select(t => t?.Trim()).Where(t => !string.IsNullOrWhiteSpace(t)));
                        AddNormalizedTag(target, uKey, uVal);
                        break;
                }
            }
        }

        if (tagFile.GetTag(TagLib.TagTypes.Apple) is TagLib.Mpeg4.AppleTag appleTag)
        {
            foreach (var box in appleTag.DataBoxes())
            {
                try
                {
                    if (box is TagLib.Mpeg4.AppleDataBox dataBox && !string.IsNullOrWhiteSpace(dataBox.Text))
                    {
                        var boxKey = box.BoxType?.ToString()?.Trim() ?? "";
                        if (!string.IsNullOrWhiteSpace(boxKey) && boxKey != "data")
                        {
                            AddNormalizedTag(target, boxKey, dataBox.Text.Trim());
                        }
                    }
                }
                catch
                {
                    // Skip unreadable box.
                }
            }
        }

        // 2. Fallback to generic TagLib combined tag properties (covers ID3v1, APE, RIFF INFO, MP4 standard tags).
        var tag = tagFile.Tag;
        if (tag is null)
        {
            return;
        }

        AddIfMissing(target, "Title", tag.Title);
        AddIfMissing(target, "Artist", JoinNonEmpty(tag.Performers));
        AddIfMissing(target, "Album Artist", JoinNonEmpty(tag.AlbumArtists));
        AddIfMissing(target, "Album", tag.Album);
        AddIfMissing(target, "Genre", JoinNonEmpty(tag.Genres));
        if (tag.Year > 0) AddIfMissing(target, "Date", tag.Year.ToString());
        if (tag.Track > 0) AddIfMissing(target, "Track", tag.TrackCount > 0 ? $"{tag.Track}/{tag.TrackCount}" : tag.Track.ToString());
        if (tag.Disc > 0) AddIfMissing(target, "Disc", tag.DiscCount > 0 ? $"{tag.Disc}/{tag.DiscCount}" : tag.Disc.ToString());
        if (tag.BeatsPerMinute > 0) AddIfMissing(target, "BPM", tag.BeatsPerMinute.ToString());
        AddIfMissing(target, "Key", tag.InitialKey);
        AddIfMissing(target, "Publisher", tag.Publisher);
        AddIfMissing(target, "Composer", JoinNonEmpty(tag.Composers));
        AddIfMissing(target, "Conductor", tag.Conductor);
        AddIfMissing(target, "Copyright", tag.Copyright);
        AddIfMissing(target, "Grouping", tag.Grouping);
        AddIfMissing(target, "ISRC", tag.ISRC);
        AddIfMissing(target, "Comment", tag.Comment);
        AddIfMissing(target, "Lyrics", tag.Lyrics);
    }

    private static void TryReadWavBextTags(string wavPath, Dictionary<string, string> target)
    {
        try
        {
            using var stream = File.OpenRead(wavPath);
            using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);
            if (stream.Length < 12) return;
            var riff = new string(reader.ReadChars(4));
            reader.ReadInt32();
            var wave = new string(reader.ReadChars(4));
            if (riff != "RIFF" || wave != "WAVE") return;

            while (stream.Position + 8 <= stream.Length)
            {
                var chunkId = new string(reader.ReadChars(4));
                var chunkSize = reader.ReadUInt32();
                var nextPos = stream.Position + chunkSize + (chunkSize % 2);
                if (nextPos > stream.Length) break;

                if (chunkId == "bext" && chunkSize >= 338)
                {
                    var description = ReadFixedAscii(reader, 256);
                    var originator = ReadFixedAscii(reader, 32);
                    var origRef = ReadFixedAscii(reader, 32);
                    var origDate = ReadFixedAscii(reader, 10);
                    var origTime = ReadFixedAscii(reader, 8);
                    AddNormalizedTag(target, "Comment", description);
                    AddNormalizedTag(target, "Originator", originator);
                    AddNormalizedTag(target, "OrigReference", origRef);
                    if (!string.IsNullOrWhiteSpace(origDate))
                    {
                        AddNormalizedTag(target, "OrigDate", string.IsNullOrWhiteSpace(origTime) ? origDate : $"{origDate} {origTime}");
                    }
                    break;
                }

                stream.Position = nextPos;
            }
        }
        catch
        {
            // Ignore malformed BWF chunks.
        }
    }

    private static string ReadFixedAscii(BinaryReader reader, int count)
    {
        var bytes = reader.ReadBytes(count);
        var zeroIdx = Array.IndexOf(bytes, (byte)0);
        var len = zeroIdx >= 0 ? zeroIdx : bytes.Length;
        return Encoding.UTF8.GetString(bytes, 0, len).Trim();
    }

    private static void AddNormalizedTag(Dictionary<string, string> target, string rawKey, string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawKey) || string.IsNullOrWhiteSpace(rawValue))
        {
            return;
        }

        var trimmedKey = rawKey.Trim();
        if (IgnoredTechnicalKeys.Contains(trimmedKey) ||
            trimmedKey.StartsWith("id3v2_priv.", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var value = CleanTagValue(rawValue);
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var canonical = CanonicalNames.TryGetValue(trimmedKey, out var mapped) ? mapped : FormatCustomTagKey(trimmedKey);
        if (target.TryGetValue(canonical, out var existing))
        {
            if (existing.Equals(value, StringComparison.OrdinalIgnoreCase) ||
                existing.Contains(value, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            // Prefer cleaner/longer non-placeholder value (e.g. skip "0000" date if real date exists).
            if (existing is "0000" or "0")
            {
                target[canonical] = value;
            }
        }
        else
        {
            target[canonical] = value;
        }
    }

    private static void AddIfMissing(Dictionary<string, string> target, string key, string? value)
    {
        if (!target.ContainsKey(key) && !string.IsNullOrWhiteSpace(value))
        {
            var cleaned = CleanTagValue(value);
            if (!string.IsNullOrWhiteSpace(cleaned))
            {
                target[key] = cleaned;
            }
        }
    }

    private static string CleanTagValue(string value)
    {
        var cleaned = value.Replace("\0", "").Trim();
        // Guard against binary garbage sneaking into text frames.
        var controlCount = 0;
        foreach (var ch in cleaned)
        {
            if (char.IsControl(ch) && ch is not '\r' and not '\n' and not '\t')
            {
                controlCount++;
            }
        }

        return controlCount > 2 ? "" : cleaned;
    }

    private static string FormatCustomTagKey(string key)
    {
        if (key.Length <= 5 && key.All(c => char.IsUpper(c) || char.IsDigit(c)))
        {
            return key; // Keep acronyms like SDR, ISRC, UPC, TMED
        }

        return key.Replace('_', ' ').Trim();
    }

    private static string JoinNonEmpty(IEnumerable<string>? items)
    {
        if (items is null) return "";
        return string.Join(", ", items.Select(s => s?.Trim()).Where(s => !string.IsNullOrWhiteSpace(s)));
    }

    private static string BuildKey(string fullPath, long sizeBytes, long modifiedTicks) =>
        $"{CacheVersion}|{fullPath}|{sizeBytes}|{modifiedTicks}";

    private static string ResolveCacheFilePath()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AudioWavePlayer");
        return Path.Combine(dir, "metadata-cache.json");
    }
}

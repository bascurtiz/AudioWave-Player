using System.IO;
using System.Text;
using System.Text.Json;
using AudioWavePlayer.Models;

namespace AudioWavePlayer.Services;

public sealed class MarkerStoreService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _storePath;
    private readonly object _sync = new();
    private Dictionary<string, List<StoredMarker>>? _store;

    public MarkerStoreService()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AudioWavePlayer");
        _storePath = Path.Combine(dir, "markers.json");
    }

    private Dictionary<string, List<StoredMarker>> EnsureStoreLoaded()
    {
        lock (_sync)
        {
            if (_store is not null)
            {
                return _store;
            }

            _store = Load();
            return _store;
        }
    }

    public List<WaveformMarker> LoadMarkersForFile(string filePath, TimeSpan duration)
    {
        var result = new List<WaveformMarker>();
        if (duration <= TimeSpan.Zero)
        {
            return result;
        }

        List<StoredMarker>? saved;
        lock (_sync)
        {
            var store = EnsureStoreLoaded();
            store.TryGetValue(filePath, out saved);
        }

        if (saved is not null)
        {
            foreach (var entry in saved)
            {
                var pos = Math.Clamp(entry.Position, 0, 1);
                var time = TimeSpan.FromTicks((long)(duration.Ticks * pos));
                result.Add(new WaveformMarker(entry.Id == Guid.Empty ? Guid.NewGuid() : entry.Id, entry.Name, pos, time));
            }
        }
        else if (Path.GetExtension(filePath).Equals(".wav", StringComparison.OrdinalIgnoreCase))
        {
            var embedded = TryReadWavCueMarkers(filePath, duration);
            result.AddRange(embedded);
        }

        result.Sort((a, b) => a.Position.CompareTo(b.Position));
        Reindex(result);
        return result;
    }

    public void SaveMarkersForFile(string filePath, IEnumerable<WaveformMarker> markers)
    {
        var list = markers
            .OrderBy(m => m.Position)
            .Select(m => new StoredMarker(m.Id, m.Name, m.Position))
            .ToList();

        lock (_sync)
        {
            var store = EnsureStoreLoaded();
            if (list.Count == 0)
            {
                store.Remove(filePath);
            }
            else
            {
                store[filePath] = list;
            }

            Save(store);
        }
    }

    public static void Reindex(IList<WaveformMarker> markers)
    {
        for (var i = 0; i < markers.Count; i++)
        {
            markers[i].Index = i + 1;
        }
    }

    private Dictionary<string, List<StoredMarker>> Load()
    {
        try
        {
            if (File.Exists(_storePath))
            {
                var json = File.ReadAllText(_storePath);
                var loaded = JsonSerializer.Deserialize<Dictionary<string, List<StoredMarker>>>(json, JsonOptions);
                if (loaded is not null)
                {
                    return new Dictionary<string, List<StoredMarker>>(loaded, StringComparer.OrdinalIgnoreCase);
                }
            }
        }
        catch
        {
            // Ignore corrupt markers file.
        }

        return new Dictionary<string, List<StoredMarker>>(StringComparer.OrdinalIgnoreCase);
    }

    private void Save(Dictionary<string, List<StoredMarker>> store)
    {
        try
        {
            var dir = Path.GetDirectoryName(_storePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(_storePath, JsonSerializer.Serialize(store, JsonOptions));
        }
        catch
        {
            // Ignore persistence failures.
        }
    }

    private static List<WaveformMarker> TryReadWavCueMarkers(string wavPath, TimeSpan duration)
    {
        var markers = new List<WaveformMarker>();
        try
        {
            using var stream = File.OpenRead(wavPath);
            using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);
            if (stream.Length < 12)
            {
                return markers;
            }

            var riff = new string(reader.ReadChars(4));
            reader.ReadInt32();
            var wave = new string(reader.ReadChars(4));
            if (riff != "RIFF" || wave != "WAVE")
            {
                return markers;
            }

            int sampleRate = 0;
            var cuePoints = new List<(uint Id, uint SampleOffset)>();
            var labels = new Dictionary<uint, string>();

            while (stream.Position + 8 <= stream.Length)
            {
                var chunkId = new string(reader.ReadChars(4));
                var chunkSize = reader.ReadUInt32();
                var nextPos = stream.Position + chunkSize + (chunkSize % 2);
                if (nextPos > stream.Length)
                {
                    break;
                }

                if (chunkId == "fmt " && chunkSize >= 16)
                {
                    reader.ReadUInt16();
                    reader.ReadUInt16();
                    sampleRate = reader.ReadInt32();
                }
                else if (chunkId == "cue " && chunkSize >= 4)
                {
                    var count = reader.ReadUInt32();
                    for (uint i = 0; i < count && stream.Position + 24 <= nextPos; i++)
                    {
                        var cueId = reader.ReadUInt32();
                        var position = reader.ReadUInt32();
                        reader.ReadUInt32(); // fccChunk
                        reader.ReadUInt32(); // chunkStart
                        reader.ReadUInt32(); // blockStart
                        var sampleOffset = reader.ReadUInt32();
                        cuePoints.Add((cueId, sampleOffset > 0 ? sampleOffset : position));
                    }
                }
                else if (chunkId == "LIST" && chunkSize >= 4)
                {
                    var listType = new string(reader.ReadChars(4));
                    if (listType == "adtl")
                    {
                        while (stream.Position + 8 <= nextPos)
                        {
                            var subId = new string(reader.ReadChars(4));
                            var subSize = reader.ReadUInt32();
                            var subNext = stream.Position + subSize + (subSize % 2);
                            if (subNext > nextPos)
                            {
                                break;
                            }

                            if (subId == "labl" && subSize >= 4)
                            {
                                var cueId = reader.ReadUInt32();
                                var textBytes = reader.ReadBytes((int)(subSize - 4));
                                var text = Encoding.UTF8.GetString(textBytes).TrimEnd('\0').Trim();
                                if (!string.IsNullOrWhiteSpace(text))
                                {
                                    labels[cueId] = text;
                                }
                            }

                            stream.Position = subNext;
                        }
                    }
                }

                stream.Position = nextPos;
            }

            if (sampleRate > 0 && cuePoints.Count > 0 && duration.TotalSeconds > 0)
            {
                var idx = 1;
                foreach (var (cueId, sampleOffset) in cuePoints)
                {
                    var seconds = sampleOffset / (double)sampleRate;
                    var pos = Math.Clamp(seconds / duration.TotalSeconds, 0, 1);
                    var time = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, duration.TotalSeconds));
                    var name = labels.TryGetValue(cueId, out var label) ? label : $"Cue {idx}";
                    markers.Add(new WaveformMarker(Guid.NewGuid(), name, pos, time, isEmbedded: true));
                    idx++;
                }
            }
        }
        catch
        {
            // Ignore malformed cue chunks.
        }

        return markers;
    }

    private sealed record StoredMarker(Guid Id, string Name, double Position);
}

using System.IO;
using System.Text.Json;

namespace AudioWavePlayer.Services;

public sealed class AppStateService
{
    private const int MaxRecentLocations = 14;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _statePath;
    private readonly object _saveLock = new();

    public AppStateService()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AudioWavePlayer");
        _statePath = Path.Combine(dir, "state.json");
        State = Load();
    }

    public PersistedAppState State { get; private set; }

    public void AddRecentLocation(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            return;
        }

        var normalized = Path.GetFullPath(folderPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (normalized.Length == 2 && normalized[1] == ':')
        {
            normalized += Path.DirectorySeparatorChar;
        }

        State.RecentLocations.RemoveAll(p => p.Equals(normalized, StringComparison.OrdinalIgnoreCase));
        State.RecentLocations.Insert(0, normalized);
        if (State.RecentLocations.Count > MaxRecentLocations)
        {
            State.RecentLocations.RemoveRange(MaxRecentLocations, State.RecentLocations.Count - MaxRecentLocations);
        }

        Save();
    }

    public bool AddBatchTarget(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            return false;
        }

        var normalized = Path.GetFullPath(folderPath);
        if (State.BatchTargets.Any(p => p.Equals(normalized, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        State.BatchTargets.Add(normalized);
        Save();
        return true;
    }

    public void RemoveBatchTarget(string folderPath)
    {
        State.BatchTargets.RemoveAll(p => p.Equals(folderPath, StringComparison.OrdinalIgnoreCase));
        Save();
    }

    public bool ToggleFavoriteFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return false;
        }

        var normalized = NormalizeFolderPath(folderPath);
        var removed = State.FavoriteFolders.RemoveAll(p =>
            p.Equals(folderPath, StringComparison.OrdinalIgnoreCase) ||
            p.Equals(normalized, StringComparison.OrdinalIgnoreCase)) > 0;
        if (removed)
        {
            Save();
            return false;
        }

        if (!Directory.Exists(folderPath))
        {
            return false;
        }

        State.FavoriteFolders.Add(normalized);
        Save();
        return true;
    }

    public bool RemoveFavoriteFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return false;
        }

        var normalized = NormalizeFolderPath(folderPath);
        var removed = State.FavoriteFolders.RemoveAll(p =>
            p.Equals(folderPath, StringComparison.OrdinalIgnoreCase) ||
            p.Equals(normalized, StringComparison.OrdinalIgnoreCase)) > 0;
        if (removed)
        {
            Save();
        }

        return removed;
    }

    public bool ToggleFavoriteFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        var normalized = NormalizeFilePath(filePath);
        var removed = State.FavoriteFiles.RemoveAll(p =>
            p.Equals(filePath, StringComparison.OrdinalIgnoreCase) ||
            p.Equals(normalized, StringComparison.OrdinalIgnoreCase)) > 0;
        if (removed)
        {
            Save();
            return false;
        }

        if (!File.Exists(filePath))
        {
            return false;
        }

        State.FavoriteFiles.Add(normalized);
        Save();
        return true;
    }

    public bool RemoveFavoriteFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        var normalized = NormalizeFilePath(filePath);
        var removed = State.FavoriteFiles.RemoveAll(p =>
            p.Equals(filePath, StringComparison.OrdinalIgnoreCase) ||
            p.Equals(normalized, StringComparison.OrdinalIgnoreCase)) > 0;
        if (removed)
        {
            Save();
        }

        return removed;
    }

    private static string NormalizeFolderPath(string folderPath)
    {
        try
        {
            var normalized = Path.GetFullPath(folderPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (normalized.Length == 2 && normalized[1] == ':')
            {
                normalized += Path.DirectorySeparatorChar;
            }

            return normalized;
        }
        catch
        {
            return folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }

    private static string NormalizeFilePath(string filePath)
    {
        try
        {
            return Path.GetFullPath(filePath);
        }
        catch
        {
            return filePath;
        }
    }

    public bool IsFavoriteFolder(string? folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return false;
        var normalized = folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (normalized.Length == 2 && normalized[1] == ':') normalized += Path.DirectorySeparatorChar;
        return State.FavoriteFolders.Any(p => p.Equals(normalized, StringComparison.OrdinalIgnoreCase));
    }

    public bool IsFavoriteFile(string? filePath) =>
        !string.IsNullOrWhiteSpace(filePath) &&
        State.FavoriteFiles.Any(p => p.Equals(filePath, StringComparison.OrdinalIgnoreCase));

    public void Save()
    {
        // Serialize snapshot quickly and write to disk off the UI thread so theme switches never stutter audio.
        string json;
        try
        {
            json = JsonSerializer.Serialize(State, JsonOptions);
        }
        catch
        {
            return;
        }

        _ = Task.Run(() => WriteJsonToDisk(json));
    }

    public void SaveSync()
    {
        try
        {
            WriteJsonToDisk(JsonSerializer.Serialize(State, JsonOptions));
        }
        catch
        {
            // Ignore state save errors.
        }
    }

    private void WriteJsonToDisk(string json)
    {
        lock (_saveLock)
        {
            try
            {
                var dir = Path.GetDirectoryName(_statePath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                File.WriteAllText(_statePath, json);
            }
            catch
            {
                // Ignore state save errors.
            }
        }
    }

    private PersistedAppState Load()
    {
        try
        {
            if (File.Exists(_statePath))
            {
                var loaded = JsonSerializer.Deserialize<PersistedAppState>(File.ReadAllText(_statePath), JsonOptions);
                if (loaded is not null)
                {
                    loaded.RecentLocations ??= [];
                    loaded.BatchTargets ??= [];
                    loaded.FavoriteFolders ??= [];
                    loaded.FavoriteFiles ??= [];
                    loaded.HiddenColumns ??= [];
                    loaded.ColumnOrder ??= [];
                    loaded.ColumnWidths ??= new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                    return loaded;
                }
            }
        }
        catch
        {
            // Ignore corrupt state file.
        }

        return new PersistedAppState();
    }
}

public sealed class PersistedAppState
{
    public bool IsDarkTheme { get; set; } = true;
    public bool ShowSilence { get; set; } = true;
    public bool IncludeSubfolders { get; set; }
    public double SpectrogramBlend { get; set; } = 0.5;
    public bool IsLinearSpectrogram { get; set; } = true;
    public bool TempoLock { get; set; }
    public bool PreserveFormants { get; set; }
    public int PlaybackOrder { get; set; }
    public int MonitorMode { get; set; }
    public bool AutoNormalize { get; set; }
    public string AudioOutputDeviceId { get; set; } = "";
    public int AudioOutputMode { get; set; }
    public List<string> RecentLocations { get; set; } = [];
    public List<string> BatchTargets { get; set; } = [];
    public List<string> FavoriteFolders { get; set; } = [];
    public List<string> FavoriteFiles { get; set; } = [];
    public List<string> HiddenColumns { get; set; } = [];
    public List<string> ColumnOrder { get; set; } = [];
    public Dictionary<string, double> ColumnWidths { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

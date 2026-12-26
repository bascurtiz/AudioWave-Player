using System.IO;
using System.Security.Cryptography;
using System.Text;
using SharpCompress.Archives;

namespace AudioWavePlayer.Services;

public sealed record ArchiveAudioEntry(
    string ArchivePath,
    string EntryKey,
    string FileName,
    string Extension,
    long SizeBytes,
    DateTime LastModified);

/// <summary>
/// Reads and lazily extracts playable audio, video-audio, and MIDI files inside .zip, .rar, and .7z archives
/// using SharpCompress (pure managed .NET, zero external archiver dependencies).
/// </summary>
public static class ArchiveAudioService
{
    private static readonly string[] ArchiveExtensions = [".zip", ".rar", ".7z"];

    public static bool IsArchive(string path)
    {
        var ext = Path.GetExtension(path);
        return ArchiveExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase);
    }

    public static List<ArchiveAudioEntry> ListAudioEntries(string archivePath)
    {
        var results = new List<ArchiveAudioEntry>();
        if (!File.Exists(archivePath))
        {
            return results;
        }

        using var archive = ArchiveFactory.OpenArchive(archivePath);
        foreach (var entry in archive.Entries)
        {
            if (entry.IsDirectory || string.IsNullOrWhiteSpace(entry.Key))
            {
                continue;
            }

            var fileName = Path.GetFileName(entry.Key.Replace('\\', '/'));
            if (string.IsNullOrWhiteSpace(fileName) || !FfmpegService.IsSupported(fileName))
            {
                continue;
            }

            results.Add(new ArchiveAudioEntry(
                archivePath,
                entry.Key,
                fileName,
                Path.GetExtension(fileName).TrimStart('.').ToUpperInvariant(),
                entry.Size,
                entry.LastModifiedTime ?? File.GetLastWriteTime(archivePath)));
        }

        return results;
    }

    public static Task<string> ExtractEntryToCacheAsync(string archivePath, string entryKey, CancellationToken cancellationToken)
    {
        return Task.Run(() => ExtractEntryToCache(archivePath, entryKey, cancellationToken), cancellationToken);
    }

    public static string ExtractEntryToCache(string archivePath, string entryKey, CancellationToken cancellationToken)
    {
        var fi = new FileInfo(archivePath);
        var hashInput = $"{archivePath}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}|{entryKey}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hashInput)))[..16];

        var safeName = Path.GetFileName(entryKey.Replace('\\', '/'));
        foreach (var bad in Path.GetInvalidFileNameChars())
        {
            safeName = safeName.Replace(bad, '_');
        }

        var cacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AudioWavePlayer",
            "cache",
            "archives",
            hash);
        var targetPath = Path.Combine(cacheDir, safeName);
        if (File.Exists(targetPath) && new FileInfo(targetPath).Length > 0)
        {
            return targetPath;
        }

        Directory.CreateDirectory(cacheDir);
        cancellationToken.ThrowIfCancellationRequested();

        using var archive = ArchiveFactory.OpenArchive(archivePath);
        var match = archive.Entries.FirstOrDefault(e =>
            !e.IsDirectory && string.Equals(e.Key, entryKey, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            throw new FileNotFoundException($"Entry '{entryKey}' not found in archive '{Path.GetFileName(archivePath)}'.");
        }

        var tempPath = targetPath + ".tmp";
        using (var src = match.OpenEntryStream())
        using (var dst = File.Create(tempPath))
        {
            src.CopyTo(dst);
        }

        File.Move(tempPath, targetPath, overwrite: true);
        return targetPath;
    }
}

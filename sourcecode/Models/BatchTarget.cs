using System.IO;

namespace AudioWavePlayer.Models;

public sealed record BatchTarget(string Name, string FolderPath)
{
    public static BatchTarget FromPath(string folderPath)
    {
        var trimmed = folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        if (string.IsNullOrWhiteSpace(name))
        {
            name = folderPath;
        }

        return new BatchTarget(name, folderPath);
    }
}

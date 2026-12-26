using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace AudioWavePlayer.Services;

public static class FileOperationsService
{
    private const uint FoDelete = 0x0003;
    private const ushort FofAllowUndo = 0x0040;
    private const ushort FofNoConfirmation = 0x0010;
    private const ushort FofSilent = 0x0004;

    public static string CopyFileToDirectory(string sourceFilePath, string targetDirectory)
    {
        Directory.CreateDirectory(targetDirectory);
        var destination = ResolveUniqueDestination(targetDirectory, Path.GetFileName(sourceFilePath));
        File.Copy(sourceFilePath, destination, overwrite: false);
        return destination;
    }

    public static string MoveFileToDirectory(string sourceFilePath, string targetDirectory)
    {
        Directory.CreateDirectory(targetDirectory);
        var sourceDir = Path.GetDirectoryName(Path.GetFullPath(sourceFilePath));
        var targetFull = Path.GetFullPath(targetDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (sourceDir is not null &&
            sourceDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Equals(targetFull, StringComparison.OrdinalIgnoreCase))
        {
            return sourceFilePath;
        }

        var destination = ResolveUniqueDestination(targetDirectory, Path.GetFileName(sourceFilePath));
        File.Move(sourceFilePath, destination);
        return destination;
    }

    public static bool MoveToRecycleBin(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return false;
        }

        var op = new ShFileOpStruct
        {
            wFunc = FoDelete,
            pFrom = filePath + '\0' + '\0',
            fFlags = FofAllowUndo | FofNoConfirmation | FofSilent
        };

        var result = SHFileOperation(ref op);
        return result == 0 && !op.fAnyOperationsAborted;
    }

    public static void RevealInExplorer(string path)
    {
        if (File.Exists(path))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        else if (Directory.Exists(path))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
    }

    private static string ResolveUniqueDestination(string targetDirectory, string fileName)
    {
        var candidate = Path.Combine(targetDirectory, fileName);
        if (!File.Exists(candidate))
        {
            return candidate;
        }

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        var counter = 1;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(targetDirectory, $"{stem} ({counter}){ext}");
            counter++;
        }

        return candidate;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref ShFileOpStruct fileOp);
}

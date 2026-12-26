using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AudioWavePlayer.Services;

/// <summary>
/// Fetches and caches native Windows Explorer Shell icons for folders and drives
/// via SHGetFileInfo (zero per-folder disk overhead; frozen BitmapSources shared across the TreeView).
/// </summary>
public static class ShellIconService
{
    private const uint ShgfiIcon = 0x000000100;
    private const uint ShgfiSmallIcon = 0x000000001;
    private const uint ShgfiUseFileAttributes = 0x000000010;
    private const uint FileAttributeDirectory = 0x00000010;
    private const uint FileAttributeNormal = 0x00000080;

    private static readonly ConcurrentDictionary<string, ImageSource?> DriveIconCache =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly ConcurrentDictionary<string, ImageSource?> FileExtIconCache =
        new(StringComparer.OrdinalIgnoreCase);

    private static ImageSource? _cachedFolderIcon;
    private static bool _folderIconLoaded;
    private static readonly object FolderIconLock = new();

    public static void ClearFileIconCache() => FileExtIconCache.Clear();

    /// <summary>
    /// Returns the exact 16x16 Windows Explorer Details-view icon for the given file extension (e.g. ".flac", "MP3").
    /// </summary>
    public static ImageSource? GetFileIconForExtension(string extensionOrFormat)
    {
        var ext = (extensionOrFormat ?? "").Trim().TrimStart('.').ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(ext))
        {
            return null;
        }

        return FileExtIconCache.GetOrAdd(ext, static key =>
            LoadShellIcon(
                $".{key}",
                FileAttributeNormal,
                ShgfiIcon | ShgfiSmallIcon | ShgfiUseFileAttributes));
    }

    public static ImageSource? GetFolderIcon()
    {
        if (_folderIconLoaded)
        {
            return _cachedFolderIcon;
        }

        lock (FolderIconLock)
        {
            if (_folderIconLoaded)
            {
                return _cachedFolderIcon;
            }

            _cachedFolderIcon = LoadShellIcon(
                "folder",
                FileAttributeDirectory,
                ShgfiIcon | ShgfiSmallIcon | ShgfiUseFileAttributes);
            _folderIconLoaded = true;
            return _cachedFolderIcon;
        }
    }

    public static ImageSource? GetDriveIcon(string driveRootPath)
    {
        if (string.IsNullOrWhiteSpace(driveRootPath))
        {
            return GetFolderIcon();
        }

        return DriveIconCache.GetOrAdd(driveRootPath, static root =>
            LoadShellIcon(root, 0, ShgfiIcon | ShgfiSmallIcon) ?? GetFolderIcon());
    }

    private static ImageSource? LoadShellIcon(string path, uint fileAttributes, uint flags)
    {
        var shfi = new SHFILEINFO();
        var result = SHGetFileInfo(path, fileAttributes, ref shfi, (uint)Marshal.SizeOf<SHFILEINFO>(), flags);
        if (result == IntPtr.Zero || shfi.hIcon == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(
                shfi.hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
        finally
        {
            DestroyIcon(shfi.hIcon);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(
        string pszPath,
        uint dwFileAttributes,
        ref SHFILEINFO psfi,
        uint cbFileInfo,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}

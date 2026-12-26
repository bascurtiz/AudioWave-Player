using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace AudioWavePlayer.Services;

public static class FileAssociationService
{
    private const string AppName = "AudioWavePlayer";
    private const string FriendlyName = "AudioWave Player";
    private const string AppDescription = "Fast waveform audio player, metadata browser, and slicer (FLAC, MP3, WAV, M4A, OGG, OPUS, AAC)";
    private const string CapabilitiesRegPath = @"Software\AudioWavePlayer\Capabilities";
    private const uint ShcneAssocChanged = 0x08000000;
    private const uint ShcnfIdList = 0x0000;

    public static readonly (string Extension, string Description, string ColorHex)[] SupportedFormats =
    [
        (".mp3",  "MP3 Audio File",         "#E53935"),
        (".flac", "FLAC Audio File",        "#2E9E47"),
        (".wav",  "WAV Audio File",         "#1E88E5"),
        (".m4a",  "M4A Audio File",         "#FB8C00"),
        (".ogg",  "OGG Vorbis Audio File",  "#8E24AA"),
        (".opus", "Opus Audio File",        "#00897B"),
        (".aac",  "AAC Audio File",         "#F4511E"),
        (".aiff", "AIFF Audio File",        "#3949AB"),
        (".aif",  "AIFF Audio File",        "#3949AB"),
        (".wma",  "WMA Audio File",         "#D81B60")
    ];

    public static string GetFormatColorHex(string extension)
    {
        var normalized = extension.StartsWith('.') ? extension : "." + extension;
        foreach (var (ext, _, color) in SupportedFormats)
        {
            if (ext.Equals(normalized, StringComparison.OrdinalIgnoreCase))
            {
                return color;
            }
        }

        return "#FF7A3D";
    }

    public static string GetIconLocationForExtension(string extension, string fallbackExePath)
    {
        var extName = extension.TrimStart('.').ToLowerInvariant();
        var exeDir = Path.GetDirectoryName(fallbackExePath) ?? AppContext.BaseDirectory;
        var icoPath = Path.Combine(exeDir, "Assets", "FileIcons", $"{extName}.ico");
        if (File.Exists(icoPath))
        {
            return $"\"{icoPath}\",0";
        }

        return $"\"{fallbackExePath}\",0";
    }

    public static string GetExecutablePath()
    {
        var path = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        return Path.Combine(AppContext.BaseDirectory, "AudioWavePlayer.exe");
    }

    public static bool IsRegistered(out string? registeredExePath)
    {
        registeredExePath = null;
        try
        {
            using var cmdKey = Registry.CurrentUser.OpenSubKey($@"Software\Classes\Applications\{AppName}.exe\shell\open\command");
            var cmd = cmdKey?.GetValue(null) as string;
            if (string.IsNullOrWhiteSpace(cmd))
            {
                return false;
            }

            if (cmd.StartsWith('"'))
            {
                var endQuote = cmd.IndexOf('"', 1);
                if (endQuote > 1)
                {
                    registeredExePath = cmd[1..endQuote];
                }
            }

            using var regApps = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications");
            return regApps?.GetValue(AppName) is string;
        }
        catch
        {
            return false;
        }
    }

    public static HashSet<string> GetRegisteredExtensions()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var fileAssocKey = Registry.CurrentUser.OpenSubKey($@"{CapabilitiesRegPath}\FileAssociations");
            if (fileAssocKey is not null)
            {
                foreach (var ext in fileAssocKey.GetValueNames())
                {
                    result.Add(ext);
                }
            }
        }
        catch
        {
            // Ignore read errors.
        }

        return result;
    }

    public static void RegisterAssociations(IEnumerable<string> extensions, bool includeFolderContextMenu = true)
    {
        var exePath = GetExecutablePath();
        if (!File.Exists(exePath))
        {
            throw new FileNotFoundException("Executable not found.", exePath);
        }

        var selectedSet = new HashSet<string>(
            extensions.Select(e => e.StartsWith('.') ? e.ToLowerInvariant() : "." + e.ToLowerInvariant()),
            StringComparer.OrdinalIgnoreCase);

        var openCommand = $"\"{exePath}\" \"%1\"";
        var iconLocation = $"\"{exePath}\",0";

        // 1. Register Applications\AudioWavePlayer.exe (powers "Open with" menu immediately).
        using (var appKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\Applications\{AppName}.exe"))
        {
            appKey.SetValue("FriendlyAppName", FriendlyName);
            using var iconKey = appKey.CreateSubKey("DefaultIcon");
            iconKey.SetValue(null, iconLocation);

            using var shellCmd = appKey.CreateSubKey(@"shell\open\command");
            shellCmd.SetValue(null, openCommand);

            appKey.DeleteSubKeyTree("SupportedTypes", throwOnMissingSubKey: false);
            using var supportedTypes = appKey.CreateSubKey("SupportedTypes");
            foreach (var ext in selectedSet)
            {
                supportedTypes.SetValue(ext, "");
            }
        }

        // 2. Register Capabilities + RegisteredApplications (powers Windows Settings -> Default Apps).
        Registry.CurrentUser.DeleteSubKeyTree($@"{CapabilitiesRegPath}\FileAssociations", throwOnMissingSubKey: false);
        using (var capKey = Registry.CurrentUser.CreateSubKey(CapabilitiesRegPath))
        {
            capKey.SetValue("ApplicationName", FriendlyName);
            capKey.SetValue("ApplicationDescription", AppDescription);
            capKey.SetValue("ApplicationIcon", iconLocation);

            using var fileAssoc = capKey.CreateSubKey("FileAssociations");
            foreach (var (ext, desc, _) in SupportedFormats)
            {
                var progId = $"{AppName}{ext}";
                if (selectedSet.Contains(ext))
                {
                    var formatIconLocation = GetIconLocationForExtension(ext, exePath);
                    fileAssoc.SetValue(ext, progId);

                    using var progKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{progId}");
                    progKey.SetValue(null, $"{desc} ({FriendlyName})");
                    progKey.SetValue("FriendlyTypeName", $"{desc} ({FriendlyName})");

                    using var progIcon = progKey.CreateSubKey("DefaultIcon");
                    progIcon.SetValue(null, formatIconLocation);

                    using var progShell = progKey.CreateSubKey(@"shell\open");
                    progShell.SetValue(null, $"Play in {FriendlyName}");
                    progShell.SetValue("Icon", formatIconLocation);

                    using var progCmd = progKey.CreateSubKey(@"shell\open\command");
                    progCmd.SetValue(null, openCommand);

                    using var openWith = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ext}\OpenWithProgids");
                    openWith.SetValue(progId, Array.Empty<byte>(), RegistryValueKind.None);
                }
                else
                {
                    Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{progId}", throwOnMissingSubKey: false);
                    using var openWith = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ext}\OpenWithProgids", writable: true);
                    openWith?.DeleteValue(progId, throwOnMissingValue: false);
                }
            }
        }

        using (var regApps = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
        {
            regApps.SetValue(AppName, CapabilitiesRegPath);
        }

        // 3. Optional Explorer folder context menu ("Browse in AudioWave Player").
        if (includeFolderContextMenu)
        {
            using var dirShell = Registry.CurrentUser.CreateSubKey($@"Software\Classes\Directory\shell\{AppName}");
            dirShell.SetValue(null, $"Browse in {FriendlyName}");
            dirShell.SetValue("Icon", iconLocation);
            using var dirCmd = dirShell.CreateSubKey("command");
            dirCmd.SetValue(null, openCommand);
        }
        else
        {
            Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\Directory\shell\{AppName}", throwOnMissingSubKey: false);
        }

        NotifyShell();
    }

    public static void UnregisterAssociations()
    {
        foreach (var (ext, _, _) in SupportedFormats)
        {
            var progId = $"{AppName}{ext}";
            Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{progId}", throwOnMissingSubKey: false);
            try
            {
                using var openWith = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ext}\OpenWithProgids", writable: true);
                openWith?.DeleteValue(progId, throwOnMissingValue: false);
            }
            catch
            {
                // Ignore missing subkey.
            }
        }

        Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\Applications\{AppName}.exe", throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\AudioWavePlayer", throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\Directory\shell\{AppName}", throwOnMissingSubKey: false);

        try
        {
            using var regApps = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", writable: true);
            regApps?.DeleteValue(AppName, throwOnMissingValue: false);
        }
        catch
        {
            // Ignore.
        }

        NotifyShell();
    }

    public static void OpenWindowsDefaultAppsSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo($"ms-settings:defaultapps?registeredAppUser={AppName}")
            {
                UseShellExecute = true
            });
        }
        catch
        {
            Process.Start(new ProcessStartInfo("ms-settings:defaultapps")
            {
                UseShellExecute = true
            });
        }
    }

    private static void NotifyShell()
    {
        try
        {
            SHChangeNotify(ShcneAssocChanged, ShcnfIdList, IntPtr.Zero, IntPtr.Zero);
        }
        catch
        {
            // Best-effort Explorer notification.
        }
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
}

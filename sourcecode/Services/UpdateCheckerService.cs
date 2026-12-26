using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AudioWavePlayer.Services;

public sealed record ReleaseInfo(string TagName, string HtmlUrl, string? Name);

/// <summary>
/// Checks GitHub Releases for newer versions of AudioWave Player in a background task
/// and displays a themed update dialog when a newer release tag is available.
/// </summary>
public static class UpdateCheckerService
{
    public const string GitHubRepoOwner = "bascurtiz";
    public const string GitHubRepoName = "AudioWave-Player";
    public static readonly string GitHubApiUrl =
        $"https://api.github.com/repos/{GitHubRepoOwner}/{GitHubRepoName}/releases/latest";
    public static readonly string ReleasesPageUrl =
        $"https://github.com/{GitHubRepoOwner}/{GitHubRepoName}/releases";

    private static readonly HttpClient Http = CreateHttpClient();

    public static string CurrentVersion
    {
        get
        {
            var asm = Assembly.GetExecutingAssembly();
            var infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(infoVer))
            {
                var plusIdx = infoVer.IndexOf('+');
                return (plusIdx >= 0 ? infoVer[..plusIdx] : infoVer).Trim();
            }

            var ver = asm.GetName().Version;
            return ver is null ? "1.0.0" : $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}";
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/vnd.github.v3+json");
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"{GitHubRepoName}/{CurrentVersion}");
        return client;
    }

    private static bool IsForceDialogEnabled()
    {
        var val = Environment.GetEnvironmentVariable("AUDIOWAVE_FORCE_UPDATE_DIALOG")?.Trim();
        return string.Equals(val, "1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(val, "yes", StringComparison.OrdinalIgnoreCase);
    }

    private static string GetForceDialogTag()
    {
        var tag = Environment.GetEnvironmentVariable("AUDIOWAVE_FORCE_UPDATE_TAG")?.Trim();
        return string.IsNullOrWhiteSpace(tag) ? "v99.0.0" : tag;
    }

    public static async Task<ReleaseInfo?> GetLatestReleaseInfoAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await Http.GetAsync(GitHubApiUrl, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = doc.RootElement;

            if (!root.TryGetProperty("tag_name", out var tagProp))
            {
                return null;
            }

            var tagName = tagProp.GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(tagName))
            {
                return null;
            }

            var htmlUrl = root.TryGetProperty("html_url", out var urlProp)
                ? urlProp.GetString()?.Trim()
                : null;
            var name = root.TryGetProperty("name", out var nameProp)
                ? nameProp.GetString()?.Trim()
                : null;

            return new ReleaseInfo(
                tagName,
                string.IsNullOrWhiteSpace(htmlUrl) ? ReleasesPageUrl : htmlUrl,
                name);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Returns true when <paramref name="latestVersionStr"/> represents a newer version than
    /// <paramref name="currentVersionStr"/>.
    /// </summary>
    public static bool IsNewerVersion(string currentVersionStr, string latestVersionStr)
    {
        if (!TryParseSemVer(currentVersionStr, out var curNums, out var curPre) ||
            !TryParseSemVer(latestVersionStr, out var latNums, out var latPre))
        {
            return false;
        }

        var len = Math.Max(curNums.Length, latNums.Length);
        for (var i = 0; i < len; i++)
        {
            var c = i < curNums.Length ? curNums[i] : 0;
            var l = i < latNums.Length ? latNums[i] : 0;
            if (l != c)
            {
                return l > c;
            }
        }

        // Same numeric version: stable release > pre-release
        if (string.IsNullOrEmpty(curPre) && string.IsNullOrEmpty(latPre)) return false;
        if (string.IsNullOrEmpty(latPre)) return true;
        if (string.IsNullOrEmpty(curPre)) return false;
        return string.Compare(latPre, curPre, StringComparison.OrdinalIgnoreCase) > 0;
    }

    private static bool TryParseSemVer(string raw, out int[] numbers, out string preRelease)
    {
        numbers = [];
        preRelease = "";
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var cleaned = raw.Trim().TrimStart('v', 'V', '.');
        var plusIdx = cleaned.IndexOf('+');
        if (plusIdx >= 0)
        {
            cleaned = cleaned[..plusIdx];
        }

        var dashIdx = cleaned.IndexOf('-');
        string corePart;
        if (dashIdx >= 0)
        {
            corePart = cleaned[..dashIdx];
            preRelease = cleaned[(dashIdx + 1)..];
        }
        else
        {
            corePart = cleaned;
        }

        var parts = corePart.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        var parsed = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out parsed[i]) || parsed[i] < 0)
            {
                return false;
            }
        }

        numbers = parsed;
        return true;
    }

    /// <summary>
    /// Runs a non-blocking background GitHub release check shortly after window startup,
    /// scheduling the themed dialog on the WPF UI thread if a newer version is available.
    /// </summary>
    public static void RunBackgroundCheck(Window ownerWindow, Func<bool> isDarkThemeProvider)
    {
        var current = CurrentVersion;

        if (IsForceDialogEnabled())
        {
            var fakeTag = GetForceDialogTag();
            _ = Task.Run(async () =>
            {
                await Task.Delay(500).ConfigureAwait(false);
                _ = ownerWindow.Dispatcher.BeginInvoke(() =>
                {
                    if (ownerWindow.IsLoaded && ownerWindow.IsVisible)
                    {
                        ShowUpdateDialog(ownerWindow, current, fakeTag, ReleasesPageUrl, isDarkThemeProvider());
                    }
                });
            });
            return;
        }

        _ = Task.Run(async () =>
        {
            // Defer slightly so cold startup remains instantaneous and UI finishes painting first.
            await Task.Delay(1500).ConfigureAwait(false);
            var release = await GetLatestReleaseInfoAsync().ConfigureAwait(false);
            if (release is null)
            {
                return;
            }

            if (!IsNewerVersion(current, release.TagName))
            {
                return;
            }

            _ = ownerWindow.Dispatcher.BeginInvoke(() =>
            {
                if (ownerWindow.IsLoaded && ownerWindow.IsVisible)
                {
                    ShowUpdateDialog(ownerWindow, current, release.TagName, release.HtmlUrl, isDarkThemeProvider());
                }
            });
        });
    }

    public static void ShowUpdateDialog(
        Window owner,
        string currentVersion,
        string newVersionTag,
        string downloadUrl,
        bool isDarkTheme)
    {
        var bgBrush = Freeze(new SolidColorBrush(isDarkTheme ? Color.FromRgb(0x1D, 0x20, 0x26) : Color.FromRgb(0xFF, 0xFF, 0xFF)));
        var primaryBrush = Freeze(new SolidColorBrush(isDarkTheme ? Color.FromRgb(0xEE, 0xF2, 0xF6) : Color.FromRgb(0x18, 0x20, 0x2A)));
        var secondaryBrush = Freeze(new SolidColorBrush(isDarkTheme ? Color.FromRgb(0x98, 0xA4, 0xB3) : Color.FromRgb(0x65, 0x71, 0x81)));
        var accentBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x7A, 0x3D)));
        var controlBgBrush = Freeze(new SolidColorBrush(isDarkTheme ? Color.FromRgb(0x26, 0x2A, 0x32) : Color.FromRgb(0xF2, 0xF4, 0xF7)));
        var borderBrush = Freeze(new SolidColorBrush(isDarkTheme ? Color.FromRgb(0x31, 0x37, 0x47) : Color.FromRgb(0xD0, 0xD7, 0xE2)));

        var dlg = new Window
        {
            Title = "Update Available",
            Owner = owner,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.Height,
            Width = 410,
            ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false
        };

        var rootBorder = new Border
        {
            Background = bgBrush,
            BorderBrush = accentBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(20, 18, 20, 18)
        };

        var stack = new StackPanel();

        var header = new TextBlock
        {
            Text = "UPDATE AVAILABLE",
            Foreground = accentBrush,
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 10)
        };
        stack.Children.Add(header);

        var normalizedNew = newVersionTag.StartsWith('v') || newVersionTag.StartsWith('V')
            ? newVersionTag
            : $"v{newVersionTag}";
        var normalizedCur = currentVersion.StartsWith('v') || currentVersion.StartsWith('V')
            ? currentVersion
            : $"v{currentVersion}";

        var headline = new TextBlock
        {
            Text = $"A new version ({normalizedNew}) of AudioWave Player is available.",
            Foreground = primaryBrush,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6)
        };
        stack.Children.Add(headline);

        var body = new TextBlock
        {
            Text = $"You are currently running {normalizedCur}.\nVisit the Releases page on GitHub to download the latest update.",
            Foreground = secondaryBrush,
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 18)
        };
        stack.Children.Add(body);

        var btnRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };

        var laterBtn = CreateDialogButton("Later", controlBgBrush, borderBrush, primaryBrush, isDefault: false);
        laterBtn.Margin = new Thickness(0, 0, 8, 0);
        laterBtn.Click += (_, _) => dlg.Close();

        var downloadBtn = CreateDialogButton("Download Update", accentBrush, accentBrush, Brushes.White, isDefault: true);
        downloadBtn.Click += (_, _) =>
        {
            OpenUrl(downloadUrl);
            dlg.Close();
        };

        btnRow.Children.Add(laterBtn);
        btnRow.Children.Add(downloadBtn);
        stack.Children.Add(btnRow);

        rootBorder.Child = stack;
        dlg.Content = rootBorder;

        dlg.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                dlg.Close();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                OpenUrl(downloadUrl);
                dlg.Close();
                e.Handled = true;
            }
        };

        // Allow dragging the borderless dialog
        rootBorder.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                try { dlg.DragMove(); } catch { }
            }
        };

        dlg.ShowDialog();
    }

    private static Button CreateDialogButton(string text, Brush background, Brush border, Brush foreground, bool isDefault)
    {
        var btn = new Button
        {
            Content = text,
            Foreground = foreground,
            Background = background,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            FontSize = 11.5,
            FontWeight = isDefault ? FontWeights.SemiBold : FontWeights.Medium,
            Padding = new Thickness(14, 6, 14, 6),
            Cursor = Cursors.Hand,
            IsDefault = isDefault
        };

        var template = new ControlTemplate(typeof(Button));
        var bdFactory = new FrameworkElementFactory(typeof(Border));
        bdFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
        bdFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
        bdFactory.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
        bdFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
        bdFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));

        var cpFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        cpFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cpFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        bdFactory.AppendChild(cpFactory);

        template.VisualTree = bdFactory;
        btn.Template = template;
        return btn;
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = string.IsNullOrWhiteSpace(url) ? ReleasesPageUrl : url,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore browser launch errors
        }
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}

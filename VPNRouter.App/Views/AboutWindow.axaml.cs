using System;
using System.Diagnostics;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using VPNRouter.Core;
using VPNRouter.Core.Services;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.App.Views;

public partial class AboutWindow : Window
{
    private Bitmap? _logoBitmap;
    internal Func<string> ReadComponentVersion { get; init; } = GetSingBoxVersion;

    public AboutWindow()
    {
        InitializeComponent();
        _ = new WindowWorkArea(this);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close();
        }, RoutingStrategies.Tunnel);

        try
        {
            using var stream = AssetLoader.Open(
                new Uri("avares://VPNRouter.App/Assets/penguin_logo.png"));
            _logoBitmap = new Bitmap(stream);
            LogoImage.Source = _logoBitmap;
        }
        catch
        {
        }

        Closed += (_, _) =>
        {
            LogoImage.Source = null;
            _logoBitmap?.Dispose();
            _logoBitmap = null;
        };

        VersionTextBlock.Text = $"v{AppVersion.Version}";
        SingBoxTextBlock.Text = Strings.AboutVersionLoading;
        Opened += async (_, _) =>
        {
            CloseAboutButton.Focus();
            var version = await Task.Run(ReadComponentVersion);
            if (IsVisible) SingBoxTextBlock.Text = version;
        };
    }

    private void OnCloseClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => Close();

    private void OnOpenRepoClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            const string url = "https://github.com/PavelLizunov/VPNRouter";
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = uri.AbsoluteUri,
                    UseShellExecute = true
                });
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Logger.Debug(ex, "[AboutWindow] OpenRepo failed");
        }
    }

    private static string GetSingBoxVersion()
    {
        try
        {
            var singboxPath = AppPaths.DeployedSingBoxExePath(null);
            if (!System.IO.File.Exists(singboxPath))
                return Strings.AboutVersionMissing;

            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = singboxPath,
                    Arguments = "version",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError  = true,
                    CreateNoWindow = true
                }
            };
            proc.Start();

            if (!BoundedProcessOutput.TryWaitAndRead(proc, 3000, out var stdout, out var stderr))
                return Strings.AboutVersionUnknown;

            foreach (var source in new[] { stdout, stderr })
            {
                foreach (var line in source.Split('\n'))
                {
                    var trimmed = line.Trim();
                    if (trimmed.StartsWith("sing-box version", StringComparison.OrdinalIgnoreCase))
                        return trimmed.Substring("sing-box version".Length).Trim();
                }
            }

            var firstLine = (stdout + "\n" + stderr)
                .Split('\n')
                .Select(l => l.Trim())
                .FirstOrDefault(l => !string.IsNullOrEmpty(l));
            if (!string.IsNullOrEmpty(firstLine))
                return firstLine.Length > 48 ? firstLine.Substring(0, 48) + "…" : firstLine;

            return Strings.AboutVersionUnknown;
        }
        catch (Exception ex)
        {
            try
            {
                var logPath = System.IO.Path.Combine(AppPaths.LogsDir, "about-probe.log");
                System.IO.Directory.CreateDirectory(AppPaths.LogsDir);
                System.IO.File.AppendAllText(
                    logPath,
                    $"[{DateTime.UtcNow:u}] GetSingBoxVersion failed: {ex.GetType().Name}: {CrashReporter.ScrubSecrets(ex.Message)}\n");
            }
            catch { }

            return Strings.AboutVersionUnknown;
        }
    }
}

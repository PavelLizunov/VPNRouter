using Avalonia;
using Avalonia.Styling;
using VPNRouter.App.ViewModels;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Strings = VPNRouter.App.Localization.Strings;

namespace VPNRouter.Tests.Fakes;

internal sealed class BackgroundProbesContext : IDisposable
{
    private readonly ThemeVariant? _previousTheme = Application.Current!.RequestedThemeVariant;
    private readonly string _previous = AppPaths.DataDir;
    private readonly string _language = Strings.Lang;
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();
    private readonly Serilog.Core.Logger _logger = new Serilog.LoggerConfiguration().CreateLogger();
    public readonly NoConnectionReportsNetwork ReportsHandler = new();
    public readonly List<bool> ReportWrites = [];
    public readonly List<bool> ProbeWrites = [];
    public readonly InMemorySettingsStore Store = new();
    public readonly ConnectionReports Reports;
    public readonly BackgroundProbes Probes;
    public readonly MainWindowViewModel Vm;
    public bool CanWriteReports = true;
    public bool CanWriteProbes = true;
    public int ProbeCalls;
    public int PostCalls;

    public BackgroundProbesContext(
        bool probesEnabled = false,
        bool reportsEnabled = false,
        bool platformSupported = true,
        string? language = null)
    {
        AppPaths.OverrideDataDir(_directory.FullName);
        Reports = new ConnectionReports(() => reportsEnabled, value =>
        {
            ReportWrites.Add(value);
            return CanWriteReports;
        }, ReportsHandler);

        Probes = new BackgroundProbes(
            readConsent: () => probesEnabled,
            writeConsent: value =>
            {
                ProbeWrites.Add(value);
                return CanWriteProbes;
            },
            readEnvironment: () => new BackgroundProbeEnvironment(false, null, 0, null, Array.Empty<BackgroundProbeTarget>()),
            checkControl: (_, _) => Task.FromResult(false),
            probeTarget: (_, _, _, _) =>
            {
                Interlocked.Increment(ref ProbeCalls);
                return Task.FromResult(BackgroundProbeOutcome.Skipped);
            },
            postReport: (_, _, _) =>
            {
                Interlocked.Increment(ref PostCalls);
                return Task.FromResult(false);
            },
            platformSupported: platformSupported,
            autoStartLoop: false);

        try
        {
            if (language != null)
            {
                var settings = new AppSettings();
                settings.App.Language = language;
                Store.Save(settings, AppPaths.ConfigYamlPath);
            }
            Vm = new MainWindowViewModel(Store, _logger, connectionReports: Reports, backgroundProbes: Probes);
            if (language != null) Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
        }
        catch { Dispose(); throw; }
    }

    public void Dispose()
    {
        try { Vm?.Dispose(); }
        finally
        {
            Probes.Dispose();
            Reports.Dispose();
            ReportsHandler.Dispose();
            _logger.Dispose();
            AppPaths.OverrideDataDir(_previous);
            Strings.Lang = _language;
            Application.Current!.RequestedThemeVariant = _previousTheme;
            _directory.Delete(recursive: true);
        }
    }
}

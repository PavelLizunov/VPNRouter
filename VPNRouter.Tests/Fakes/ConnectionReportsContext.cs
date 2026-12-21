using Avalonia;
using Avalonia.Styling;
using VPNRouter.App.ViewModels;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Strings = VPNRouter.App.Localization.Strings;

namespace VPNRouter.Tests.Fakes;

internal sealed class ConnectionReportsContext : IDisposable
{
    private readonly ThemeVariant? _previousTheme = Application.Current!.RequestedThemeVariant;
    private readonly string _previous = AppPaths.DataDir;
    private readonly string _language = Strings.Lang;
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();
    private readonly Serilog.Core.Logger _logger = new Serilog.LoggerConfiguration().CreateLogger();
    public readonly NoConnectionReportsNetwork Handler = new();
    public readonly List<bool> Writes = [];
    public readonly InMemorySettingsStore Store = new();
    public readonly ConnectionReports Reports;
    public readonly MainWindowViewModel Vm;
    public bool CanWrite = true;

    public ConnectionReportsContext(bool enabled = false, string? language = null)
    {
        AppPaths.OverrideDataDir(_directory.FullName);
        Reports = new ConnectionReports(() => enabled, value =>
        {
            Writes.Add(value);
            return CanWrite;
        }, Handler);
        try
        {
            if (language != null)
            {
                var settings = new AppSettings();
                settings.App.Language = language;
                Store.Save(settings, AppPaths.ConfigYamlPath);
            }
            Vm = new MainWindowViewModel(Store, _logger, connectionReports: Reports);
            if (language != null) Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
        }
        catch { Dispose(); throw; }
    }

    public void Dispose()
    {
        try { Vm?.Dispose(); }
        finally
        {
            Reports.Dispose();
            Handler.Dispose();
            _logger.Dispose();
            AppPaths.OverrideDataDir(_previous);
            Strings.Lang = _language;
            Application.Current!.RequestedThemeVariant = _previousTheme;
            _directory.Delete(recursive: true);
        }
    }
}

internal sealed class NoConnectionReportsNetwork : HttpMessageHandler
{
    public int Requests;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Interlocked.Increment(ref Requests);
        throw new InvalidOperationException("The consent dialog must not contact the receiver.");
    }
}

using CommunityToolkit.Mvvm.ComponentModel;
using VPNRouter.Core.Models;

namespace VPNRouter.App.ViewModels;

public partial class CustomConfigViewModel : ViewModelBase
{
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _path = string.Empty;
    [ObservableProperty] private string _protocols = "?";
    [ObservableProperty] private string _server = "?";
    [ObservableProperty] private bool _isActive;

    public bool UsesDnstt { get; }
    private readonly bool _legacyImport;

    public CustomConfigViewModel() { }

    public CustomConfigViewModel(CustomConfigEntry entry, bool isActive = false)
    {
        Name = entry.Name;
        Path = entry.Path;
        _legacyImport = entry.LegacyImport;
        IsActive = isActive;

        var resolvedPath = Environment.ExpandEnvironmentVariables(entry.Path);
        if (File.Exists(resolvedPath))
        {
            try
            {
                var json = File.ReadAllText(resolvedPath);
                var (protocols, server) = Core.Services.CustomConfigInjector.ParseConfigInfo(json);
                UsesDnstt = Core.Services.CustomConfigInjector.HasDnsttSshRoute(json);
                Protocols = UsesDnstt ? "DNSTT · SSH" : protocols;
                Server = server;
            }
            catch { }
        }
    }

    public CustomConfigEntry ToEntry() => new()
    {
        Name = Name,
        Path = Path,
        LegacyImport = _legacyImport
    };
}

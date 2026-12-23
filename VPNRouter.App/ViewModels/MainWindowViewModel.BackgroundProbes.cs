using CommunityToolkit.Mvvm.Input;
using VPNRouter.App.Localization;
using VPNRouter.App.Services;
using VPNRouter.Core.Services;

namespace VPNRouter.App.ViewModels;

public partial class MainWindowViewModel
{
    private sealed record BackgroundProbeConfigSnapshot(
        string TunName,
        string? LocalDns,
        bool SuperStrictMode,
        bool IsFullTunnel,
        IReadOnlyList<BackgroundProbeTarget> Candidates)
    {
        internal static BackgroundProbeConfigSnapshot Empty { get; } = new(
            "VPNRouter-TUN", null, false, false, Array.Empty<BackgroundProbeTarget>());
    }

    private readonly BackgroundProbes? _backgroundProbes;
    private volatile BackgroundProbeConfigSnapshot _probeConfigSnapshot = BackgroundProbeConfigSnapshot.Empty;
    // Fakes must never touch the real desktop user's consent marker.
    internal Func<bool> ClearBackgroundProbesMarker { get; init; }
    private bool _probesPreviewOpen;
    private bool? _failedProbesConsentChoice;
    private bool _probesResetFailed;

    internal event Action? BackgroundProbesRequested;

    public string ProbesTitle => Strings.HelpProjectTitle;
    public string ProbesStatus => Strings.HelpProjectStatus(ProbesEnabled);
    public string ProbesBannerText => ProbesEnabled ? Strings.HelpProjectActiveBanner : ProbesStatus;
    public string ProbesQuickOff => Strings.HelpProjectQuickOff;
    public string ProbesShowExample => Strings.ReportsShowExample;
    public string ProbesHideExample => Strings.ReportsHideExample;
    public string ProbesAction => Strings.HelpProjectAction(ProbesIsRevokeAction);
    public string ProbesIntro => Strings.HelpProjectIntro;
    public string ProbesScope => Strings.HelpProjectScope;
    public string ProbesGuards => Strings.HelpProjectGuards;
    public string ProbesData => Strings.HelpProjectData;
    public string ProbesNetwork => Strings.HelpProjectNetwork;
    public string ProbesStop => Strings.HelpProjectStop;
    public string ProbesWindowsOnly => Strings.HelpProjectWindowsOnly;
    public string ProbesExample => Strings.HelpProjectExample;
    public string ProbesSampleJson => Strings.HelpProjectSampleJson;
    public string ProbesEndpoint => BackgroundProbes.Endpoint;
    public string ProbesClose => Strings.AboutCloseBtn;
    public string ProbesSaveError => _probesResetFailed ? Strings.HelpProjectResetError :
        _failedProbesConsentChoice is bool choice ? Strings.HelpProjectSaveError(choice) : string.Empty;

    public bool ProbesPlatformSupported => _backgroundProbes?.PlatformSupported == true;
    public bool ProbesShowUnsupportedNotice => ProbesAvailable && !ProbesPlatformSupported;
    public bool ProbesEnabled => _backgroundProbes?.Enabled == true;
    public bool HasProbesSaveError => _failedProbesConsentChoice.HasValue;
    public bool ShowProbesBanner => ProbesEnabled || HasProbesSaveError;
    public bool ProbesIsRevokeAction => ProbesEnabled || _failedProbesConsentChoice == false;
    public bool ProbesAvailable => !_disposed && _backgroundProbes != null;
    public bool ProbesCanChangeConsent => ProbesAvailable && (ProbesPlatformSupported || ProbesIsRevokeAction);

    private BackgroundProbes? CreateBackgroundProbes(bool autoStartLoop)
    {
        try
        {
            var consent = BackgroundProbeConsent.ForCurrentUser();
            return new BackgroundProbes(
                consent.Read,
                consent.Write,
                ReadBackgroundProbeEnvironment,
                stillAllowed: () => !_disposed && !SafeMode.Enabled && !AppAutomationDriver.IsRunning && consent.Read(),
                platformSupported: OperatingSystem.IsWindows(),
                autoStartLoop: autoStartLoop,
                deferInitialStart: true,
                logger: _logger);
        }
        catch { return null; } // Background probes must never prevent VPN startup.
    }

    internal void RefreshBackgroundProbeConfigSnapshot()
    {
        try
        {
            var settings = _settings;
            if (settings == null)
            {
                _probeConfigSnapshot = BackgroundProbeConfigSnapshot.Empty;
                return;
            }
            var tunName = ConfigGenerator.GetTunInterfaceName(settings.Tun);
            var localDns = settings.Dns?.LocalDns;
            var superStrict = SuperStrictPolicy.IsEnabled(settings);
            var fullTunnel = string.Equals((settings.App.RoutingMode ?? "split").Trim(), "full", StringComparison.OrdinalIgnoreCase);
            var candidates = BackgroundProbeTarget.CollectFromSettings(settings);
            _probeConfigSnapshot = new BackgroundProbeConfigSnapshot(tunName, localDns, superStrict, fullTunnel, candidates);
        }
        catch
        {
            _probeConfigSnapshot = BackgroundProbeConfigSnapshot.Empty;
        }
    }

    internal BackgroundProbeEnvironment ReadBackgroundProbeEnvironment()
    {
        var snapshot = _probeConfigSnapshot;
        if (_disposed || SafeMode.Enabled || AppAutomationDriver.IsRunning ||
            snapshot.SuperStrictMode || SuperStrictMode || _engine.SuperStrictState != SuperStrictStatus.Off ||
            IsConnecting || IsApplying ||
            (snapshot.IsFullTunnel && (IsConnected || _engine.HasActiveTunnel || IsServiceManagedVpn)) ||
            IsZapretActiveForProbes())
        {
            return new BackgroundProbeEnvironment(false, null, Interlocked.Read(ref _autoPickNetworkGeneration),
                snapshot.LocalDns, snapshot.Candidates);
        }

        if (ConflictingVpnDetector.DetectConflictingVpnProcesses(_logger).Count > 0 ||
            ConflictingVpnDetector.DetectCoexistingVpnProcesses(_logger).Count > 0)
        {
            return new BackgroundProbeEnvironment(false, null, Interlocked.Read(ref _autoPickNetworkGeneration),
                snapshot.LocalDns, snapshot.Candidates);
        }

        var uplink = NetworkInterfaceDetector.GetUnambiguousProbeInterface(snapshot.TunName, _logger);
        var netGen = Interlocked.Read(ref _autoPickNetworkGeneration);
        return new BackgroundProbeEnvironment(uplink is { Index: > 0 }, uplink, netGen, snapshot.LocalDns, snapshot.Candidates);
    }

    private bool IsZapretActiveForProbes()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                if (IsZapretRunning() || Zapret2Vm?.IsRunning() == true ||
                    RuntimeStatusDetector.IsZapretRunning() || RuntimeStatusDetector.IsZapret2Running())
                    return true;
            }
        }
        catch { return true; }
        return false;
    }

    [RelayCommand]
    private void ShowBackgroundProbes()
    {
        if (_disposed || _probesPreviewOpen || BackgroundProbesRequested is not { } open) return;
        _probesPreviewOpen = true;
        try { open(); }
        catch
        {
            CloseBackgroundProbes();
            throw;
        }
    }

    internal void CloseBackgroundProbes() => _probesPreviewOpen = false;

    [RelayCommand]
    private void ChangeBackgroundProbesConsent()
    {
        if (!_probesPreviewOpen || !ProbesCanChangeConsent) return;
        // Revocation is immediate even if deleting the marker fails. In that
        // case the next click must retry deletion, including after reopening.
        var enable = !ProbesEnabled && _failedProbesConsentChoice != false;
        if (enable && !ProbesPlatformSupported) return;
        SaveBackgroundProbesConsent(enable);
    }

    [RelayCommand]
    private void DisableBackgroundProbes()
    {
        if (_disposed || !ProbesIsRevokeAction) return;
        SaveBackgroundProbesConsent(false);
    }

    private bool SaveBackgroundProbesConsent(bool enabled, bool resetting = false)
    {
        if (enabled && !ProbesPlatformSupported)
            return false;

        if (enabled)
        {
            RefreshBackgroundProbeConfigSnapshot();
            WatchAutoPickNetwork();
        }

        var saved = _backgroundProbes?.SetEnabled(enabled) ??
            (resetting && !enabled && ClearBackgroundProbesMarker());
        _probesResetFailed = resetting && !saved;
        _failedProbesConsentChoice = saved ? null : enabled;
        NotifyBackgroundProbesPropertiesChanged();
        return saved;
    }

    private void NotifyBackgroundProbesPropertiesChanged()
    {
        OnPropertyChanged(nameof(ProbesPlatformSupported));
        OnPropertyChanged(nameof(ProbesShowUnsupportedNotice));
        OnPropertyChanged(nameof(ProbesEnabled));
        OnPropertyChanged(nameof(ProbesStatus));
        OnPropertyChanged(nameof(ProbesBannerText));
        OnPropertyChanged(nameof(ProbesQuickOff));
        OnPropertyChanged(nameof(ProbesAction));
        OnPropertyChanged(nameof(ProbesIsRevokeAction));
        OnPropertyChanged(nameof(ProbesCanChangeConsent));
        OnPropertyChanged(nameof(ProbesSaveError));
        OnPropertyChanged(nameof(HasProbesSaveError));
        OnPropertyChanged(nameof(ShowProbesBanner));
        OnPropertyChanged(nameof(ProbesAvailable));
    }
}

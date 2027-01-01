using CommunityToolkit.Mvvm.Input;
using VPNRouter.App.Localization;
using VPNRouter.App.Services;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.App.ViewModels;

public partial class MainWindowViewModel
{
    private sealed record BackgroundProbeConfigSnapshot(
        string TunName,
        string? LocalDns,
        bool SuperStrictMode,
        bool SettingsAllowDirect,
        IReadOnlyList<BackgroundProbeTarget> Candidates, long Revision = 0,
        Func<bool>? StillAuthorized = null)
    {
        internal static BackgroundProbeConfigSnapshot Empty { get; } = new(
            "VPNRouter-TUN", null, false, false, Array.Empty<BackgroundProbeTarget>());
    }

    private readonly BackgroundProbes? _backgroundProbes;
    private long _probeSettingsRevision;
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
    public string ProbesDetails => Strings.HelpProjectDetails;
    public string ProbesWhen => Strings.HelpProjectWhen;
    public string ProbesShared => Strings.HelpProjectShared;
    public string ProbesStopping => Strings.HelpProjectStopping;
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
                stillAllowed: () => !_disposed && !SafeMode.Enabled && !AppAutomationDriver.IsRunning,
                readGrant: consent.ReadGrant,
                platformSupported: OperatingSystem.IsWindows(),
                autoStartLoop: autoStartLoop,
                deferInitialStart: true,
                logger: _logger);
        }
        catch { return null; } // Background probes must never prevent VPN startup.
    }

    internal void RefreshBackgroundProbeConfigSnapshot(bool enabling = false)
    {
        try
        {
            var settings = _settings;
            if (settings == null || (!enabling && !ProbesEnabled))
            {
                _probeConfigSnapshot = BackgroundProbeConfigSnapshot.Empty;
                return;
            }
            var tunName = ConfigGenerator.GetTunInterfaceName(settings.Tun);
            var localDns = settings.Dns?.LocalDns;
            var superStrict = SuperStrictPolicy.IsEnabled(settings);
            var direct = AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(settings);
            var journal = RejectionJournal;
            // While applying changes is deferred, the published rows can be newer
            // than the running session. Read them without committing editor data.
            IReadOnlyList<SubscriptionEntry> feeds = _deferSubscriptionRefreshApply
                ? Subscriptions.Select(row => row.UnderlyingEntry).ToArray()
                : settings.App.Subscriptions;
            var admitted = journal?.CaptureProbeAdmission(feeds);
            var candidates = BackgroundProbeTarget.CollectFromFeeds(feeds, journal);
            _probeConfigSnapshot = new BackgroundProbeConfigSnapshot(tunName, localDns, superStrict, direct, candidates,
                Interlocked.Increment(ref _probeSettingsRevision), admitted);
        }
        catch
        {
            _probeConfigSnapshot = BackgroundProbeConfigSnapshot.Empty;
        }
    }

    // A settings change can be saved before Apply. Only trust a live tunnel
    // when the app owns it and both engine views confirm split routing.
    internal static bool ProbeRoutePermitted(bool transitioning, bool externalTunnel,
        bool tunnelActive, bool settingsAllowDirect, string? activeMode, bool tunnelAllowsDirect)
    {
        if (transitioning || externalTunnel) return false;
        if (!tunnelActive) return true;
        return settingsAllowDirect && tunnelAllowsDirect &&
            string.Equals(activeMode, "split", StringComparison.OrdinalIgnoreCase);
    }

    internal BackgroundProbeEnvironment ReadBackgroundProbeEnvironment()
    {
        var snapshot = _probeConfigSnapshot;
        // A rejection can arrive from another process during a round, without
        // a UI event. Recheck before each candidate and before sending.
        if (!ProbesEnabled || snapshot.Candidates.Count == 0 || !ProbeCachesAvailable(snapshot))
            return new BackgroundProbeEnvironment(false, null, 0, null, Array.Empty<BackgroundProbeTarget>());

        if (_disposed || _restartReserved || SafeMode.Enabled || AppAutomationDriver.IsRunning ||
            snapshot.SuperStrictMode || SuperStrictMode || _engine.SuperStrictState != SuperStrictStatus.Off ||
            !ProbeRoutePermitted(
                IsConnecting || IsApplying || IsSimpleConnectActive || _isReconnecting,
                _displayExternalTunnel || IsServiceManagedVpn,
                IsConnected || _engine.HasActiveTunnel, snapshot.SettingsAllowDirect,
                _engine.ActiveRoutingMode, _engine.AcceptedTunnel?.AllowsDirectBackgroundProbes == true) ||
            IsZapretActiveForProbes())
        {
            return new BackgroundProbeEnvironment(false, null, Interlocked.Read(ref _autoPickNetworkGeneration),
                snapshot.LocalDns, snapshot.Candidates, snapshot.Revision);
        }

        if (ConflictingVpnDetector.DetectConflictingVpnProcesses(_logger).Count > 0 ||
            ConflictingVpnDetector.DetectCoexistingVpnProcesses(_logger).Count > 0)
        {
            return new BackgroundProbeEnvironment(false, null, Interlocked.Read(ref _autoPickNetworkGeneration),
                snapshot.LocalDns, snapshot.Candidates, snapshot.Revision);
        }

        var uplink = NetworkInterfaceDetector.GetUnambiguousProbeInterface(snapshot.TunName, _logger);
        var netGen = Interlocked.Read(ref _autoPickNetworkGeneration);
        return new BackgroundProbeEnvironment(uplink is { Index: > 0 }, uplink, netGen, snapshot.LocalDns, snapshot.Candidates, snapshot.Revision);
    }

    private static bool ProbeCachesAvailable(BackgroundProbeConfigSnapshot snapshot)
    {
        try { return snapshot.StillAuthorized?.Invoke() != false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private bool IsZapretActiveForProbes()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                if (IsZapretRunning() || Zapret2Vm?.IsRunning() == true)
                    return true;
                var (zapretRunning, zapret2Running) = RuntimeStatusDetector.GetZapretStates();
                if (zapretRunning || zapret2Running)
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
            RefreshBackgroundProbeConfigSnapshot(enabling: true);
            WatchAutoPickNetwork();
        }

        var saved = _backgroundProbes?.SetEnabled(enabled) ??
            (resetting && !enabled && ClearBackgroundProbesMarker());
        if (!ProbesEnabled) _probeConfigSnapshot = BackgroundProbeConfigSnapshot.Empty;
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

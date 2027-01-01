using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Threading;
using Avalonia.Threading;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VPNRouter.App.Localization;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.App.ViewModels;

public partial class MainWindowViewModel
{
    [ObservableProperty] private string _smpInput = string.Empty;

    [ObservableProperty] private string _smpErrorText = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SimpleStatusIsOn))]
    [NotifyPropertyChangedFor(nameof(SimpleStatusIsWarn))]
    [NotifyPropertyChangedFor(nameof(SimpleStatusIsOff))]
    [NotifyPropertyChangedFor(nameof(VpnBadgeTooltip))]
    private bool _smpStopUnconfirmed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(L_SmpConfigRowToggle))]
    private bool _smpFormExpanded;

    public string L_SmpConfigRowToggle => SmpFormExpanded
        ? Core.Localization.Strings.SmpCollapseCategory
        : Core.Localization.Strings.SmpExpandCategory;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(L_FcSettingsToggle))]
    private bool _fcSettingsExpanded;

    public string L_FcSettingsToggle => FcSettingsExpanded ? Strings.SectionHide : Strings.SectionShow;
    public string L_FcSettingsLabel => UiIcons.StripSymbols(Strings.FcAdvancedSettings);
    public string L_SrvManualEmptyHint => Strings.SrvManualEmptyHint;
    public string L_SrvEmptyTitle => Strings.SrvEmptyTitle;
    public string L_SrvEmptyBody => Strings.SrvEmptyBody;
    public string L_SubsEmptyTitle => Strings.SubsEmptyTitle;
    public string L_SubsEmptyBody => Strings.SubsEmptyBody;
    public string L_AddSubscriptionTitle => VPNRouter.Core.Localization.Strings.AdvSubscribeAddSubscription;

    [RelayCommand]
    private void ToggleFcSettings() => FcSettingsExpanded = !FcSettingsExpanded;

    public bool SmpAutostartChecked
    {
        get => ServiceVm.IsInstalled
               && ServiceVm.IsRunning
               && AutostartVpn;
        set
        {
            if (_isLoadingUI) return;
            if (SmpAutostartChecked == value) return;

            if (value)
            {
                if (!ServiceVm.AutostartChecked)
                    ServiceVm.AutostartChecked = true;
                AutostartVpn = true;
            }
            else
            {
                AutostartVpn = false;
                var stillNeeded = _settings.App.AutostartZapret
                                  || _settings.App.AutostartTgProxy;
                if (!stillNeeded && ServiceVm.AutostartChecked)
                    ServiceVm.AutostartChecked = false;
            }
            SaveSettings();
            OnPropertyChanged(nameof(SmpAutostartChecked));
        }
    }

    public const string SimpleSplitProfile =
        "Discord_Privacy,Messengers,AI_Tools,Browsers,Work_Suite,Streaming,Gaming,Privacy_Shell";

    public string SmpConnectButtonText => IsConnected ? Strings.SmpStopVpn : Strings.SmpStartVpn;

    private static readonly IBrush SmpFallbackDangerBrush =
        new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26));
    private static readonly IBrush SmpFallbackAccentBrush =
        new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromRgb(0x0E, 0xA5, 0xE9));

    public IBrush SmpConnectButtonBrush
    {
        get
        {
            var key = IsConnected ? "DangerSolidBrush" : "AccentSolidBrush";
            var app = Avalonia.Application.Current;
            if (app != null &&
                app.Resources.TryGetResource(key, app.ActualThemeVariant, out var res) &&
                res is IBrush brush)
                return brush;
            return IsConnected ? SmpFallbackDangerBrush : SmpFallbackAccentBrush;
        }
    }

    public string SmpHeroTitle => IsConnected ? Strings.SmpConnectedTitle : Strings.SmpDisconnectedTitle;

    public string SmpActiveServerLine
    {
        get
        {
            if (!IsConnected) return string.Empty;
            var (name, ip) = DeriveConnectedServerLabel();
            if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(ip)) return string.Empty;
            if (string.IsNullOrEmpty(name)) return $"{Strings.SmpActiveThrough} {ip}";
            if (string.IsNullOrEmpty(ip))   return $"{Strings.SmpActiveThrough} {name}";
            return $"{Strings.SmpActiveThrough} {name} · {ip}";
        }
    }

    private string? _lastConnectionAlert;

    // Why the connected server is not the one that was selected (set by the pre-flight, cleared on the next Connect).
    private string? _smpChoiceNote;

    private bool HasConnectionAlert => !string.IsNullOrEmpty(_lastConnectionAlert);

    private void RaiseSimpleAlertProps()
    {
        RaiseSimpleHomeProps();
        OnPropertyChanged(nameof(SimpleStatusIsOn));
        OnPropertyChanged(nameof(SimpleStatusIsWarn));
        OnPropertyChanged(nameof(SimpleStatusIsOff));
        OnPropertyChanged(nameof(SimpleStatusTitle));
        OnPropertyChanged(nameof(SimpleStatusDescription));
    }

    partial void OnIsConnectingChanged(bool value)
    {
        Interlocked.Increment(ref _connectionGeneration);
        if (!value) _simplePreparationGeneration = null;
        if (value && HasConnectionAlert)
        {
            _lastConnectionAlert = null;
            RaiseSimpleAlertProps();
        }
    }

    private bool StrictProtectionPending => SuperStrictMode && _displayedStrictState != SuperStrictStatus.Protected;

    public bool SimpleStatusIsOn   => IsConnected && !SimpleStatusIsWarn;
    public bool SimpleStatusIsWarn => IsConnecting || IsApplying || HasConnectionAlert ||
        SmpStopUnconfirmed || StrictProtectionPending || ShowExitRecovery;
    public bool SimpleStatusIsOff  => !IsConnected && !SimpleStatusIsWarn;

    public string SimpleStatusTitle => IsConnecting
        ? Strings.SmpStatusConnecting
        : IsApplying
            ? Strings.SmpStatusApplying
        : StrictProtectionPending ? SuperStrictStatusText
        : ShowExitRecovery ? Strings.ExitUnverifiedTitle
        : (IsConnected && !HasConnectionAlert)
            ? Strings.SmpStatusProtected
            : Strings.SmpStatusNotConnected;

    public string SimpleStatusDescription
    {
        get
        {
            if (IsConnecting) return SmpSubscriptionsRefreshing
                ? (IsRussian ? "Обновляем список серверов…" : "Updating server list…")
                : Strings.SmpStatusConnectingHint;
            if (IsApplying) return Strings.SmpStatusApplyingHint;
            if (HasConnectionAlert) return _lastConnectionAlert!;
            if (StrictProtectionPending) return SuperStrictModeLabel;
            if (IsConnected)
            {
                if (DisplayedTunnel == null) return Strings.SmpStatusConnectedNoDetails;
                var (name, ip) = DeriveConnectedServerLabel();
                var via = Strings.SmpStatusConnectedVia;
                var note = string.IsNullOrEmpty(_smpChoiceNote) ? string.Empty : $"\n{_smpChoiceNote}";
                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(ip)) return $"{via} {name} · {ip}{note}";
                if (!string.IsNullOrEmpty(name)) return $"{via} {name}{note}";
                if (!string.IsNullOrEmpty(ip))   return $"{via} {ip}";
                return Strings.SmpStatusConnectedNoDetails;
            }
            return Strings.SmpStatusDisconnectedHint;
        }
    }

    public string SimpleConfigModeSummary => SuperStrictMode ? SuperStrictModeLabel : DisplayedTunnel is { } tunnel
        ? Core.Localization.Strings.SmpActiveMode(FormatConfigMode(tunnel.ConfigMode, tunnel.RoutingMode == "split"))
        : IsConnected ? Core.Localization.Strings.SmpModeUnknown : FormatConfigMode(_settings.App.ConfigMode, IsSplitTunnel);

    // Hide the repeated caption only if the editor actually describes the running tunnel.
    public bool ShowSimpleActiveMode => IsConnected &&
        (HasPendingAppChanges || SuperStrictMode || DisplayedTunnel is not { } tunnel ||
         tunnel.ConfigMode is not ("generated" or "subscribe") ||
         tunnel.ConfigMode != _settings.App.ConfigMode ||
         tunnel.RoutingMode != (IsSplitTunnel ? "split" : "full"));

    public string SimplePendingSummary
    {
        get
        {
            var mode = SuperStrictMode ? SuperStrictModeLabel : FormatConfigMode(_settings.App.ConfigMode, IsSplitTunnel);
            var (name, _) = EditorServerLabel();
            return Core.Localization.Strings.SmpPendingConfig(string.IsNullOrEmpty(name) ? mode : $"{name} · {mode}");
        }
    }

    private static string FormatConfigMode(string? source, bool split)
    {
        var config = (source ?? "generated").ToLowerInvariant() switch
        {
            "subscribe" => Strings.SmpCfgSubscribe,
            "generated" => Strings.SmpCfgManual,
            _ => Strings.SmpCfgCustom
        };
        return $"{config} · {(split ? Strings.SmpCfgSplit : Strings.SmpCfgFull)}";
    }

    public string SimpleActiveOutboundLine
    {
        get
        {
            if (!IsConnected) return string.Empty;
            var (name, ip) = DeriveConnectedServerLabel();
            if (string.IsNullOrEmpty(ip)) return string.Empty;

            return string.IsNullOrEmpty(name)
                ? $"{Strings.SmpStatusConnectedVia} {ip}"
                : $"{Strings.SmpStatusConnectedVia} {name}@{ip}";
        }
    }

    public bool SimpleActiveOutboundIsSuspect
    {
        get
        {
            var tunnel = DisplayedTunnel;
            if (tunnel?.ConfigMode != "custom") return false;
            var ip = tunnel.Server.Address;
            if (string.IsNullOrEmpty(ip) || _settings == null)
                return false;

            return !IsServerKnown(ip!, _settings);
        }
    }

    public bool SimpleActiveOutboundNormalVisible
        => !string.IsNullOrEmpty(SimpleActiveOutboundLine) && !SimpleActiveOutboundIsSuspect;

    public bool SimpleActiveOutboundSuspectVisible
        => !string.IsNullOrEmpty(SimpleActiveOutboundLine) && SimpleActiveOutboundIsSuspect;

    private static bool IsServerKnown(string ip, AppSettings settings)
    {
        bool MatchSet(IEnumerable<VlessServerEntry>? list)
        {
            if (list == null) return false;
            foreach (var s in list)
            {
                if (s != null && !string.IsNullOrWhiteSpace(s.Server)
                    && string.Equals(s.Server.Trim(), ip, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        var legacy = settings.Vless?.Server;
        if (!string.IsNullOrWhiteSpace(legacy)
            && string.Equals(legacy!.Trim(), ip, StringComparison.OrdinalIgnoreCase))
            return true;

        if (MatchSet(settings.Vless?.Servers)) return true;
        if (MatchSet(settings.App?.SubscriptionServers)) return true;

        var subs = settings.App?.Subscriptions;
        if (subs != null)
        {
            foreach (var sub in subs)
            {
                if (MatchSet(sub?.Servers)) return true;
            }
        }

        return false;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SimpleCtaText))]
    [NotifyPropertyChangedFor(nameof(SimpleCtaIsConnected))]
    [NotifyPropertyChangedFor(nameof(SimpleCtaIsConnecting))]
    [NotifyPropertyChangedFor(nameof(SimpleCtaIsDisconnected))]
    [NotifyPropertyChangedFor(nameof(CanCancelSimpleConnect))]
    [NotifyPropertyChangedFor(nameof(SmpWaitCtaText))]
    private bool _isSimpleConnectActive;

    private CancellationTokenSource? _simpleConnectCts;

    public bool CanCancelSimpleConnect =>
        IsSimpleConnectActive && !IsConnected && !IsApplying && _simpleConnectCts is { IsCancellationRequested: false };

    public string SmpWaitCtaText => CanCancelSimpleConnect ? Strings.SmpCtaCancel : Strings.SmpCtaWait;

    [RelayCommand]
    private void CancelSimpleConnect()
    {
        var cts = _simpleConnectCts;
        if (cts == null || !CanCancelSimpleConnect) return;
        try { cts.Cancel(); } catch (ObjectDisposedException) { }
        CancelCategoryVerification();
        OnPropertyChanged(nameof(CanCancelSimpleConnect));
        OnPropertyChanged(nameof(SmpWaitCtaText));
    }

    public string SimpleCtaText => (IsConnecting || IsSimpleConnectActive)
        ? Strings.SmpCtaCancel
        : IsApplying
            ? Strings.SmpCtaWait
        : IsConnected
            ? Strings.SmpCtaDisconnect
            : Strings.SmpCtaConnect;

    public bool SimpleCtaIsConnected    => IsConnected && !IsConnecting && !IsApplying && !IsSimpleConnectActive;
    public bool SimpleCtaIsConnecting   => IsConnecting || IsApplying || IsSimpleConnectActive;
    public bool SimpleCtaIsDisconnected => !IsConnected && !IsConnecting && !IsApplying && !IsSimpleConnectActive;

    [RelayCommand]
    private void OpenConfigPicker()
    {
        SmpFormExpanded = !SmpFormExpanded;
    }

    internal SubscriptionServerPreference? SimpleServerPreference =>
        SubscriptionServerPreference.For(_settings.App);

    private bool MissingManualSubscriptionServer =>
        SelectedSubscriptionServer == null && SimpleServerPreference?.IsManualPin() == true;

    internal bool AutoPickSelected => SimpleServerPreference?.IsAutomatic() == true;

    private readonly record struct VerifiedHomePick(
        VlessServerEntry Server, int LatencyMs, long Network, (string Url, DateTimeOffset? Generation) Cache);

    // Completed probe verdicts for one Connect click. A retry after a Phase B timeout reuses them
    // while the network generation and the feed cache generation that produced them stay current,
    // so a ranked intent does not reverify the pool it already ranked. A probe cancelled by an
    // early success never becomes a verdict.
    private sealed class AutoPickProbeLedger
    {
        private sealed record Verdict(long Network, DeepVerifyResult Result);

        private readonly Dictionary<string, Verdict> _verdicts = new(StringComparer.Ordinal);
        private readonly object _gate = new();

        // The outbound identity plus the feed cache that produced the verdict: a mirrored row in
        // another feed keeps its own entry and revocation still invalidates it.
        private static string Key(VlessServerEntry row, (string Url, DateTimeOffset? Generation) cache) =>
            $"{SubscriptionEntry.AutoSelectOutboundKey(row)}|{cache.Url}|{cache.Generation?.UtcTicks}";

        internal DeepVerifyResult? TryReuse(VlessServerEntry row, long network,
            (string Url, DateTimeOffset? Generation) cache)
        {
            var key = Key(row, cache);
            lock (_gate)
            {
                return _verdicts.TryGetValue(key, out var verdict) && verdict.Network == network
                    ? verdict.Result
                    : null;
            }
        }

        internal void Record(VlessServerEntry row, long network,
            (string Url, DateTimeOffset? Generation) cache, DeepVerifyResult result)
        {
            var key = Key(row, cache);
            lock (_gate) _verdicts[key] = new Verdict(network, result);
        }
    }

    private readonly record struct AutoPickMeasurement(
        int LatencyMs, string Intent, long Network, NicSnapshot? Uplink, long VerifiedAt);
    private (ServerViewModel Row, (string Url, DateTimeOffset? Generation) Cache, AutoPickMeasurement Measurement)? _autoPickResult;
    private bool _autoPickNetworkWatching;
    private long _autoPickNetworkGeneration;
    private string? _autoPickUplinkState;
    private readonly object _autoPickNetworkGate = new();

    internal Func<IEnumerable<(string Name, Func<string> ReadState)>> AutoPickInterfaces { get; set; } = () =>
        NetworkInterface.GetAllNetworkInterfaces().Select(iface =>
            (iface.Name, (Func<string>)(() => DescribeAutoPickInterface(iface))));

    private static readonly TimeSpan WindowsAutoPickUplinkCacheTtl = TimeSpan.FromSeconds(10);
    private NicSnapshot? _cachedWindowsAutoPickUplink;
    private long _cachedWindowsAutoPickUplinkGeneration = -1;
    private long _cachedWindowsAutoPickUplinkAt;
    private string? _cachedWindowsAutoPickUplinkTun;
    internal Func<string, NicSnapshot?>? WindowsAutoPickUplinkReader { get; set; }

    internal (ServerViewModel Row, int LatencyMs)? AutoPickResult =>
        _autoPickResult is { } result && ReferenceEquals(result.Row, SelectedSubscriptionServer) &&
        result.Measurement.Intent == ConnectionIntent.Normalize(_settings.App.ConnectionIntent) &&
        AutoPickSelected && Stopwatch.GetElapsedTime(result.Measurement.VerifiedAt) < TimeSpan.FromMinutes(5) &&
        IsCurrentAutoPickNetwork(result.Measurement.Network, result.Measurement.Uplink) &&
        AutoPickCache(result.Row) == result.Cache && IsAutoPickCacheAvailable(RejectionJournal, result.Cache)
            ? (result.Row, result.Measurement.LatencyMs) : null;

    private NicSnapshot? ReadWindowsAutoPickUplink(bool forceRefresh = false)
    {
        var tunName = ConfigGenerator.GetTunInterfaceName(_settings.Tun);
        var generation = Interlocked.Read(ref _autoPickNetworkGeneration);
        lock (_autoPickNetworkGate)
        {
            if (!forceRefresh &&
                _cachedWindowsAutoPickUplinkAt != 0 &&
                _cachedWindowsAutoPickUplinkGeneration == generation &&
                string.Equals(_cachedWindowsAutoPickUplinkTun, tunName, StringComparison.OrdinalIgnoreCase) &&
                Stopwatch.GetElapsedTime(_cachedWindowsAutoPickUplinkAt) < WindowsAutoPickUplinkCacheTtl)
            {
                return _cachedWindowsAutoPickUplink;
            }
        }

        var snapshot = WindowsAutoPickUplinkReader != null
            ? WindowsAutoPickUplinkReader(tunName)
            : NetworkInterfaceDetector.GetUnambiguousProbeInterface(tunName, _logger);

        lock (_autoPickNetworkGate)
        {
            if (generation == Interlocked.Read(ref _autoPickNetworkGeneration))
            {
                _cachedWindowsAutoPickUplink = snapshot;
                _cachedWindowsAutoPickUplinkGeneration = generation;
                _cachedWindowsAutoPickUplinkTun = tunName;
                _cachedWindowsAutoPickUplinkAt = Stopwatch.GetTimestamp();
            }
        }
        return snapshot;
    }

    private bool IsCurrentAutoPickNetwork(long generation, NicSnapshot? uplink) =>
        generation == Interlocked.Read(ref _autoPickNetworkGeneration) &&
        (uplink == null || uplink == ReadWindowsAutoPickUplink());

    private void WatchAutoPickNetwork()
    {
        lock (_autoPickNetworkGate)
        {
            if (_autoPickNetworkWatching) return;
            try
            {
                NetworkChange.NetworkAddressChanged += OnAutoPickNetworkChanged;
                NetworkChange.NetworkAvailabilityChanged += OnAutoPickAvailabilityChanged;
                _autoPickUplinkState = ReadAutoPickUplinkState();
            }
            catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException
                                       or System.Net.Sockets.SocketException)
            {
                NetworkChange.NetworkAddressChanged -= OnAutoPickNetworkChanged;
                NetworkChange.NetworkAvailabilityChanged -= OnAutoPickAvailabilityChanged;
                return;
            }
            _autoPickNetworkWatching = true;
            ProviderAutoHints.Shared.MatchesUplink = static address =>
                NetworkInterfaceDetector.GetUnambiguousProbeInterface(string.Empty) is { } nic &&
                address.Equals(nic.V4);
        }
    }

    private void StopWatchingAutoPickNetwork()
    {
        lock (_autoPickNetworkGate)
        {
            _cachedWindowsAutoPickUplinkAt = 0;
            if (!_autoPickNetworkWatching) return;
            NetworkChange.NetworkAddressChanged -= OnAutoPickNetworkChanged;
            NetworkChange.NetworkAvailabilityChanged -= OnAutoPickAvailabilityChanged;
            _autoPickNetworkWatching = false;
            ProviderAutoHints.Shared.MatchesUplink = null;
            ProviderAutoHints.Shared.NetworkChanged();
        }
    }

    private void OnAutoPickAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs args) => ObserveAutoPickNetworkChange();

    private void OnAutoPickNetworkChanged(object? sender, EventArgs args) => ObserveAutoPickNetworkChange();

    private static string DescribeAutoPickInterface(NetworkInterface iface)
    {
        var properties = iface.GetIPProperties();
        var addresses = properties.UnicastAddresses.Select(address => $"{address.Address}/{address.PrefixLength}")
            .Order(StringComparer.Ordinal);
        var gateways = properties.GatewayAddresses.Select(gateway => gateway.Address.ToString()).Order(StringComparer.Ordinal);
        return $"{iface.Id}|{iface.OperationalStatus}|{string.Join(',', addresses)}|{string.Join(',', gateways)}";
    }

    private string? ReadAutoPickUplinkState()
    {
        try
        {
            var tunName = ConfigGenerator.GetTunInterfaceName(_settings.Tun);
            return string.Join('\n', AutoPickInterfaces()
                .Where(iface => !string.Equals(iface.Name, tunName, StringComparison.OrdinalIgnoreCase))
                .Select(iface => $"{iface.Name}|{iface.ReadState()}")
                .Order(StringComparer.Ordinal));
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException) { return null; }
    }

    internal void ObserveAutoPickNetworkChange()
    {
        // NetworkChange does not identify the changed interface. Compare the remaining
        // interfaces so adding and removing our TUN during startup does not retire probes.
        lock (_autoPickNetworkGate)
        {
            var current = ReadAutoPickUplinkState();
            if (current != null && current == _autoPickUplinkState) return;
            _autoPickUplinkState = current;
            _cachedWindowsAutoPickUplinkAt = 0;
            ProviderAutoHints.Shared.NetworkChanged();
            Interlocked.Increment(ref _autoPickNetworkGeneration);
        }
        NotifyAutoPickNetworkChanged();
    }

    internal void InvalidateAutoPickNetwork()
    {
        lock (_autoPickNetworkGate)
        {
            _cachedWindowsAutoPickUplinkAt = 0;
            ProviderAutoHints.Shared.NetworkChanged();
            Interlocked.Increment(ref _autoPickNetworkGeneration);
        }
        NotifyAutoPickNetworkChanged();
    }

    private void NotifyAutoPickNetworkChanged() =>
        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed) RaiseSimpleHomeProps();
        });

    // The worker may check admission while the editor is replacing its collections.
    // Publish only immutable route identities, never the UI rows or their mutable feeds.
    private volatile AutomaticExitRoutes _automaticExitRoutes = new([]);

    private void RefreshAutomaticExitRoutes() =>
        _automaticExitRoutes = new(Subscriptions.Select(view => view.ToEntry()));

    private bool CanUseAutomaticExit(AutomaticExitRoutes.Route candidate)
    {
        if (_disposed || _automaticExitRoutes.Find(candidate.FeedId, candidate.RowKey) is not { } current ||
            !candidate.Matches(current)) return false;
        var journal = RejectionJournal;
        return IsAutoPickCacheAvailable(journal, candidate.Cache) &&
            (candidate.Cache == current.Cache || IsAutoPickCacheAvailable(journal, current.Cache));
    }

    private (string Url, DateTimeOffset? Generation)? AutoPickCache(ServerViewModel row, AutomaticExitRoutes? saved = null)
    {
        if (row.SubscriptionId is not { } id) return null;
        var key = SubscriptionEntry.RowKey(row.SourceEntry);
        var shown = _automaticExitRoutes.Find(id, key);
        saved ??= new AutomaticExitRoutes(_settings.App.Subscriptions, row.SourceEntry.Name);
        var current = saved.Find(id, key);
        if (shown == null || current == null || !shown.Matches(current) || !current.Matches(row.SourceEntry) ||
            shown.Cache != current.Cache || Subscriptions.Where(view => view.Id == id).Take(2).ToArray() is not [var owner] ||
            !owner.Enabled || owner.UnderlyingEntry.CacheRejected || (owner.Url, owner.LastRefreshedAt) != current.Cache)
            return null;
        return current.Cache;
    }

    private static bool IsAutoPickCacheAvailable(SubscriptionRejectionJournal? journal,
        (string Url, DateTimeOffset? Generation) cache)
    {
        try { return journal?.IsCacheRevoked(cache.Url, cache.Generation) != true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    internal void ConfirmSimpleServer(ServerViewModel row)
    {
        if (row.SubscriptionId is not { } feedId || !SubscriptionServers.Contains(row)) return;
        if (!row.CanSelectInSimpleMode)
        {
            SmpErrorText = row.UnavailableReasonText;
            return;
        }
        ConfirmSimplePreference(new() { FeedId = feedId, RowKey = SubscriptionEntry.RowKey(row.SourceEntry) }, row);
    }

    // Home owns the connection, not the lifetime of the expandable manual list.
    internal async Task ConnectAutomaticallyAsync()
    {
        if (!CanConfirmSimplePreference() || IsConnected || SimpleConnectRefreshPending) return;
        var row = SelectedSubscriptionServer;
        if (row == null || !SubscriptionServerPreference.CanAutoSelect(row.SourceEntry))
            row = SubscriptionServers.FirstOrDefault(item => SubscriptionServerPreference.CanAutoSelect(item.SourceEntry));
        if (row?.SubscriptionId is not { } feedId) return;

        // Save the mode even when offline. The saved row is a hint, never proof of connectivity.
        var automatic = new SubscriptionServerPreference
        {
            Automatic = true, FeedId = feedId, RowKey = SubscriptionEntry.RowKey(row.SourceEntry)
        };
        if (!ConfirmSimplePreference(automatic, row)) return;
        await PrepareSubscriptionConnectionAsync(useSimpleInput: false, manualConnect: false);
    }

    internal async Task<(ServerViewModel Row, int LatencyMs)?> ConfirmVerifiedServerAsync(CancellationToken cancellation)
    {
        if (!CanConfirmSimplePreference() || _categoryProbeCts != null) return null;
        // A new scan supersedes the previous measurement even when no server replies.
        _autoPickResult = null;
        WatchAutoPickNetwork();
        var network = Interlocked.Read(ref _autoPickNetworkGeneration);
        var requiresUplink = OperatingSystem.IsWindows() && (IsConnected || _engine.HasActiveTunnel) && CategoryProbe == null;
        var uplink = requiresUplink ? ReadWindowsAutoPickUplink(forceRefresh: true) : null;
        if (requiresUplink && uplink == null) return null;
        var journal = RejectionJournal;
        var caches = new Dictionary<VlessServerEntry, (string Url, DateTimeOffset? Generation)>(ReferenceEqualityComparer.Instance);
        var saved = new AutomaticExitRoutes(_settings.App.Subscriptions);
        var rows = SubscriptionServers.Where(row => SubscriptionServerPreference.CanAutoSelect(row.SourceEntry) &&
            AutoPickCache(row, saved) is { } cache && IsAutoPickCacheAvailable(journal, cache) &&
            caches.TryAdd(row.SourceEntry, cache)).ToList();
        if (rows.Count == 0) return null;

        var unchanged = CaptureSimpleChoice(out _);
        var revision = _routingSettingsRevision;
        var generation = _connectionGeneration;
        var connected = IsConnected;
        var intent = ConnectionIntent.Normalize(_settings.App.ConnectionIntent);
        var preferred = intent == ConnectionIntent.General ? null : SelectedSubscriptionServer?.SourceEntry;
        var ordered = rows.Select(row => row.SourceEntry)
            .OrderByDescending(row => ProviderAutoHints.Shared.Priority(caches[row], row)).ToList();
        var winner = await VerifyServerCandidatesAsync(ordered, _settings.Dns.LocalDns,
            cancellation, entry => IsCurrentAutoPickNetwork(network, uplink) &&
                IsAutoPickCacheAvailable(journal, caches[entry]), outboundInterface: uplink?.Name,
            rank: results => ConnectionIntentScorer.PickRegisteredServer(results, intent, preferred),
            perCandidateLimit: TimeSpan.FromSeconds(6));
        if (winner is not { LatencyMs: > 0 } verified || cancellation.IsCancellationRequested || !CanConfirmSimplePreference() ||
            generation != _connectionGeneration || connected != IsConnected || revision != _routingSettingsRevision || !unchanged()) return null;

        var row = rows.FirstOrDefault(row => ReferenceEquals(row.SourceEntry, verified.Server));
        if (row?.SubscriptionId is not { } feedId || !SubscriptionServers.Contains(row) ||
            AutoPickCache(row) != caches[verified.Server] || !IsAutoPickCacheAvailable(journal, caches[verified.Server])) return null;
        var preference = new SubscriptionServerPreference
        {
            Automatic = true, FeedId = feedId, RowKey = SubscriptionEntry.RowKey(row.SourceEntry),
        };
        var measurement = new AutoPickMeasurement(verified.LatencyMs, intent, network, uplink, Stopwatch.GetTimestamp());
        return ConfirmSimplePreference(preference, row, measurement, cancellation) ? AutoPickResult : null;
    }

    internal async Task ConfirmSimpleCategoryAsync(ProtocolGroup category)
    {
        if (!CanConfirmSimplePreference() || _categoryProbeCts != null) return;
        var rows = GetCategoryRows(category);
        if (rows.Count == 0) return;

        var row = SelectedSubscriptionServer is { } selected && rows.Contains(selected) ? selected : rows[0];
        if (IsConnected)
        {
            var choiceUnchanged = CaptureSimpleChoice(out _, includePresentation: false);
            var revision = _routingSettingsRevision;
            var generation = _connectionGeneration;
            try
            {
                var winner = await VerifyCategoryRowsAsync(rows);
                if (_disposed || !IsConnected || generation != _connectionGeneration ||
                    revision != _routingSettingsRevision || !choiceUnchanged()) return;
                if (winner == null)
                {
                    ShowCategoryVerificationFailure();
                    return;
                }
                ClearCategoryVerificationFailure();
                row = winner;
            }
            catch (OperationCanceledException) { return; }
        }

        ConfirmSimplePreference(SubscriptionServerPreference.InCategory(category), row);
    }

    private bool CanConfirmSimplePreference() =>
        !_disposed && !_isLoadingUI && !SimpleCtaIsConnecting && !_isReconnecting &&
        (IsSimpleMode ? CanPickSimpleSubscriptionServer : IsSubscribeMode);

    private List<ServerViewModel> GetCategoryRows(ProtocolGroup category) =>
        SubscriptionServers.Where(row => row.ProtocolGroup == category &&
            SubscriptionServerPreference.CanAutoSelect(row.SourceEntry)).ToList();

    private async Task<ServerViewModel?> VerifyCategoryRowsAsync(List<ServerViewModel> rows)
    {
        var winner = await PickCategoryServerAsync(rows.Select(row => row.SourceEntry).ToList(), _settings.Dns.LocalDns);
        return rows.FirstOrDefault(row => ReferenceEquals(row.SourceEntry, winner));
    }

    private bool ConfirmSimplePreference(SubscriptionServerPreference preference, ServerViewModel row,
        AutoPickMeasurement? verification = null, CancellationToken cancellation = default)
    {
        if (!CanConfirmSimplePreference() || !SubscriptionServers.Contains(row)) return false;
        var verificationCache = verification.HasValue ? AutoPickCache(row) : null;
        if (verification is { } measured &&
            (cancellation.IsCancellationRequested || !IsCurrentAutoPickNetwork(measured.Network, measured.Uplink) ||
             verificationCache is not { } cache || !IsAutoPickCacheAvailable(RejectionJournal, cache))) return false;
        CancelCategoryVerification();
        // A Home Auto click can apply its own selection, never unrelated queued edits.
        var applyServiceAuto = verification != null && IsSimpleMode && IsServiceManagedVpn &&
            !HasPendingAppChanges && CanApplyAppChanges && OperatingSystem.IsWindows() &&
            ReferenceEquals(_settingsStore, RealSettingsStore.Instance);
        var previousResult = _autoPickResult;
        _autoPickResult = null;

        if (verification == null && IsSimpleMode && !preference.IsAutomatic()) SmpFormExpanded = false;
        if (!AutoSelectBestServer && SimpleServerPreference == preference && ReferenceEquals(SelectedSubscriptionServer, row))
        {
            if (verification is { } existing && verificationCache is { } existingCache)
                _autoPickResult = (row, existingCache, existing);
            RaiseSimpleHomeProps();
            return true;
        }

        var previousSettings = _settings;
        var previousChoice = (IsSubscribeMode, IsVlessMode, AutoSelectBestServer, SelectedSubscriptionServer, SmpInput);
        if (verification != null) _settings = CaptureConnectionSettings();

        IsSubscribeMode = true;
        IsVlessMode = false;
        AutoSelectBestServer = false;
        _settings.App.ConfigMode = "subscribe";
        _settings.App.SubscriptionPreference = preference;
        SetSubscriptionPickerRow(row);

        if (verification is { } verified && verificationCache is { } measuredCache)
        {
            void RestorePreviousChoice()
            {
                _isLoadingUI = true;
                try
                {
                    _settings = previousSettings;
                    (IsSubscribeMode, IsVlessMode, AutoSelectBestServer, SelectedSubscriptionServer, SmpInput) = previousChoice;
                    _autoPickResult = previousResult;
                }
                finally { _isLoadingUI = false; }
                RefreshBackgroundProbeConfigSnapshot();
            }

            bool PublishIfCurrent(Action publish)
            {
                lock (_autoPickNetworkGate)
                {
                    if (cancellation.IsCancellationRequested ||
                        !IsCurrentAutoPickNetwork(verified.Network, verified.Uplink) ||
                        !IsAutoPickCacheAvailable(RejectionJournal, measuredCache)) return false;
                    publish();
                    return true;
                }
            }

            try
            {
                if (!TrySaveVerifiedSelection(PublishIfCurrent))
                {
                    RestorePreviousChoice();
                    RaiseSimpleHomeProps();
                    return false;
                }
            }
            catch (Exception ex)
            {
                RestorePreviousChoice();
                _logger.Warning("[Simple] Verified selection save failed ({ErrorType})", ex.GetType().Name);
                SmpErrorText = Strings.ApplyFailed;
                RaiseSimpleHomeProps();
                return false;
            }
            _autoPickResult = (row, measuredCache, verified);
        }

        ClearCategoryVerificationFailure();
        MarkRoutingSettingsChanged();
        RaiseSimpleHomeProps();

        if (IsConnected)
        {
            var label = preference.GetCategory() is { } category ? SimpleCategoryName(category) : row.DisplayName;
            if (applyServiceAuto) _ = ApplyPendingChangesInternalAsync(forceRestart: true, explicitServiceApply: true);
            else if (IsServiceManagedVpn) WarnServiceManagedReconnect(label, selectionSaved: verification != null);
            else _ = ReconnectAsync(label, ReconnectIntent.Subscription, selectionSaved: verification != null,
                verifySelection: verification is { } measuredSelection && verificationCache is { } expectedCache
                    ? snapshot => IsCurrentAutoPickNetwork(measuredSelection.Network, measuredSelection.Uplink) &&
                        SubscriptionServerPreference.For(snapshot.App) == preference &&
                        snapshot.App.Subscriptions.Any(feed => feed.Enabled && feed.Id == preference.FeedId &&
                            (feed.Url, feed.LastRefreshedAt) == expectedCache)
                    : null);
            return true;
        }

        if (verification != null) return true;
        try { SaveSettings(); return true; }
        catch (Exception ex)
        {
            _logger.Warning("[Simple] Server selection save failed ({ErrorType})", ex.GetType().Name);
            SmpErrorText = Strings.ApplyFailed;
            return false;
        }
    }

    private void SetSubscriptionPickerRow(ServerViewModel row)
    {
        _updatingServerPickerSelection = true;
        try { SelectedSubscriptionServer = row; }
        finally { _updatingServerPickerSelection = false; }

        if (Subscriptions.FirstOrDefault(feed => feed.Id == row.SubscriptionId) is { } source)
            SmpInput = source.Url;
    }

    internal static string SimpleCategoryName(ProtocolGroup group) => ProtocolGroups.Name(group);

    internal bool CanPickSimpleSubscriptionServer =>
        IsSubscribeConfig(_settings.App.ConfigMode);

    internal void OpenSimpleApplicationRules()
    {
        if (!IsSimpleMode) return;
        IsSubscribeMode = CanPickSimpleSubscriptionServer;
        IsVlessMode = string.Equals(_settings.App.ConfigMode, "generated", StringComparison.OrdinalIgnoreCase);
        SelectedTabIndex = 3;
        ToggleUiMode();
    }

    // Only the command that raised IsConnecting may release it after pre-flight.
    private int? _simplePreparationGeneration;
    private CancellationTokenSource? _categoryProbeCts;
    private static readonly TimeSpan PreConnectRefreshTimeout = TimeSpan.FromSeconds(4);

    internal Func<IReadOnlyList<VlessServerEntry>, TimeSpan, Task<List<ServerLiveness>>>? SimpleProbe { get; set; }
    internal Func<VlessServerEntry, string?, CancellationToken, Task<DeepVerifyResult>>? CategoryProbe { get; set; }
    internal Func<AppSettings, CancellationToken, bool,
        Task<(Task StartTask, Internals.TwoPhaseStartOutcome Outcome)>>? SimpleTunnelStart { get; set; }

    // The verified pick's admission gate for the start currently in flight. The guarded engine
    // re-checks the same gate at its final launch admission; regressions drive it through here.
    internal Internals.VerifiedLaunchAdmission? PendingVerifiedLaunch { get; private set; }

    private bool IsCurrentConnectionPreparation(int generation) =>
        !_disposed && IsConnecting && !IsConnected && !IsApplying && !_isReconnecting
        && generation == _connectionGeneration;

    [RelayCommand]
    private Task SmpToggleConnectAsync() => PrepareSubscriptionConnectionAsync(useSimpleInput: true);

    private async Task PrepareSubscriptionConnectionAsync(bool useSimpleInput, bool manualConnect = true)
    {
        if (SimpleCtaIsConnecting || _isReconnecting) return;

        if (IsConnected)
        {
            await ToggleConnectionAsync();
            return;
        }

        if (SimpleConnectRefreshPending) return;
        if (_engine.HasActiveTunnel)
        {
            AdoptRunningEngine();
            return;
        }

        var reportAttempt = manualConnect ? BeginConnectionReportAttempt() : null;
        // One Connect click owns one exclusion set, one completed-probe ledger, one cancel scope and one retry loop.
        using var connectCts = new CancellationTokenSource();
        _simpleConnectCts = connectCts;
        IsSimpleConnectActive = true;
        var failedOutbounds = new HashSet<string>(StringComparer.Ordinal);
        var probes = new AutoPickProbeLedger();
        string? pendingFailure = null;
        string pendingFailureCode = "phase-b-timeout";
        try
        {
            while (!connectCts.IsCancellationRequested &&
                await PrepareSubscriptionConnectionAttemptAsync(useSimpleInput, failedOutbounds, probes, connectCts.Token, reportAttempt) is { } retry)
            {
                pendingFailure = retry.FailureId;
                pendingFailureCode = retry.FailureCode;
                if (!retry.CanContinue()) break;
            }
            if (connectCts.IsCancellationRequested)
            {
                if (pendingFailure != null)
                    CompleteManualRollbackFailure(pendingFailure,
                        new ConnectionAttemptAssessment(ConnectionFailureCategory.UserCancelled, "user-cancelled"));
                if (!_disposed && !IsConnected && !SmpStopUnconfirmed)
                {
                    SmpErrorText = string.Empty;
                    StatusText = Strings.NotConnected;
                }
                return;
            }

            if (IsConnected)
            {
                if (pendingFailure != null && _manualRollbackAttempt?.Id == pendingFailure)
                    _manualRollbackAttempt = null;
                return;
            }

            if (pendingFailure != null)
                CompleteManualRollbackFailure(pendingFailure,
                    new ConnectionAttemptAssessment(ConnectionFailureCategory.Technical, pendingFailureCode));
        }
        finally
        {
            DropConnectionReportAttempt(reportAttempt);
            if (ReferenceEquals(_simpleConnectCts, connectCts)) _simpleConnectCts = null;
            IsSimpleConnectActive = false;
        }
    }

    private async Task<(Func<bool> CanContinue, string? FailureId, string FailureCode)?> PrepareSubscriptionConnectionAttemptAsync(
        bool useSimpleInput, HashSet<string> failedOutbounds, AutoPickProbeLedger probes, CancellationToken cancelToken,
        ManualReportAttempt? reportAttempt = null)
    {
        var retrying = failedOutbounds.Count > 0;
        if (IsConnecting || IsApplying || _isReconnecting || cancelToken.IsCancellationRequested) return null;

        if (IsConnected) return null;

        SmpErrorText = string.Empty;
        _smpChoiceNote = null;

        if (SimpleConnectRefreshPending) return null;
        if (_engine.HasActiveTunnel) return null;
        IsConnecting = true;
        var generation = _connectionGeneration;
        _simplePreparationGeneration = generation;
        var input = SmpInput;
        var editorInput = input;
        var revision = _routingSettingsRevision;
        Func<bool>? choiceUnchanged = null;
        SubscriptionCacheUpdate.RejectionScope? rejections = null;
        bool Preparing() => !cancelToken.IsCancellationRequested && IsCurrentConnectionPreparation(generation);
        void FailPreparation(string message)
        {
            SmpErrorText = message;
            StatusText = message;
        }
        try
        {
            var kind = useSimpleInput ? SimpleInputDetector.Classify(input) : SmpInputKind.Invalid;
            var refresh = false;
            if (kind == SmpInputKind.ServerUri)
            {
                if (!TryApplyVless(input.Trim())) return null;
            }
            else if (kind == SmpInputKind.SubscriptionUrl)
            {
                if (SuperStrictMode && SimpleConnectPolicy.DecideSubscriptionInput(input, _settings.App.Subscriptions)
                    is SubscriptionInputAction.Replace or SubscriptionInputAction.KeepAndRefresh)
                {
                    FailPreparation(IsRussian
                        ? "Нет сохранённых серверов для этой подписки. Подключите VPN по ссылке сервера и обновите подписку."
                        : "No cached servers for this subscription. Connect using a server link and refresh the subscription over VPN.");
                    return null;
                }
                var action = ApplySimpleSubscriptionInput(input);
                if (action == SubscriptionInputAction.Disabled)
                {
                    FailPreparation(SubscriptionDisabledMessage);
                    return null;
                }
                refresh = action != SubscriptionInputAction.KeepCached;
            }
            if (RejectRetiredDesktopSelection(_settings)) return null;

            if (kind == SmpInputKind.Invalid && !(UsesCustomProfile && HasCustomProfile) &&
                _settings.Vless.Servers is not { Count: > 0 } &&
                _settings.App.Subscriptions?.Any(s => s.Enabled && s.Servers.Count > 0) != true)
            {
                if (SimpleServerPreference != null)
                {
                    FailPreparation(Core.Localization.Strings.SmpSelectionUnavailable);
                    return null;
                }
                FailPreparation(IsRussian
                    ? "Вставь ссылку (vless:// / vmess:// / trusttunnel:// / mieru://) или URL подписки (http:// / https://)."
                    : "Paste a server link (vless:// / vmess:// / trusttunnel:// / mieru://) or a subscription URL (http:// / https://).");
                return null;
            }

            // A generated-mode home connect has no subscription URL input to refresh. Fetch the
            // single enabled registration once so a rotated imported DNSTT grant is current.
            // This also covers a retained dnstt:// link, which may be a stale copy of an owned
            // grant: Capture returns null for a genuinely manual or different row.
            var blocked = await RefreshGeneratedDnsttSelectionAsync(generation, cancelToken);
            if (!Preparing()) return null;
            if (blocked != null)
            {
                FailPreparation(blocked);
                return null;
            }

            if ((useSimpleInput || IsSimpleMode && AutoPickSelected) && IsSplitTunnel)
                EnsureSimpleSplitProfile();
            var scoped = SimpleServerPreference != null;
            // Saving the editor drops the legacy subscription fields. Keep their pre-request provenance.
            rejections = new(_settings.App, Subscriptions.Select(row => row.ToEntry()));
            SaveSettingsFromControls(preserveConfigMode: scoped);
            var submitted = CaptureConnectionSettings();
            if (RejectRetiredDesktopSelection(submitted)) return null;
            (string Url, DateTimeOffset? Generation)? FeedCacheOf(string? feedId) =>
                submitted.App.Subscriptions.FirstOrDefault(feed =>
                    feed.Id == feedId && feed.Enabled && feed.Servers.Any(VlessServersResolver.IsUsableRow)) is { } feed
                    ? (feed.Url, feed.LastRefreshedAt)
                    : null;
            RejectionJournal?.RetireRevokedCaches(submitted);
            revision = _routingSettingsRevision;
            choiceUnchanged = CaptureSimpleChoice(out editorInput, includePresentation: !scoped);
            var selectedSource = submitted.App.Subscriptions.FirstOrDefault(s => s.Enabled && s.Id == submitted.App.ActiveSubscriptionId);
            if (kind == SmpInputKind.SubscriptionUrl && !SimpleConnectPolicy.SameUrl(selectedSource?.Url, input))
                selectedSource = submitted.App.Subscriptions.FirstOrDefault(s => s.Enabled && SimpleConnectPolicy.SameUrl(s.Url, input));
            var sameRegistration = selectedSource?.Id == submitted.App.ActiveSubscriptionId;
            var selectedName = sameRegistration ? submitted.App.ActiveSubscriptionServer : null;
            var selectedKey = sameRegistration ? submitted.App.ActiveSubscriptionRow : null;
            var previous = selectedSource?.FindExactRow(selectedName, selectedKey);
            var previousRoute = previous == null ? null : SubscriptionEntry.RouteKey(previous, selectedSource!.Servers);

            var isSubscribe = IsSubscribeConfig(submitted.App.ConfigMode);
            var liveRows = Subscriptions.Where(s => s.Enabled && !string.IsNullOrWhiteSpace(s.Url)).ToList();
            var rows = submitted.App.Subscriptions.Where(s => s.Enabled && !string.IsNullOrWhiteSpace(s.Url))
                .Select(s => new SubscriptionViewModel(s)).ToList();
            var bestEffortRefresh = !submitted.App.SuperStrictMode && !refresh && !retrying && useSimpleInput && isSubscribe && AutoPickResult == null &&
                rows.Count > 0 && !liveRows.Any(r => r.IsRefreshing);
            if (refresh || bestEffortRefresh)
            {
                StatusText = Strings.Syncing;
                foreach (var row in liveRows) row.IsRefreshing = true;
                NotifySubscriptionRefreshState();
                var published = false;
                string? rejectedOption = null;
                SubscriptionChainSelection? previousChain = null;
                try
                {
                    using var refreshCts = CancellationTokenSource.CreateLinkedTokenSource(cancelToken);
                    if (bestEffortRefresh) refreshCts.CancelAfter(PreConnectRefreshTimeout);
                    SubscriptionCacheUpdate[]? updates = null;
                    try
                    {
                        updates = await FetchSubscriptionRowsAsync(rows, refreshCts.Token, rejections);
                    }
                    catch (OperationCanceledException) when (refreshCts.IsCancellationRequested)
                    {
                        updates = null;
                    }
                    if (!Preparing()) return null;
                    if (refreshCts.IsCancellationRequested) updates = null;
                    rejectedOption = updates?.Select(update => update.RejectedOption).FirstOrDefault(option => option != null)
                        ?? rejections.RejectedOption;
                    if (rejectedOption != null) previousChain = SubscriptionChainSelection.Capture(submitted.App);
                    if (refresh)
                    {
                        if (updates == null || !PublishSubscriptionRows(rows, updates, rejections, submitted).Accepted)
                        {
                            FailPreparation(rejectedOption == null ? Strings.SyncEmpty : Core.Localization.Strings.UnsupportedServerOption(rejectedOption));
                            return null;
                        }
                        published = true;
                    }
                    else if (updates != null && (rejectedOption != null || updates.Any(u => !u.Failed)) &&
                             PublishSubscriptionRows(rows, updates, rejections, submitted).Accepted)
                    {
                        published = true;
                    }
                    else
                    {
                        _logger.Information("[SmartConnect] Pre-connect subscription refresh unavailable; continuing with cached servers");
                    }
                }
                finally
                {
                    foreach (var row in liveRows) row.IsRefreshing = false;
                    NotifySubscriptionRefreshState();
                }
                if (!Preparing()) return null;
                if (rejectedOption != null && !choiceUnchanged()) return null;
                if (published && choiceUnchanged())
                {
                    rejections.Retire(submitted, submitted.App.Subscriptions);
                    if (rejections.RejectedProjection() is { } previousCache)
                        previousCache.RemoveMirrors(submitted.Vless, rejections.RetainedProjection(submitted.App, submitted.App.Subscriptions));
                    PublishSimpleRefresh(submitted, liveRows, rows, rejections);
                    rejections = null;
                    choiceUnchanged = CaptureSimpleChoice(out editorInput, includePresentation: !scoped);
                }
                if (rejectedOption != null && (!published ||
                    !submitted.App.Subscriptions.Any(feed => feed.Enabled &&
                        feed.Servers.Any(row => !row.IsTurnRelay && VlessServersResolver.IsUsableRow(row))) ||
                    VlessSecurityOptions.IsRejection(rejectedOption) &&
                        SubscriptionServerPreference.For(submitted.App) is { } pin && pin.Preferred(submitted.App) == null ||
                    previousChain != null && previousChain.Match(
                        submitted.App.Subscriptions.FirstOrDefault(feed => feed.Id == previousChain.FeedId),
                        submitted.App.Subscriptions.Where(feed => feed.Enabled).SelectMany(feed => feed.Servers)) == null))
                {
                    FailPreparation(Core.Localization.Strings.UnsupportedServerOption(rejectedOption));
                    return null;
                }
            }

            bool RejectRevokedCache()
            {
                if (RejectionJournal?.RetireRevokedCaches(submitted) != true) return false;
                RefreshBackgroundProbeConfigSnapshot();
                FailPreparation(Core.Localization.Strings.UnsupportedServerOption("previously rejected subscription cache"));
                return true;
            }
            if (RejectRevokedCache()) return null;

            VlessServerEntry? verifiedForStart = null;
            VerifiedHomePick? newlyVerified = null;
            Internals.VerifiedLaunchAdmission? verifiedLaunch = null;
            if (isSubscribe)
            {
                if (RejectRetiredDesktopSelection(submitted)) return null;
                var preference = SubscriptionServerPreference.For(submitted.App);
                var automatic = preference?.IsAutomatic() == true;
                var candidates = preference != null
                    ? preference.Candidates(submitted.App.Subscriptions).Select(row => row.Server).ToList()
                    : submitted.App.Subscriptions.Where(s => s.Enabled).SelectMany(s => s.Servers)
                        .Where(row => !row.IsRetiredDnsTunnel()).ToList();
                if (submitted.App.SuperStrictMode)
                    candidates.RemoveAll(row => !VlessServersResolver.IsUsableRow(row) ||
                        automatic && failedOutbounds.Contains(SubscriptionEntry.AutoSelectOutboundKey(row)));
                if (candidates.Count == 0)
                {
                    if (retrying && Preparing() && revision == _routingSettingsRevision && choiceUnchanged())
                        FinishFailedConnectionReport(reportAttempt, cancelToken);
                    FailPreparation(retrying ? Core.Localization.Strings.SmpAutoPickPoolExhausted :
                        VlessServersResolver.HasRejectedSubscriptionCache(submitted.App) ?
                            Core.Localization.Strings.UnsupportedServerOption("previously rejected subscription cache") :
                        automatic ? Core.Localization.Strings.SmpAutoPickFailed :
                        preference == null ? Strings.SyncEmpty : Core.Localization.Strings.SmpSelectionUnavailable);
                    return null;
                }

                var preferred = preference != null
                    ? preference.Preferred(submitted.App)?.Server
                    : SubscriptionRefreshDiff.FindRegisteredServer(selectedSource, candidates,
                        selectedName, selectedKey, previous, previousRoute);
                if (preference == null && preferred == null && SubscriptionChainSelection.RequiresMatchingSuccessor(previous))
                {
                    FailPreparation(Strings.SyncEmpty);
                    return null;
                }
                if (preferred?.IsTurnRelay != false)
                    preferred = candidates.FirstOrDefault(row => !row.IsTurnRelay);
                if (preferred == null)
                {
                    FailPreparation(Strings.SmpTurnRelayChainRequired);
                    return null;
                }
                // A legacy Auto pool has no scoped choice. Admit it to the same
                // verification and retry path, keeping dedicated routes intact.
                var legacyAuto = preference == null && submitted.Vless.AutoSelectBestServer &&
                    !SubscriptionChainSelection.RequiresMatchingSuccessor(preferred) &&
                    SubscriptionServerPreference.CanAutoSelect(preferred);
                automatic |= legacyAuto;
                if (legacyAuto && submitted.App.SuperStrictMode)
                {
                    candidates.RemoveAll(row => !SubscriptionServerPreference.CanAutoSelect(row) ||
                        failedOutbounds.Contains(SubscriptionEntry.AutoSelectOutboundKey(row)));
                    if (candidates.Count == 0)
                    {
                        FailPreparation(Core.Localization.Strings.SmpAutoPickPoolExhausted);
                        return null;
                    }
                }
                StatusText = IsRussian ? "Подбираем рабочий сервер…" : "Finding a working server…";
                VlessServerEntry? chosen = preferred;
                if (submitted.App.SuperStrictMode)
                {
                    // The disconnected firewall forbids direct probes. Check each automatic
                    // candidate through the guarded tunnel, with the same per-click exclusions.
                    if (automatic)
                    {
                        // Only order the existing guarded attempts. Never open a direct probe here.
                        var priorities = ProviderAutoHints.Shared.Priorities(submitted.App.Subscriptions);
                        chosen = candidates.OrderByDescending(row => row.DirectIpv6 != null && ReferenceEquals(row, preferred))
                            .ThenByDescending(row => priorities.GetValueOrDefault(row))
                            .ThenByDescending(row => ReferenceEquals(row, preferred)).First();
                        verifiedForStart = chosen;
                    }
                    else if (!candidates.Contains(preferred))
                    {
                        FailPreparation(Core.Localization.Strings.SmpSelectionUnavailable);
                        return null;
                    }
                    submitted.Vless.AutoSelectBestServer = false;
                }
                else if (preference?.CategoryName != null)
                    chosen = await PickCategoryServerAsync(candidates, submitted.Dns.LocalDns, cancelToken);
                // A direct probe of an exit cannot judge the selected route through its required hop.
                else if (automatic || preference == null && !SubscriptionChainSelection.RequiresMatchingSuccessor(preferred))
                {
                    bool CanUseVerification() => Preparing() && revision == _routingSettingsRevision && choiceUnchanged();
                    var cachedMeasurement = _autoPickResult;
                    var verified = !retrying && preference != null && automatic && CanUseVerification() && AutoPickResult != null &&
                        cachedMeasurement is not null &&
                        preference.Preferred(submitted.App) is { } cachedRow &&
                        cachedRow.Feed.Id == preference.FeedId &&
                        SubscriptionEntry.RowKey(cachedRow.Server) == preference.RowKey
                            ? cachedRow.Server
                            : null;
                    var verificationInterrupted = false;
                    if (verified == null && (useSimpleInput || automatic) && CanUseVerification())
                    {
                        WatchAutoPickNetwork();
                        var network = Interlocked.Read(ref _autoPickNetworkGeneration);
                        newlyVerified = await PickVerifiedHomeServerAsync(
                            submitted, preferred, automatic, CanUseVerification, failedOutbounds, network, probes, cancelToken);
                        if (cancelToken.IsCancellationRequested) return null;
                        verificationInterrupted = !IsCurrentAutoPickNetwork(network, null);
                        if (!verificationInterrupted) verified = newlyVerified?.Server;
                    }
                    if (cancelToken.IsCancellationRequested || !Preparing() || RejectRevokedCache()) return null;
                    if (retrying && !CanUseVerification())
                    {
                        FailPreparation(Core.Localization.Strings.SmpAutoPickInterrupted);
                        return null;
                    }
                    if (verified != null)
                    {
                        chosen = verifiedForStart = verified;
                        // Use this click's verified exit. Keep the user's runtime auto-select setting on disk.
                        submitted.Vless.AutoSelectBestServer = false;
                        // The guarded engine start re-checks this at its final launch admission, after
                        // cold-start cleanup or macOS privilege setup may have awaited.
                        verifiedLaunch = newlyVerified is { } fresh
                            ? new Internals.VerifiedLaunchAdmission(() =>
                                IsCurrentAutoPickNetwork(fresh.Network, null) &&
                                IsAutoPickCacheAvailable(RejectionJournal, fresh.Cache))
                            : cachedMeasurement is { } cachedPick
                                ? new Internals.VerifiedLaunchAdmission(() =>
                                    IsCurrentAutoPickNetwork(cachedPick.Measurement.Network, cachedPick.Measurement.Uplink) &&
                                    FeedCacheOf(cachedPick.Row.SubscriptionId) == cachedPick.Cache &&
                                    IsAutoPickCacheAvailable(RejectionJournal, cachedPick.Cache))
                                : null;
                    }
                    else if (automatic || retrying)
                    {
                        if (CanUseVerification())
                        {
                            if (retrying && !verificationInterrupted)
                                FinishFailedConnectionReport(reportAttempt, cancelToken);
                            FailPreparation(verificationInterrupted ? Core.Localization.Strings.SmpAutoPickInterrupted :
                                retrying ? Core.Localization.Strings.SmpAutoPickPoolExhausted :
                                Core.Localization.Strings.SmpAutoPickFailed);
                        }
                        return null;
                    }
                    else
                        chosen = await PickSimpleServerAsync(
                            candidates.Where(server => server.Dnstt == null && !server.IsTurnRelay).ToList(),
                            preferred, submitted.App.ConnectionIntent, Preparing, cancelToken);
                }
                if (!Preparing() || preference != SimpleServerPreference ||
                    ((preference != null || legacyAuto) && (revision != _routingSettingsRevision || !choiceUnchanged()))) return null;
                if (RejectRevokedCache()) return null;
                if (chosen == null)
                {
                    if (preference?.CategoryName != null) ShowCategoryVerificationFailure();
                    else FailPreparation(IsRussian
                        ? "Все серверы недоступны — проверь подписку или интернет."
                        : "All servers are unreachable — check your subscription or internet.");
                    return null;
                }

                var source = selectedSource != null && selectedSource.Servers.Contains(chosen)
                    ? selectedSource : submitted.App.Subscriptions.First(s => s.Enabled && s.Servers.Contains(chosen));
                if (Subscriptions.Any(s => !s.Enabled && s.Id == source.Id))
                {
                    FailPreparation(SubscriptionDisabledMessage);
                    return null;
                }
                if (chosen.IsTurnRelay)
                {
                    FailPreparation(Strings.SmpTurnRelayChainRequired);
                    return null;
                }
                if ((chosen.Dnstt != null || !string.IsNullOrEmpty(chosen.DetourVia)) &&
                    new SubscriptionChainSelection(source.Id, source.Url, chosen, SubscriptionEntry.RouteKey(chosen, source.Servers))
                        .Match(source, submitted.App.Subscriptions.Where(feed => feed.Enabled).SelectMany(feed => feed.Servers)) != chosen)
                {
                    FailPreparation(Strings.SyncEmpty);
                    return null;
                }
                var rowKey = SubscriptionEntry.RowKey(chosen);
                submitted.App.ActiveSubscriptionId = source.Id;
                submitted.App.ActiveSubscriptionRow = rowKey;
                submitted.App.ActiveSubscriptionSuggested = preference == null && !automatic && chosen.Awg != null;
                submitted.App.ActiveSubscriptionServer = submitted.Vless.ActiveServer = chosen.Name;
                var automaticPreference = automatic
                    ? new SubscriptionServerPreference { Automatic = true, FeedId = source.Id, RowKey = rowKey }
                    : null;
                if (automaticPreference != null) submitted.App.SubscriptionPreference = automaticPreference;
                VlessServersResolver.Resolve(submitted);
                if (choiceUnchanged())
                {
                    var winner = SubscriptionServers.FirstOrDefault(row => row.SubscriptionId == source.Id &&
                        row.Name == chosen.Name && SubscriptionEntry.RowKey(row.SourceEntry) == rowKey);
                    if (winner != null)
                    {
                        if (legacyAuto) AutoSelectBestServer = false;
                        ApplySmartConnectSelection(chosen, winner, automaticPreference);
                        if (automatic && newlyVerified is { } pick &&
                            IsCurrentAutoPickNetwork(pick.Network, null) &&
                            AutoPickCache(winner) == pick.Cache &&
                            IsAutoPickCacheAvailable(RejectionJournal, pick.Cache))
                        {
                            _autoPickResult = (winner, pick.Cache,
                                new AutoPickMeasurement(pick.LatencyMs, ConnectionIntent.Normalize(submitted.App.ConnectionIntent),
                                    pick.Network, null, Stopwatch.GetTimestamp()));
                            RaiseSimpleHomeProps();
                        }
                    }
                    if (ConnectionIntent.Normalize(submitted.App.ConnectionIntent) != ConnectionIntent.General)
                        StatusText = $"{ConnectionIntentStatusText} -> {chosen.Name}";
                    choiceUnchanged = CaptureSimpleChoice(out editorInput, includePresentation: !scoped);
                }
            }

            if (cancelToken.IsCancellationRequested || !Preparing()) return null;
            IsConnecting = false;
            var usedMeasurement = _autoPickResult;
            var canRetryPhaseB = verifiedForStart != null;
            Internals.TwoPhaseStartOutcome? outcome;
            PendingVerifiedLaunch = verifiedLaunch;
            try
            {
                outcome = await ToggleConnectionCoreAsync(submitted, cancellationToken: cancelToken, manual: true, deferPhaseBFailure: canRetryPhaseB,
                    verifiedLaunch: verifiedLaunch, callerOwnsRetrySelection: canRetryPhaseB, reportAttempt: reportAttempt);
            }
            finally { PendingVerifiedLaunch = null; }
            if (!IsConnected && usedMeasurement != null && _autoPickResult == usedMeasurement)
            {
                _autoPickResult = null;
                RaiseSimpleHomeProps();
            }
            if (cancelToken.IsCancellationRequested) return null;
            if (canRetryPhaseB && outcome is (Internals.TwoPhaseStartOutcome.PhaseBTimeout or
                Internals.TwoPhaseStartOutcome.SelectedOutboundRejected))
            {
                var rejectedBeforeLaunch = outcome == Internals.TwoPhaseStartOutcome.SelectedOutboundRejected;
                var failureCode = rejectedBeforeLaunch ? "pre-start-check-failed" : "phase-b-timeout";
                var expectedChoice = choiceUnchanged;
                bool CanContinue() =>
                    !_disposed && !IsConnecting && !IsApplying && !IsConnected && !_isReconnecting && !_engine.HasActiveTunnel &&
                    !cancelToken.IsCancellationRequested &&
                    revision == _routingSettingsRevision && expectedChoice?.Invoke() == true;
                if (CanContinue() && failedOutbounds.Add(SubscriptionEntry.AutoSelectOutboundKey(verifiedForStart!)))
                {
                    _logger.Information("[SmartConnect] Verified route failed ({Outcome}); checking an alternative", outcome);
                    choiceUnchanged = null;
                    return (CanContinue, _manualRollbackAttempt?.Id, failureCode);
                }
                CompleteManualRollbackFailure(_manualRollbackAttempt?.Id,
                    new ConnectionAttemptAssessment(ConnectionFailureCategory.Technical, failureCode));
                FailPreparation(rejectedBeforeLaunch ? Strings.FailedStartVpn : Strings.StartTimeoutPhaseB);
            }
        }
        catch (OperationCanceledException) when (cancelToken.IsCancellationRequested || !Preparing()) { }
        catch (UnsupportedServerOptionException ex)
        {
            if (Preparing()) FailPreparation(Core.Localization.Strings.UnsupportedServerOption(ex.Option));
        }
        finally
        {
            if (rejections != null) ApplyDesktopSubscriptionRejections(rejections);
            if (_simplePreparationGeneration == generation) IsConnecting = false;
            if (!_disposed && choiceUnchanged != null && (revision != _routingSettingsRevision || !choiceUnchanged()))
            {
                if (useSimpleInput && SmpInput != editorInput && (IsSimpleMode ||
                    (IsSubscribeMode && SimpleInputDetector.Classify(SmpInput) == SmpInputKind.SubscriptionUrl) ||
                    (IsVlessMode && SimpleInputDetector.Classify(SmpInput) == SmpInputKind.ServerUri)))
                    ApplyPendingSimpleInput();
                SaveSettingsFromControls(preserveConfigMode: SimpleServerPreference != null);
                HasPendingAppChanges = true;
            }
        }
        return null;
    }

    private void PublishSimpleRefresh(AppSettings submitted, List<SubscriptionViewModel> liveRows,
        List<SubscriptionViewModel> rows, SubscriptionCacheUpdate.RejectionScope rejections)
    {
        // The editor and the engine must not share mutable servers after publishing the cache.
        _settings.App.SubscriptionPreference = submitted.App.SubscriptionPreference;
        var caches = VpnEngine.CopySessionSettings(submitted).App.Subscriptions
            .Where(s => s.Enabled && !string.IsNullOrWhiteSpace(s.Url));
        foreach (var live in liveRows)
        {
            var refreshed = rows.First(s => s.Id == live.Id && s.Url == live.Url);
            var cache = caches.First(s => s.Id == live.Id && s.Url == live.Url);
            live.UnderlyingEntry.Servers = cache.Servers;
            live.UnderlyingEntry.UserInfo = cache.UserInfo;
            live.UnderlyingEntry.CacheRejected = cache.CacheRejected;
            live.LastRefreshedAt = refreshed.LastRefreshedAt;
            live.LastServerCount = cache.LastServerCount;
            live.LastRefreshFailed = refreshed.LastRefreshFailed || rejections.Revokes(cache);
        }
        ApplyDesktopSubscriptionRejections(rejections);
        RebuildSubscriptionPool();
        SaveSettingsFromControls(preserveConfigMode: SimpleServerPreference != null);
    }

    private async Task<VlessServerEntry?> PickCategoryServerAsync(List<VlessServerEntry> candidates, string? localDns,
        CancellationToken cancellationToken = default) =>
        (await VerifyServerCandidatesAsync(candidates, localDns, cancellationToken))?.Server;

    private int? _homeServerCheckGeneration;
    internal TimeSpan HomeVerifyPreferredLimit { get; set; } = TimeSpan.FromSeconds(5);
    internal TimeSpan HomeVerifyCandidateLimit { get; set; } = TimeSpan.FromSeconds(5);

    private async Task<VerifiedHomePick?> PickVerifiedHomeServerAsync(AppSettings submitted, VlessServerEntry preferred,
        bool automatic, Func<bool> isCurrent, HashSet<string> failedOutbounds, long network, AutoPickProbeLedger probes,
        CancellationToken cancellationToken)
    {
        var journal = RejectionJournal;
        var caches = new Dictionary<VlessServerEntry, (string Url, DateTimeOffset? Generation)>(ReferenceEqualityComparer.Instance);
        foreach (var feed in submitted.App.Subscriptions.Where(feed => feed.Enabled))
        {
            var cache = (feed.Url, feed.LastRefreshedAt);
            if (!IsAutoPickCacheAvailable(journal, cache)) continue;
            foreach (var row in feed.Servers.Where(SubscriptionServerPreference.CanAutoSelect))
            {
                if (failedOutbounds.Contains(SubscriptionEntry.AutoSelectOutboundKey(row))) continue;
                caches.TryAdd(row, cache);
            }
        }
        if (caches.Count == 0) return null;

        bool IsAvailable(VlessServerEntry row) => IsCurrentAutoPickNetwork(network, null) &&
            IsAutoPickCacheAvailable(journal, caches[row]);

        // A completed verdict is reused only while its network generation and feed cache are
        // current. Revocation and refresh both fail this lookup and force a fresh probe.
        DeepVerifyResult? Reuse(VlessServerEntry row) =>
            caches.TryGetValue(row, out var cache) && IsCurrentAutoPickNetwork(network, null) &&
            IsAutoPickCacheAvailable(journal, cache)
                ? probes.TryReuse(row, network, cache)
                : null;
        void Retain(VlessServerEntry row, DeepVerifyResult result)
        {
            if (caches.TryGetValue(row, out var cache)) probes.Record(row, network, cache, result);
        }

        var generation = _connectionGeneration;
        _homeServerCheckGeneration = generation;
        OnPropertyChanged(nameof(SmpHomeSubline));
        try
        {
            var intent = submitted.App.ConnectionIntent;
            var isGeneral = ConnectionIntent.Normalize(intent) == ConnectionIntent.General;
            var remaining = automatic
                ? caches.Keys.OrderByDescending(row => ProviderAutoHints.Shared.Priority(caches[row], row))
                    .ThenByDescending(row => isGeneral && ReferenceEquals(row, preferred)).ToList()
                : caches.Keys.ToList();
            // The saved automatic row wins ties. A stronger candidate gets
            // the same single-probe time budget and must prove connectivity.
            if (isGeneral && caches.ContainsKey(preferred))
            {
                var first = automatic && preferred.DirectIpv6 == null ? remaining[0] : preferred;
                remaining.Remove(first);
                var current = await VerifyServerCandidatesAsync([first], submitted.Dns.LocalDns,
                    cancellationToken, IsAvailable, timeLimit: HomeVerifyPreferredLimit,
                    perCandidateLimit: HomeVerifyPreferredLimit, reuse: Reuse, retain: Retain);
                if (!isCurrent() || cancellationToken.IsCancellationRequested) return null;
                if (current is { } verifiedFirst && IsAvailable(first))
                    return new(first, verifiedFirst.LatencyMs, network, caches[first]);
            }

            var winner = await VerifyServerCandidatesAsync(remaining, submitted.Dns.LocalDns,
                cancellationToken, IsAvailable, timeLimit: Timeout.InfiniteTimeSpan,
                perCandidateLimit: HomeVerifyCandidateLimit,
                stopOnFirstVerified: isGeneral,
                rank: results => ConnectionIntentScorer.PickRegisteredServer(results, intent, preferred),
                reuse: Reuse, retain: Retain);
            return winner is { } verified && isCurrent() && !cancellationToken.IsCancellationRequested && IsAvailable(verified.Server)
                ? new(verified.Server, verified.LatencyMs, network, caches[verified.Server])
                : null;
        }
        catch (OperationCanceledException) { return null; }
        finally
        {
            if (_homeServerCheckGeneration == generation)
            {
                _homeServerCheckGeneration = null;
                OnPropertyChanged(nameof(SmpHomeSubline));
            }
        }
    }

    private async Task<(VlessServerEntry Server, int LatencyMs)?> VerifyServerCandidatesAsync(
        List<VlessServerEntry> candidates, string? localDns, CancellationToken cancellation,
        Func<VlessServerEntry, bool>? isAvailable = null, string? outboundInterface = null,
        TimeSpan? timeLimit = null, Func<IEnumerable<ServerLiveness>, VlessServerEntry?>? rank = null,
        TimeSpan? perCandidateLimit = null, bool stopOnFirstVerified = false,
        Func<VlessServerEntry, DeepVerifyResult?>? reuse = null,
        Action<VlessServerEntry, DeepVerifyResult>? retain = null)
    {
        if (candidates.Count == 0) return null;
        const int concurrency = 2;
        var probe = CategoryProbe;
        if (probe == null)
        {
            var tunName = ConfigGenerator.GetTunInterfaceName(_settings.Tun);
            if (IsConnected && outboundInterface == null)
                outboundInterface = NetworkInterfaceDetector.GetInternetInterfaceName(tunName, _logger);
            if (IsConnected && outboundInterface == null) return null;
            var verifier = new VlessDeepVerifier(_logger) { MaxConcurrency = concurrency };
            probe = (entry, dns, token) => verifier.VerifyForSelectionAsync(entry, dns, outboundInterface, token);
        }

        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(request.Token);
        deadline.CancelAfter(timeLimit ?? TimeSpan.FromSeconds(20));
        var results = new DeepVerifyResult?[candidates.Count];
        var hasReusedVerified = false;
        if (reuse != null)
        {
            for (var index = 0; index < candidates.Count; index++)
            {
                var reused = reuse(candidates[index]);
                results[index] = reused;
                if (stopOnFirstVerified && reused is { Ok: true, HttpLatencyMs: > 0 } && isAvailable?.Invoke(candidates[index]) != false)
                    hasReusedVerified = true;
            }
        }
        CancelCategoryVerification();
        _categoryProbeCts = request;
        try
        {
            if (!hasReusedVerified)
            {
                await Parallel.ForEachAsync(Enumerable.Range(0, candidates.Count), new ParallelOptions
                {
                    CancellationToken = deadline.Token,
                    MaxDegreeOfParallelism = concurrency
                }, async (index, token) =>
                {
                    var entry = candidates[index];
                    // A completed verdict from an earlier attempt in this click is not probed again.
                    if (results[index] != null) return;
                    if (isAvailable?.Invoke(entry) == false) return;
                    using var attempt = perCandidateLimit.HasValue
                        ? CancellationTokenSource.CreateLinkedTokenSource(token)
                        : null;
                    if (attempt != null && perCandidateLimit is { } limit) attempt.CancelAfter(limit);
                    var probeToken = attempt?.Token ?? token;
                    try
                    {
                        var result = await probe(entry, localDns, probeToken);
                        results[index] = result;
                        retain?.Invoke(entry, result);
                        if (stopOnFirstVerified && result is { Ok: true, HttpLatencyMs: > 0 } && isAvailable?.Invoke(entry) != false)
                        {
                            try { deadline.Cancel(); } catch (ObjectDisposedException) { }
                        }
                    }
                    catch (OperationCanceledException) when (attempt?.IsCancellationRequested == true && !token.IsCancellationRequested)
                    {
                        results[index] = DeepVerifyResult.Failed("timeout", DeepVerifyFailurePhase.Timeout);
                        retain?.Invoke(entry, results[index]!);
                    }
                    catch (Exception ex) when (!token.IsCancellationRequested)
                    {
                        _logger.Debug("[SmartConnect] Candidate check failed ({ErrorType})", ex.GetType().Name);
                        results[index] = DeepVerifyResult.Failed("probe failed");
                        retain?.Invoke(entry, results[index]!);
                    }
                });
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _logger.Warning("[SmartConnect] Category verification failed ({ErrorType})", ex.GetType().Name);
        }
        finally
        {
            if (ReferenceEquals(_categoryProbeCts, request)) _categoryProbeCts = null;
        }

        request.Token.ThrowIfCancellationRequested();
        var verified = Enumerable.Range(0, candidates.Count)
            .Where(index => results[index] is { Ok: true, HttpLatencyMs: > 0 } && isAvailable?.Invoke(candidates[index]) != false)
            .Select(index => new ServerLiveness(candidates[index], Alive: true, LatencyMs: results[index]!.HttpLatencyMs)).ToList();
        var ranked = rank?.Invoke(verified);
        var winner = rank == null ? verified.OrderBy(row => row.LatencyMs).FirstOrDefault() :
            verified.Find(row => ReferenceEquals(row.Server, ranked));
        return winner == null ? null : (winner.Server, winner.LatencyMs);
    }

    private void CancelCategoryVerification()
    {
        try { _categoryProbeCts?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private void ShowCategoryVerificationFailure()
    {
        SmpErrorText = Core.Localization.Strings.SmpNoVerifiedServerInCategory;
        StatusText = SmpErrorText;
        if (!IsConnected) return;
        _lastConnectionAlert = SmpErrorText;
        RaiseSimpleAlertProps();
    }

    private void ClearCategoryVerificationFailure()
    {
        if (HasConnectionAlert && _lastConnectionAlert == SmpErrorText)
        {
            _lastConnectionAlert = null;
            RaiseSimpleAlertProps();
        }
        SmpErrorText = string.Empty;
    }

    private async Task<VlessServerEntry?> PickSimpleServerAsync(List<VlessServerEntry> candidates,
        VlessServerEntry preferred, string intent, Func<bool> preparing, CancellationToken cancellationToken)
    {
        try
        {
            var probe = SimpleProbe ?? ((servers, timeout) =>
                new ServerHealthProbe(_logger).ProbeAllAsync(servers, timeout, cancellationToken));
            if (SimpleConnectPolicy.ShouldProbeSelectedFirst(preferred.Name, candidates,
                ConnectionIntent.Normalize(intent) == ConnectionIntent.General, preferred))
            {
                if (SimpleConnectPolicy.CannotBeVerifiedByProbe(preferred)) return preferred;
                var result = await probe(new[] { preferred }, TimeSpan.FromSeconds(2));
                if (!preparing()) return null;
                if (SimpleConnectPolicy.KeepSelectedAfterProbe(result) || result.Any(r => r.Alive)) return preferred;
            }
            var results = await probe(candidates, TimeSpan.FromSeconds(4));
            return ConnectionIntentScorer.PickRegisteredServer(results, intent, preferred);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            _logger.Warning("[SmartConnect] Probe failed, connecting without pre-flight");
            return preferred;
        }
    }

    private SubscriptionInputAction ApplySimpleSubscriptionInput(string input)
    {
        var action = SimpleConnectPolicy.DecideSubscriptionInput(input, _settings.App.Subscriptions);
        if (action == SubscriptionInputAction.Disabled) return action;
        var currentFeed = SelectedSubscriptionServer?.SubscriptionId ??
            (SimpleServerPreference is { } preference ? preference.FeedId ?? _settings.App.ActiveSubscriptionId : null);
        if (currentFeed == null && IsSubscribeConfig(_settings.App.ConfigMode))
            currentFeed = VlessServersResolver.FindRetiredSubscriptionSelection(
                _settings.App, _settings.Vless.ActiveServer)?.Feed?.Id;
        if (action == SubscriptionInputAction.Replace)
        {
            var entry = new SubscriptionEntry
            {
                Name = "simple",
                Url = input.Trim(),
                Enabled = true,
                Servers = new List<VlessServerEntry>(),
            };
            _settings.App.SubscriptionPreference = null;
            _settings.App.ActiveSubscriptionId = null;
            _settings.App.ActiveSubscriptionRow = null;
            _settings.App.ActiveSubscriptionServer = string.Empty;
            _settings.App.Subscriptions = new List<SubscriptionEntry> { entry };

            Subscriptions.Clear();
            Subscriptions.Add(CreateSubscriptionView(entry));
            RebuildSubscriptionPool();
        }
        else if (!Subscriptions.Any(s => s.Id == currentFeed && SimpleConnectPolicy.SameUrl(s.Url, input)))
        {
            var source = Subscriptions.FirstOrDefault(s => s.Enabled && SimpleConnectPolicy.SameUrl(s.Url, input));
            if (source != null)
            {
                _settings.App.SubscriptionPreference = null;
                _settings.App.ActiveSubscriptionId = source.Id;
                _settings.App.ActiveSubscriptionRow = null;
                _settings.App.ActiveSubscriptionServer = string.Empty;
                SelectedSubscriptionServer = SubscriptionServers.FirstOrDefault(row => row.SubscriptionId == source.Id);
            }
        }
        _settings.App.ConfigMode = "subscribe";
        IsSubscribeMode = true;
        IsVlessMode = false;
        RefreshBackgroundProbeConfigSnapshot();
        return action;
    }

    private void ApplyPendingSimpleInput()
    {
        // Materialize the next choice without triggering a reconnect or fetching the draft URL.
        var loading = _isLoadingUI;
        _isLoadingUI = true;
        try
        {
            var input = SmpInput.Trim();
            if (SimpleInputDetector.Classify(input) == SmpInputKind.ServerUri)
            {
                var submissionError = SmpErrorText;
                if (!TryApplyVless(input)) SmpErrorText = submissionError;
            }
            else if (Uri.TryCreate(input, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
                ApplySimpleSubscriptionInput(input);
        }
        finally { _isLoadingUI = loading; }
    }

    private Func<bool> CaptureSimpleChoice(out string editorInput, bool includePresentation = true)
    {
        var input = editorInput = SmpInput;
        var mode = _settings.App.ConfigMode;
        var intent = ConnectionIntentIndex;
        var preference = SimpleServerPreference;
        var tabs = (IsSimpleMode, SelectedTabIndex, SelectedServerModeIndex, IsSubscribeMode, IsVlessMode, SelectedCustomConfig);
        var selected = SelectedSubscriptionServer;
        var manual = SelectedServer;
        var feeds = Subscriptions.Select(s => (s, s.Url, s.Enabled, s.UnderlyingEntry.Servers)).ToArray();
        return () => SmpInput == input && _settings.App.ConfigMode == mode && ConnectionIntentIndex == intent &&
            preference == SimpleServerPreference &&
            (!includePresentation || tabs == (IsSimpleMode, SelectedTabIndex, SelectedServerModeIndex,
                IsSubscribeMode, IsVlessMode, SelectedCustomConfig)) &&
            ReferenceEquals(selected, SelectedSubscriptionServer) && ReferenceEquals(manual, SelectedServer) &&
            feeds.SequenceEqual(Subscriptions.Select(s => (s, s.Url, s.Enabled, s.UnderlyingEntry.Servers)));
    }

    internal void ApplySmartConnectSelection(VlessServerEntry chosen, ServerViewModel? winnerVm = null,
        SubscriptionServerPreference? automaticPreference = null)
    {
        var previousServer = _settings.App.ActiveSubscriptionServer;
        winnerVm ??= SubscriptionServers.FirstOrDefault(row => ReferenceEquals(row.SourceEntry, chosen));
        if (winnerVm == null) return;
        if (string.Equals(chosen.Name, previousServer, StringComparison.Ordinal) &&
            ReferenceEquals(SelectedSubscriptionServer, winnerVm) &&
            (automaticPreference == null || SimpleServerPreference == automaticPreference)) return;

        _logger.Information("[SmartConnect] Switching to a reachable server");
        if (SimpleServerPreference == null && !string.IsNullOrWhiteSpace(previousServer))
            _smpChoiceNote = Strings.SmpServerSwitchedNote(previousServer);
        _settings.App.ActiveSubscriptionServer = chosen.Name ?? previousServer;
        if (automaticPreference != null)
        {
            _settings.App.SubscriptionPreference = automaticPreference;
            SetSubscriptionPickerRow(winnerVm);
        }
        else
            SelectedSubscriptionServer = winnerVm;
        SaveSettingsFromControls(preserveConfigMode: SimpleServerPreference != null);
    }

    private string? _consumedServerInput;
    private VlessServerEntry? _consumedServerEntry;

    // The home screen keeps a pasted server link in the input after Connect. Once that link has
    // been applied, a later Connect must use the saved row (which may have been rotated by the
    // feed) instead of re-importing the stale text and dropping other rows. The entry reference
    // also makes removing the saved row re-enable the import.
    private bool IsConsumedServerUri(string uri) =>
        _consumedServerInput != null &&
        _consumedServerEntry != null &&
        string.Equals(uri.Trim(), _consumedServerInput, StringComparison.Ordinal) &&
        DnsttSelectionRefresh.IsGenerated(_settings.App.ConfigMode) &&
        Servers.Any(vm => ReferenceEquals(vm.SourceEntry, _consumedServerEntry)) &&
        SelectedServer != null;

    partial void OnSmpInputChanged(string value)
    {
        if (_consumedServerInput != null &&
            !string.Equals(value?.Trim(), _consumedServerInput, StringComparison.Ordinal))
        {
            _consumedServerInput = null;
            _consumedServerEntry = null;
        }
    }

    private bool TryApplyVless(string uri)
    {
        if (IsConsumedServerUri(uri)) return true;

        var pair = uri.IndexOfAny(['\r', '\n']) >= 0 ? ServerUriParser.ParseTurnRelayPair(uri, out _) : null;
        var error = Strings.SmpTurnRelayChainRequired;
        var entry = pair?[^1] ?? (uri.Any(char.IsControl) ? null : ParseSimpleServerLink(uri, out error));
        if (entry == null)
        {
            SmpErrorText = error;
            return false;
        }

        var conflict = PrepareManualLink(entry, pair, out var existingRow, out var newHop);
        if (conflict != null)
        {
            SmpErrorText = conflict;
            return false;
        }

        if (newHop != null) Servers.Add(new ServerViewModel(newHop));
        var row = existingRow ?? new ServerViewModel(entry);
        if (existingRow == null) Servers.Add(row);
        if (string.IsNullOrWhiteSpace(row.Name) && !string.IsNullOrWhiteSpace(entry.Name))
            row.Name = entry.Name;
        SelectedServer = row;

        _settings.App.SubscriptionPreference = null;
        _settings.App.ConfigMode = "generated";
        _settings.App.ActiveSubscriptionServer = string.Empty;
        IsSubscribeMode = false;
        IsVlessMode = true;
        ApplyServersToSettings();
        if (_settings.Vless.Servers.Count > 1)
            _settings.Vless.ActiveServerRow = SubscriptionEntry.RowKey(row.SourceEntry);
        RememberSimpleDirectLink(_settings.App, row.SourceEntry, uri, pair != null);
        _consumedServerInput = uri;
        _consumedServerEntry = row.SourceEntry;
        RefreshBackgroundProbeConfigSnapshot();
        return true;
    }

    // Both Save and Connect import into the manual list. Resolve the whole pair before
    // either row is added, so a conflicting ID cannot overwrite a user's existing route.
    private string? PrepareManualLink(VlessServerEntry entry, VlessServerEntry[]? pair,
        out ServerViewModel? existingRow, out VlessServerEntry? newHop)
    {
        existingRow = null;
        newHop = null;
        if (entry.Dnstt == null)
        {
            if (pair != null)
            {
                var hop = pair[0];
                var owners = Servers.Where(row => string.Equals(row.SourceEntry.OutboundId,
                    hop.OutboundId, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                if (owners.Length == 0) newHop = hop;
                else if (owners.Length != 1 || !owners[0].SourceEntry.IsTurnRelay ||
                         SubscriptionEntry.OutboundKey(owners[0].SourceEntry) != SubscriptionEntry.OutboundKey(hop))
                    return Core.Localization.Strings.SmpLinkConflict;
            }

            var key = SubscriptionEntry.RowKey(entry);
            existingRow = Servers.FirstOrDefault(row => row.Name == entry.Name &&
                row.Server == entry.Server && SubscriptionEntry.RowKey(row.SourceEntry) == key);
            if (!string.IsNullOrEmpty(entry.OutboundId))
            {
                var match = existingRow;
                if (Servers.Any(row => !ReferenceEquals(row, match) &&
                        string.Equals(row.SourceEntry.OutboundId, entry.OutboundId, StringComparison.OrdinalIgnoreCase)) ||
                    string.Equals(newHop?.OutboundId, entry.OutboundId, StringComparison.OrdinalIgnoreCase))
                    return Core.Localization.Strings.SmpLinkConflict;
            }
            return null;
        }

        existingRow = Servers.FirstOrDefault(vm =>
            string.Equals(vm.SourceEntry.OutboundId, entry.OutboundId, StringComparison.OrdinalIgnoreCase));
        if (existingRow != null && !DnsttSelectionRefresh.SameGrant(existingRow.SourceEntry, entry) &&
            !DnsttSelectionRefresh.MatchesOriginalGrant(_settings, existingRow.SourceEntry, entry))
        {
            return IsRussian
                ? "Ссылка содержит другие параметры для сохранённого идентификатора DNSTT. Сверьте профиль с подпиской."
                : "This link has different settings for a saved DNSTT ID. Check the profile against its subscription.";
        }

        return HasConflictingDnsttRow(existingRow, entry) ? GeneratedDnsttRowConflict : null;
    }

    private VlessServerEntry? ParseSimpleServerLink(string uri, out string error)
    {
        try
        {
            if (uri.StartsWith("naive", StringComparison.OrdinalIgnoreCase) &&
                !ServerUriParser.NaiveRuntimeAvailable)
            {
                error = IsRussian
                    ? "Для NaiveProxy требуется ядро с поддержкой NaiveProxy и Cronet."
                    : "NaiveProxy requires a core with NaiveProxy and Cronet support.";
                return null;
            }

            if (uri.StartsWith("dnstt://", StringComparison.OrdinalIgnoreCase) && !SingBoxFeatures.DnsttAvailable)
            {
                error = Strings.SmpDnsttCoreRequired;
                return null;
            }

            var parsed = ServerUriParser.Parse(uri);
            if (parsed.IsTurnRelay || !string.IsNullOrEmpty(parsed.DetourVia))
            {
                error = parsed.IsTurnRelay ? Strings.SmpTurnRelayChainRequired : Core.Localization.Strings.SmpIncompleteChain;
                return null;
            }

            error = string.Empty;
            return parsed;
        }
        catch (UnsupportedServerOptionException ex)
        {
            error = ex.Message;
            return null;
        }
        catch (Exception)
        {
            _logger.Warning("[Simple] Server URI parse failed");
            error = Strings.SmpInvalidServerLink;
            return null;
        }
    }

    // Home screen (Simple page) state. Read-only projections of the state above; the page binds to these so that it
    // can show one status emblem, one sub-line and the right block for a fresh install without its own logic.
    public bool SmpHasConfig =>
        Servers.Count > 0 || SubscriptionServers.Count > 0 || Subscriptions.Count > 0 || CustomConfigs.Count > 0 ||
        VlessServersResolver.HasRetiredManualSelection(_settings.Vless);

    public bool SmpNeedsConfig => !SmpHasConfig && !IsConnected && !IsConnecting;

    // Keep the existing start/stop path for legacy configurations and any
    // tunnel whose shutdown has not yet been confirmed.
    public bool NeedsInitialSetup => SmpNeedsConfig && !SmpStopUnconfirmed && !_engine.HasActiveTunnel &&
        !HasCustomProfile && string.IsNullOrWhiteSpace(_settings.Vless.Server) &&
        string.IsNullOrWhiteSpace(_settings.App.SubscriptionUrl) && string.IsNullOrWhiteSpace(SubscriptionUrl);
    public bool OfferSetupInFooter => NeedsInitialSetup && !IsServersTabSelected &&
        !IsSubscribeTabSelected && !IsFreeConfigsTabSelected;
    public bool ShowFooterConnection => !NeedsInitialSetup && (!IsFreeConfigsTabSelected ||
        IsConnected || IsConnecting || SmpStopUnconfirmed || _engine.HasActiveTunnel);
    public string L_TraySetup => Strings.TraySetup;

    public bool SmpConfigEditorVisible => SmpNeedsConfig || SmpFormExpanded;

    // The first-run editor replaces the disconnected action until the user adds a link.
    public bool SmpFirstRunEditorVisible => SmpNeedsConfig;

    public bool SmpPickerVisible => SmpFormExpanded && SmpHasConfig;

    public bool SmpHasSubscriptionServers => SubscriptionServers.Count > 0;

    public bool SmpHasRefreshableSubscriptions => Subscriptions.Any(s => s.CanRefresh);
    public bool ShowBatchSubscriptionRefresh => Subscriptions.Where(s => s.CanRefresh).Skip(1).Any();
    public string L_FeedEmptyAction => SmpHasRefreshableSubscriptions ? Strings.FeedEmptyHint : Strings.FeedsDisabledHint;

    public bool SmpShowSubscriptionRefresh => SmpHasRefreshableSubscriptions && !SmpHasSelectableSubscriptionServers;

    public bool SmpSubscriptionsRefreshing => Subscriptions.Any(s => s.Enabled && s.IsRefreshing);

    public bool SmpCanRefreshSubscriptions => !SimpleCtaIsConnecting && !IsTestingServers && !IsDeepTestingServers;

    private bool SimpleConnectRefreshPending => !IsConnected && SmpSubscriptionsRefreshing;

    public bool SmpCanConnect => !SimpleConnectRefreshPending && (SmpHasConfig || !string.IsNullOrWhiteSpace(SmpInput));

    // Error represents a failed start. Warn covers a connection alert or an unconfirmed stop.
    public bool SmpHeroIsError => !IsConnected && !string.IsNullOrEmpty(SmpErrorText);
    public bool SmpHeroIsWarn => !IsConnecting && !SmpHeroIsError && (SmpStopUnconfirmed || HasConnectionAlert || ShowExitRecovery || StrictProtectionPending);
    public bool SmpHeroIsOn => SimpleStatusIsOn && !SmpHeroIsError && !ShowExitRecovery;
    public bool SmpHeroIsBusy => (IsConnecting || IsApplying || IsSimpleConnectActive) && !SmpHeroIsError;
    public bool SmpHeroIsIdle => !SmpHeroIsOn && !SmpHeroIsBusy && !SmpHeroIsError && !SmpHeroIsWarn;

    public string SmpHomeTitle => SmpHeroIsError
        ? Strings.SmpHeroErrorTitle
        : StrictProtectionPending && !SmpStopUnconfirmed && !HasConnectionAlert ? SimpleStatusTitle
        : SmpHeroIsWarn
            ? (ShowExitRecovery && !HasConnectionAlert ? Strings.ExitUnverifiedTitle : Strings.SmpHeroWarnTitle)
            : SmpNeedsConfig
                ? Strings.SmpHeroAddConfigTitle
                : SimpleStatusTitle;

    public string SmpHomeSubline
    {
        get
        {
            if (SmpHeroIsError) return SmpErrorText;
            if (SmpStopUnconfirmed) return Strings.TunnelStopUnconfirmed;
            if (IsConnecting || IsSimpleConnectActive) return SmpSubscriptionsRefreshing
                ? (IsRussian ? "Обновляем список серверов…" : "Updating server list…")
                : _homeServerCheckGeneration == _connectionGeneration ? Core.Localization.Strings.SmpAutoPickChecking
                : Strings.SmpStatusConnectingHint;
            if (IsApplying) return Strings.SmpStatusApplyingHint;
            if (HasConnectionAlert) return _lastConnectionAlert!.TrimStart('\u26A0', '\uFE0F', ' ').Trim();
            if (MissingManualSubscriptionServer) return Core.Localization.Strings.SmpSelectionUnavailable;
            if (SmpNeedsConfig) return Strings.SmpHeroAddConfigHint;
            return SimpleStatusDescription;
        }
    }

    public string SmpConfigName
    {
        get
        {
            if (IsConnected && DisplayedTunnel == null) return Strings.SmpStatusConnectedNoDetails;
            if (!IsConnected && SimpleServerPreference != null && SelectedSubscriptionServer == null &&
                (!AutoPickSelected || SmpHasSelectableSubscriptionServers))
                return Core.Localization.Strings.SmpSelectionUnavailableTitle;
            if (!IsConnected && IsSubscribeConfig(_settings?.App.ConfigMode) &&
                !SmpHasSelectableSubscriptionServers && Subscriptions.Any(s => s.Enabled))
                return SmpHasOnlyTurnRelayHops
                    ? Core.Localization.Strings.SmpTurnRelayOnlyHopsTitle
                    : Core.Localization.Strings.SmpEmptySubTitle;
            var (name, address) = DeriveConnectedServerLabel();
            if (!string.IsNullOrWhiteSpace(name)) return name;
            return string.IsNullOrWhiteSpace(address) ? SmpConfigKind : address;
        }
    }

    public ServerViewModel? SmpConfigServer
    {
        get
        {
            if (DisplayedTunnel is { } tunnel)
            {
                var row = DisplayedServer(tunnel);
                if (row == null || tunnel.ConfigMode == "custom") return null;
                var rows = tunnel.ConfigMode == "subscribe" ? SubscriptionServers : Servers;
                return rows.FirstOrDefault(s => s.Port == row.Port && s.Name == row.Name &&
                    string.Equals(s.Server, row.Address, StringComparison.OrdinalIgnoreCase) &&
                    s.SubscriptionId == row.FeedId && SubscriptionEntry.RowKey(s.SourceEntry) == row.RowKey);
            }
            return IsConnected ? null : EditorServerRow(_settings?.App.ConfigMode ?? "generated");
        }
    }

    public bool SmpHasConfigServer => SmpConfigServer is not null;

    public string SmpConfigKind
    {
        get
        {
            var tunnel = DisplayedTunnel;
            var app = _settings?.App;
            var mode = tunnel?.ConfigMode ?? app?.ConfigMode ?? "generated";
            if (IsConnected && tunnel == null) return string.Empty;
            if (mode.Equals("subscribe", StringComparison.OrdinalIgnoreCase))
            {
                if (tunnel != null) return $"{Strings.SmpCurrentServer} · {Strings.SmpKindSubscription}";
                if (AutoPickSelected) return Core.Localization.Strings.SmpAutoPick;
                if (app != null && SubscriptionServerPreference.For(app) is { } preference)
                {
                    if (preference.Preferred(app) != null)
                        return preference.GetCategory() is { } category
                            ? $"{SimpleCategoryName(category)} · {Core.Localization.Strings.SmpAutoInCategory}"
                            : Core.Localization.Strings.SmpPinnedServer;
                }
                var count = SmpSelectableServerCount;
                if (count > 0) return $"{Strings.SmpKindSubscription} · {Strings.SmpKindServers(count)}";
                if (SmpHasOnlyTurnRelayHops) return $"{Strings.SmpKindSubscription} · {Strings.SmpKindServers(0)}";
                if (SmpHasRefreshableSubscriptions) return $"{Strings.SmpKindSubscription} · {Core.Localization.Strings.SmpEmptySubHint}";
                return Strings.SmpKindSubscription;
            }
            return mode.Equals("generated", StringComparison.OrdinalIgnoreCase)
                ? Strings.SmpKindServer
                : Strings.SmpKindCustom;
        }
    }

    internal int SmpSelectableServerCount => SubscriptionServers.Count(row => !row.SourceEntry.IsTurnRelay);
    internal bool SmpHasSelectableSubscriptionServers => SubscriptionServers.Any(row => !row.SourceEntry.IsTurnRelay);
    internal bool SmpHasOnlyTurnRelayHops => SubscriptionServers.Count > 0 && !SmpHasSelectableSubscriptionServers;
    internal bool CanApplySimplePendingChanges => IsServiceManagedVpn && HasPendingAppChanges && CanApplyAppChanges;

    internal string SmpRefreshBlockedReason
    {
        get
        {
            if (SmpCanRefreshSubscriptions || SmpSubscriptionsRefreshing) return string.Empty;
            if (IsApplying) return Core.Localization.Strings.SmpRefreshBlockedApplying;
            if (IsTestingServers || IsDeepTestingServers) return Core.Localization.Strings.SmpRefreshBlockedTesting;
            if (SimpleCtaIsConnecting) return Core.Localization.Strings.SmpRefreshBlockedConnecting;
            return string.Empty;
        }
    }

    internal void OpenVersionHistoryFromMenu()
    {
        IsSimpleMode = false;
        _settings.App.UiMode = "advanced";
        SelectedTabIndex = 2;
        SelectedSettingsIndex = 4;
        SaveSettings();
        if (!UpdateVm.IsVersionHistoryVisible && UpdateVm.ToggleVersionHistoryCommand.CanExecute(null))
            UpdateVm.ToggleVersionHistoryCommand.Execute(null);
    }

    public string L_SmpHeroChange => Strings.SmpConfigRowChange;
    public string L_SmpCtaWait => Strings.SmpCtaWait;
    public string L_SmpSegSplit => Strings.SmpSegSplit;
    public string L_SmpSegFull => Strings.SmpSegFull;
    public string L_SmpTipSplitHome => Strings.SmpTipSplit;
    public string L_SmpTipFullHome => Strings.SmpTipFull;

    private static readonly string[] SmpHomeProps =
    {
        nameof(SmpHasConfig), nameof(SmpNeedsConfig), nameof(SmpConfigEditorVisible), nameof(SmpCanConnect),
        nameof(NeedsInitialSetup), nameof(OfferSetupInFooter), nameof(ShowFooterConnection),
        nameof(SmpFirstRunEditorVisible), nameof(SmpPickerVisible), nameof(SmpHasSubscriptionServers), nameof(L_SmpConfigRowToggle),
        nameof(SmpHasRefreshableSubscriptions), nameof(SmpShowSubscriptionRefresh), nameof(SmpSubscriptionsRefreshing), nameof(SmpCanRefreshSubscriptions),
        nameof(ShowBatchSubscriptionRefresh), nameof(L_FeedEmptyAction),
        nameof(SmpHeroIsError), nameof(SmpHeroIsWarn), nameof(SmpHeroIsOn), nameof(SmpHeroIsBusy), nameof(SmpHeroIsIdle),
        nameof(SmpHomeTitle), nameof(SmpHomeSubline), nameof(SmpConfigName), nameof(SmpConfigKind),
        nameof(SmpConfigServer), nameof(SmpHasConfigServer), nameof(SimpleConfigModeSummary), nameof(ShowSimpleActiveMode),
        nameof(SimplePendingSummary),
        nameof(CanCancelSimpleConnect), nameof(SmpWaitCtaText),
    };

    private void RaiseSimpleHomeProps()
    {
        if (_exitCheck != null) NotifyExitRecovery(updateTitle: false);
        foreach (var name in SmpHomeProps)
            OnPropertyChanged(name);
    }

    // Called once from the constructor: the home projections follow the properties and collections they read.
    private void WireSimpleHomeNotifications()
    {
        PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(IsConnected):
                case nameof(IsRussian):
                case nameof(IsConnecting):
                case nameof(IsSimpleConnectActive):
                case nameof(IsApplying):
                case nameof(IsTestingServers):
                case nameof(IsDeepTestingServers):
                case nameof(HasPendingAppChanges):
                case nameof(IsSplitTunnel):
                case nameof(SuperStrictMode):
                case nameof(SimpleStatusTitle):
                case nameof(SimpleStatusDescription):
                case nameof(SmpErrorText):
                case nameof(SmpStopUnconfirmed):
                case nameof(SubscriptionUrl):
                case nameof(SmpInput):
                case nameof(SmpFormExpanded):
                case nameof(SelectedServer):
                case nameof(SelectedSubscriptionServer):
                case nameof(SelectedCustomConfig):
                case nameof(IsSubscribeMode):
                case nameof(IsVlessMode):
                    RaiseSimpleHomeProps();
                    break;
            }
        };
        Servers.CollectionChanged += (_, _) => RaiseSimpleHomeProps();
        SubscriptionServers.CollectionChanged += (_, _) =>
        {
            // RebuildSubscriptionPool publishes once after restoring the selection.
            if (!_isLoadingUI) RaiseSimpleHomeProps();
        };
        Subscriptions.CollectionChanged += (_, _) => RaiseSimpleHomeProps();
        CustomConfigs.CollectionChanged += (_, _) => RaiseSimpleHomeProps();
    }

    private void EnsureSimpleSplitProfile() => EnsureSimpleSplitProfile(_settings);

    private static void EnsureSimpleSplitProfile(AppSettings settings)
    {
        // Windows still uses the selected profile for its disconnect guard
        // even with explicit routes. Only supply a missing first-use default.
        if (string.IsNullOrWhiteSpace(settings.ActiveProfile) && !settings.App.RoutingAppsIncludeInitialized &&
            settings.App.RoutingAppsInclude is not { Count: > 0 })
            settings.ActiveProfile = SimpleSplitProfile;
    }

    partial void OnIsSplitTunnelChanged(bool value)
    {
        if (_isLoadingUI) return;

        _settings.App.RoutingMode = value ? "split" : "full";
        if (value) EnsureSimpleSplitProfile();
        SaveSettings();

        MarkRoutingSettingsChanged();

        if (IsSimpleMode && IsConnected && !IsServiceManagedVpn && !IsConnecting && !_suppressRoutingAutoApply)
        {
            _ = ApplyPendingChangesInternalAsync(forceRestart: true);
        }
    }

}

using Serilog;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

public partial class VpnEngine
{
    internal Func<string, NicSnapshot?> AutomaticExitUplink { get; set; } =
        tun => NetworkInterfaceDetector.GetUnambiguousProbeInterface(tun);
    internal Func<VlessServerEntry, string?, string?, CancellationToken, Task<DeepVerifyResult>>? AutomaticExitProbe { get; set; }
    internal Func<SubscriptionServerPreference, bool>? StillWantsAutomaticExit { get; set; }
    internal Func<AutomaticExitRoutes.Route, bool>? CanUseAutomaticExit { get; set; }
    internal Func<List<SubscriptionEntry>, CancellationToken, Task>? RefreshAutomaticExitFeeds { get; set; }
    internal event Action<AcceptedTunnelInfo, SubscriptionServerPreference>? AutomaticExitChanged;
    internal event Action<AcceptedTunnelInfo>? AutomaticExitRestored;
    internal event Action<TunnelApplyOutcome>? AutomaticExitRejected;
    internal Func<IDisposable?>? TryBeginAutomaticExitApply { get; set; }
    private readonly Dictionary<(string Feed, string Row), long> _rejectedAutomaticRows = new();
    private long _automaticRejectionOrder;

    private Func<bool>? RestartAdmission(Func<bool>? journal, AcceptedTunnelInfo tunnel, AppSettings settings)
    {
        if (CanUseAutomaticExit == null || tunnel.AutomaticExitIntent(settings) == null) return journal;
        // A normal refresh can withdraw this exact route without revoking the
        // entire cache. Recheck the accepted route, not the last UI selection.
        var route = tunnel.AutomaticRoute;
        return CombineAdmission(journal, () => route != null && CanUseAutomaticExit?.Invoke(route) == true);
    }

    private async Task OnAutomaticExitCheckedAsync(AppSettings settings, SingBoxManager.RuntimeIdentity runtime,
        bool working, CancellationToken round)
    {
        var manager = _singBox;
        var tunnel = AcceptedTunnel;
        var session = _sessionCts;
        if (manager == null || tunnel == null || session == null || _callerOwnsStartupRetry || _confirmingCandidate ||
            tunnel.AutomaticExitIntent(settings) is not { } intent) return;

        bool StillWanted() => !_disposed && ReferenceEquals(session, _sessionCts) && !session.IsCancellationRequested &&
            ReferenceEquals(tunnel, AcceptedTunnel) && ReferenceEquals(settings, _failoverSettingsContext) &&
            StillWantsAutomaticExit?.Invoke(intent) != false;
        bool Current() => !round.IsCancellationRequested && StillWanted() && manager.IsRuntimeIdentityLive(runtime);
        if (!Current()) return;
        if (working)
        {
            AutomaticExitRestored?.Invoke(tunnel);
            return;
        }

        var lifetime = session.Token;
        var sanity = _sanityCheck ??= new ConfigSanityCheck(_logger);
        ReportUnverifiedExit(tunnel, () => StillWanted() && manager.IsSameRuntimeIdentity(runtime), lifetime,
            (token, _) => tunnel.ProbeProxyAsync(sanity, token, preferHttps: true));

        var tun = ConfigGenerator.GetTunInterfaceName(settings.Tun);
        var uplink = OperatingSystem.IsWindows() ? AutomaticExitUplink(tun) : null;
        var name = OperatingSystem.IsWindows() ? uplink?.Name : NetworkInterfaceDetector.GetInternetInterfaceName(tun);
        bool SameNetwork() => OperatingSystem.IsWindows()
            ? uplink == AutomaticExitUplink(tun)
            : name == NetworkInterfaceDetector.GetInternetInterfaceName(tun);
        if (name == null) return;
        var originalCache = JournalAdmission(LaunchJournal, settings);
        bool MaySearch() => Current() && SameNetwork() && originalCache?.Invoke() != false;

        // Never hold the lifecycle gate while consulting the desktop or testing alternatives.
        var snapshot = await FindAutomaticExitAsync(settings, name, MaySearch, round).ConfigureAwait(false);
        if (snapshot?.App.SubscriptionPreference is not { } choice) return;

        // The old route may have recovered while alternatives were being checked.
        var result = await tunnel.ProbeProxyAsync(sanity, round, preferHttps: true).ConfigureAwait(false);
        if (!Current()) return;
        if (!result.IsDead)
        {
            AutomaticExitRestored?.Invoke(tunnel);
            return;
        }

        // The host may be committing an ordinary edit. Never wait for the host
        // inside the lifecycle gate or reserve it while probing alternatives.
        var tryBegin = TryBeginAutomaticExitApply;
        using var operation = tryBegin?.Invoke();
        if (tryBegin != null && operation == null) return;
        await _lifecycleGate.WaitAsync(round).ConfigureAwait(false);
        try
        {
            if (!MaySearch() ||
                settings.App.SubscriptionPreference?.Preferred(settings.App)?.Server.DirectIpv6 != null &&
                manager.HasDualStackRoutes && !manager.BothPathsDown) return;
            // PauseForApply cancels the probe round. From here the session and user
            // intent own admission, including the final check after proxy verification.
            AutomaticExitRoutes.Route? candidate = null;
            bool Available() => candidate != null && originalCache?.Invoke() != false &&
                CanUseAutomaticExit?.Invoke(candidate) != false;
            var outcome = await ApplyGatedAsync(snapshot, lifetime, forceRestart: true, verifySelection: true,
                verifyRoute: next =>
                {
                    candidate = next.AutomaticRoute;
                    return next.MatchesSubscription(snapshot) && Available();
                },
                mayReplaceTunnel: () => StillWanted() && SameNetwork() && Available(), verifyProxy: true).ConfigureAwait(false);
            if (outcome == TunnelApplyOutcome.Applied && AcceptedTunnel is { } accepted)
            {
                _warmupConfirmed = true;
                NotifySuperStrictState();
                _healthMonitor?.RunForActiveSettings(() =>
                {
                    if (!ReferenceEquals(accepted, AcceptedTunnel) || lifetime.IsCancellationRequested) return;
                    try { _dnsHardening.EnableLockdownIfConfigured(snapshot, _logger); }
                    catch (Exception ex) { _logger?.Warning("[Auto] DNS lockdown failed ({Type})", ex.GetType().Name); }
                });
                _logger?.Information("[Auto] Replacement confirmed through the selected VPN proxy");
                AutomaticExitChanged?.Invoke(accepted, intent);
            }
            else
            {
                if (choice is { FeedId: { } feedId, RowKey: { } rowKey } && StillWanted())
                    RecordRejectedExit(snapshot.App.Subscriptions, feedId, rowKey);
                // Restoring the previous document can replace its process. Never
                // publish a different selected row for an unsuccessful attempt.
                AutomaticExitRejected?.Invoke(outcome);
            }
        }
        finally { _lifecycleGate.Release(); }
    }

    private void RecordRejectedExit(List<SubscriptionEntry> feeds, string feedId, string rowKey)
    {
        lock (_rejectedAutomaticRows)
        {
            _rejectedAutomaticRows[(feedId, rowKey)] = ++_automaticRejectionOrder;
            // An uninterrupted session can see many generations of a feed.
            // Keep retry order for surviving exits without accumulating retired rows.
            if (_rejectedAutomaticRows.Count <= feeds.Sum(feed => feed.Servers.Count)) return;
            var live = feeds.SelectMany(feed => feed.Servers.Select(row => (feed.Id, SubscriptionEntry.RowKey(row))))
                .ToHashSet();
            foreach (var stale in _rejectedAutomaticRows.Keys.Where(key => !live.Contains(key)).ToArray())
                _rejectedAutomaticRows.Remove(stale);
        }
    }

    internal async Task<AppSettings?> FindAutomaticExitAsync(AppSettings settings, string name,
        Func<bool> current, CancellationToken round)
    {
        var snapshot = CopySessionSettings(settings);
        if (RefreshAutomaticExitFeeds is { } refresh)
            await refresh(snapshot.App.Subscriptions, round).ConfigureAwait(false);
        if (!current() || LaunchJournal?.HasRevokedCache(snapshot) == true) return null;
        VlessServersResolver.Resolve(snapshot);
        var verify = AutomaticExitProbe ??
            new VlessDeepVerifier(_logger ?? Log.Logger) { MaxConcurrency = 2 }.VerifyForSelectionAsync;
        Dictionary<(string Feed, string Row), long> rejected;
        lock (_rejectedAutomaticRows) rejected = new(_rejectedAutomaticRows);
        var choice = await AutomaticExitMonitor.FindAlternativeAsync(settings,
            (server, token) => verify(server, snapshot.Dns.LocalDns, name, token),
            round, rejected, CanUseAutomaticExit, snapshot.App.Subscriptions).ConfigureAwait(false);
        if (choice == null) return null;

        snapshot.App.SubscriptionPreference = choice;
        snapshot.Vless.AutoSelectBestServer = false;
        VlessServersResolver.Resolve(snapshot);
        return snapshot.App.ActiveSubscriptionId == choice.FeedId && snapshot.App.ActiveSubscriptionRow == choice.RowKey &&
            current() ? snapshot : null;
    }
}

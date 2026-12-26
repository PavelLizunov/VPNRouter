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
    internal event Action<AcceptedTunnelInfo, SubscriptionServerPreference>? AutomaticExitChanged;
    internal event Action<AcceptedTunnelInfo>? AutomaticExitRestored;
    internal event Action<TunnelApplyOutcome>? AutomaticExitRejected;
    internal Func<IDisposable?>? TryBeginAutomaticExitApply { get; set; }
    private readonly Dictionary<(string Feed, string Row), long> _rejectedAutomaticRows = new();
    private long _automaticRejectionOrder;

    private async Task OnAutomaticExitCheckedAsync(AppSettings settings, SingBoxManager.RuntimeIdentity runtime,
        bool working, CancellationToken round)
    {
        var manager = _singBox;
        var tunnel = AcceptedTunnel;
        var session = _sessionCts;
        var preference = SubscriptionServerPreference.For(settings.App);
        if (manager == null || tunnel == null || session == null || preference?.IsAutomatic() != true ||
            !tunnel.MatchesSubscription(settings) || _callerOwnsStartupRetry || _confirmingCandidate) return;

        bool StillWanted() => !_disposed && ReferenceEquals(session, _sessionCts) && !session.IsCancellationRequested &&
            ReferenceEquals(tunnel, AcceptedTunnel) && ReferenceEquals(settings, _failoverSettingsContext) &&
            StillWantsAutomaticExit?.Invoke(preference) != false;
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
        if (name == null || LaunchJournal?.HasRevokedCache(settings) == true) return;

        // Never hold the lifecycle gate while testing alternatives. A user Stop or Apply
        // cancels the round and takes precedence over every pending candidate.
        var snapshot = CopySessionSettings(settings);
        VlessServersResolver.Resolve(snapshot);
        var verify = AutomaticExitProbe ??
            new VlessDeepVerifier(_logger ?? Log.Logger) { MaxConcurrency = 2 }.VerifyForSelectionAsync;
        Dictionary<(string Feed, string Row), long> rejected;
        lock (_rejectedAutomaticRows) rejected = new(_rejectedAutomaticRows);
        var choice = await AutomaticExitMonitor.FindAlternativeAsync(snapshot,
            (server, token) => verify(server, snapshot.Dns.LocalDns, name, token),
            round, rejected, CanUseAutomaticExit).ConfigureAwait(false);
        if (choice == null || !Current() || !SameNetwork()) return;

        // The old route may have recovered while alternatives were being checked.
        var result = await tunnel.ProbeProxyAsync(sanity, round, preferHttps: true).ConfigureAwait(false);
        if (!Current()) return;
        if (!result.IsDead)
        {
            AutomaticExitRestored?.Invoke(tunnel);
            return;
        }
        snapshot.App.SubscriptionPreference = choice;
        snapshot.Vless.AutoSelectBestServer = false;
        VlessServersResolver.Resolve(snapshot);
        if (snapshot.App.ActiveSubscriptionId != choice.FeedId || snapshot.App.ActiveSubscriptionRow != choice.RowKey) return;

        // The host may be committing an ordinary edit. Never wait for the host
        // inside the lifecycle gate or reserve it while probing alternatives.
        var tryBegin = TryBeginAutomaticExitApply;
        using var operation = tryBegin?.Invoke();
        if (tryBegin != null && operation == null) return;
        await _lifecycleGate.WaitAsync(round).ConfigureAwait(false);
        try
        {
            if (!Current() || !SameNetwork() ||
                preference.Preferred(settings.App)?.Server.DirectIpv6 != null &&
                manager.HasDualStackRoutes && !manager.BothPathsDown) return;
            // PauseForApply cancels the probe round. From here the session and user
            // intent own admission, including the final check after proxy verification.
            AutomaticExitRoutes.Route? candidate = null;
            bool Available() => candidate != null && CanUseAutomaticExit?.Invoke(candidate) != false;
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
                AutomaticExitChanged?.Invoke(accepted, preference);
            }
            else
            {
                if (choice is { FeedId: { } feedId, RowKey: { } rowKey } && StillWanted())
                {
                    lock (_rejectedAutomaticRows) _rejectedAutomaticRows[(feedId, rowKey)] = ++_automaticRejectionOrder;
                }
                // Restoring the previous document can replace its process. Never
                // publish a different selected row for an unsuccessful attempt.
                AutomaticExitRejected?.Invoke(outcome);
            }
        }
        finally { _lifecycleGate.Release(); }
    }
}

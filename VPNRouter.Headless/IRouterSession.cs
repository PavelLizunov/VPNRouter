#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Models;

namespace VPNRouter.Headless;

/// <summary>
/// Authoritative session lifecycle contract for headless VPNRouter operation.
/// Defined in Omarchy Headless Protocol v1.
/// </summary>
public interface IRouterSession : IAsyncDisposable
{
    /// <summary>
    /// Current connection state: "disconnected", "connecting", "connected", "disconnecting", "error", or "unavailable".
    /// </summary>
    string State { get; }

    /// <summary>Live connection telemetry; absent when disconnected or unsupported.</summary>
    ConnectionTelemetry? Telemetry => null;

    /// <summary>
    /// Sanitized error code when State is "error"; null otherwise.
    /// </summary>
    string? ErrorCode { get; }

    /// <summary>
    /// Whether the session is currently capable of initiating a connection.
    /// </summary>
    bool CanConnect { get; }

    bool HasOwnedTunnel => State == "connected";
    string? AcceptedServerName => null;
    bool MatchesSubscription(AppSettings settings) => false;
    Task<bool> VerifySubscriptionAsync(AppSettings settings, CancellationToken ct) => Task.FromResult(false);
    Task ApplySubscriptionAsync(AppSettings settings, CancellationToken ct) => throw new RouterException("unsupported");

    /// <summary>Stable availability code, independent of transient connected/busy state.</summary>
    string? UnavailableReasonCode => null;

    /// <summary>
    /// Whether firewall kill-switch is truthfully supported and verified on this host.
    /// </summary>
    bool SupportsKillSwitch { get; }

    /// <summary>
    /// Whether DNS leak lockdown is truthfully supported and verified on this host.
    /// </summary>
    bool SupportsDnsLockdown { get; }

    /// <summary>
    /// Whether verified OS-level Super-strict enforcement is supported on this host.
    /// </summary>
    bool SupportsSuperStrict => false;

    /// <summary>
    /// Current verified Super-strict state: "off", "protected", "network_blocked", or "unverified".
    /// </summary>
    string SuperStrictState => "off";

    SuperStrictGuardResult EnsureSuperStrictGuardArmed(AppSettings settings) =>
        new(false, false, "Super-strict OS enforcement is not supported by this session.");

    bool ReleaseSuperStrictGuard() => false;

    /// <summary>
    /// Confirms the persisted automatic preference still matches the engine's captured intent.
    /// </summary>
    Func<SubscriptionServerPreference, bool>? StillWantsAutomaticExit { get => null; set { } }
    Func<IDisposable?>? TryBeginAutomaticExitApply { get => null; set { } }

    /// <summary>
    /// Raised only after the engine accepted and confirmed an automatic replacement.
    /// </summary>
    event Action<AutomaticExitSelection>? AutomaticExitChanged { add { } remove { } }

    /// <summary>
    /// Raised whenever State, ErrorCode, or capabilities transition.
    /// </summary>
    event Action? Changed;

    /// <summary>
    /// Connect using the specified settings. Transitions to connecting then connected on typed readiness.
    /// </summary>
    Task ConnectAsync(AppSettings settings, CancellationToken ct);

    /// <summary>
    /// Apply updated settings to an active connection.
    /// </summary>
    Task ApplyAsync(AppSettings settings, CancellationToken ct);

    /// <summary>
    /// Gracefully disconnect and clean up engine resources.
    /// </summary>
    Task DisconnectAsync(CancellationToken ct);
}

public sealed record AutomaticExitSelection(string FeedId, string RowKey, SubscriptionServerPreference Previous);

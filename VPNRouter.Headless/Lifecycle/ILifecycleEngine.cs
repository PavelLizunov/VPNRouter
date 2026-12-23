#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Headless.Lifecycle;

/// <summary>
/// Core engine abstraction decoupling RouterSession from concrete VpnEngine.
/// Enables deterministic lifecycle unit testing without live network or external processes.
/// </summary>
public interface ILifecycleEngine : IAsyncDisposable, IDisposable
{
    bool IsRunning { get; }
    string ActiveProfileName { get; }
    int? SingBoxPid { get; }
    string ActiveConfigMode { get; }
    string ActiveRoutingMode { get; }
    string ActiveServerAddress { get; }
    string? AcceptedServerName => null;
    bool MatchesSubscription(AppSettings settings) => false;
    Task<bool> VerifySubscriptionAsync(AppSettings settings, CancellationToken ct) => Task.FromResult(false);
    Task<TunnelApplyOutcome> ApplySubscriptionAsync(AppSettings settings, CancellationToken ct) =>
        throw new RouterException("unsupported");

    SuperStrictStatus SuperStrictState => SuperStrictStatus.Off;
    bool SupportsSuperStrictGuard() => false;
    SuperStrictGuardResult EnsureSuperStrictGuardArmed(AppSettings settings) =>
        new(false, false, "Super-strict OS enforcement is not supported by this engine.");
    bool ReleaseSuperStrictGuard() => false;

    event Action<int>? SingBoxStarted;
    event Action<int>? Connected;
    event Action<string>? StatusChanged;
    event Action<string>? Warning;

    /// <summary>The engine's sing-box process exited unexpectedly. Engines without crash reporting never raise it.</summary>
    event Action? SingBoxCrashed { add { } remove { } }

    Func<SubscriptionServerPreference, bool>? StillWantsAutomaticExit { get => null; set { } }
    Func<IDisposable?>? TryBeginAutomaticExitApply { get => null; set { } }

    /// <summary>Raised after an automatic replacement is accepted and confirmed by the engine.</summary>
    event Action<AutomaticExitSelection>? AutomaticExitChanged { add { } remove { } }
    event Action<TunnelApplyOutcome>? AutomaticExitRejected { add { } remove { } }

    Task StartAsync(AppSettings settings, CancellationToken ct);
    Task<TunnelApplyOutcome> ApplyAsync(AppSettings settings, CancellationToken ct);
    void Stop();

    /// <summary>
    /// Captures the engine-scoped readiness guard for the given PID.
    /// Evaluated upon receiving the Connected event to ensure typed readiness.
    /// </summary>
    Func<bool>? CaptureReadinessGuard(int pid);

    string? DescribeReadiness(int pid) => null;

    /// <summary>
    /// Optional capability readiness probe. When null, production real-checks sing-box binary on disk.
    /// Injected for fake engines to simulate capability readiness without requiring real binary on disk.
    /// </summary>
    Func<bool>? CapabilityReadinessFunc { get; }
}

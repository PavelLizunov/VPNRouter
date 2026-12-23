using System;
using System.Threading;
using System.Threading.Tasks;
using VPNRouter.Core.Models;
using VPNRouter.Core.Interfaces;

namespace VPNRouter.Headless.Tests;

/// <summary>
/// Controllable fake router session implementing IRouterSession.
/// Used for hermetic offline testing of RouterBackend and feature endpoints.
/// </summary>
public sealed class FakeRouterSession : IRouterSession
{
    public string State { get; set; } = "disconnected";
    public string? ErrorCode { get; set; }
    public bool CanConnect { get; set; } = true;
    public bool SupportsKillSwitch { get; set; } = false;
    public bool SupportsDnsLockdown { get; set; } = false;
    public bool SupportsSuperStrict { get; set; }
    public bool FailGuardRelease { get; set; }
    public int GuardApplyCount { get; private set; }
    public string SuperStrictState { get; private set; } = "off";
    public SuperStrictGuardResult EnsureSuperStrictGuardArmed(AppSettings settings)
    {
        GuardApplyCount++;
        SuperStrictState = SupportsSuperStrict ? "network_blocked" : "unverified";
        return new(SupportsSuperStrict, SupportsSuperStrict);
    }
    public bool ReleaseSuperStrictGuard() => !FailGuardRelease;
    public bool FailApply { get; set; } = false;
    public bool UnconfirmedTunnel { get; set; }
    public bool HasOwnedTunnel => State == "connected" || UnconfirmedTunnel;
    public string? AcceptedServerName => LastSettings?.App.ActiveSubscriptionServer;
    public Func<bool>? VerifyProxy { get; set; }
    public bool MatchesSubscription(AppSettings settings) =>
        State == "connected" && LastSettings?.App.ActiveSubscriptionId == settings.App.ActiveSubscriptionId &&
        LastSettings?.App.ActiveSubscriptionRow == settings.App.ActiveSubscriptionRow;
    public Task<bool> VerifySubscriptionAsync(AppSettings settings, CancellationToken ct) =>
        Task.FromResult(MatchesSubscription(settings) && (VerifyProxy?.Invoke() ?? true));
    public Task ApplySubscriptionAsync(AppSettings settings, CancellationToken ct) => ApplyAsync(settings, ct);

    public Func<SubscriptionServerPreference, bool>? StillWantsAutomaticExit { get; set; }

    public event Action<AutomaticExitSelection>? AutomaticExitChanged;

    public event Action? Changed;

    public int ConnectCallCount { get; private set; }
    public int ApplyCallCount { get; private set; }
    public int DisconnectCallCount { get; private set; }
    public AppSettings? LastSettings { get; private set; }

    public Task ConnectAsync(AppSettings settings, CancellationToken ct)
    {
        ConnectCallCount++;
        LastSettings = settings;
        State = "connected";
        ErrorCode = null;
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    public Task ApplyAsync(AppSettings settings, CancellationToken ct)
    {
        ApplyCallCount++;
        if (FailApply)
        {
            throw new RouterException("internal_error", "Simulated engine apply failure");
        }

        LastSettings = settings;
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    public Task DisconnectAsync(CancellationToken ct)
    {
        DisconnectCallCount++;
        State = "disconnected";
        ErrorCode = null;
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    public void TriggerChanged(string state, string? errorCode = null)
    {
        State = state;
        ErrorCode = errorCode;
        Changed?.Invoke();
    }

    public void TriggerAutomaticExitChanged(AutomaticExitSelection selection, AppSettings? accepted = null)
    {
        if (accepted != null) LastSettings = accepted;
        AutomaticExitChanged?.Invoke(selection);
    }

    public ValueTask DisposeAsync()
    {
        State = "unavailable";
        return ValueTask.CompletedTask;
    }
}

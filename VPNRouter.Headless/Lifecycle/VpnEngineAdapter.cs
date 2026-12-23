#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using VPNRouter.Core;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Models;
using VPNRouter.Core.Platform;
using VPNRouter.Core.Services;

namespace VPNRouter.Headless.Lifecycle;

/// <summary>
/// Production adapter forwarding ILifecycleEngine calls to VPNRouter.Core.Services.VpnEngine.
/// </summary>
public sealed class VpnEngineAdapter : ILifecycleEngine
{
    private readonly VpnEngine _engine;
    private SingBoxRuntimePolicy? _policy;
    private bool _disposed;

    private SingBoxRuntimePolicy? EffectivePolicy => SingBoxRuntimePolicy.Capture(ref _policy);

    public VpnEngineAdapter()
        : this(CreateProductionEngine())
    {
    }

    private static VpnEngine CreateProductionEngine()
    {
        var policy = SingBoxRuntimePolicy.Current ?? (OperatingSystem.IsLinux() ? SingBoxRuntimePolicy.DefaultProduction : null);
        using var _ = SingBoxRuntimePolicy.EnterScope(policy);
        var engine = PlatformServices.CreateVpnEngine(Log.Logger);
        engine.LaunchJournal = new SubscriptionRejectionJournal(AppPaths.ConfigYamlPath);
        return engine;
    }

    public VpnEngineAdapter(VpnEngine engine)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _policy = SingBoxRuntimePolicy.Current ?? (OperatingSystem.IsLinux() ? SingBoxRuntimePolicy.DefaultProduction : null);
        _engine.SingBoxStarted += OnSingBoxStarted;
        _engine.Connected += OnConnected;
        _engine.ReplacementVerified += OnConnected;
        _engine.StatusChanged += OnStatusChanged;
        _engine.Warning += OnWarning;
        _engine.SingBoxCrashed += OnSingBoxCrashed;
        _engine.AutomaticExitChanged += OnAutomaticExitChanged;
    }

    private void OnSingBoxStarted(int pid) => SingBoxStarted?.Invoke(pid);
    private void OnConnected(int pid) => Connected?.Invoke(pid);
    private void OnStatusChanged(string status) => StatusChanged?.Invoke(status);
    private void OnWarning(string warning) => Warning?.Invoke(warning);
    private void OnSingBoxCrashed() => SingBoxCrashed?.Invoke();

    private void OnAutomaticExitChanged(AcceptedTunnelInfo tunnel, SubscriptionServerPreference previous)
    {
        if (_disposed || !ReferenceEquals(tunnel, _engine.AcceptedTunnel)) return;
        if (string.IsNullOrEmpty(tunnel.Server.FeedId) || string.IsNullOrEmpty(tunnel.Server.RowKey)) return;
        AutomaticExitChanged?.Invoke(new AutomaticExitSelection(tunnel.Server.FeedId, tunnel.Server.RowKey, previous));
    }

    public bool IsRunning => _engine.IsRunning;
    public string ActiveProfileName => _engine.ActiveProfileName;
    public int? SingBoxPid => _engine.SingBoxPid;
    public string ActiveConfigMode => _engine.ActiveConfigMode;
    public string ActiveRoutingMode => _engine.ActiveRoutingMode;
    public string ActiveServerAddress => _engine.ActiveServerAddress;
    public string? AcceptedServerName => _engine.AcceptedTunnel?.Server.Name;
    public bool MatchesSubscription(AppSettings settings) => _engine.AcceptedTunnel?.MatchesSubscription(settings) == true;

    public async Task<bool> VerifySubscriptionAsync(AppSettings settings, CancellationToken ct)
    {
        var tunnel = _engine.AcceptedTunnel;
        if (tunnel == null || !tunnel.MatchesSubscription(settings) || _engine.SingBoxPid is not int pid) return false;
        var current = _engine.CaptureReadinessGuard(pid);
        if (!current()) return false;
        using var sanity = new ConfigSanityCheck(Log.Logger);
        var probe = await tunnel.ProbeProxyAsync(sanity, ct, preferHttps: true).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return !probe.IsDead && current() && ReferenceEquals(tunnel, _engine.AcceptedTunnel);
    }

    public Task<TunnelApplyOutcome> ApplySubscriptionAsync(AppSettings settings, CancellationToken ct)
    {
        using var _ = SingBoxRuntimePolicy.EnterScope(EffectivePolicy);
        return _engine.ApplyWithOutcomeAsync(settings, ct, forceRestart: true, verifySubscription: true);
    }
    public SuperStrictStatus SuperStrictState => _engine.ReadVerifiedSuperStrictState();

    public bool SupportsSuperStrictGuard() => _engine.SupportsSuperStrictGuard();
    public SuperStrictGuardResult EnsureSuperStrictGuardArmed(AppSettings settings) =>
        _engine.EnsureSuperStrictGuardArmed(settings);
    public bool ReleaseSuperStrictGuard() => _engine.ReleaseSuperStrictGuard();

    public event Action<int>? SingBoxStarted;
    public event Action<int>? Connected;
    public event Action<string>? StatusChanged;
    public event Action<string>? Warning;
    public event Action? SingBoxCrashed;
    public event Action<AutomaticExitSelection>? AutomaticExitChanged;
    public event Action<TunnelApplyOutcome>? AutomaticExitRejected
    {
        add => _engine.AutomaticExitRejected += value;
        remove => _engine.AutomaticExitRejected -= value;
    }


    public Func<IDisposable?>? TryBeginAutomaticExitApply
    {
        get => _engine.TryBeginAutomaticExitApply;
        set => _engine.TryBeginAutomaticExitApply = value;
    }

    public Func<SubscriptionServerPreference, bool>? StillWantsAutomaticExit
    {
        get => _engine.StillWantsAutomaticExit;
        set => _engine.StillWantsAutomaticExit = value;
    }

    public Task StartAsync(AppSettings settings, CancellationToken ct)
    {
        using var _ = SingBoxRuntimePolicy.EnterScope(EffectivePolicy);
        return _engine.StartAsync(settings, ct);
    }

    public Task<TunnelApplyOutcome> ApplyAsync(AppSettings settings, CancellationToken ct)
    {
        using var _ = SingBoxRuntimePolicy.EnterScope(EffectivePolicy);
        return _engine.ApplyWithOutcomeAsync(settings, ct);
    }

    public void Stop()
    {
        using var _ = SingBoxRuntimePolicy.EnterScope(EffectivePolicy);
        _engine.Stop();
    }

    public Func<bool>? CaptureReadinessGuard(int pid)
        => _engine.CaptureReadinessGuard(pid);

    public string? DescribeReadiness(int pid)
        => _engine.DescribeReadiness(pid);

    public Func<bool>? CapabilityReadinessFunc => null;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        using var _ = SingBoxRuntimePolicy.EnterScope(EffectivePolicy);
        _engine.SingBoxStarted -= OnSingBoxStarted;
        _engine.Connected -= OnConnected;
        _engine.ReplacementVerified -= OnConnected;
        _engine.StatusChanged -= OnStatusChanged;
        _engine.Warning -= OnWarning;
        _engine.SingBoxCrashed -= OnSingBoxCrashed;
        _engine.AutomaticExitChanged -= OnAutomaticExitChanged;
        AutomaticExitChanged = null;
        _engine.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}

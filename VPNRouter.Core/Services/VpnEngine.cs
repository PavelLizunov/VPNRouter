using System.IO;
using System.Text.Json;
using Serilog;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Models;
using VPNRouter.Core.Platform.macOS;

namespace VPNRouter.Core.Services;

public enum TunnelApplyOutcome
{
    Applied,
    RejectedPreviousRuntimeLive,
    RolledBack,
    TunnelUnavailable,
}

public partial class VpnEngine : IDisposable
{
    private SingBoxManager? _singBox;
    private HealthMonitor? _healthMonitor;
    private IProcessMonitor? _etw;
    private IFirewallManager? _firewall;
    private bool _retainReplacementFirewall;
    private volatile bool _superStrictRequested;
    private volatile bool _superStrictGuardVerified;
    private volatile bool _superStrictTransition;
    private Profile? _activeProfile;
    private ScanResult? _scanResult;
    private readonly IProcessScanner _scanner;
    private readonly Func<IFirewallManager> _firewallFactory;
    private readonly Func<IProcessMonitor> _monitorFactory;
    private readonly IWindowsDnsHardening _dnsHardening;
    private readonly IUnixDnsHardening _unixDns;
    private readonly ISplitTunnelDriver? _splitDriver;
    private readonly ILogger? _logger;

    private ConfigSanityCheck? _sanityCheck;
    private AutoFailoverEngine? _failover;
    private long _failoverGeneration;
    private AppSettings? _failoverSettingsContext;
    private bool _skipVpnConflictCheck;
    private volatile bool _callerOwnsStartupRetry;
    private CancellationTokenSource? _probeCts;
    private bool _startupIncomplete;

    internal SubscriptionRejectionJournal? LaunchJournal { get; set; }

    private static Func<bool>? JournalAdmission(SubscriptionRejectionJournal? journal, AppSettings settings) =>
        journal?.CaptureAdmission(settings);

    private static Func<bool>? CombineAdmission(Func<bool>? first, Func<bool>? second) =>
        first == null ? second : second == null ? first : () => first() && second();

    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private CancellationTokenSource? _sessionCts;

    private volatile bool _warmupConfirmed;

    private volatile bool _postStartPhase;

    private ConnectionHealthState? _connHealth;
    private ClashLogStream? _connHealthStream;

    private bool _disposed;
    private SingBoxRuntimePolicy? _policy;

    private SingBoxRuntimePolicy? EffectivePolicy => SingBoxRuntimePolicy.Capture(ref _policy);

    public bool IsRunning => _singBox?.IsRunning() ?? false;
    public string ActiveProfileName => _activeProfile?.Name ?? string.Empty;
    public int? SingBoxPid => _singBox?.Pid;
    // Unix readiness uses Clash, which can be unavailable while the owned process is alive.
    internal bool RequireCompleteRuleSetsOnStart { get; set; }
    internal Func<IProcessHandle, string, CancellationToken, Task<bool>>? ConfirmServiceReplacement { get; set; }
    public bool HasActiveTunnel => _singBox is { } manager && (manager.ExactStopUnconfirmed || manager.HasActiveTunnel);
    public List<string> MonitoredProcesses => _scanResult?.ProcessNames ?? new();

    public string ActiveConfigMode { get; private set; } = "generated";

    public string ActiveRoutingMode { get; private set; } = "split";

    public string ActiveServerAddress { get; private set; } = string.Empty;

    internal bool? VerifiedPrimaryIpv6 => _singBox?.VerifiedPrimaryIpv6;
    internal AcceptedTunnelInfo? AcceptedTunnel => Volatile.Read(ref _acceptedTunnel);
    private AcceptedTunnelInfo? _acceptedTunnel;

    internal void CommitTunnelInfo(AcceptedTunnelInfo tunnel) => Volatile.Write(ref _acceptedTunnel, tunnel);

    internal string TunFingerprint { get; private set; } = string.Empty;

    internal string ActiveAppRoutingFingerprint { get; private set; } = string.Empty;

    internal bool SkipVpnConflictCheckSnapshot => _skipVpnConflictCheck;

    // A caller-begun start may keep replacement selection (for example the desktop Connect retry
    // loop). Typed readiness ends that window so ordinary post-connect recovery resumes.
    internal bool CallerOwnsReplacementSelection => _callerOwnsStartupRetry;

    internal void EnterPostStartPhase() => _postStartPhase = true;

    public event Action<string>? StatusChanged;

    public event Action<string, int>? ProcessDetected;

    public event Action<int, int>? RestartAttempted;

    public event Action<string>? Warning;

    public event Action<int>? SingBoxStarted;

    public event Action<int>? Connected;

    internal event Action<RetainedExitCheck>? ExitCheckUnverified;

    /// <summary>The current sing-box process exited unexpectedly.</summary>
    public event Action? SingBoxCrashed;

    public SuperStrictStatus SuperStrictState =>
        SuperStrictPolicy.EvaluateStatus(_superStrictRequested, _superStrictGuardVerified, !_superStrictTransition && _warmupConfirmed && IsRunning);

    internal SuperStrictStatus ReadVerifiedSuperStrictState()
    {
        var state = SuperStrictState;
        if (state is SuperStrictStatus.Off or SuperStrictStatus.Unverified) return state;
        return _firewall is ISuperStrictFirewall guard && guard.VerifySuperStrictActive()
            ? SuperStrictState : SuperStrictStatus.Unverified;
    }

    public event Action<SuperStrictStatus>? SuperStrictStateChanged;

    internal void NotifySuperStrictState() =>
        SuperStrictStateChanged?.Invoke(SuperStrictState);

    internal static SuperStrictGuardSpec BuildSuperStrictGuardSpec(
        AppSettings settings, string? configJson, ILogger? logger = null)
    {
        IReadOnlyList<FirewallEndpoint> endpoints = Array.Empty<FirewallEndpoint>();
        if (!string.IsNullOrWhiteSpace(configJson))
        {
            endpoints = Platform.FirewallEndpointExtractor.Extract(configJson, logger: logger);
        }

        // A disconnected guard has no dial permissions. Only grant the validated candidate's first hop.
        var tunName = ConfigGenerator.GetTunInterfaceName(settings.Tun);
        var allowIpv6 = settings.Tun.Ipv6Enabled && !settings.App.ForceIpv4Only;
        var singBoxPath = endpoints.Count == 0 ? null : AppPaths.DeployedSingBoxExePath(settings.SingBox);
        return new SuperStrictGuardSpec(tunName, allowIpv6, endpoints, singBoxPath, PersistAcrossBoot: true);
    }

    public bool SupportsSuperStrictGuard()
    {
        if (_firewall is ISuperStrictFirewall existing)
            return existing.SupportsSuperStrict();
        using var probe = _firewallFactory();
        return probe is ISuperStrictFirewall ss && ss.SupportsSuperStrict();
    }

    public SuperStrictGuardResult EnsureSuperStrictGuardArmed(AppSettings settings, string? configJson = null)
    {
        _firewall ??= _firewallFactory();
        _superStrictRequested = true;
        if (_firewall is not ISuperStrictFirewall ss)
        {
            _superStrictGuardVerified = false;
            NotifySuperStrictState();
            return new SuperStrictGuardResult(false, false, "OS-level Super-strict guard is not available on this platform.");
        }

        var spec = BuildSuperStrictGuardSpec(settings, configJson, _logger);
        var result = ss.ApplySuperStrict(spec);
        _superStrictGuardVerified = result.Applied && result.Verified;
        NotifySuperStrictState();
        return result;
    }

    public bool ReleaseSuperStrictGuard()
    {
        var released = true;
        try
        {
            if (_firewall is ISuperStrictFirewall existing)
            {
                released = existing.ReleaseSuperStrict();
            }
            else
            {
                using var transient = _firewallFactory();
                if (transient is ISuperStrictFirewall ss)
                    released = ss.ReleaseSuperStrict();
            }
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "[VpnEngine] Failed to release Super-strict OS guard");
            released = false;
        }

        if (released)
        {
            if (_superStrictRequested && !IsRunning)
            {
                try { _dnsHardening.Restore(_logger); }
                catch (Exception ex) { _logger?.Warning(ex, "[VpnEngine] DNS restoration failed"); }
                try { _unixDns.Restore(_logger); }
                catch (Exception ex) { _logger?.Warning(ex, "[VpnEngine] Unix DNS restoration failed"); }
            }
            _superStrictRequested = false;
            _superStrictGuardVerified = false;
            NotifySuperStrictState();
        }
        else
        {
            _superStrictGuardVerified = false;
            NotifySuperStrictState();
        }
        return released;
    }

    // Names the first readiness condition that fails for pid, or null when ready.
    internal string? DescribeReadiness(int pid)
    {
        if (_disposed) return "disposed";
        if (!_warmupConfirmed) return "warmup not confirmed";
        if (_singBox == null) return "no sing-box manager";
        if (_sessionCts == null || _sessionCts.IsCancellationRequested) return "no live session";
        var handle = _singBox.OwnedProcessHandle;
        if (handle == null || handle.HasExited) return "no live process handle";
        if (_singBox.Pid != pid) return $"pid {_singBox.Pid} != {pid}";
        if (_singBox.State != SingBoxState.Running) return $"sing-box state {_singBox.State}";
        return null;
    }

    internal Func<bool> CaptureReadinessGuard(int pid)
    {
        if (_disposed) return () => false;
        var capturedSingBox = _singBox;
        var capturedSessionCts = _sessionCts;
        var capturedGeneration = _failoverGeneration;
        var capturedHandle = capturedSingBox?.OwnedProcessHandle;

        return () =>
        {
            try
            {
                if (_disposed) return false;
                if (!_warmupConfirmed) return false;
                if (capturedSingBox == null || !ReferenceEquals(_singBox, capturedSingBox)) return false;
                if (capturedSessionCts == null || !ReferenceEquals(_sessionCts, capturedSessionCts) || capturedSessionCts.IsCancellationRequested) return false;
                if (_failoverGeneration != capturedGeneration) return false;
                if (capturedHandle == null || !ReferenceEquals(_singBox.OwnedProcessHandle, capturedHandle)) return false;
                if (capturedSingBox.Pid != pid) return false;
                if (capturedHandle.HasExited) return false;
                if (capturedSingBox.State != SingBoxState.Running) return false;
                return true;
            }
            catch
            {
                return false;
            }
        };
    }

    public event Action<string>? AutoFailoverTriggered;

    public event Action<bool>? TrueSplitEngagedChanged;
    public event Action<TrueSplitState, string>? TrueSplitStateChanged;

    public TrueSplitState CurrentTrueSplitState { get; private set; } = TrueSplitState.NotApplicable;

    [Obsolete(
        "Use PlatformServices.CreateVpnEngine — direct construction bypasses " +
        "the platform-specific scanner / firewall / monitor wiring. This " +
        "warning is non-fatal during Phase 3; will become an error in " +
        "Phase 4 once all call sites are migrated.",
        error: false)]
    public VpnEngine(
        IProcessScanner scanner,
        Func<IFirewallManager> firewallFactory,
        Func<IProcessMonitor> monitorFactory,
        ILogger? logger = null,
        IWindowsDnsHardening? dnsHardening = null,
        IUnixDnsHardening? unixDnsHardening = null,
        ISplitTunnelDriver? splitDriver = null)
    {
        _scanner = scanner;
        _firewallFactory = firewallFactory;
        _monitorFactory = monitorFactory;
        _logger = logger;
        _splitDriver = splitDriver;
        if (_splitDriver is not null)
            _splitDriver.EngagedChanged += engaged => TrueSplitEngagedChanged?.Invoke(engaged);
        _dnsHardening = dnsHardening ?? WindowsDnsHardeningImpl.Default;
        _unixDns = unixDnsHardening ?? NullUnixDnsHardening.Default;
        _policy = SingBoxRuntimePolicy.Current;
        try { _unixDns.RestoreStrandedIfAny(_logger); } catch { }
    }

    internal static AppSettings CopySessionSettings(AppSettings settings)
    {
        var snapshot = SettingsLoader.Copy(settings);
        if (settings.Tun?.AutoDetectedExcludeAddress is { Count: > 0 } detected)
            snapshot.Tun.AutoDetectedExcludeAddress = [.. detected];
        return snapshot;
    }

    public Task StartAsync(AppSettings settings, CancellationToken ct = default, bool skipVpnConflictCheck = false) =>
        StartAsync(settings, ct, skipVpnConflictCheck, restoreAcceptedImport: false);

    internal async Task StartAsync(AppSettings settings, CancellationToken ct, bool skipVpnConflictCheck, bool restoreAcceptedImport,
        Func<bool>? mayLaunchTunnel = null, bool callerOwnsStartupRetry = false)
    {
        var policy = EffectivePolicy;
        using var _ = SingBoxRuntimePolicy.EnterScope(policy);
        policy?.Authorize(SingBoxRuntimeOperation.Start);
        settings = CopySessionSettings(settings);

        await _lifecycleGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (mayLaunchTunnel?.Invoke() == false)
                throw new InvalidOperationException("The saved route changed before the tunnel could start.");
            await StartSessionGatedAsync(settings, ct, skipVpnConflictCheck, restoreAcceptedImport,
                mayLaunchTunnel: mayLaunchTunnel, callerOwnsStartupRetry: callerOwnsStartupRetry).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private async Task StartSessionGatedAsync(AppSettings settings, CancellationToken ct, bool skipVpnConflictCheck,
        bool restoreAcceptedImport = false, string? sessionImportJson = null, bool deferActiveProfileSave = false,
        Func<bool>? mayLaunchTunnel = null, bool callerOwnsStartupRetry = false)
    {
        VlessServersResolver.ThrowIfRetiredSelection(settings);
        if (_startupIncomplete || (ConfirmServiceReplacement != null && HasLiveOrStartingSingBox() &&
            _singBox != null && _healthMonitor?.IsMonitoring(_singBox) != true))
            RetireIncompleteStartup();

        if (HasLiveOrStartingSingBox())
        {
            _logger?.Warning(
                "[VpnEngine] StartAsync ignored - sing-box already {State} (PID {Pid}); use ApplyAsync/ReloadConfigJson for reconfigure",
                _singBox?.State,
                SingBoxPid);
            return;
        }

        _sessionCts?.Cancel();
        if (_singBox != null || _healthMonitor != null) TeardownInternal();
        _sessionCts?.Dispose();
        _sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _callerOwnsStartupRetry = callerOwnsStartupRetry;
        ResetFailoverContext(settings);
        await StartAsyncInternal(settings, _sessionCts.Token, skipVpnConflictCheck,
            restoreAcceptedImport: restoreAcceptedImport, sessionImportJson: sessionImportJson,
            deferActiveProfileSave: deferActiveProfileSave, mayLaunchTunnel: mayLaunchTunnel).ConfigureAwait(false);
    }

    private void RetireIncompleteStartup()
    {
        // Keep this flag and exact ownership if the child cannot be stopped. A retry must finish
        // cleanup before treating any running child as a successful start.
        _startupIncomplete = true;
        _probeCts?.Cancel();
        _healthMonitor?.Stop();
        TeardownInternal();
        _startupIncomplete = false;
    }

    private bool HasLiveOrStartingSingBox()
    {
        var singBox = _singBox;
        if (singBox == null) return false;

        if (singBox.State is SingBoxState.Starting or SingBoxState.Restarting)
            return true;

        return singBox.ExactStopUnconfirmed ||
            (singBox.OwnedProcessHandle is { } child && child.QueryHasExited() != true) ||
            singBox.HasActiveTunnel;
    }

    internal async Task StartAsyncInternal(AppSettings settings, CancellationToken ct, bool skipVpnConflictCheck,
        Action<Func<bool>?>? retireAfterValidation = null, bool restoreAcceptedImport = false, string? sessionImportJson = null,
        bool deferActiveProfileSave = false, Func<bool>? mayLaunchTunnel = null)
    {
        var journal = LaunchJournal;
        var restartAdmission = JournalAdmission(journal, settings);
        var startupAdmission = CombineAdmission(restartAdmission, mayLaunchTunnel);
        if (startupAdmission != null)
            startupAdmission = CombineAdmission(() => !ct.IsCancellationRequested, startupAdmission);

        bool preparingNewRuntime = false;
        async Task PrepareRuntimeAsync()
        {
            ct.ThrowIfCancellationRequested();
            retireAfterValidation?.Invoke(startupAdmission);
            preparingNewRuntime = _startupIncomplete = true;
            _skipVpnConflictCheck = skipVpnConflictCheck;
            _warmupConfirmed = false;
            _postStartPhase = false;
            if (_splitDriver is not null)
            {
                using var reservation = new TunOwnershipLock(_logger);
                if (reservation.TryReserveForCleanup())
                    await _splitDriver.SweepStaleStateAsync(ct).ConfigureAwait(false);
            }
        }

        var isSuperStrict = SuperStrictPolicy.IsEnabled(settings);
        if (isSuperStrict)
            _superStrictRequested = true;

        var host = new VpnEngineStartupHost(this, mayLaunchTunnel);
        var pipeline = new StartupPipeline(host, dnsHardening: _dnsHardening);
        var mode = retireAfterValidation == null ? StartupMode.ColdStart : StartupMode.AutoFailover;
        try
        {
            if (restartAdmission?.Invoke() == false)
                throw new TunnelLaunchRejectedException();
            if (mode == StartupMode.ColdStart)
            {
                if (isSuperStrict)
                {
                    var guard = EnsureSuperStrictGuardArmed(settings);
                    if (!guard.Applied || !guard.Verified)
                        throw new SuperStrictGuardUnavailableException(
                            guard.Error ?? "Cannot verify VPN protection before startup.");
                }
                await PrepareRuntimeAsync().ConfigureAwait(false);
            }

            var result = await pipeline.ExecuteAsync(
                new StartupContext(settings, mode, skipVpnConflictCheck)
                {
                    RequireCompleteRuleSets = RequireCompleteRuleSetsOnStart,
                    DeferActiveProfileSave = deferActiveProfileSave,
                    RestoreAcceptedImport = restoreAcceptedImport,
                    SessionImportJson = sessionImportJson,
                    MayLaunchTunnel = startupAdmission,
                    LaunchJournal = journal,
                    GetRestartAdmission = tunnel => RestartAdmission(restartAdmission, tunnel, settings)
                }, ct,
                retireAfterValidation: mode == StartupMode.AutoFailover ? PrepareRuntimeAsync : null);

            if (result.EarlyReturn)
            {
                _logger?.Information(
                    "[VpnEngine] StartAsync: F-E re-entry handled by inner call (outer aborting)");
                return;
            }

            if (isSuperStrict)
            {
                _superStrictGuardVerified = _firewall is ISuperStrictFirewall ss && ss.VerifySuperStrictActive();
                NotifySuperStrictState();
                if (!_superStrictGuardVerified)
                    throw new SuperStrictGuardUnavailableException("VPN protection was lost during startup.");
            }

            ActiveAppRoutingFingerprint = ConfigGenerator.ComputeAppRoutingFingerprint(
                _scanResult?.ProcessNames ?? [],
                settings);

            ApplyUnixDnsSettings(settings);

            await TryEngageSplitDriverAsync(settings, ct).ConfigureAwait(false);
            _startupIncomplete = false;
        }
        catch when (preparingNewRuntime)
        {
            if (isSuperStrict)
            {
                _superStrictGuardVerified = _firewall is ISuperStrictFirewall ss && ss.VerifySuperStrictActive();
                NotifySuperStrictState();
            }
            RetireIncompleteStartup();
            throw;
        }
    }

    private void ApplyUnixDnsSettings(AppSettings settings)
    {
        var isLinux = OperatingSystem.IsLinux();
        var managesLinuxDns = isLinux && EffectivePolicy != null;
        if (SuperStrictPolicy.EffectiveDnsLeakLockdown(settings)
            || (managesLinuxDns && Platform.Linux.LinuxDnsHardening.ShouldSteerResolver(settings)))
        {
            try
            {
                var gateway = isLinux
                    ? Platform.Linux.LinuxDnsHardening.DeriveDnsTarget(settings.Tun?.Ipv4Address)
                    : Platform.Unix.MacDnsParsers.DeriveDnsTarget(settings.Tun?.Ipv4Address);
                if (!string.IsNullOrEmpty(gateway))
                    _unixDns.Apply(gateway!, _logger);
            }
            catch (Exception ex)
            {
                _logger?.Warning(ex, "[VpnEngine] Unix DNS hardening Apply failed (non-fatal)");
            }
        }
        else if (managesLinuxDns)
        {
            _unixDns.Restore(_logger);
        }
    }

    public async Task<bool> ApplyAsync(AppSettings settings, CancellationToken ct = default, bool forceRestart = false) =>
        await ApplyWithOutcomeAsync(settings, ct, forceRestart).ConfigureAwait(false) == TunnelApplyOutcome.Applied;

    internal Task<TunnelApplyOutcome> ApplyWithOutcomeAsync(AppSettings settings, CancellationToken ct = default,
        bool forceRestart = false, Func<bool>? mayReplaceTunnel = null, bool verifySubscription = false) =>
        ApplySettingsWithGateAsync(settings, ct, forceRestart, mayReplaceTunnel, verifySubscription);

    internal async Task<bool> ApplyGuardedSettingsAsync(AppSettings settings, Func<bool> mayReplaceTunnel, CancellationToken ct,
        bool forceRestart = false) =>
        await ApplySettingsWithGateAsync(settings, ct, forceRestart, mayReplaceTunnel).ConfigureAwait(false) == TunnelApplyOutcome.Applied;

    private async Task<TunnelApplyOutcome> ApplySettingsWithGateAsync(AppSettings settings, CancellationToken ct, bool forceRestart,
        Func<bool>? mayReplaceTunnel, bool verifySubscription = false)
    {
        settings = CopySessionSettings(settings);
        verifySubscription |= SubscriptionServerPreference.For(settings.App)?.IsAutomatic() == true;
        await _lifecycleGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (mayReplaceTunnel?.Invoke() == false) return RejectedWithoutReplacement();
            return await ApplyGatedAsync(settings, ct, forceRestart, verifySelection: verifySubscription,
                verifyRoute: verifySubscription ? tunnel => tunnel.MatchesSubscription(settings) : null,
                mayReplaceTunnel: mayReplaceTunnel, verifyProxy: verifySubscription).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private TunnelApplyOutcome RejectedWithoutReplacement() =>
        _sessionCts is { IsCancellationRequested: false } && _singBox is { } manager &&
        manager.IsRuntimeIdentityLive(manager.CaptureRuntimeIdentity())
            ? TunnelApplyOutcome.RejectedPreviousRuntimeLive
            : TunnelApplyOutcome.TunnelUnavailable;

    private async Task<TunnelApplyOutcome> ApplyGatedAsync(AppSettings settings, CancellationToken ct, bool forceRestart, bool verifySelection = false,
        Func<AcceptedTunnelInfo, bool>? verifyRoute = null, Func<bool>? mayReplaceTunnel = null, bool verifyProxy = false)
    {
        if (VlessServersResolver.HasRetiredSelection(settings))
        {
            OnStatus(Localization.Strings.RetiredDnsTunnelSelection);
            return RejectedWithoutReplacement();
        }

        if (_sessionCts is null || _sessionCts.IsCancellationRequested)
        {
            _logger?.Warning("[VpnEngine] Apply skipped — no active session (stopped or never started)");
            return TunnelApplyOutcome.TunnelUnavailable;
        }

        if (_singBox == null || !HasActiveTunnel)
        {
            _logger?.Warning("[VpnEngine] Apply called but sing-box not running");
            return TunnelApplyOutcome.TunnelUnavailable;
        }

        if (_startupIncomplete || (ConfirmServiceReplacement != null && _healthMonitor?.IsMonitoring(_singBox) != true))
        {
            _logger?.Warning("[VpnEngine] Apply skipped while service recovery is unavailable");
            return RejectedWithoutReplacement();
        }

        var oldConfigMode = ActiveConfigMode;
        var oldRoutingMode = ActiveRoutingMode;
        var oldTunFingerprint = TunFingerprint;
        var oldAppRoutingFingerprint = ActiveAppRoutingFingerprint;
        var oldServerAddress = ActiveServerAddress;
        var oldProfile = _activeProfile;
        var oldScanResult = _scanResult;
        var configCommitted = false;
        var previousSettings = _failoverSettingsContext;
        var rollbackAdmission = _singBox.MayRestartAcceptedTunnel;
        var launchJournal = LaunchJournal ?? _singBox.LaunchJournal;
        var acceptedAdmission = JournalAdmission(launchJournal, settings);
        var routeAdmission = CombineAdmission(acceptedAdmission, mayReplaceTunnel);
        bool CandidateAdmission() => !ct.IsCancellationRequested && !_sessionCts.IsCancellationRequested &&
            routeAdmission?.Invoke() != false;
        bool pausedHealth = false;
        bool pausedStrictDnsFailedOver = false;
        AutomaticExitMonitor.RetryState? pausedAutomaticRetry = null;
        bool pausedTelemetry = false;
        string? lastGoodJson = null;
        SingBoxManager.RuntimeIdentity? replacementRuntimeIdentity = null;
        long baselineRetirementGeneration = 0;
        bool rolledBack = false;
        bool applyProtectionArmed = false;
        bool previousWasSuperStrict = _superStrictRequested;
        bool armedSpeculativeSuperStrict = false;

        void RestoreBaselineGuard(bool live)
        {
            if (!_superStrictTransition) return;
            try
            {
                if (previousWasSuperStrict)
                {
                    _superStrictRequested = true;
                    _superStrictGuardVerified = false;
                    if (previousSettings != null && _firewall is ISuperStrictFirewall guard)
                    {
                        var restored = guard.ApplySuperStrict(BuildSuperStrictGuardSpec(
                            previousSettings, live ? lastGoodJson : null, _logger));
                        _superStrictGuardVerified = restored.Applied && restored.Verified;
                    }
                    if (!_superStrictGuardVerified)
                        _logger?.Error("[VpnEngine] Could not verify the restored Super-strict firewall policy");
                }
                else if (armedSpeculativeSuperStrict && !ReleaseSuperStrictGuard())
                {
                    _logger?.Error("[VpnEngine] Could not release the rejected Super-strict policy");
                }
            }
            catch (Exception ex)
            {
                _superStrictGuardVerified = false;
                _logger?.Error("[VpnEngine] Super-strict rollback failed ({ExceptionType})", ex.GetType().Name);
            }
        }

        IProcessHandle? confirmedServiceHandle = null;

        bool PreviousRuntimeRetired() => replacementRuntimeIdentity.HasValue &&
            _singBox.RetirementGeneration != baselineRetirementGeneration;

        SingBoxManager.RuntimeIdentity BaselineIdentity() => replacementRuntimeIdentity ?? _singBox.CaptureRuntimeIdentity();

        bool BaselineRuntimeIsLive() => !_sessionCts.IsCancellationRequested && _singBox.IsRuntimeIdentityLive(BaselineIdentity());

        bool BaselineRuntimeRetained() => _singBox.RetainsRuntimeIdentity(BaselineIdentity());

        TunnelApplyOutcome RejectedBaseline(bool isLive) => isLive
            ? TunnelApplyOutcome.RejectedPreviousRuntimeLive
            : TunnelApplyOutcome.TunnelUnavailable;

        bool ReleaseApplyProtection()
        {
            try
            {
                if (_firewall is MacFirewallManager macFirewall)
                    return macFirewall.TryDisableBlockRules();
                _firewall?.DisableBlockRules();
                return true;
            }
            catch (Exception ex)
            {
                _logger?.Warning(ex, "[VpnEngine] Could not release temporary apply protection");
                return false;
            }
        }

        void ReleaseApplyProtectionOrRetry(string reason)
        {
            if (!applyProtectionArmed) return;
            if (ReleaseApplyProtection())
            {
                applyProtectionArmed = false;
                return;
            }

            _logger?.Warning("[VpnEngine] Temporary apply protection could not be released {Reason}", reason);
            _healthMonitor?.ScheduleBlockRuleReleaseRetry();
        }

        void RestoreActiveBaseline(bool activeBaselineIsLive)
        {
            ActiveConfigMode = oldConfigMode;
            ActiveRoutingMode = oldRoutingMode;
            TunFingerprint = oldTunFingerprint;
            ActiveAppRoutingFingerprint = oldAppRoutingFingerprint;
            ActiveServerAddress = oldServerAddress;
            _activeProfile = oldProfile;
            _scanResult = oldScanResult;

            if (!activeBaselineIsLive)
            {
                // Neither the accepted runtime nor a confirmed rollback is available.
                Volatile.Write(ref _acceptedTunnel, null);
                _warmupConfirmed = false;
            }

            if (pausedTelemetry && previousSettings != null && !_sessionCts.IsCancellationRequested &&
                activeBaselineIsLive)
            {
                pausedTelemetry = false;
                TryStartConnectionHealthStream(previousSettings);
            }
            if (pausedHealth && oldProfile != null && previousSettings != null &&
                !_sessionCts.IsCancellationRequested && activeBaselineIsLive)
            {
                pausedHealth = false;
                _healthMonitor?.ResumeAfterApply(oldProfile, previousSettings, oldScanResult,
                    strictDnsFailedOver: pausedStrictDnsFailedOver, automaticRetry: pausedAutomaticRetry);
            }
        }

        OnStatus("Applying config changes...");

        try
        {
            var host = new VpnEngineStartupHost(this);
            var pipeline = new StartupPipeline(host, dnsHardening: _dnsHardening);
            var result = await pipeline.ExecuteAsync(
                new StartupContext(settings, StartupMode.HotReload),
                ct);

            if (!result.Success || result.ConfigJson == null)
                throw new InvalidOperationException("The settings did not produce a tunnel configuration.");

            var configJson = result.ConfigJson;
            if (verifySelection)
            {
                var sanity = _sanityCheck ??= new ConfigSanityCheck(_logger);
                if (sanity.CheckBeforeStart(configJson).IsDead || !await _singBox.CheckCandidateAsync(configJson, ct).ConfigureAwait(false))
                    throw new InvalidOperationException("Selected proxy configuration failed validation");
            }

            var newSuperStrict = SuperStrictPolicy.IsEnabled(settings);
            var newConfigMode = (settings.App.ConfigMode ?? "generated")
                .Equals("custom", StringComparison.OrdinalIgnoreCase)
                ? "custom"
                : "generated";
            var newRoutingMode = SuperStrictPolicy.EffectiveRoutingMode(settings)
                .Equals("full", StringComparison.OrdinalIgnoreCase)
                ? "full"
                : "split";
            var newTunFingerprint = ComputeTunFingerprint(settings.Tun, newSuperStrict);
            var newAppRoutingFingerprint = ConfigGenerator.ComputeAppRoutingFingerprint(
                _scanResult?.ProcessNames ?? [],
                settings);
            var (configModeChanged, routingModeChanged, tunChanged, appRoutingChanged) = DetectStructuralChanges(
                oldConfigMode,
                newConfigMode,
                oldRoutingMode,
                newRoutingMode,
                oldTunFingerprint,
                newTunFingerprint,
                oldAppRoutingFingerprint,
                newAppRoutingFingerprint);

            if (configModeChanged)
            {
                _logger?.Information(
                    "[VpnEngine] ConfigMode change detected ({Old} -> {New}) -- escalating to full restart",
                    oldConfigMode, newConfigMode);
            }

            if (routingModeChanged)
            {
                _logger?.Information(
                    "[VpnEngine] RoutingMode change detected ({Old} -> {New}) -- escalating to full restart so TUN routes are re-laid",
                    oldRoutingMode, newRoutingMode);
            }

            if (tunChanged)
            {
                _logger?.Information(
                    "[VpnEngine] TUN settings change detected -- escalating to full restart. Old fingerprint {Old}, new {New}",
                    oldTunFingerprint, newTunFingerprint);
            }

            if (appRoutingChanged)
            {
                _logger?.Information(
                    "[VpnEngine] Effective app routing change detected -- escalating to full restart so existing TCP connections rejoin under the new Include/Exclude policy");
            }

            forceRestart |= configModeChanged || routingModeChanged || tunChanged || appRoutingChanged;

            // sing-box's Clash API accepts PUT /configs but does not reload anything,
            // so a "hot reload" left the old server and rules running. Restart instead.
            _logger?.Information(forceRestart
                ? "[VpnEngine] Forced full restart (structural change)"
                : "[VpnEngine] Applying config via full restart");

            // Generation can project subscriptions into an otherwise manual
            // profile. Require traffic even without a single row ID to match.
            verifyProxy |= VlessServersResolver.UsesSubscription(settings);
            // Resolve the control endpoint before retiring a live tunnel.
            var controller = _healthMonitor != null || ConfirmServiceReplacement != null || verifySelection || verifyProxy
                ? ClashSingBoxApi.ReadLocalController(configJson) : ((Uri Endpoint, string? Secret)?)null;
            var tunnelInfo = new AcceptedTunnelInfo(settings, configJson, ActiveServerAddress, controller, result.ProxySources);
            if (verifyRoute?.Invoke(tunnelInfo) == false)
                throw new InvalidOperationException("Generated routes do not match the confirmed request.");
            if (controller is { } target)
                await ClashSingBoxApi.ResolveControlTargetsAsync(target.Endpoint, ct).ConfigureAwait(false);
            var confirm = ConfirmServiceReplacement;
            // Quiesce recovery before capturing what is being replaced or its
            // rollback document. Otherwise a concurrent rescan/recovery can
            // replace the runtime between the snapshot and the pause.
            if (_healthMonitor != null)
            {
                (pausedStrictDnsFailedOver, pausedAutomaticRetry) = _healthMonitor.PauseForApply();
                pausedHealth = true;
            }
            replacementRuntimeIdentity = _singBox.CaptureRuntimeIdentity();
            baselineRetirementGeneration = _singBox.RetirementGeneration;

            // Every replacement (desktop Apply, service and import) must be able
            // to restore the configuration the accepted tunnel is running.
            // Refuse the replacement when no rollback snapshot is available.
            var snapshotPath = AppPaths.CurrentConfigPath;
            if (!File.Exists(snapshotPath))
            {
                _logger?.Error("[VpnEngine] Apply refused: the previous applied config is missing, so a failed replacement could not be rolled back");
                var baselineIsLive = BaselineRuntimeIsLive();
                RestoreActiveBaseline(BaselineRuntimeRetained());
                OnStatus("Apply failed: the previous configuration is unavailable. Reconnect to recover.");
                return RejectedBaseline(baselineIsLive);
            }
            try
            {
                lastGoodJson = File.ReadAllText(snapshotPath);
            }
            catch (Exception ex)
            {
                _logger?.Warning(ex, "[VpnEngine] Apply refused: the previous applied config could not be read for rollback");
                var baselineIsLive = BaselineRuntimeIsLive();
                RestoreActiveBaseline(BaselineRuntimeRetained());
                OnStatus("Apply failed: the previous configuration could not be read. Reconnect to recover.");
                return RejectedBaseline(baselineIsLive);
            }

            // Keep configured protection armed from before the stop through any
            // rollback; release it only after the accepted or restored runtime.
            _superStrictTransition = previousWasSuperStrict || newSuperStrict;
            if (_superStrictTransition) NotifySuperStrictState();
            if (newSuperStrict)
            {
                _firewall ??= _firewallFactory();
                if (_firewall is not ISuperStrictFirewall ssFirewall)
                    throw new SuperStrictGuardUnavailableException(
                        "OS-level Super-strict guard is not available on this platform or runtime.");
                var ssResult = ssFirewall.ApplySuperStrict(BuildSuperStrictGuardSpec(settings, configJson, _logger));
                armedSpeculativeSuperStrict = ssResult.Applied && !previousWasSuperStrict;
                if (armedSpeculativeSuperStrict) _superStrictRequested = true;
                if (!ssResult.Applied || !ssResult.Verified)
                    throw new SuperStrictGuardUnavailableException(
                        ssResult.Error ?? "OS-level Super-strict guard could not be verified before apply.");
                _superStrictRequested = true;
                _superStrictGuardVerified = true;
                NotifySuperStrictState();
            }
            else if (oldProfile?.BlockOnVpnFail == true || result.Profile?.BlockOnVpnFail == true)
            {
                try
                {
                    _firewall?.EnableBlockRules();
                    applyProtectionArmed = _firewall != null;
                }
                catch (Exception fwEx)
                {
                    _logger?.Warning(fwEx, "[VpnEngine] Could not arm temporary protection for the replacement");
                }
            }

            // Stop old control requests before replacing the listener or its credentials.
            _probeCts?.Cancel();
            if (_connHealthStream != null)
            {
                _connHealthStream.Dispose();
                _connHealthStream = null;
                pausedTelemetry = true;
            }
            _singBox.LaunchJournal = launchJournal;
            var applyOutcome = _singBox.ReloadConfigJsonWithOutcome(configJson, forceRestart: true,
                mayReplaceTunnel: CandidateAdmission, retainLeaseOnFailure: true);
            if (applyOutcome != ConfigApplyState.Confirmed)
            {
                if (!PreviousRuntimeRetired())
                {
                    var baselineIsLive = BaselineRuntimeIsLive();
                    RestoreBaselineGuard(baselineIsLive);
                    if (baselineIsLive)
                        ReleaseApplyProtectionOrRetry("after the unchanged runtime");
                    RestoreActiveBaseline(BaselineRuntimeRetained());
                    OnStatus("Apply failed: sing-box reload or restart was not confirmed");
                    return RejectedBaseline(baselineIsLive);
                }
                throw new InvalidOperationException("The replacement runtime did not confirm the candidate configuration.");
            }

            if (confirm != null)
            {
                var replacement = _singBox.OwnedProcessHandle;
                using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct, _sessionCts.Token);
                if (replacement == null || !await confirm(replacement, configJson, lifetime.Token).ConfigureAwait(false) ||
                    lifetime.IsCancellationRequested || replacement.QueryHasExited() != false ||
                    !ReferenceEquals(replacement, _singBox.OwnedProcessHandle))
                    throw new InvalidOperationException("The service tunnel did not confirm its replacement configuration.");
                confirmedServiceHandle = replacement;
            }

            // Keep the previous document available for rollback until the exact
            // selected route has carried traffic through the replacement.
            if (verifyProxy)
            {
                var identity = _singBox.CaptureRuntimeIdentity();
                using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct, _sessionCts.Token);
                var sanity = _sanityCheck ??= new ConfigSanityCheck(_logger);
                var resultProbe = await tunnelInfo.ProbeProxyAsync(sanity, lifetime.Token, preferHttps: true).ConfigureAwait(false);
                if (resultProbe.IsDead || lifetime.IsCancellationRequested || !_singBox.IsRuntimeIdentityLive(identity))
                    throw new InvalidOperationException("The replacement failed the proxy readiness check.");
            }

            ActiveConfigMode = newConfigMode;
            ActiveRoutingMode = newRoutingMode;
            TunFingerprint = newTunFingerprint;
            ActiveAppRoutingFingerprint = newAppRoutingFingerprint;
            void AcceptSettings()
            {
                if (!CandidateAdmission()) throw new TunnelLaunchRejectedException();
                if (confirm != null &&
                    (ct.IsCancellationRequested || _sessionCts.IsCancellationRequested ||
                     confirmedServiceHandle?.QueryHasExited() != false ||
                     !ReferenceEquals(confirmedServiceHandle, _singBox.OwnedProcessHandle)))
                    throw new InvalidOperationException("The replacement exited before accepting settings.");

                // The replacement can have a different TUN identity. Verify its
                // guard before publishing it, while rollback is still possible.
                if (newSuperStrict)
                {
                    var guard = EnsureSuperStrictGuardArmed(settings, configJson);
                    if (!guard.Applied || !guard.Verified)
                        throw new SuperStrictGuardUnavailableException(
                            guard.Error ?? "Super-strict OS guard could not be verified after apply.");
                }

                result.PublishAcceptedImport?.Invoke();
                var previousTunnel = AcceptedTunnel;
                CommitTunnelInfo(tunnelInfo);
                try
                {
                    // Only the committed replacement may retire the previous policy.
                    if (!newSuperStrict)
                        ReconcileCommittedProtection(configJson, newRoutingMode, result.Profile ?? _activeProfile, settings);
                }
                catch
                {
                    Interlocked.CompareExchange(ref _acceptedTunnel, previousTunnel, tunnelInfo);
                    throw;
                }
                if (_healthMonitor != null) _healthMonitor.AcceptedImportJson = result.ImportedJson;
                _singBox.MayRestartAcceptedTunnel = RestartAdmission(acceptedAdmission, tunnelInfo, settings);
                ResetFailoverContext(settings);
                configCommitted = true;
                ReleaseApplyProtectionOrRetry("after the accepted replacement");
            }

            if (pausedHealth && result.Profile != null)
                _healthMonitor!.ResumeAfterApply(result.Profile, settings, _scanResult, controller, AcceptSettings);
            else if (confirm == null)
                AcceptSettings();
            else
                throw new InvalidOperationException("Service recovery could not accept the replacement settings.");
            if (newConfigMode == "generated") TryStartConnectionHealthStream(settings);
            // Restart replaces the link and resolved drops its per-link settings.
            ApplyUnixDnsSettings(settings);
            OnStatus($"Applied (restart, PID {_singBox.Pid})");

            await TryEngageSplitDriverAsync(settings, CancellationToken.None).ConfigureAwait(false);
            return TunnelApplyOutcome.Applied;
        }
        catch (Exception ex)
        {
            if (configCommitted)
            {
                ReleaseApplyProtectionOrRetry("after the accepted replacement");
                _logger?.Warning("[VpnEngine] Post-apply step failed ({ExceptionType})", ex.GetType().Name);
                return TunnelApplyOutcome.Applied;
            }
            var previousRuntimeRetired = PreviousRuntimeRetired();
            if (lastGoodJson != null && !_sessionCts.IsCancellationRequested && previousRuntimeRetired &&
                (launchJournal == null || rollbackAdmission != null))
            {
                try
                {
                    bool CanRestore() => !_sessionCts.IsCancellationRequested && rollbackAdmission?.Invoke() != false;
                    rolledBack = _singBox.ReloadConfigJsonWithOutcome(lastGoodJson, forceRestart: true,
                        mayReplaceTunnel: CanRestore, retainLeaseOnFailure: true) == ConfigApplyState.Confirmed;
                    if (!rolledBack) _logger?.Error("[VpnEngine] Tunnel rollback was not confirmed");
                }
                catch (Exception) { _logger?.Error("[VpnEngine] Tunnel rollback failed"); }
            }

            var activeBaselineIsLive = rolledBack || (!previousRuntimeRetired && BaselineRuntimeIsLive());
            var canResumeBaseline = rolledBack || (!previousRuntimeRetired && BaselineRuntimeRetained());
            RestoreBaselineGuard(activeBaselineIsLive);
            if (activeBaselineIsLive)
            {
                if (rolledBack && previousSettings != null)
                {
                    try { ApplyUnixDnsSettings(previousSettings); }
                    catch (Exception) { _logger?.Warning("[VpnEngine] Could not restore DNS steering after rollback"); }
                }
                ReleaseApplyProtectionOrRetry("after the restored runtime");
            }
            else if (!activeBaselineIsLive && !applyProtectionArmed &&
                     !_sessionCts.IsCancellationRequested && oldProfile?.BlockOnVpnFail == true)
            {
                // A live rejected candidate must not be presented as the old
                // accepted tunnel, and configured protection must not be left
                // disarmed while the user reconnects.
                try { _firewall?.EnableBlockRules(); }
                catch (Exception fwEx) { _logger?.Error(fwEx, "[VpnEngine] Failed to arm protection after an unconfirmed apply rollback"); }
            }
            if (!activeBaselineIsLive && previousRuntimeRetired && _singBox.HasActiveTunnel)
            {
                try { _singBox.KillWedgedForRecovery(); }
                catch (Exception) { _logger?.Error("[VpnEngine] Could not stop the unconfirmed replacement tunnel"); }
            }
            RestoreActiveBaseline(canResumeBaseline);
            _logger?.Error("[VpnEngine] Apply failed ({ExceptionType})", ex.GetType().Name);
            OnStatus(canResumeBaseline
                ? "Apply failed: check the selected configuration and required rule sets, then retry."
                : "Apply failed: the previous configuration could not be restored. Reconnect to recover.");
            return rolledBack ? TunnelApplyOutcome.RolledBack : RejectedBaseline(activeBaselineIsLive);
        }
        finally
        {
            if (_superStrictTransition)
            {
                _superStrictTransition = false;
                NotifySuperStrictState();
            }
        }
    }

    private void ReconcileCommittedProtection(string configJson, string routingMode, Profile? profile,
        AppSettings settings)
    {
        if (_superStrictRequested && !ReleaseSuperStrictGuard())
            throw new SuperStrictGuardUnavailableException("The previous VPN protection could not be released.");

        try
        {
            var blockOnFailure = profile?.BlockOnVpnFail == true;
            if (_firewall is FirewallManager windowsFirewall)
                windowsFirewall.UpdateCommittedProfile(_scanResult?.ProcessNames ?? [], blockOnFailure);
            else if (_firewall is ICommittedFirewallConfig committed)
                committed.UpdateCommittedConfig(configJson, blockOnFailure && routingMode == "full");
        }
        catch (Exception ex) { _logger?.Warning(ex, "[VpnEngine] Could not reconcile the committed firewall profile"); }

        if (!settings.App.DnsLeakLockdown)
        {
            try { _dnsHardening.ReconcileLockdownForHealth(tunnelServing: true, settings, _logger); }
            catch (Exception ex) { _logger?.Warning(ex, "[VpnEngine] Could not lift DNS lockdown after apply"); }
        }
    }

    internal bool TryPrepareColdReconnect()
    {
        // A concurrent start/restart may have acquired a process since the desktop checked.
        if (!_lifecycleGate.Wait(0)) return false;
        try
        {
            if (HasLiveOrStartingSingBox()) return false;
            _sessionCts?.Cancel();
            EndSession();
            return true;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public void Stop() => Stop(onlyOwnedSession: false);

    internal void StopOwnedSession() => Stop(onlyOwnedSession: true);

    private void Stop(bool onlyOwnedSession)
    {
        try { _sessionCts?.Cancel(); } catch { }
        try { _healthMonitor?.Stop(); } catch { }
        _lifecycleGate.Wait();
        try
        {
            // A child with unreadable exit status still belongs to its manager.
            if (!onlyOwnedSession || _singBox != null || _healthMonitor != null || _etw != null
                || _connHealthStream != null || _firewall != null)
                EndSession(releaseRetainedFirewall: true);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private void EndSession(bool releaseRetainedFirewall = false)
    {
        _failoverGeneration++;
        _failover = null;
        _callerOwnsStartupRetry = false;
        TeardownInternal(releaseRetainedFirewall);
    }

    private void FinishReplacementFirewall()
    {
        if (!_retainReplacementFirewall || _firewall is not { } firewall ||
            _singBox?.OwnedProcessHandle?.QueryHasExited() != false) return;

        try
        {
            if (_activeProfile?.BlockOnVpnFail == true)
                firewall.CreateBlockRules(_scanResult?.ProcessNames ?? [], ActiveRoutingMode == "full");
            else
                firewall.DeleteAllRules();
            _retainReplacementFirewall = false;
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "[VpnEngine] Failed to reconfigure the firewall after accepting a replacement");
        }
    }

    private void TeardownInternal(bool releaseRetainedFirewall = false)
    {
        OnStatus("Stopping...");

        if (_singBox is { } manager &&
            !(_healthMonitor?.TryRetireForFailover(manager.TryRetireForReplacement) ?? manager.TryRetireForReplacement()))
        {
            OnStatus("Tunnel stop was not confirmed. Retry disconnect.");
            throw new InvalidOperationException("Tunnel stop was not confirmed.");
        }

        try { _probeCts?.Cancel(); } catch { }
        _warmupConfirmed = false;
        // Dispose the health monitor before sing-box, or its poll sees sing-box exiting and restarts it mid-stop.
        try { _healthMonitor?.Dispose(); } catch { }

        try { _splitDriver?.DisengageAsync(CancellationToken.None).Wait(TimeSpan.FromSeconds(5)); } catch { }

        try { _connHealthStream?.Stop(); } catch { }
        try { _connHealthStream?.Dispose(); } catch { }
        _connHealthStream = null;

        try { _etw?.Dispose(); } catch { }

        var keepSuperStrictGuard = _superStrictRequested;
        var releaseFirewall = !keepSuperStrictGuard && (!_retainReplacementFirewall || releaseRetainedFirewall);
        void RestoreMachinePolicy()
        {
            if (!keepSuperStrictGuard)
            {
                try { _dnsHardening.Restore(_logger); } catch { }
                try { _unixDns.Restore(_logger); } catch { }
            }

            if (!releaseFirewall)
            {
                if (keepSuperStrictGuard && _firewall is ISuperStrictFirewall ssFirewall)
                {
                    try
                    {
                        var previous = _failoverSettingsContext;
                        if (previous != null)
                        {
                            var blocked = ssFirewall.ApplySuperStrict(BuildSuperStrictGuardSpec(previous, null, _logger));
                            _superStrictGuardVerified = blocked.Applied && blocked.Verified;
                        }
                        else
                        {
                            _superStrictGuardVerified = ssFirewall.VerifySuperStrictActive();
                        }
                    }
                    catch { _superStrictGuardVerified = false; }
                }
                return;
            }
            if (_retainReplacementFirewall || _activeProfile?.BlockOnVpnFail == true)
            {
                try { _firewall?.DisableBlockRules(); } catch { }
                try { _firewall?.DeleteAllRules(); } catch { }
            }

            try { _firewall?.Dispose(); } catch { }
            if (_firewall is MacFirewallManager macFirewall)
                macFirewall.RecoverInactivePolicy();
        }

        // Retirement releases the runtime's lease. A new owner may already have taken it.
        if (OperatingSystem.IsWindows())
        {
            try { TunOwnershipLock.RunWithCleanupReservation(RestoreMachinePolicy, _logger); }
            catch (Exception ex) { _logger?.Warning(ex, "[VpnEngine] Could not reserve the TUN for policy cleanup"); }
        }
        else
        {
            RestoreMachinePolicy();
        }

        if (releaseFirewall)
        {
            _firewall = null;
            _retainReplacementFirewall = false;
        }

        Volatile.Write(ref _acceptedTunnel, null);
        _singBox = null;
        _healthMonitor = null;
        _etw = null;

        try
        {
            if (OperatingSystem.IsWindows())
                TunAdapterDiagnostics.LogAdapterState(_logger, "VpnEngine.after-stop");
        }
        catch { }

        OnStatus("Stopped");
        if (keepSuperStrictGuard)
            NotifySuperStrictState();
        _logger?.Information("[VpnEngine] Stopped (superStrictGuardRetained={Retained})", keepSuperStrictGuard);
    }

    public void Dispose() => DisposeOwnedSession();

    internal void DisposeOwnedSession()
    {
        if (_disposed) return;

        StopOwnedSession();
        _disposed = true;
        try { _sanityCheck?.Dispose(); } catch { }
        _sanityCheck = null;
        try { _splitDriver?.Dispose(); } catch { }
        try { _probeCts?.Cancel(); } catch { }
        try { _probeCts?.Dispose(); } catch { }
        _probeCts = null;
        try { _sessionCts?.Cancel(); } catch { }
        try { _sessionCts?.Dispose(); } catch { }
        _sessionCts = null;
        try { _lifecycleGate.Dispose(); } catch { }
        GC.SuppressFinalize(this);
    }

    private void OnStatus(string message)
    {
        _logger?.Information("[VpnEngine] {Status}", message);
        StatusChanged?.Invoke(message);
    }

    internal static int ParseClashApiPort(string? hostPort)
    {
        const int Default = 9090;
        if (string.IsNullOrWhiteSpace(hostPort)) return Default;
        var colonIdx = hostPort.LastIndexOf(':');
        if (colonIdx < 0 || colonIdx == hostPort.Length - 1) return Default;
        var portStr = hostPort[(colonIdx + 1)..];
        return int.TryParse(portStr, out var port) && port > 0 && port <= 65535
            ? port
            : Default;
    }

    internal void TryStartConnectionHealthStream(AppSettings settings)
    {
        var flag = Environment.GetEnvironmentVariable("VPNROUTER_CONN_HEALTH");
        bool enabled = string.Equals(flag, "1", StringComparison.Ordinal) ||
                       string.Equals(flag, "true", StringComparison.OrdinalIgnoreCase);
        if (!enabled)
            return;

        try
        {
            _connHealthStream?.Dispose();
            _connHealth ??= new ConnectionHealthState();
            var clashPort = ParseClashApiPort(settings.SingBox.ClashApi);
            _connHealthStream = new ClashLogStream(
                $"http://127.0.0.1:{clashPort}",
                _connHealth,
                proxyEndpoints: null,
                logger: _logger,
                secret: settings.SingBox.ClashApiSecret);
            _connHealthStream.Start();
            _logger?.Information(
                "[VpnEngine] Connection-health telemetry started (observe-only, Clash port {Port})", clashPort);
        }
        catch (Exception ex)
        {
            _logger?.Debug(ex, "[VpnEngine] Connection-health telemetry start failed (non-fatal)");
        }
    }

    internal static (bool ConfigModeChanged, bool RoutingModeChanged, bool TunChanged, bool AppRoutingChanged)
        DetectStructuralChanges(
            string activeConfigMode,
            string candidateConfigMode,
            string activeRoutingMode,
            string candidateRoutingMode,
            string activeTunFingerprint,
            string candidateTunFingerprint,
            string activeAppRoutingFingerprint,
            string candidateAppRoutingFingerprint)
        => (
            !string.Equals(
                activeConfigMode,
                candidateConfigMode,
                StringComparison.OrdinalIgnoreCase),
            !string.Equals(
                activeRoutingMode,
                candidateRoutingMode,
                StringComparison.OrdinalIgnoreCase),
            !string.Equals(
                activeTunFingerprint,
                candidateTunFingerprint,
                StringComparison.Ordinal),
            !string.Equals(
                activeAppRoutingFingerprint,
                candidateAppRoutingFingerprint,
                StringComparison.Ordinal));
}

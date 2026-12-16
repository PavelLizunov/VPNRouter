using Serilog;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

public partial class VpnEngine
{
    internal event Action<int>? ReplacementVerified;

    private sealed class VpnEngineStartupHost : StartupHostInternal
    {
        private readonly VpnEngine _engine;
        private readonly long _generation;
        private readonly CancellationTokenSource? _sessionCts;
        private readonly Func<bool>? _mayLaunchTunnel;
        private SingBoxManager? _singBoxManager;
        private IProcessHandle? _startedHandle;

        public VpnEngineStartupHost(VpnEngine engine, Func<bool>? mayLaunchTunnel = null)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));
            _generation = engine._failoverGeneration;
            _sessionCts = engine._sessionCts;
            _mayLaunchTunnel = mayLaunchTunnel;
        }

        public ILogger? Logger => _engine._logger;
        public IProcessScanner Scanner => _engine._scanner;
        public Func<IFirewallManager> FirewallFactory => _engine._firewallFactory;
        public bool ReuseArmedFirewall => _engine._retainReplacementFirewall;
        public Func<IProcessMonitor> MonitorFactory => _engine._monitorFactory;

        public SingBoxManager? SingBox => _engine._singBox;
        public IFirewallManager? Firewall => _engine._firewall;

        public void OnStatus(string message) => _engine.OnStatus(message);

        public void OnWarning(string message) => _engine.Warning?.Invoke(message);

        public void OnSingBoxStarted(int pid)
        {
            // The manager also raises Started for recovery children. This host's probes belong to its first child.
            _startedHandle ??= _singBoxManager?.OwnedProcessHandle;
            _engine.EnterPostStartPhase();
            _engine.SingBoxStarted?.Invoke(pid);
        }

        public bool CallerConfirmsProxy => _engine._confirmingCandidate;

        public bool IsCurrentStart(int pid)
        {
            try
            {
                if (_engine._disposed) return false;
                if (_generation != _engine._failoverGeneration) return false;
                if (_sessionCts == null || _sessionCts.IsCancellationRequested || !ReferenceEquals(_engine._sessionCts, _sessionCts))
                    return false;

                if (_singBoxManager == null || !ReferenceEquals(_engine._singBox, _singBoxManager) || _singBoxManager.Pid != pid || _singBoxManager.State != SingBoxState.Running)
                    return false;

                return _startedHandle != null && !_startedHandle.HasExited
                    && ReferenceEquals(_singBoxManager.OwnedProcessHandle, _startedHandle);
            }
            catch
            {
                return false;
            }
        }

        public void OnConnected(int pid)
        {
            if (!IsCurrentStart(pid) || _engine._confirmingCandidate) return;

            _engine._warmupConfirmed = true;
            _engine._callerOwnsStartupRetry = false;
            _engine._failover?.ResetCycle();
            _engine.NotifySuperStrictState();
            _engine.Connected?.Invoke(pid);
        }

        public void RunForCurrentStart(int pid, Action work) =>
            _engine._healthMonitor?.RunForActiveSettings(() =>
            {
                if (IsCurrentStart(pid)) work();
            });

        public void OnRestartAttempted(int attempt, int max) =>
            _engine.RestartAttempted?.Invoke(attempt, max);

        public void OnAutoFailoverTriggered(string message) =>
            _engine.AutoFailoverTriggered?.Invoke(message);

        public void OnFailoverRequested(string reason)
        {
            // The monitor raises this event under its settings gate. Freeze the active policy
            // here; a queued task may begin after Apply accepts a different one.
            var token = _engine._sessionCts?.Token ?? CancellationToken.None;
            var captured = _engine._failoverSettingsContext ?? CapturedSettings();
            var generation = _engine._failoverGeneration;
            var sanity = _engine._sanityCheck ??= new ConfigSanityCheck(_engine._logger);
            var failover = WireFailoverWithStop(sanity);
            _ = Task.Run(async () =>
            {
                try
                {
                    var outcome = await _engine.HandlePostStartFailureAsync(failover, reason, captured,
                        generation, probeChild: null, token);
                    if (outcome?.UserFacingMessage is { } message && failover.IsCurrentIntent?.Invoke() == true)
                        _engine.AutoFailoverTriggered?.Invoke(message);
                }
                catch (Exception)
                {
                    _engine._logger?.Warning(
                        "[VpnEngine] HealthMonitor-requested failover failed — leaving VPN stopped");
                }
            });
        }

        public void OnProcessDetected(string name, int pid) =>
            _engine.ProcessDetected?.Invoke(name, pid);

        public void CommitTunnelInfo(AcceptedTunnelInfo tunnel)
        {
            _engine.CommitTunnelInfo(tunnel);
            if (!_engine._confirmingCandidate)
                _engine.FinishReplacementFirewall();
        }

        public void SetActiveServerAddress(string address) =>
            _engine.ActiveServerAddress = address;

        public void SetActiveModes(string configMode, string routingMode, string tunFingerprint)
        {
            _engine.ActiveConfigMode = configMode;
            _engine.ActiveRoutingMode = routingMode;
            _engine.TunFingerprint = tunFingerprint;
        }

        public void SetActiveProfile(Profile profile) => _engine._activeProfile = profile;

        public void SetScanResult(ScanResult result) => _engine._scanResult = result;

        public void SetSingBoxManager(SingBoxManager manager)
        {
            _singBoxManager = manager;
            _engine._singBox = manager;
            manager.Crashed += (_, _) =>
            {
                if (ReferenceEquals(_engine._singBox, manager))
                {
                    _engine._warmupConfirmed = false;
                    _engine.NotifySuperStrictState();
                    _engine.SingBoxCrashed?.Invoke();
                }
            };
        }

        public void SetFirewallManager(IFirewallManager firewall) => _engine._firewall = firewall;

        public void SetProcessMonitor(IProcessMonitor etw) => _engine._etw = etw;

        public void SetHealthMonitor(HealthMonitor monitor)
        {
            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
                monitor.ReapplyUnixDnsOnRestart = _engine.ApplyUnixDnsSettings;
            _engine._healthMonitor = monitor;
            monitor.AutomaticExitChecked = _engine.OnAutomaticExitCheckedAsync;
            if (_engine.ReplacementVerified != null)
                monitor.ReplacementVerified = child => OnReplacementVerified(monitor, child);
        }

        // A health restart keeps this manager and session, but replaces the
        // child. Never widen IsCurrentStart: its probes belong to the first PID.
        private void OnReplacementVerified(HealthMonitor monitor, IProcessHandle child)
        {
            if (_engine._disposed || _engine._confirmingCandidate ||
                _sessionCts == null || _sessionCts.IsCancellationRequested ||
                !ReferenceEquals(_engine._sessionCts, _sessionCts) ||
                !ReferenceEquals(_engine._healthMonitor, monitor) ||
                _singBoxManager == null || !ReferenceEquals(_engine._singBox, _singBoxManager) ||
                !ReferenceEquals(_singBoxManager.OwnedProcessHandle, child) ||
                ReferenceEquals(_startedHandle, child) || child.QueryHasExited() != false ||
                _singBoxManager.State != SingBoxState.Running || _singBoxManager.Pid != child.Pid) return;

            _engine._warmupConfirmed = true;
            if (_engine.CaptureReadinessGuard(child.Pid)())
                _engine.ReplacementVerified?.Invoke(child.Pid);
        }

        public void EnsureSanityCheckScaffolding(AppSettings settings, out ConfigSanityCheck sanityCheck)
        {
            CaptureSettings(settings);
            _engine._sanityCheck ??= new ConfigSanityCheck(_engine._logger);
            sanityCheck = _engine._sanityCheck;
        }

        public AutoFailoverEngine WireFailover(ConfigSanityCheck sanityCheck)
            => WireFailoverCore(sanityCheck);

        public AutoFailoverEngine WireFailoverWithStop(ConfigSanityCheck sanityCheck)
            => WireFailoverCore(sanityCheck);

        private AutoFailoverEngine WireFailoverCore(ConfigSanityCheck sanityCheck)
        {
            var settings = _engine._failoverSettingsContext ?? CapturedSettings();
            var generation = _engine._failoverGeneration;
            var session = _engine._sessionCts;
            _engine._failover ??= new AutoFailoverEngine(
                settings,
                sanityCheck,
                restart: (innerCt) =>
                    _engine.ExecuteFailoverRestartAsync(settings, innerCt, generation, _mayLaunchTunnel),
                logger: _engine._logger)
            {
                IsSelectionConfirmed = () => _engine._warmupConfirmed,
                ProbeCandidate = (server, probeCt) => TcpTlsProbe.ProbeServerAsync(server, probeCt),
                ReplacementSelectionDeferred = () => _engine.CallerOwnsReplacementSelection,
                IsCurrentIntent = () =>
                {
                    var sessionCts = _engine._sessionCts;
                    return !_engine._disposed && !_engine._confirmingCandidate
                        && _engine._failoverGeneration == generation && ReferenceEquals(session, sessionCts)
                        && (sessionCts == null || !sessionCts.IsCancellationRequested);
                }
            };
            return _engine._failover;
        }

        private AppSettings _capturedSettings = null!;
        public void CaptureSettings(AppSettings settings) => _capturedSettings = settings;
        private AppSettings CapturedSettings() =>
            _capturedSettings ?? throw new InvalidOperationException(
                "StartupHost: CaptureSettings was not called before F-E wire-up.");

        public CancellationToken BeginStartupProbes(CancellationToken ct)
        {
            _engine._probeCts?.Cancel();
            _engine._probeCts?.Dispose();
            _engine._probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            return _engine._probeCts.Token;
        }

        public void SchedulePostStartProbe(
            AppSettings settings,
            ConfigSanityCheck sanityCheck,
            StartupProxyProbe probeProxy,
            CancellationToken ct)
        {
            CaptureSettings(settings);

            _engine.TryStartConnectionHealthStream(settings);

            // Automatic sessions have a continuous exact-proxy check. Do not race it
            // with a one-shot TCP-ranked replacement during a slow initial warmup.
            if (SubscriptionServerPreference.For(settings.App)?.IsAutomatic() == true) return;
            var child = _startedHandle;
            if (child == null) return;
            var accepted = _engine.AcceptedTunnel;
            bool IsCurrentChild() => IsCurrentStart(child.Pid);
            var captured = _engine._failoverSettingsContext ?? settings;
            var failover = WireFailoverWithStop(sanityCheck);
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(15), ct);
                    var probe = await ProbeCurrentStartAsync(
                        IsCurrentChild, token => probeProxy(token, IsCurrentChild), ct);
                    if (probe == null || ct.IsCancellationRequested) return;
                    var warmedUp = _engine._warmupConfirmed;
                    var action = AfterPostStartProbe(probe.IsDead, ct.IsCancellationRequested, warmedUp);
                    if (action != PostStartProbeAction.Failover)
                    {
                        if (action == PostStartProbeAction.ReportUnverified)
                        {
                            _engine._logger?.Warning(
                                "[VpnEngine] F-E post-start probe failed after TUN warmup confirmed connectivity, keeping current server");
                            _engine.ReportUnverifiedExit(accepted, IsCurrentChild, ct, probeProxy);
                        }
                        return;
                    }

                    _engine._logger?.Warning("[VpnEngine] F-E post-start probe failed, requesting failover");
                    var outcome = await _engine.HandlePostStartFailureAsync(failover, probe.Reason ?? "probe failed",
                        captured, _generation, child, ct);
                    if (outcome?.UserFacingMessage is { } message && failover.IsCurrentIntent?.Invoke() == true)
                        _engine.AutoFailoverTriggered?.Invoke(message);
                }
                catch (OperationCanceledException) { }
                catch (Exception)
                {
                    _engine._logger?.Debug(
                        "[VpnEngine] F-E probe task threw (non-fatal)");
                }
            }, ct);
        }
    }
}

using System.Diagnostics;
using System.Net.Http;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Serilog;
using VPNRouter.Core.Localization;
using VPNRouter.Core.Models;
using VPNRouter.Core.Platform.Linux;
using VPNRouter.Core.Platform.macOS;

namespace VPNRouter.Core.Services;

public partial class SingBoxManager
{
    private DualStackMonitor.Plan? _pathPlan;
    private volatile DualStackMonitor? _pathMonitor;
    internal bool HasDualStackRoutes => _pathMonitor != null;
    internal bool? VerifiedPrimaryIpv6 => _pathMonitor?.VerifiedPrimaryIpv6;
    internal bool BothPathsDown => _pathMonitor?.BothDown == true;

    private void StopPathMonitor()
    {
        _pathMonitor?.Stop();
        _pathMonitor = null;
    }

    public void Start(SingBoxConfig config) =>
        StartWithJson(ConfigGenerator.Serialize(config));

    public void StartWithJson(string configJson) => StartWithJson(configJson, mayLaunchTunnel: null);

    internal void StartWithJson(string configJson, Func<bool>? mayLaunchTunnel)
    {
        var policy = EffectivePolicy;
        using var _ = SingBoxRuntimePolicy.EnterScope(policy);
        policy?.Authorize(SingBoxRuntimeOperation.Start);

        lock (_lifecycleGate)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                _logger.Debug("[SingBoxManager] Start ignored — manager already disposed");
                return;
            }
            StartWithJsonCore(configJson, mayLaunchTunnel);
        }
    }

    private void StartWithJsonCore(string configJson, Func<bool>? mayLaunchTunnel)
    {
        if (State == SingBoxState.Starting || _handle is { HasExited: false })
        {
            _logger.Warning(
                "[SingBoxManager] StartWithJson ignored - sing-box already {State} (PID {Pid}); use Restart/ReloadConfigJson for reconfigure",
                State,
                Pid);
            return;
        }

        if (State == SingBoxState.Running)
        {
            _logger.Warning("[SingBoxManager] Running state without live handle before StartWithJson; cleaning up stale state first");
            Stop();
        }

        var exePath = RuntimeExecutablePath;
        if (!TryAcquireTunOwnership())
        {
            throw new TunOwnershipException(
                "Another VPNRouter instance already owns the TUN adapter. " +
                "Stop the other instance (e.g. disable Windows Service autostart) and try again.");
        }

        if (!File.Exists(exePath))
        {
            ReleaseTunOwnership();
            throw new FileNotFoundException($"sing-box not found at: {exePath}");
        }

        State = SingBoxState.Starting;
        string? stagedConfig = null;
        try
        {
            ProcessOwnership.ConfiguredExePath = exePath;
            RotateSingBoxLog();
            if (OperatingSystem.IsMacOS())
                configJson = MacPrivilegedConfigContract.Prepare(configJson);
            if (mayLaunchTunnel == null)
                _currentConfigPath = WriteJsonToDisk(configJson);
            else
                stagedConfig = StageConfig(configJson);
            LaunchProcess(exePath, stagedConfig, mayLaunchTunnel, DualStackMonitor.Plan.Read(configJson));
            if (_handle is null)
            {
                State = SingBoxState.Failed;
                ReleaseTunOwnership();
            }
        }
        catch (TunnelLaunchRejectedException)
        {
            State = SingBoxState.Stopped;
            ReleaseTunOwnership();
            throw;
        }
        catch
        {
            CleanupAfterLaunchFailure();
            State = SingBoxState.Failed;
            throw;
        }
        finally
        {
            if (stagedConfig != null) DeleteRejectedConfig(stagedConfig);
        }
    }

    private void CleanupAfterLaunchFailure()
    {
        if (OperatingSystem.IsMacOS() && _macLaunchPending)
        {
            StopInternal(releaseLock: true);
            return;
        }

        try
        {
            if (_handle is { HasExited: false } handle)
            {
                handle.SuppressExitedEvent();
                handle.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[SingBoxManager] Could not stop the process launched before a start failure");
        }
        ReleaseTunOwnership();
    }

    private bool TryAcquireTunOwnership()
    {
        if (_ownsTunLock) return !_exactStopUnconfirmed;
        if (!_tunLock.TryAcquireExclusive()) return false;
        // On Windows a failed semaphore operation cannot authorize machine-wide policy changes.
        if (OperatingSystem.IsWindows() && !_tunLock.HasOwnership) return false;
        _ownsTunLock = true;
        return true;
    }

    private void ReleaseTunOwnership()
    {
        if (!_ownsTunLock) return;
        _tunLock.Release();
        _ownsTunLock = false;
        _exactStopUnconfirmed = false;
    }

    public void Stop()
    {
        lock (_lifecycleGate)
            StopCore();
    }

    private void StopCore()
    {
        LastCrashWasTunOrphan = false;
        LastCrashWasLinuxTunPermissionFailure = false;
        StopInternal(releaseLock: true);
    }

    public void KillWedgedForRecovery()
    {
        lock (_lifecycleGate)
            StopInternal(releaseLock: false);
    }

    private void StopInternal(bool releaseLock)
    {
        // Only one thread runs StopInternal at a time; _stopState resets in finally.
        if (Interlocked.CompareExchange(ref _stopState, 1, 0) != 0)
        {
            _logger.Debug("[SingBoxManager] StopInternal: concurrent call detected (releaseLock={Release}), skipping", releaseLock);
            return;
        }
        // Set before any Kill so a late Exited callback is recognised as part of the intentional stop.
        _stopInProgress = true;
        StopPathMonitor();
        try
        {
            _logger.Information(
                "[SingBoxManager] Stopping sing-box (state={State}, releaseLock={ReleaseLock})",
                State,
                releaseLock);

            if (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux())
            {
                StopUnix(releaseLock);
                return;
            }

            StopWindows(releaseLock);
        }
        finally
        {
            _stopInProgress = false;
            Volatile.Write(ref _stopState, 0);
        }
    }

    private void StopUnix(bool releaseLock)
    {
        if (!_ownsTunLock)
        {
            State = _handle is null ? SingBoxState.Stopped : SingBoxState.Failed;
            return;
        }

        if (OperatingSystem.IsLinux() && !_linuxUsedPkexec)
        {
            StopLinuxCapabilityMode(releaseLock);
            return;
        }

        StopUnixEscalated(releaseLock);
    }

    private void StopLinuxCapabilityMode(bool releaseLock)
    {
        var targetHandle = _handle;
        var capabilityStopped = targetHandle == null;
        try
        {
            if (targetHandle != null)
            {
                if (targetHandle.QueryHasExited() == false)
                {
                    targetHandle.SuppressExitedEvent();
                    // SIGTERM first: sing-box removes its auto_route ip rules only on a
                    // graceful exit; SIGKILL leaves them behind after every disconnect.
                    targetHandle.Terminate();
                    if (WaitForHandleExit(targetHandle, TimeSpan.FromSeconds(5)) == false)
                    {
                        _logger.Warning("[SingBoxManager] sing-box ignored SIGTERM; killing");
                        targetHandle.Kill(entireProcessTree: false);
                        WaitForHandleExit(targetHandle, TimeSpan.FromSeconds(5));
                    }
                }

                capabilityStopped = targetHandle.QueryHasExited() == true;
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[SingBoxManager] Linux capability-mode exact Stop failed");
            capabilityStopped = false;
        }
        finally
        {
            if (!ReferenceEquals(_handle, targetHandle))
            {
                _logger.Error("[SingBoxManager] Capability stop lost exact-handle ownership");
                capabilityStopped = false;
            }
            else if (capabilityStopped)
            {
                targetHandle?.Dispose();
                _handle = null;
            }
            _exactStopUnconfirmed = !capabilityStopped;
            State = capabilityStopped ? SingBoxState.Stopped : SingBoxState.Failed;
            if (releaseLock && capabilityStopped) ReleaseTunOwnership();
            _logger.Information(
                "[SingBoxManager] Linux capability-mode stop completed={Stopped}",
                capabilityStopped);
        }
    }

    private static bool? WaitForHandleExit(IProcessHandle handle, TimeSpan timeout)
    {
        try
        {
            using var cts = new CancellationTokenSource(timeout);
            handle.WaitForExitAsync(cts.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
        }
        return handle.QueryHasExited();
    }

    private void StopUnixEscalated(bool releaseLock)
    {
        var targetHandle = _handle;
        var unixStopped = false;
        try
        {
            unixStopped = OperatingSystem.IsMacOS()
                ? StopMacLaunch(targetHandle)
                : LinuxStopEscalationChain();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[SingBoxManager] Error stopping sing-box");
        }
        finally
        {
            if (!ReferenceEquals(_handle, targetHandle))
                unixStopped = false;
            if (unixStopped)
            {
                if (OperatingSystem.IsMacOS())
                    targetHandle?.DisposeAfterExit();
                else
                    targetHandle?.Dispose();
                _handle = null;
                _macLaunchPending = false;
            }
            _exactStopUnconfirmed = !unixStopped;
            State = unixStopped ? SingBoxState.Stopped : SingBoxState.Failed;
            if (releaseLock && unixStopped) ReleaseTunOwnership();
            _logger.Information(
                "[SingBoxManager] Unix sing-box stop completed={Stopped}",
                unixStopped);
        }
        
    }

    private bool StopMacLaunch(IProcessHandle? launcher)
    {
        // An already-stopped launch or a launcher that never spawned has no runtime to stop.
        if (!_macLaunchPending || launcher is { Pid: 0 })
            return true;
        if (MacPrivilegeLaunchId is not { } launchId || EffectivePolicy != null)
            return false;

        var launcherExited = launcher?.QueryHasExited() == true;
        launcher?.SuppressExitedEvent();
        return new MacPrivilegedClient(_runner, _logger).StopLaunch(launchId, launcherExited);
    }

    private void StopWindows(bool releaseLock)
    {
        var winTargetHandle = _handle;
        if (!_ownsTunLock && winTargetHandle == null)
        {
            State = SingBoxState.Stopped;
            return;
        }
        if (winTargetHandle == null)
        {
            _logger.Information(
                "[SingBoxManager] Stop called but sing-box already exited (process=null) — running cleanup-only path");
            FinishCleanupOnlyStop(releaseLock);
            return;
        }

        bool? alreadyExited = null;
        try
        {
            alreadyExited = winTargetHandle.QueryHasExited();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[SingBoxManager] Error probing sing-box process exit state");
        }

        if (!alreadyExited.HasValue)
        {
            _exactStopUnconfirmed = true;
            State = SingBoxState.Failed;
            _logger.Warning(
                "[SingBoxManager] Stop unconfirmed: failed to probe process exit state");
            return;
        }

        if (alreadyExited == true)
        {
            _logger.Information(
                "[SingBoxManager] Stop called but sing-box already exited (process=HasExited) — running cleanup-only path");
            winTargetHandle.Dispose();
            if (ReferenceEquals(_handle, winTargetHandle))
                _handle = null;
            FinishCleanupOnlyStop(releaseLock);
            return;
        }

        KillWindowsProcess(winTargetHandle, releaseLock);
    }

    private void FinishCleanupOnlyStop(bool releaseLock)
    {
        _exactStopUnconfirmed = false;
        State = SingBoxState.Stopped;

        if (OperatingSystem.IsWindows())
        {
            try
            {
                QueueTunAdapterRemoval("SingBoxManager.StopInternal.early.async");
                if (releaseLock)
                    WaitForQueuedTunAdapterRemoval();
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "[SingBoxManager] Orphan adapter cleanup failed (non-fatal)");
            }
        }
        if (releaseLock) ReleaseTunOwnership();
    }

    private void KillWindowsProcess(IProcessHandle winTargetHandle, bool releaseLock)
    {
        var winStopped = false;
        try
        {
            try
            {
                winTargetHandle.SuppressExitedEvent();
                winTargetHandle.Kill(entireProcessTree: true);
                try
                {
                    using var killCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    winTargetHandle.WaitForExitAsync(killCts.Token).GetAwaiter().GetResult();
                }
                catch (OperationCanceledException)
                {
                }
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "[SingBoxManager] Error while stopping process");
            }

            try
            {
                winStopped = winTargetHandle.QueryHasExited() == true;
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "[SingBoxManager] Error inspecting process exit status after stop");
                winStopped = false;
            }
        }
        finally
        {
            if (!ReferenceEquals(_handle, winTargetHandle))
            {
                _logger.Error("[SingBoxManager] Windows stop lost exact-handle ownership");
                winStopped = false;
            }
            else if (winStopped)
            {
                winTargetHandle.Dispose();
                _handle = null;
            }

            _exactStopUnconfirmed = !winStopped;
            State = winStopped ? SingBoxState.Stopped : SingBoxState.Failed;

            if (winStopped)
            {
                _logger.Information("[SingBoxManager] sing-box stopped");

                if (OperatingSystem.IsWindows())
                {
                    try
                    {
                        QueueTunAdapterRemoval("SingBoxManager.StopInternal.killed.async");
                        if (releaseLock)
                            WaitForQueuedTunAdapterRemoval();
                    }
                    catch (Exception ex)
                    {
                        _logger.Warning(ex, "[SingBoxManager] Orphan adapter cleanup failed (non-fatal)");
                    }
                }

                if (releaseLock) ReleaseTunOwnership();
            }
            else
            {
                _logger.Warning(
                    "[SingBoxManager] Windows exact stop was not confirmed — preserving handle and TUN lease");
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private void QueueTunAdapterRemoval(string context)
    {
        lock (s_tunRemovalGate)
        {
            var previous = s_pendingTunRemoval;
            s_pendingTunRemoval = Task.Run(async () =>
            {
                var previousFailure = await previous.ConfigureAwait(false);
                try
                {
                    await TunAdapterDiagnostics.TryRemoveAdapterAsync(
                        _logger, DefaultTunInterfaceName, context).ConfigureAwait(false);
                    return previousFailure;
                }
                catch (TunAdapterNotReadyException ex)
                {
                    _logger.Warning(ex,
                        "[SingBoxManager] Queued orphan adapter removal did not settle");
                    return previousFailure ?? ex;
                }
                catch (Exception ex)
                {
                    _logger.Warning(ex,
                        "[SingBoxManager] Queued orphan adapter removal failed");
                    return previousFailure;
                }
            });
        }
    }

    [SupportedOSPlatform("windows")]
    private void WaitForQueuedTunAdapterRemoval()
    {
        while (true)
        {
            Task<TunAdapterNotReadyException?> pending;
            lock (s_tunRemovalGate)
                pending = s_pendingTunRemoval;

            var failure = pending.GetAwaiter().GetResult();

            if (failure != null)
            {
                if (string.IsNullOrWhiteSpace(failure.InstanceId))
                    throw failure;

                TunAdapterDiagnostics.WaitForExactPnpRemovalSettledAsync(
                        _logger, failure.InstanceId, DefaultTunInterfaceName,
                        "SingBoxManager.LaunchProcess.queued")
                    .GetAwaiter().GetResult();
            }

            lock (s_tunRemovalGate)
            {
                // A cleanup may have been queued while awaiting; join the new tail too so launch never races a pnputil removal.
                if (!ReferenceEquals(s_pendingTunRemoval, pending))
                    continue;

                if (failure != null)
                    s_pendingTunRemoval = Task.FromResult<TunAdapterNotReadyException?>(null);
                return;
            }
        }
    }

    public void Restart() => TryRestart();

    internal bool TryRestart()
    {
        var policy = EffectivePolicy;
        using var _ = SingBoxRuntimePolicy.EnterScope(policy);
        policy?.Authorize(SingBoxRuntimeOperation.Restart);

        lock (_lifecycleGate)
        {
            try { return RestartCore(mayReplaceTunnel: MayRestartAcceptedTunnel); }
            catch (TunnelLaunchRejectedException) { return false; }
        }
    }

    private bool RestartWithConfig(string json, Func<bool>? mayReplaceTunnel, bool retainLeaseOnFailure)
    {
        var staged = StageConfig(json);
        try
        {
            return RestartCore(staged, mayReplaceTunnel, retainLeaseOnFailure, DualStackMonitor.Plan.Read(json));
        }
        finally
        {
            DeleteRejectedConfig(staged);
        }
    }

    private bool TryStopForRestart()
    {
        StopInternal(releaseLock: false);
        if (State != SingBoxState.Stopped || _exactStopUnconfirmed) return false;

        Interlocked.Increment(ref _retirementGeneration);
        return true;
    }

    private bool RestartCore(string? stagedConfig = null, Func<bool>? mayReplaceTunnel = null,
        bool retainLeaseOnFailure = false, DualStackMonitor.Plan? newPlan = null)
    {
        // A stale HealthMonitor restart continuation can arrive after Dispose: never relaunch a disposed manager.
        if (Volatile.Read(ref _disposed) != 0)
        {
            _logger.Debug("[SingBoxManager] Restart ignored — manager already disposed");
            return false;
        }
        if (!_ownsTunLock)
        {
            _logger.Warning("[SingBoxManager] Restart ignored — manager does not own the TUN lease");
            return false;
        }
        try { EnsureLaunchAllowed(mayReplaceTunnel); }
        catch (TunnelLaunchRejectedException) { return false; }

        _logger.Information("[SingBoxManager] Restarting sing-box");
        var oldState = State;
        State = SingBoxState.Restarting;

        // Set before StopInternal so a late Exited event during Restart is not reported as a crash.
        _restartInProgress = true;
        var oldHandle = _handle;
        try
        {
            if (!TryStopForRestart())
            {
                _logger.Error(
                    "[SingBoxManager] Restart aborted: exact stop was not confirmed (state={State})",
                    State);
                if (retainLeaseOnFailure && oldState == SingBoxState.Running && oldHandle is not null &&
                    ReferenceEquals(oldHandle, _handle) && oldHandle.QueryHasExited() == false)
                    State = oldState;
                return false;
            }
            State = SingBoxState.Restarting;

            if (OperatingSystem.IsWindows())
            {
                try { Thread.Sleep(750); } catch { }
            }

            var exePath = RuntimeExecutablePath;
            LaunchProcess(exePath, stagedConfig, mayReplaceTunnel, stagedConfig == null ? _pathPlan : newPlan);
            if (_handle is null)
            {
                State = SingBoxState.Failed;
                if (!retainLeaseOnFailure) ReleaseTunOwnership();
                return false;
            }

            var newHandle = _handle;
            return newHandle != null
                && !ReferenceEquals(newHandle, oldHandle)
                && State == SingBoxState.Running
                && !newHandle.HasExited;
        }
        catch (TunnelLaunchRejectedException)
        {
            State = SingBoxState.Stopped;
            if (!retainLeaseOnFailure) ReleaseTunOwnership();
            throw;
        }
        catch
        {
            if (!retainLeaseOnFailure) CleanupAfterLaunchFailure();
            State = SingBoxState.Failed;
            throw;
        }
        finally
        {
            _restartInProgress = false;
        }
    }

    private void RotateSingBoxLog()
    {
        try
        {
            var logPath = AppPaths.SingBoxLogPath;

            if (!File.Exists(logPath))
                return;

            var fileInfo = new FileInfo(logPath);
            if (fileInfo.Length <= MaxLogSizeBytes)
                return;

            var oldPath = Path.ChangeExtension(logPath, ".old.log");
            if (File.Exists(oldPath))
                File.Delete(oldPath);

            File.Move(logPath, oldPath);
            _logger.Information("[SingBoxManager] Rotated singbox.log ({Size:F1} MB → singbox.old.log)",
                fileInfo.Length / 1024.0 / 1024.0);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[SingBoxManager] Failed to rotate singbox.log");
        }
    }

    private bool HasNetCapability(string exePath)
    {
        if (!OperatingSystem.IsLinux()) return false;
        if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return false;

        return SingBoxRuntimePolicy.HasNetAdminCapability(exePath);
    }

    internal static bool TryColocateCronet(string singBoxExePath, string bundledDir, ILogger? logger)
    {
        var libName = OperatingSystem.IsWindows() ? "libcronet.dll"
                    : OperatingSystem.IsLinux()   ? "libcronet.so"
                    : null;
        if (libName == null) return false;
        try
        {
            var src = Path.Combine(bundledDir, libName);
            if (!File.Exists(src)) return false;
            var destDir = Path.GetDirectoryName(singBoxExePath);
            if (string.IsNullOrEmpty(destDir)) return false;
            var dest = Path.Combine(destDir, libName);
            if (string.Equals(Path.GetFullPath(src), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
                return true;
            if (File.Exists(dest) && new FileInfo(dest).Length == new FileInfo(src).Length)
                return true;
            File.Copy(src, dest, overwrite: true);
            logger?.Information("[SingBoxManager] Co-located {Lib} next to sing-box at {Dest}", libName, dest);
            return true;
        }
        catch (Exception ex)
        {
            logger?.Warning(ex, "[SingBoxManager] Could not co-locate {Lib} next to sing-box — NaiveProxy may fail to start", libName);
            return false;
        }
    }

    private void LaunchProcess(string exePath, string? stagedConfig, Func<bool>? mayLaunchTunnel, DualStackMonitor.Plan? plan)
    {
        LastCrashWasTunOrphan = false;
        LastCrashWasLinuxTunPermissionFailure = false;
        lock (_capturedStderrLock)
        {
            _capturedStderrCount = 0;
            Array.Clear(_capturedStderr, 0, _capturedStderr.Length);
        }

        if (EffectivePolicy == null)
            TryColocateCronet(exePath, AppContext.BaseDirectory, _logger);

        if (OperatingSystem.IsWindows())
        {
            WaitForQueuedTunAdapterRemoval();
            TunAdapterDiagnostics
                .PreStartCleanupAsync(_logger, "SingBoxManager.LaunchProcess")
                .GetAwaiter().GetResult();
        }

        var launchConfig = stagedConfig == null ? _currentConfigPath : AppPaths.CurrentConfigPath;
        ProcessRequest request;
        string? macLaunchId = null;
        if (OperatingSystem.IsMacOS())
        {
            // The only authorized macOS command is the root-owned helper. It
            // receives a typed request on stdin and execs the root-owned runtime.
            macLaunchId = Guid.NewGuid().ToString("N");
            request = new MacPrivilegedClient(_runner, _logger)
                .CreateStartRequest(stagedConfig ?? launchConfig, macLaunchId);
        }
        else
        {
            string spawnExe;
            IReadOnlyList<string> spawnArgs;

            if (OperatingSystem.IsLinux())
            {
                var blocker = LinuxRuntimeEnvironment.GetTunPrivilegeBlocker();
                if (blocker != null)
                {
                    _linuxUsedPkexec = false;
                    throw new InvalidOperationException(
                        $"{Strings.LinuxTunSandboxUnsupported} ({blocker})");
                }

                if (HasNetCapability(exePath) || (EffectivePolicy?.AssumesNetAdminCapabilityFor(exePath) ?? false))
                {
                    _logger.Information("[SingBoxManager] Linux: launching as user (CAP_NET_ADMIN present, no pkexec needed)");
                    _linuxUsedPkexec = false;
                    spawnExe = exePath;
                    spawnArgs = new[] { "run", "-c", launchConfig };
                }
                else if (EffectivePolicy != null)
                {
                    // A selected runtime is never escalated. Missing capability fails closed.
                    _linuxUsedPkexec = false;
                    throw new SingBoxRuntimePolicyException(
                        SingBoxRuntimeOperation.Start,
                        SingBoxRuntimeFailure.PrerequisiteUnavailable);
                }
                else
                {
                    _logger.Information("[SingBoxManager] Linux: falling back to pkexec (sing-box lacks CAP_NET_ADMIN — install via .deb or run 'sudo setcap cap_net_admin,cap_net_raw+ep {Exe}' once)",
                        exePath);
                    _linuxUsedPkexec = true;
                    spawnExe = LinuxRuntimeEnvironment.ResolvePkexec()
                        ?? throw new InvalidOperationException(Strings.LinuxPkexecUnavailable);
                    ApplyPkexecMemoryTarget(stagedConfig ?? launchConfig);
                    spawnArgs = BuildPkexecRuntimeArguments(exePath, launchConfig);
                }
            }
            else
            {
                spawnExe = exePath;
                spawnArgs = new[] { "run", "-c", launchConfig };
            }

            request = new ProcessRequest(
                ExecutablePath: spawnExe,
                Arguments: spawnArgs,
                CaptureStdout: true,
                CaptureStderr: true,
                EnvironmentOverrides: _linuxUsedPkexec ? null : BuildGoMemLimitOverride());
        }

        EnsureLaunchAllowed(mayLaunchTunnel);
        if (stagedConfig != null)
        {
            File.Move(stagedConfig, launchConfig, overwrite: true);
            _currentConfigPath = launchConfig;
        }

        // Last-moment disposal re-check at the spawn point: Dispose can race past the entry guard.
        if (Volatile.Read(ref _disposed) != 0)
        {
            _logger.Debug("[SingBoxManager] LaunchProcess aborted — manager disposed before spawn");
            return;
        }

        try
        {
            using var order = SubscriptionRejectionJournal.AdmitSpawn(LaunchJournal, mayLaunchTunnel);
            if (Volatile.Read(ref _disposed) != 0) return;

            if (macLaunchId != null)
            {
                _handle = _runner.Start(request, launcher =>
                {
                    _macPrivilegeLaunchId = macLaunchId;
                    _macLaunchPending = true;
                    _handle = launcher;
                });
            }
            else
                _handle = _runner.Start(request);
            Interlocked.Increment(ref _spawnGeneration);
        }
        catch (TunnelLaunchRejectedException)
        {
            if (stagedConfig != null)
            {
                _currentConfigPath = string.Empty;
                DeleteRejectedConfig(launchConfig);
            }
            throw;
        }

        var startedHandle = _handle;
        if (OperatingSystem.IsLinux() && LinuxDesktopPackage.IsKnownRuntime(exePath))
            TunOwnershipLock.RegisterExecutablePath(exePath, startedHandle.Pid);
        startedHandle.OutputLine += (_, line) =>
        {
            if (!string.IsNullOrEmpty(line))
                _logger.Debug("[sing-box] {Line}", line);
        };
        startedHandle.ErrorLine += (_, line) =>
        {
            if (!string.IsNullOrEmpty(line))
            {
                _logger.Warning("[sing-box] {Line}", line);
                lock (_capturedStderrLock)
                {
                    _capturedStderr[_capturedStderrCount % StderrBufferSize] = line;
                    _capturedStderrCount++;
                }
            }
        };
        startedHandle.Exited += (_, code) => OnProcessExited(startedHandle, code);

        State = SingBoxState.Running;
        _logger.Information("[SingBoxManager] sing-box started (PID {Pid})", startedHandle.Pid);
        _pathPlan = plan;
        if (plan != null) _pathMonitor = new DualStackMonitor(plan, _logger);
        Started?.Invoke(startedHandle.Pid);
    }

    private void EnsureLaunchAllowed(Func<bool>? mayLaunchTunnel)
    {
        if (mayLaunchTunnel == null) return;
        try
        {
            if (mayLaunchTunnel()) return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            _logger.Warning("[SingBoxManager] Could not verify tunnel launch permission ({ExceptionType})", ex.GetType().Name);
        }
        throw new TunnelLaunchRejectedException();
    }

    private string StageConfig(string json)
    {
        var path = Path.Combine(AppPaths.ConfigDir, $"current-{Guid.NewGuid():N}.tmp");
        try { WriteConfigFile(path, json); }
        catch
        {
            DeleteRejectedConfig(path);
            throw;
        }
        return path;
    }

    private void DeleteRejectedConfig(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Warning("[SingBoxManager] Could not remove an unused tunnel configuration ({ExceptionType})", ex.GetType().Name);
        }
    }

    internal const string DefaultGoMemLimit = "256MiB";
    internal const string DeepVerifyGoMemLimit = "64MiB";

    internal static IReadOnlyList<string> BuildPkexecRuntimeArguments(string executable, string configPath) =>
        [executable, "run", "-c", configPath];

    private static void ApplyPkexecMemoryTarget(string configPath)
    {
        var original = File.ReadAllText(configPath);
        var prepared = WithPkexecMemoryTarget(original);
        if (prepared == original) return;

        var staged = $"{configPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            WriteConfigFile(staged, prepared);
            File.Move(staged, configPath, overwrite: true);
        }
        finally
        {
            File.Delete(staged);
        }
    }

    internal static string WithPkexecMemoryTarget(string original)
    {
        // pkexec strips GOMEMLIMIT. The core applies two thirds of debug.memory_limit to the Go GC.
        const int memoryLimitBytes = 384 * 1024 * 1024;
        const string memoryLimit = "memory_limit";
        try
        {
            if (JsonNode.Parse(original) is not JsonObject config) return original;
            var experimental = config["experimental"];
            if (experimental is not (null or JsonObject)) return original;
            var options = (JsonObject?)experimental ?? new JsonObject();
            var debug = options["debug"];
            if (debug is not (null or JsonObject)) return original;
            var settings = (JsonObject?)debug ?? new JsonObject();
            if (settings.ContainsKey(memoryLimit)) return original;

            settings[memoryLimit] = memoryLimitBytes;
            if (debug is null) options["debug"] = settings;
            if (experimental is null) config["experimental"] = options;
            return config.ToJsonString();
        }
        catch (JsonException) { return original; }
        catch (ArgumentException) { return original; }
    }

    internal static IReadOnlyDictionary<string, string>? BuildGoMemLimitOverride(
        string defaultLimit = DefaultGoMemLimit,
        string? existingEnvValue = null,
        bool useProcessEnv = true)
    {
        var current = useProcessEnv ? Environment.GetEnvironmentVariable("GOMEMLIMIT") : existingEnvValue;
        if (!string.IsNullOrWhiteSpace(current))
            return null;
        return new Dictionary<string, string> { ["GOMEMLIMIT"] = defaultLimit };
    }

    private static string WriteJsonToDisk(string json)
    {
        var path = AppPaths.CurrentConfigPath;
        WriteConfigFile(path, json);
        return path;
    }

    private static void WriteConfigFile(string path, string json)
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            AppPaths.EnsurePrivateUnixDirectory(AppPaths.DataDir);
            AppPaths.EnsurePrivateUnixDirectory(AppPaths.ConfigDir);
        }
        else
            Directory.CreateDirectory(AppPaths.ConfigDir);

        AppPaths.WritePrivateText(path, json);
    }

}

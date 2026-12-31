using System;
using System.Threading;
using Serilog;
using VPNRouter.Core.Platform.Linux;

namespace VPNRouter.Core.Services;

public enum TunOwnershipStatus
{
    Free,
    Owned,
    Unavailable
}

public sealed class TunOwnershipLock : IDisposable
{
    private const string MutexName = @"Global\VPNRouter-SingBox-Owner";

    private readonly ILogger _logger;
    private Semaphore? _semaphore;
    private LinuxTunOwnership? _linuxLock;
    private bool _owned;
    private bool _disposed;
    private CancellationTokenSource? _ownerRecordMonitorCts;
    private readonly object _ownerRecordMonitorGate = new();

    private static readonly object InstanceGate = new();
    private static TunOwnershipLock? _instance;
    public static TunOwnershipLock Instance(ILogger? logger = null)
    {
        lock (InstanceGate)
        {
            if (_instance is null || _instance._disposed)
                _instance = new TunOwnershipLock(logger);
            return _instance;
        }
    }

    public TunOwnershipLock(ILogger? logger = null)
    {
        _logger = logger ?? Log.Logger;
        if (OperatingSystem.IsLinux())
            _linuxLock = new LinuxTunOwnership(_logger);
    }

    internal bool HasOwnership => _owned;

    public bool TryAcquire()
    {
        if (OperatingSystem.IsLinux())
        {
            lock (InstanceGate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_owned) return true;

                _linuxLock ??= new LinuxTunOwnership(_logger);
                _owned = _linuxLock.TryAcquire();
                if (_owned)
                    _logger.Information("[TunLock] Acquired Linux flock (process owns sing-box)");
                else
                    _logger.Information("[TunLock] Held by another VPNRouter instance on Linux");
                return _owned;
            }
        }

        if (_owned) return true;

        try
        {
            _semaphore ??= new Semaphore(1, 1, MutexName, out _);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[TunLock] Failed to create semaphore (continuing without lock)");
            return true;
        }

        try
        {
            _owned = _semaphore.WaitOne(TimeSpan.Zero);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[TunLock] WaitOne failed");
            return true;
        }

        if (_owned)
        {
            _logger.Information("[TunLock] Acquired (process owns sing-box)");
        }
        else
            _logger.Information("[TunLock] Held by another VPNRouter instance");

        return _owned;
    }

    internal bool TryAcquireExclusive()
    {
        lock (InstanceGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_owned) return false;
            return TryAcquire();
        }
    }

    internal bool TryReserveForCleanup() => TryAcquireExclusive() && HasOwnership;

    internal static void RunWithCleanupReservation(Action cleanup, ILogger? logger = null)
    {
        using var reservation = new TunOwnershipLock(logger);
        if (reservation.TryReserveForCleanup()) cleanup();
    }

    public void Release()
    {
        if (OperatingSystem.IsLinux())
        {
            lock (InstanceGate)
            {
                if (!_owned) return;
                StopOwnerRecordMonitor();
                _linuxLock?.Release();
                _owned = false;
                _logger.Information("[TunLock] Released Linux flock");
            }
            return;
        }

        if (!_owned || _semaphore == null) return;
        StopOwnerRecordMonitor();
        try
        {
            _semaphore.Release();
            _logger.Information("[TunLock] Released");
        }
        catch (SemaphoreFullException)
        {
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[TunLock] Release failed");
        }
        finally
        {
            _owned = false;
        }
    }

    public void Dispose()
    {
        lock (InstanceGate)
        {
            if (_disposed) return;
            _disposed = true;
            Release();
            if (OperatingSystem.IsLinux())
            {
                _linuxLock?.Dispose();
                _linuxLock = null;
            }
            else
            {
                _semaphore?.Dispose();
                _semaphore = null;
            }
            if (ReferenceEquals(_instance, this))
                _instance = null;
        }
    }

    internal static void RegisterExecutablePath(string executablePath, int? launchedPid = null)
    {
        lock (InstanceGate)
        {
            var instance = _instance;
            if (instance is null || !instance._owned || instance._disposed) return;
            // A packaged image is shared with other users and test probes.
            // Wait for the launch handle instead of searching by image name.
            if (OperatingSystem.IsLinux() && LinuxDesktopPackage.IsKnownRuntime(executablePath) && launchedPid == null)
            {
                instance.StopOwnerRecordMonitor();
                return;
            }
            instance.StartOwnerRecordMonitor(executablePath, launchedPid);
        }
    }

    private static readonly TimeSpan FastOwnerPollInterval = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan IdleOwnerPollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SteadyOwnerPollInterval = TimeSpan.FromSeconds(5);
    private const int FastOwnerPollAttemptsBeforeBackoff = 50;

    private void StartOwnerRecordMonitor(string executablePath, int? launchedPid)
    {
        CancellationTokenSource cts;
        lock (_ownerRecordMonitorGate)
        {
            StopOwnerRecordMonitorUnderLock();
            cts = new CancellationTokenSource();
            _ownerRecordMonitorCts = cts;
        }

        var notBeforeUtcTicks = OperatingSystem.IsLinux() && launchedPid == null
            ? LinuxProcessClock.LaunchCutoff()
            : DateTime.UtcNow.Ticks;
        _ = Task.Run(async () =>
        {
            try
            {
                OwnedProcessIdentity? publishedChild = null;
                var consecutiveMisses = 0;

                while (!cts.IsCancellationRequested && _owned)
                {
                    var delay = FastOwnerPollInterval;
                    try
                    {
                        if (!DeepVerifyProbe.AnyProbeInFlight)
                        {
                            var ownerRecordPath = Path.Combine(AppPaths.DataDir, "runtime-owner.json");
                            OwnedProcessIdentity? liveChild = null;
                            if (launchedPid is { } pid)
                                liveChild = ProcessOwnership.ReadLinuxChild(pid, Environment.ProcessId, executablePath);
                            else if (publishedChild is { } known)
                            {
                                var byPid = ProcessOwnership.TryReadIdentityByPid(known.Pid);
                                if (byPid is { } current && ProcessOwnership.IsSameProcessIdentity(known, current))
                                {
                                    liveChild = current;
                                }
                                else
                                {
                                    publishedChild = null;
                                    consecutiveMisses = 0;
                                }
                            }

                            if (launchedPid == null)
                                liveChild ??= ProcessOwnership.FindProcessAtPath(
                                    executablePath,
                                    notBeforeUtcTicks,
                                    Environment.ProcessId);

                            if (!cts.IsCancellationRequested && liveChild is { } identity)
                            {
                                var existing = ProcessOwnership.ReadRuntimeOwnerRecord(ownerRecordPath);
                                var alreadyPublished = existing.Kind == RuntimeOwnerRecordKind.CurrentV2
                                                       && existing.Record is { } record
                                                       && record.OwnerPid == Environment.ProcessId
                                                       && record.ChildPid == identity.Pid
                                                       && record.ChildStartedAtUtcTicks == identity.StartedAtUtcTicks
                                                       && ProcessOwnership.IsSamePath(
                                                           record.ExecutablePath,
                                                           identity.ExecutablePath);
                                if (!alreadyPublished)
                                    ProcessOwnership.WriteRuntimeOwnerRecord(identity);
                                publishedChild = identity;
                                consecutiveMisses = 0;
                                delay = SteadyOwnerPollInterval;
                            }
                            else
                            {
                                consecutiveMisses++;
                                if (consecutiveMisses >= FastOwnerPollAttemptsBeforeBackoff)
                                    delay = IdleOwnerPollInterval;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.Debug(ex, "[TunLock] Runtime owner record monitor iteration failed");
                    }

                    try
                    {
                        await Task.Delay(delay, cts.Token)
                            .ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
            finally
            {
                cts.Dispose();
            }
        });
    }

    private void StopOwnerRecordMonitor()
    {
        lock (_ownerRecordMonitorGate)
            StopOwnerRecordMonitorUnderLock();
    }

    private void StopOwnerRecordMonitorUnderLock()
    {
        var cts = _ownerRecordMonitorCts;
        _ownerRecordMonitorCts = null;
        if (cts is null) return;
        try { cts.Cancel(); } catch (ObjectDisposedException) { }
    }

    public static bool IsOwnedByAnyone()
        => ProbeOwnership() == TunOwnershipStatus.Owned;

    public static TunOwnershipStatus ProbeOwnership()
    {
        if (OperatingSystem.IsLinux())
            return LinuxTunOwnership.ProbeOwnership();

        try
        {
            using var probe = new Semaphore(1, 1, MutexName, out _);
            var gotIt = probe.WaitOne(0);
            if (gotIt)
            {
                try { probe.Release(); } catch { }
                return TunOwnershipStatus.Free;
            }
            return TunOwnershipStatus.Owned;
        }
        catch
        {
            return TunOwnershipStatus.Unavailable;
        }
    }
}

public class TunOwnershipException : Exception
{
    public TunOwnershipException(string message) : base(message) { }
}

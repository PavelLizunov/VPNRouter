using System.Diagnostics;
using System.Globalization;
using VPNRouter.Core.Platform.Linux;

namespace VPNRouter.Core.Services;

public partial class SingBoxManager
{
    private enum OwnedTargetState
    {
        Matching,
        GoneOrReplaced,
        IdentityUnavailable
    }

    private bool LinuxStopEscalationChain()
    {
        // pkexec replaces the launcher via exec. Its live handle still pins
        // the child before the owner monitor publishes the first record.
        var launched = _linuxUsedPkexec && _handle != null;
        if (launched && _handle?.QueryHasExited() == true) return true;
        var target = launched
            ? ProcessOwnership.ReadLinuxChild(_handle?.Pid ?? 0, Environment.ProcessId, AppPaths.SingBoxExePath)
            : ProcessOwnership.FindOwnedSingBox(ProcessOwnership.ConfiguredExePath);
        if (target is not { } owned)
        {
            _logger.Error(
                "[SingBoxManager] Unix stop refused: no exact VPNRouter-owned sing-box identity is available");
            return false;
        }

        if (OperatingSystem.IsLinux())
        {
            var direct = UnixOwnedProcessSignal.SignalLinux(owned, signal: 15);
            if (direct == UnixOwnedSignalResult.TargetGone)
                return true;
            if (direct == UnixOwnedSignalResult.IdentityMismatch)
            {
                if (launched && _handle?.QueryHasExited() != true)
                    return RefuseUnknownIdentity(owned.Pid);
                _logger.Warning(
                    "[SingBoxManager] Linux stop: owned PID {Pid} was replaced; refusing to signal its replacement",
                    owned.Pid);
                return true;
            }

            if (direct == UnixOwnedSignalResult.Signaled)
            {
                Thread.Sleep(800);
                var state = InspectOwnedTarget(owned);
                if (state == OwnedTargetState.GoneOrReplaced)
                {
                    _logger.Information(
                        "[SingBoxManager] Linux stop: exact PID {Pid} exited after pidfd SIGTERM",
                        owned.Pid);
                    return true;
                }
                if (state == OwnedTargetState.IdentityUnavailable)
                    return RefuseUnknownIdentity(owned.Pid);
                _logger.Information(
                    "[SingBoxManager] Linux stop: PID {Pid} survived pidfd SIGTERM; escalating",
                    owned.Pid);
            }
            else
            {
                _logger.Warning(
                    "[SingBoxManager] Linux stop: direct pidfd signal returned {Result}; escalating",
                    direct);
            }

            var policy = EffectivePolicy;
            if (policy != null)
            {
                _logger.Information("[SingBoxManager] Linux stop: under runtime policy, avoiding pkexec/sudo escalation");
                return false;
            }

            var hostPath = ResolveSignalHelperHost(Environment.ProcessPath);
            if (hostPath is null)
            {
                _logger.Error(
                    "[SingBoxManager] Linux stop refused: current VPNRouter helper executable is unavailable");
                return false;
            }

            var pkexec = LinuxRuntimeEnvironment.ResolvePkexec();
            if (pkexec != null)
            {
                _ = TrySpawnAndWait(
                    pkexec,
                    BuildLinuxOwnedSignalHelperArguments(hostPath, owned, signal: 9),
                    30_000,
                    "pkexec exact pidfd SIGKILL");
                Thread.Sleep(500);

                var state = InspectOwnedTarget(owned);
                if (state == OwnedTargetState.GoneOrReplaced)
                {
                    _logger.Information(
                        "[SingBoxManager] Linux stop: exact PID {Pid} exited after pkexec pidfd SIGKILL",
                        owned.Pid);
                    return true;
                }
                if (state == OwnedTargetState.IdentityUnavailable)
                    return RefuseUnknownIdentity(owned.Pid);
            }
            else
            {
                _logger.Warning("[SingBoxManager] Linux stop: trusted pkexec not found");
            }

            _ = TrySpawnAndWait(
                "/usr/bin/sudo",
                BuildLinuxOwnedSignalHelperArguments(hostPath, owned, signal: 9, nonInteractiveSudo: true),
                5_000,
                "sudo -n exact pidfd SIGKILL");
        }
        else
        {
            return false;
        }

        Thread.Sleep(500);
        var finalState = InspectOwnedTarget(owned);
        if (finalState == OwnedTargetState.GoneOrReplaced)
        {
            _logger.Information(
                "[SingBoxManager] Unix stop: exact owned PID {Pid} is gone",
                owned.Pid);
            return true;
        }

        if (finalState == OwnedTargetState.IdentityUnavailable)
            return RefuseUnknownIdentity(owned.Pid);

        _logger.Error(
            "[SingBoxManager] Unix stop failed: exact VPNRouter-owned PID {Pid} remains alive. " +
            "Manual intervention: verify that PID's start time and executable path, then run `sudo /bin/kill -KILL -- {Pid}`. " +
            "Possible cause: pkexec/polkit agent is unavailable and sudo NOPASSWD is not configured.",
            owned.Pid,
            owned.Pid);
        return false;
    }

    private bool RefuseUnknownIdentity(int pid)
    {
        _logger.Error(
            "[SingBoxManager] Unix stop refused: PID {Pid} exists but its exact identity cannot be re-read",
            pid);
        return false;
    }

    private OwnedTargetState InspectOwnedTarget(OwnedProcessIdentity expected)
    {
        try
        {
            if (_handle is { } handle && handle.Pid == expected.Pid && handle.QueryHasExited() == true)
                return OwnedTargetState.GoneOrReplaced;
            using var process = Process.GetProcessById(expected.Pid);
            if (process.HasExited) return OwnedTargetState.GoneOrReplaced;
            if (ProcessOwnership.StartTicks(process) != expected.StartedAtUtcTicks)
                return _handle?.Pid == expected.Pid && _handle.QueryHasExited() != true
                    ? OwnedTargetState.IdentityUnavailable
                    : OwnedTargetState.GoneOrReplaced;
            var current = _linuxUsedPkexec && LinuxDesktopPackage.IsKnownRuntime(expected.ExecutablePath)
                ? ProcessOwnership.ReadLinuxChild(expected.Pid, Environment.ProcessId, expected.ExecutablePath)
                : ProcessOwnership.TryReadOwnedSingBoxIdentity(process);
            if (current is null) return OwnedTargetState.IdentityUnavailable;
            return ProcessOwnership.IsSameProcessIdentity(expected, current.Value)
                ? OwnedTargetState.Matching
                : OwnedTargetState.GoneOrReplaced;
        }
        catch (ArgumentException)
        {
            return OwnedTargetState.GoneOrReplaced;
        }
        catch (InvalidOperationException)
        {
            return OwnedTargetState.GoneOrReplaced;
        }
        catch
        {
            return OwnedTargetState.IdentityUnavailable;
        }
    }

    internal static IReadOnlyList<string> BuildLinuxOwnedSignalHelperArguments(
        string hostPath,
        OwnedProcessIdentity target,
        int signal,
        bool nonInteractiveSudo = false)
    {
        var args = new List<string>();
        if (nonInteractiveSudo) args.Add("-n");
        args.Add(hostPath);
        args.Add(UnixOwnedProcessSignal.HelperFlag);
        args.Add(target.Pid.ToString(CultureInfo.InvariantCulture));
        args.Add(target.StartedAtUtcTicks.ToString(CultureInfo.InvariantCulture));
        args.Add(target.ExecutablePath);
        args.Add(signal.ToString(CultureInfo.InvariantCulture));
        return args;
    }

    internal static string? ResolveSignalHelperHost(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            return null;

        var name = Path.GetFileName(path);
        return name is "VPNRouter.App" or "VPNRouter.CLI" ? path : null;
    }

    private bool TrySpawnAndWait(
        string fileName,
        IReadOnlyList<string> args,
        int timeoutMs,
        string label)
    {
        try
        {
            var result = _runner.RunAsync(new ProcessRequest(
                    ExecutablePath: fileName,
                    Arguments: args,
                    Timeout: TimeSpan.FromMilliseconds(timeoutMs)))
                .GetAwaiter()
                .GetResult();

            _logger.Information(
                "[SingBoxManager] Unix stop: {Label} exit={Code} timeout={TimedOut}",
                label,
                result.ExitCode,
                result.TimedOut);
            return !result.TimedOut && result.ExitCode == 0;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[SingBoxManager] Unix stop: {Label} threw", label);
            return false;
        }
    }
}

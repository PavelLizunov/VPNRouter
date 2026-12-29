using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Serilog;

namespace VPNRouter.Core.Services;

public static class OrphanCleanup
{
    public static void KillOrphans(ILogger? logger = null, bool respectTunLock = true)
    {
        if (OperatingSystem.IsWindows())
            TunAdapterDiagnostics.LogAdapterState(logger, "OrphanCleanup.before");

        using (var reservation = respectTunLock && OperatingSystem.IsWindows() ? new TunOwnershipLock(logger) : null)
        {
            var canCleanTunnel = reservation != null
                ? reservation.TryReserveForCleanup()
                : !respectTunLock || !TunOwnershipLock.IsOwnedByAnyone();

            if (canCleanTunnel)
            {
                // Older installs may still have a running helper. Match the deployed image, never the name alone.
                var legacyHelper = Path.Combine(AppPaths.DataDir, "slipstream", "bin",
                    OperatingSystem.IsWindows() ? "slipstream-client.exe" : "slipstream-client");
                if (OperatingSystem.IsWindows())
                {
                    KillWindowsByNames(
                        ("sing-box", ProcessOwnership.IsOwnedSingBox),
                        ("slipstream-client", p => ProcessOwnership.IsSamePath(ProcessOwnership.ImagePathOf(p), legacyHelper)));
                }
                else
                {
                    KillByName("sing-box", null, killOnly: ProcessOwnership.IsOwnedSingBox);
                    KillByName("slipstream-client", null, p =>
                        ProcessOwnership.IsSamePath(ProcessOwnership.ImagePathOf(p), legacyHelper));
                }
            }
            else
            {
                (logger ?? Log.Logger).Information("[OrphanCleanup] TUN reservation held or unavailable — skipping tunnel process cleanup");
            }
        }

        if (OperatingSystem.IsWindows())
        {
            var guiPath = Path.Combine(AppContext.BaseDirectory, "VPNRouter.GUI.exe");
            KillWindowsByNames(("VPNRouter.GUI", p => ProcessOwnership.IsSamePath(ProcessOwnership.ImagePathOf(p), guiPath)));
        }
        else
        {
            KillByName("VPNRouter.GUI", null);
        }

        if (OperatingSystem.IsWindows())
            TunAdapterDiagnostics.LogAdapterState(logger, "OrphanCleanup.after");
    }

    public static void KillOrphans() => KillOrphans(null);

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void KillWindowsByNames(params (string Name, Func<Process, bool> KillOnly)[] targets)
    {
        var matched = new List<(int Pid, string Name, Func<Process, bool> KillOnly)>();
        if (!WindowsProcessSnapshot.TryEnumerate(entry =>
            {
                if (entry.Pid <= 0)
                    return true;
                foreach (var (name, killOnly) in targets)
                {
                    if (WindowsProcessSnapshot.MatchesProcessName(entry.ExeFile, name))
                    {
                        matched.Add((entry.Pid, name, killOnly));
                        break;
                    }
                }
                return true;
            }))
        {
            foreach (var (name, killOnly) in targets)
                KillByName(name, null, killOnly);
            return;
        }

        foreach (var (pid, name, killOnly) in matched)
        {
            try
            {
                using var proc = Process.GetProcessById(pid);
                _ = proc.Handle; // Pin the PID through verification and termination.
                if (proc.HasExited || !string.Equals(proc.ProcessName, name, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!killOnly(proc)) continue;
                proc.Kill(entireProcessTree: false);
                proc.WaitForExit(2000);
            }
            catch
            {
            }
        }
    }

    private static void KillByName(string processName, int? exceptPid, Func<Process, bool>? killOnly = null)
    {
        try
        {
            foreach (var proc in Process.GetProcessesByName(processName))
            {
                try
                {
                    if (exceptPid.HasValue && proc.Id == exceptPid.Value) continue;
                    if (OperatingSystem.IsWindows()) _ = proc.Handle; // Pin the PID through verification and termination.
                    if (killOnly != null && !killOnly(proc)) continue;
                    proc.Kill(entireProcessTree: !OperatingSystem.IsWindows());
                    proc.WaitForExit(2000);
                }
                catch
                {
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch
        {
        }
    }
}

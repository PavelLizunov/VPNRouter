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
                KillByName("sing-box", null, killOnly: ProcessOwnership.IsOwnedSingBox);

                // Older installs may still have a running helper. Match the deployed image, never the name alone.
                var legacyHelper = Path.Combine(AppPaths.DataDir, "slipstream", "bin",
                    OperatingSystem.IsWindows() ? "slipstream-client.exe" : "slipstream-client");
                KillByName("slipstream-client", null, p =>
                    ProcessOwnership.IsSamePath(ProcessOwnership.ImagePathOf(p), legacyHelper));
            }
            else
            {
                (logger ?? Log.Logger).Information("[OrphanCleanup] TUN reservation held or unavailable — skipping tunnel process cleanup");
            }
        }

        KillByName("VPNRouter.GUI", null, p => !OperatingSystem.IsWindows() ||
            ProcessOwnership.IsSamePath(ProcessOwnership.ImagePathOf(p), Path.Combine(AppContext.BaseDirectory, "VPNRouter.GUI.exe")));

        if (OperatingSystem.IsWindows())
            TunAdapterDiagnostics.LogAdapterState(logger, "OrphanCleanup.after");
    }

    public static void KillOrphans() => KillOrphans(null);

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

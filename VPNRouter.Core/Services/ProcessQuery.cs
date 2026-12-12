#nullable enable
using System;
using System.ComponentModel;
using System.Diagnostics;

namespace VPNRouter.Core.Services;

public static class ProcessQuery
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _lastKnownAlivePids =
        new(StringComparer.OrdinalIgnoreCase);

    public static bool AnyAlive(string? processName) => AnyAlive(processName, null, blockOnQueryFailure: false);

    internal static bool AnyAliveExcept(string processName, int? excludedPid) =>
        AnyAlive(processName, excludedPid, blockOnQueryFailure: true);

    private static bool AnyAlive(string? processName, int? excludedPid, bool blockOnQueryFailure)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;

        if ((string.Equals(processName, "winws", StringComparison.OrdinalIgnoreCase)
             || string.Equals(processName, "winws2", StringComparison.OrdinalIgnoreCase)) && !OperatingSystem.IsWindows())
            return false;

        if (_lastKnownAlivePids.TryGetValue(processName, out var lastPid) && lastPid != excludedPid)
        {
            try
            {
                using var p = Process.GetProcessById(lastPid);
                if (!p.HasExited && string.Equals(p.ProcessName, processName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            catch
            {
                _lastKnownAlivePids.TryRemove(processName, out _);
            }
        }

        Process[]? procs = null;
        try
        {
            procs = Process.GetProcessesByName(processName);
            foreach (var process in procs)
            {
                if (process.Id == excludedPid || !IsPotentiallyAlive(process)) continue;
                _lastKnownAlivePids[processName] = process.Id;
                return true;
            }
            _lastKnownAlivePids.TryRemove(processName, out _);
            return false;
        }
        catch
        {
            return blockOnQueryFailure;
        }
        finally
        {
            DisposeAll(procs);
        }
    }

    private static bool IsPotentiallyAlive(Process process)
    {
        try { return !process.HasExited; }
        catch (InvalidOperationException) { return false; } // The snapshot's process is gone.
        catch (Win32Exception) { return true; } // Windows may deny status for a live process.
    }

    public static bool AnyAlive(params string[]? processNames)
    {
        if (processNames == null) return false;
        foreach (var name in processNames)
            if (AnyAlive(name)) return true;
        return false;
    }

    private static void DisposeAll(Process[]? procs)
    {
        if (procs == null) return;
        foreach (var p in procs)
        {
            try { p.Dispose(); }
            catch { }
        }
    }
}

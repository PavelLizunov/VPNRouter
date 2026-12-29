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
            if (VerifyPidMatchesAndAlive(lastPid, processName))
                return true;
            _lastKnownAlivePids.TryRemove(processName, out _);
        }

        if (OperatingSystem.IsWindows())
        {
            var matched = false;
            if (WindowsProcessSnapshot.TryEnumerate(entry =>
                {
                    if (entry.Pid == excludedPid || !WindowsProcessSnapshot.MatchesName(entry.ExeFile, processName))
                        return true;
                    if (VerifyPidAlive(entry.Pid))
                    {
                        _lastKnownAlivePids[processName] = entry.Pid;
                        matched = true;
                        return false;
                    }
                    return true;
                }))
            {
                if (!matched) _lastKnownAlivePids.TryRemove(processName, out _);
                return matched;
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

    internal static (bool FirstAlive, bool SecondAlive) AnyAlivePairWindows(string firstName, string secondName)
    {
        if (!OperatingSystem.IsWindows())
            return (false, false);

        var firstCached = TryCheckCachedAlive(firstName);
        var secondCached = TryCheckCachedAlive(secondName);
        if (firstCached && secondCached)
            return (true, true);

        bool first = firstCached;
        bool second = secondCached;

        if (WindowsProcessSnapshot.TryEnumerate(entry =>
            {
                if (!first && WindowsProcessSnapshot.MatchesName(entry.ExeFile, firstName) && VerifyPidAlive(entry.Pid))
                {
                    _lastKnownAlivePids[firstName] = entry.Pid;
                    first = true;
                }
                if (!second && WindowsProcessSnapshot.MatchesName(entry.ExeFile, secondName) && VerifyPidAlive(entry.Pid))
                {
                    _lastKnownAlivePids[secondName] = entry.Pid;
                    second = true;
                }
                return !(first && second);
            }))
        {
            if (!first) _lastKnownAlivePids.TryRemove(firstName, out _);
            if (!second) _lastKnownAlivePids.TryRemove(secondName, out _);
            return (first, second);
        }

        return (first || AnyAlive(firstName), second || AnyAlive(secondName));
    }

    private static bool TryCheckCachedAlive(string processName)
    {
        if (!_lastKnownAlivePids.TryGetValue(processName, out var lastPid))
            return false;
        if (VerifyPidMatchesAndAlive(lastPid, processName))
            return true;
        _lastKnownAlivePids.TryRemove(processName, out _);
        return false;
    }

    private static bool VerifyPidMatchesAndAlive(int pid, string processName)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited && string.Equals(p.ProcessName, processName, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool VerifyPidAlive(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return IsPotentiallyAlive(p);
        }
        catch (ArgumentException) { return false; } // Process exited after snapshot.
        catch (InvalidOperationException) { return false; }
        catch (Win32Exception) { return true; } // Windows may deny status for a live process.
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

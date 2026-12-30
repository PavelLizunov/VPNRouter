#nullable enable
using System;
using System.Collections.Generic;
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
            if (WindowsProcessSnapshot.InspectLiveProcess(lastPid, processName, out _) == WindowsProcessSnapshot.ProcessIdentityCheck.MatchedAlive)
                return true;
            _lastKnownAlivePids.TryRemove(processName, out _);
        }

        if (OperatingSystem.IsWindows())
        {
            var matched = false;
            var sawUnverified = false;
            if (WindowsProcessSnapshot.TryEnumerate(entry =>
                {
                    if (entry.Pid <= 0 || entry.Pid == excludedPid || !WindowsProcessSnapshot.MatchesProcessName(entry.ExeFile, processName))
                        return true;
                    var check = WindowsProcessSnapshot.InspectLiveProcess(entry.Pid, processName, out _);
                    if (check == WindowsProcessSnapshot.ProcessIdentityCheck.MatchedAlive)
                    {
                        _lastKnownAlivePids[processName] = entry.Pid;
                        matched = true;
                        return false;
                    }
                    if (check == WindowsProcessSnapshot.ProcessIdentityCheck.AccessDeniedUnverified)
                        sawUnverified = true;
                    return true;
                }))
            {
                if (matched)
                    return true;
                if (!sawUnverified)
                {
                    _lastKnownAlivePids.TryRemove(processName, out _);
                    return false;
                }
                // Fall through to Process.GetProcessesByName when a candidate's live identity
                // could not be verified with minimal query rights (preserves blockOnQueryFailure
                // semantics without falsely blaming an unrelated recycled PID).
            }
        }

        return AnyAliveManaged(processName, excludedPid, blockOnQueryFailure);
    }

    private static bool AnyAliveManaged(string processName, int? excludedPid, bool blockOnQueryFailure)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;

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
        bool firstUnverified = false;
        bool secondUnverified = false;

        if (WindowsProcessSnapshot.TryEnumerate(entry =>
            {
                if (entry.Pid <= 0)
                    return true;

                if (!first && WindowsProcessSnapshot.MatchesProcessName(entry.ExeFile, firstName))
                {
                    var check = WindowsProcessSnapshot.InspectLiveProcess(entry.Pid, firstName, out _);
                    if (check == WindowsProcessSnapshot.ProcessIdentityCheck.MatchedAlive)
                    {
                        _lastKnownAlivePids[firstName] = entry.Pid;
                        first = true;
                    }
                    else if (check == WindowsProcessSnapshot.ProcessIdentityCheck.AccessDeniedUnverified)
                    {
                        firstUnverified = true;
                    }
                }
                if (!second && WindowsProcessSnapshot.MatchesProcessName(entry.ExeFile, secondName))
                {
                    var check = WindowsProcessSnapshot.InspectLiveProcess(entry.Pid, secondName, out _);
                    if (check == WindowsProcessSnapshot.ProcessIdentityCheck.MatchedAlive)
                    {
                        _lastKnownAlivePids[secondName] = entry.Pid;
                        second = true;
                    }
                    else if (check == WindowsProcessSnapshot.ProcessIdentityCheck.AccessDeniedUnverified)
                    {
                        secondUnverified = true;
                    }
                }
                return !(first && second);
            }))
        {
            if (!first)
            {
                _lastKnownAlivePids.TryRemove(firstName, out _);
                if (firstUnverified) first = AnyAliveManaged(firstName, excludedPid: null, blockOnQueryFailure: false);
            }
            if (!second)
            {
                _lastKnownAlivePids.TryRemove(secondName, out _);
                if (secondUnverified) second = AnyAliveManaged(secondName, excludedPid: null, blockOnQueryFailure: false);
            }
            return (first, second);
        }

        return (
            first || AnyAliveManaged(firstName, excludedPid: null, blockOnQueryFailure: false),
            second || AnyAliveManaged(secondName, excludedPid: null, blockOnQueryFailure: false));
    }

    internal static (bool Matched, int MatchedPid, bool SawUnverified) EvaluateSnapshotCandidates(
        string processName,
        int? excludedPid,
        IEnumerable<WindowsProcessSnapshot.Entry> snapshot,
        Func<int, string, WindowsProcessSnapshot.ProcessIdentityCheck> verifyIdentity)
    {
        bool sawUnverified = false;
        foreach (var entry in snapshot)
        {
            if (entry.Pid <= 0 || entry.Pid == excludedPid || !WindowsProcessSnapshot.MatchesProcessName(entry.ExeFile, processName))
                continue;
            var check = verifyIdentity(entry.Pid, processName);
            if (check == WindowsProcessSnapshot.ProcessIdentityCheck.MatchedAlive)
                return (true, entry.Pid, false);
            if (check == WindowsProcessSnapshot.ProcessIdentityCheck.AccessDeniedUnverified)
                sawUnverified = true;
        }
        return (false, 0, sawUnverified);
    }

    private static bool TryCheckCachedAlive(string processName)
    {
        if (!_lastKnownAlivePids.TryGetValue(processName, out var lastPid))
            return false;
        if (WindowsProcessSnapshot.InspectLiveProcess(lastPid, processName, out _) == WindowsProcessSnapshot.ProcessIdentityCheck.MatchedAlive)
            return true;
        _lastKnownAlivePids.TryRemove(processName, out _);
        return false;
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

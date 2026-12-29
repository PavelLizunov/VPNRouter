#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace VPNRouter.Core.Services;

/// <summary>
/// Lightweight Windows process snapshot backed by <c>CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS)</c>.
/// Avoids <c>Process.GetProcesses*</c> thread enumeration (<c>NtQuerySystemInformation</c>) and WMI RPC
/// overhead while preserving exact executable names, PIDs, live-process identity verification, and
/// parent-PID relationships.
/// </summary>
internal static class WindowsProcessSnapshot
{
    internal readonly record struct Entry(int Pid, int ParentPid, string ExeFile);

    internal enum ProcessIdentityCheck
    {
        MatchedAlive,
        NotMatchingOrGone,
        AccessDeniedUnverified,
    }

    private const uint Th32csSnapProcess = 0x00000002;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public nuint th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32FirstW(IntPtr hSnapshot, ref ProcessEntry32W lppe);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "Process32NextW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32NextW(IntPtr hSnapshot, ref ProcessEntry32W lppe);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    /// <summary>
    /// Matches a Toolhelp32 executable name against a .NET <see cref="Process.ProcessName"/> target
    /// (stripping one trailing <c>.exe</c> from <paramref name="exeFile"/> only, matching
    /// <see cref="Process.GetProcessesByName(string)"/> semantics for names both with and without <c>.exe</c>).
    /// </summary>
    internal static bool MatchesProcessName(string exeFile, string processName)
    {
        if (string.IsNullOrEmpty(exeFile) || string.IsNullOrEmpty(processName))
            return false;

        var exeSpan = StripSingleExeSuffix(exeFile.AsSpan());
        return exeSpan.Equals(processName.AsSpan(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Normalizes a Toolhelp32 executable name to match .NET's <c>Process.ProcessName + ".exe"</c>
    /// (stripping any trailing <c>.exe</c>/<c>.EXE</c> and appending lowercase <c>.exe</c>).
    /// </summary>
    internal static string NormalizeToExeName(string exeFile)
    {
        var stem = StripSingleExeSuffix(exeFile.AsSpan());
        if (exeFile.EndsWith(".exe", StringComparison.Ordinal))
            return exeFile;
        return string.Concat(stem, ".exe");
    }

    private static ReadOnlySpan<char> StripSingleExeSuffix(ReadOnlySpan<char> name) =>
        name.EndsWith(".exe".AsSpan(), StringComparison.OrdinalIgnoreCase)
            ? name[..^4]
            : name;

    /// <summary>
    /// Verifies that an opened <see cref="Process"/> is still alive and still matches
    /// <paramref name="expectedProcessName"/>, pinning the OS process handle before reading the
    /// name so Windows cannot reuse the PID between checks.
    /// </summary>
    internal static ProcessIdentityCheck VerifyProcessIdentity(Process process, string expectedProcessName) =>
        VerifyProcessIdentity(() => process.HasExited, () => process.ProcessName, expectedProcessName);

    internal static ProcessIdentityCheck VerifyPidIdentity(int pid, string expectedProcessName)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return VerifyProcessIdentity(p, expectedProcessName);
        }
        catch (ArgumentException) { return ProcessIdentityCheck.NotMatchingOrGone; }
        catch (InvalidOperationException) { return ProcessIdentityCheck.NotMatchingOrGone; }
        catch (Win32Exception) { return ProcessIdentityCheck.AccessDeniedUnverified; }
    }

    internal static ProcessIdentityCheck VerifyProcessIdentity(
        Func<bool> checkHasExited,
        Func<string> readProcessName,
        string expectedProcessName)
    {
        bool accessDeniedOnExit = false;
        try
        {
            if (checkHasExited())
                return ProcessIdentityCheck.NotMatchingOrGone;
        }
        catch (InvalidOperationException)
        {
            return ProcessIdentityCheck.NotMatchingOrGone;
        }
        catch (Win32Exception)
        {
            // Windows may deny PROCESS_QUERY_LIMITED_INFORMATION for a live protected process.
            // Still verify ProcessName below before treating it as a match.
            accessDeniedOnExit = true;
        }

        string actualName;
        try
        {
            actualName = readProcessName();
        }
        catch (InvalidOperationException)
        {
            return ProcessIdentityCheck.NotMatchingOrGone;
        }
        catch (Win32Exception)
        {
            return ProcessIdentityCheck.AccessDeniedUnverified;
        }

        if (!string.Equals(actualName, expectedProcessName, StringComparison.OrdinalIgnoreCase))
            return ProcessIdentityCheck.NotMatchingOrGone;

        if (!accessDeniedOnExit)
        {
            try
            {
                if (checkHasExited())
                    return ProcessIdentityCheck.NotMatchingOrGone;
            }
            catch (InvalidOperationException)
            {
                return ProcessIdentityCheck.NotMatchingOrGone;
            }
            catch (Win32Exception)
            {
                // Name already matched a live process; status access denied preserves live status.
            }
        }

        return ProcessIdentityCheck.MatchedAlive;
    }

    internal static IEnumerable<string> CollectDescendantNames(
        HashSet<int> rootPids,
        IReadOnlyList<Entry> snapshot)
    {
        if (rootPids.Count == 0 || snapshot.Count == 0)
            yield break;

        var nameByPid = new Dictionary<int, string>(snapshot.Count);
        var childrenByParent = new Dictionary<int, List<int>>();

        foreach (var entry in snapshot)
        {
            if (entry.Pid <= 0) continue;
            nameByPid[entry.Pid] = entry.ExeFile;
            if (!childrenByParent.TryGetValue(entry.ParentPid, out var list))
            {
                list = new List<int>();
                childrenByParent[entry.ParentPid] = list;
            }
            list.Add(entry.Pid);
        }

        var visited = new HashSet<int>();
        var queue = new Queue<int>();
        foreach (var root in rootPids)
            if (root > 0 && visited.Add(root))
                queue.Enqueue(root);

        while (queue.Count > 0)
        {
            var pid = queue.Dequeue();
            if (!childrenByParent.TryGetValue(pid, out var kids))
                continue;

            foreach (var k in kids)
            {
                if (!visited.Add(k)) continue;
                if (nameByPid.TryGetValue(k, out var kname) && !string.IsNullOrEmpty(kname))
                    yield return kname;
                queue.Enqueue(k);
            }
        }
    }

    [SupportedOSPlatform("windows")]
    internal static bool TryEnumerate(Func<Entry, bool> onEntry)
    {
        if (!OperatingSystem.IsWindows()) return false;

        IntPtr snapshot = IntPtr.Zero;
        try
        {
            snapshot = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
            if (snapshot == IntPtr.Zero || snapshot == InvalidHandleValue)
                return false;

            var pe = new ProcessEntry32W
            {
                dwSize = (uint)Marshal.SizeOf<ProcessEntry32W>()
            };

            if (!Process32FirstW(snapshot, ref pe))
                return false;

            do
            {
                var entry = new Entry(
                    unchecked((int)pe.th32ProcessID),
                    unchecked((int)pe.th32ParentProcessID),
                    pe.szExeFile ?? string.Empty);
                if (!onEntry(entry))
                    break;
            } while (Process32NextW(snapshot, ref pe));

            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (snapshot != IntPtr.Zero && snapshot != InvalidHandleValue)
                CloseHandle(snapshot);
        }
    }

    [SupportedOSPlatform("windows")]
    internal static bool TrySnapshotAll(out List<Entry> entries)
    {
        var list = new List<Entry>(256);
        if (!TryEnumerate(entry =>
            {
                list.Add(entry);
                return true;
            }))
        {
            entries = [];
            return false;
        }

        entries = list;
        return true;
    }
}

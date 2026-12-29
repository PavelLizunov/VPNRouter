#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace VPNRouter.Core.Services;

/// <summary>
/// Lightweight Windows process snapshot backed by <c>CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS)</c>.
/// Avoids <c>Process.GetProcesses*</c> thread enumeration (<c>NtQuerySystemInformation</c>) and WMI RPC
/// overhead while preserving exact executable names, PIDs and parent-PID relationships.
/// </summary>
internal static class WindowsProcessSnapshot
{
    internal readonly record struct Entry(int Pid, int ParentPid, string ExeFile);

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

    internal static bool MatchesName(string exeFile, string processName)
    {
        if (string.IsNullOrEmpty(exeFile) || string.IsNullOrEmpty(processName))
            return false;

        var exeSpan = StripExeSuffix(exeFile.AsSpan());
        var targetSpan = StripExeSuffix(processName.AsSpan());
        return exeSpan.Equals(targetSpan, StringComparison.OrdinalIgnoreCase);
    }

    private static ReadOnlySpan<char> StripExeSuffix(ReadOnlySpan<char> name) =>
        name.EndsWith(".exe".AsSpan(), StringComparison.OrdinalIgnoreCase)
            ? name[..^4]
            : name;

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
            if (visited.Add(root))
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

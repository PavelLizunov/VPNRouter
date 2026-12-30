#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace VPNRouter.Core.Services;

/// <summary>
/// Lightweight Windows process snapshot backed by <c>CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS)</c>
/// paired with held-handle live inspection via <c>OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)</c>.
/// Avoids <c>Process.GetProcesses*</c> thread enumeration (<c>NtQuerySystemInformation</c>) and WMI RPC
/// overhead while preserving exact executable names, PIDs, held-handle live-process verification, and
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

    internal delegate ProcessIdentityCheck InspectProcessDelegate(int pid, string expectedProcessName, out string? imagePath);
    internal delegate bool TryGetExitCodeDelegate<in TState>(TState state, out uint exitCode, out int win32Error);
    internal delegate bool TryQueryImagePathDelegate<in TState>(TState state, out string? imagePath);

    private const uint Th32csSnapProcess = 0x00000002;
    private const uint ProcessQueryLimitedInformation = 0x00001000;
    internal const uint StillActiveExitCode = 259;
    internal const int ErrorAccessDenied = 5;
    internal const int ErrorInvalidParameter = 87;
    private const int ErrorInsufficientBuffer = 122;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    [SupportedOSPlatform("windows")]
    private static class Win32Probes
    {
        internal static readonly TryGetExitCodeDelegate<IntPtr> GetExitCode = static (IntPtr hProcess, out uint exitCode, out int win32Error) =>
        {
            if (GetExitCodeProcess(hProcess, out exitCode))
            {
                win32Error = 0;
                return true;
            }
            win32Error = Marshal.GetLastWin32Error();
            return false;
        };

        internal static readonly TryQueryImagePathDelegate<IntPtr> QueryImagePath = TryQueryImagePath;
    }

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
    private static extern IntPtr OpenProcess(
        uint dwDesiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle,
        int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(
        IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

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

    internal static string ExtractWindowsFileName(string fullPath)
    {
        if (string.IsNullOrEmpty(fullPath))
            return string.Empty;
        int slash = fullPath.LastIndexOfAny(['\\', '/']);
        return slash >= 0 ? fullPath[(slash + 1)..] : fullPath;
    }

    private static ReadOnlySpan<char> StripSingleExeSuffix(ReadOnlySpan<char> name) =>
        name.EndsWith(".exe".AsSpan(), StringComparison.OrdinalIgnoreCase)
            ? name[..^4]
            : name;

    /// <summary>
    /// Inspects a live process by PID and verifies its executable name matches
    /// <paramref name="expectedProcessName"/>. On Windows, opens and holds a minimal-privilege
    /// <c>PROCESS_QUERY_LIMITED_INFORMATION</c> (<c>0x1000</c>) kernel handle across
    /// <c>GetExitCodeProcess</c> and <c>QueryFullProcessImageNameW</c>, preventing Windows from
    /// recycling the PID between the name check and reading <paramref name="imagePath"/> while
    /// avoiding <c>NtQuerySystemInformation</c> and elevated handle rights. On non-Windows
    /// platforms, falls back to managed <see cref="VerifyPidIdentity"/> with <paramref name="imagePath"/>
    /// set to <c>null</c>.
    /// </summary>
    internal static ProcessIdentityCheck InspectLiveProcess(
        int pid,
        string expectedProcessName,
        out string? imagePath)
    {
        imagePath = null;
        if (pid <= 0 || string.IsNullOrEmpty(expectedProcessName))
            return ProcessIdentityCheck.NotMatchingOrGone;

        if (OperatingSystem.IsWindows())
            return InspectLiveWindowsProcess(pid, expectedProcessName, out imagePath);

        return VerifyPidIdentity(pid, expectedProcessName);
    }

    [SupportedOSPlatform("windows")]
    private static ProcessIdentityCheck InspectLiveWindowsProcess(
        int pid,
        string expectedProcessName,
        out string? imagePath)
    {
        var hProcess = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (hProcess == IntPtr.Zero)
        {
            var openErr = Marshal.GetLastWin32Error();
            return EvaluateHeldHandleProcess(
                handleOpened: false,
                openWin32Error: openErr,
                expectedProcessName: expectedProcessName,
                state: IntPtr.Zero,
                tryGetExitCode: Win32Probes.GetExitCode,
                tryQueryImagePath: Win32Probes.QueryImagePath,
                out imagePath);
        }

        try
        {
            return EvaluateHeldHandleProcess(
                handleOpened: true,
                openWin32Error: 0,
                expectedProcessName: expectedProcessName,
                state: hProcess,
                tryGetExitCode: Win32Probes.GetExitCode,
                tryQueryImagePath: Win32Probes.QueryImagePath,
                out imagePath);
        }
        finally
        {
            CloseHandle(hProcess);
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool TryQueryImagePath(IntPtr hProcess, out string? imagePath)
    {
        uint capacity = 1024;
        var sb = new StringBuilder((int)capacity);
        if (QueryFullProcessImageNameW(hProcess, 0, sb, ref capacity))
        {
            imagePath = sb.ToString(0, Math.Min((int)capacity, sb.Length));
            return true;
        }

        if (Marshal.GetLastWin32Error() == ErrorInsufficientBuffer)
        {
            capacity = 32768;
            sb = new StringBuilder((int)capacity);
            if (QueryFullProcessImageNameW(hProcess, 0, sb, ref capacity))
            {
                imagePath = sb.ToString(0, Math.Min((int)capacity, sb.Length));
                return true;
            }
        }

        imagePath = null;
        return false;
    }

    /// <summary>
    /// Evaluates liveness and executable identity against a single held minimal-privilege process
    /// handle. Returns <see cref="ProcessIdentityCheck.AccessDeniedUnverified"/> when access is
    /// denied or the image path cannot be queried for a still-active process so callers fall back
    /// conservatively to managed name lookup.
    /// </summary>
    internal static ProcessIdentityCheck EvaluateHeldHandleProcess<TState>(
        bool handleOpened,
        int openWin32Error,
        string expectedProcessName,
        TState state,
        TryGetExitCodeDelegate<TState> tryGetExitCode,
        TryQueryImagePathDelegate<TState> tryQueryImagePath,
        out string? imagePath)
    {
        imagePath = null;
        if (string.IsNullOrEmpty(expectedProcessName))
            return ProcessIdentityCheck.NotMatchingOrGone;

        if (!handleOpened)
        {
            return openWin32Error == ErrorInvalidParameter
                ? ProcessIdentityCheck.NotMatchingOrGone
                : ProcessIdentityCheck.AccessDeniedUnverified;
        }

        if (!tryGetExitCode(state, out var exitCode, out var exitErr))
        {
            return exitErr == ErrorAccessDenied
                ? ProcessIdentityCheck.AccessDeniedUnverified
                : ProcessIdentityCheck.NotMatchingOrGone;
        }

        if (exitCode != StillActiveExitCode)
            return ProcessIdentityCheck.NotMatchingOrGone;

        if (!tryQueryImagePath(state, out var fullPath) || string.IsNullOrEmpty(fullPath))
        {
            if (tryGetExitCode(state, out exitCode, out _) && exitCode != StillActiveExitCode)
                return ProcessIdentityCheck.NotMatchingOrGone;
            return ProcessIdentityCheck.AccessDeniedUnverified;
        }

        var fileName = ExtractWindowsFileName(fullPath);
        if (!MatchesProcessName(fileName, expectedProcessName))
            return ProcessIdentityCheck.NotMatchingOrGone;

        if (!tryGetExitCode(state, out exitCode, out exitErr))
        {
            return exitErr == ErrorAccessDenied
                ? ProcessIdentityCheck.AccessDeniedUnverified
                : ProcessIdentityCheck.NotMatchingOrGone;
        }

        if (exitCode != StillActiveExitCode)
            return ProcessIdentityCheck.NotMatchingOrGone;

        imagePath = fullPath;
        return ProcessIdentityCheck.MatchedAlive;
    }

    /// <summary>
    /// Best-effort managed liveness and name check for an opened <see cref="Process"/>
    /// (used on non-Windows platforms). Does not pin an OS process handle on Windows because
    /// <see cref="Process.HasExited"/> closes its temporary handle before returning; Windows
    /// inspection paths use <see cref="InspectLiveProcess"/> (or pin <see cref="Process.Handle"/>
    /// directly before termination, as in <see cref="OrphanCleanup"/>).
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

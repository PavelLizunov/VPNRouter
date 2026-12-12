#nullable enable

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Serilog;
using Native = VPNRouter.Core.Services.SplitTunnelDriverInterop;
using Text = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Core.Services;

public sealed record ZapretConflictProcess(
    int Pid,
    long StartedAtUtcTicks,
    string Name,
    string? ExecutablePath,
    string? OwningServiceName,
    string? OwningServiceDisplayName);

public sealed record ZapretConflictService(
    string Name,
    string? DisplayName,
    string? ImagePath,
    bool IsActive,
    bool CanStop);

public sealed record ZapretConflictDriver(
    string Name,
    string? ImagePath,
    bool IsActive);

public sealed record ZapretConflictSnapshot(
    IReadOnlyList<ZapretConflictProcess> Processes,
    IReadOnlyList<ZapretConflictService> Services,
    IReadOnlyList<ZapretConflictDriver> Drivers,
    bool HasProtectedVpnRouterConflict = false)
{
    public static ZapretConflictSnapshot Empty { get; } = new([], [], [], false);

    public bool HasConflict => Processes.Count > 0 || Services.Count > 0 || Drivers.Count > 0;

    public bool CanResolve =>
        !HasProtectedVpnRouterConflict
        && (Processes.Count > 0 || Services.Any(s => s.CanStop) || Drivers.Count > 0);

    public string FormatDetails()
    {
        var lines = new List<string>();
        foreach (var proc in Processes)
        {
            lines.Add(Text.ZapretConflictProcessLine(
                proc.Name,
                proc.Pid,
                proc.ExecutablePath,
                proc.OwningServiceName));
        }
        var mentionedServices = new HashSet<string>(
            Processes
                .Select(p => p.OwningServiceName)
                .Where(n => !string.IsNullOrWhiteSpace(n))!,
            StringComparer.OrdinalIgnoreCase);
        foreach (var svc in Services)
        {
            if (mentionedServices.Contains(svc.Name)) continue;
            lines.Add(Text.ZapretConflictServiceLine(svc.Name, ZapretConflictResolver.ExtractExecutablePath(svc.ImagePath)));
        }
        foreach (var drv in Drivers)
        {
            lines.Add(Text.ZapretConflictDriverLine(drv.Name, ZapretConflictResolver.NormalizeDriverPath(drv.ImagePath), drv.IsActive));
        }
        return string.Join(Environment.NewLine, lines);
    }

    public string FormatPlannedActions()
    {
        var actions = new List<string>();
        foreach (var svc in Services.Where(s => s.CanStop))
            actions.Add(Text.ZapretConflictActionStopService(svc.Name));
        foreach (var proc in Processes)
            actions.Add(Text.ZapretConflictActionStopProcess(proc.Name, proc.Pid));
        foreach (var drv in Drivers)
            actions.Add(Text.ZapretConflictActionReleaseDriver(drv.Name));
        return string.Join(", ", actions);
    }
}

public sealed record ZapretConflictResolutionResult(
    bool Cleared,
    string Summary,
    ZapretConflictSnapshot RemainingConflict);

public static class ZapretConflictResolver
{
    private const uint ScManagerConnect = 0x0001;
    private const uint ScManagerEnumerateService = 0x0004;
    private const uint ScEnumProcessInfo = 0;
    private const uint ServiceWin32OwnProcess = 0x00000010;
    private const uint ServiceActive = 0x00000001;
    private const int ErrorMoreData = 234;
    private const int MaxAncestorDepth = 8;

    private static readonly AsyncLocal<Func<int?, ZapretConflictSnapshot>?> _testInspectOverride = new();
    private static readonly AsyncLocal<Func<ZapretConflictSnapshot, CancellationToken, Task<ZapretConflictResolutionResult>>?> _testResolveOverride = new();

    internal static Func<int?, ZapretConflictSnapshot>? TestInspectOverride
    {
        get => _testInspectOverride.Value;
        set => _testInspectOverride.Value = value;
    }

    internal static Func<ZapretConflictSnapshot, CancellationToken, Task<ZapretConflictResolutionResult>>? TestResolveOverride
    {
        get => _testResolveOverride.Value;
        set => _testResolveOverride.Value = value;
    }

    public static ZapretConflictSnapshot Inspect(int? excludedPid = null, ILogger? logger = null)
    {
        if (TestInspectOverride is { } testInspect)
            return testInspect(excludedPid);

        if (!OperatingSystem.IsWindows() || ZapretRuntimeDirectory.TestRoot != null)
            return ZapretConflictSnapshot.Empty;

        try
        {
            var paths = ZapretServiceOwnership.Current();
            return InspectCore(
                paths,
                pid => EnumerateLiveCompetingProcesses(pid, logger),
                WindowsServiceRegistration.Open,
                excludedPid,
                logger);
        }
        catch (Exception ex)
        {
            logger?.Debug(ex, "[ZapretConflict] Inspect failed");
            return ZapretConflictSnapshot.Empty;
        }
    }

    public static Task<ZapretConflictResolutionResult> ResolveAsync(
        ZapretConflictSnapshot conflict,
        int? excludedPid = null,
        ILogger? logger = null,
        CancellationToken ct = default)
    {
        if (TestResolveOverride is { } testResolve)
            return testResolve(conflict, ct);

        if (!OperatingSystem.IsWindows() || ZapretRuntimeDirectory.TestRoot != null)
        {
            return Task.FromResult(new ZapretConflictResolutionResult(
                Cleared: !conflict.HasConflict,
                Summary: Text.ZapretConflictCleared,
                RemainingConflict: ZapretConflictSnapshot.Empty));
        }

        return Task.Run(() =>
            OperatingSystem.IsWindows()
                ? ResolveLiveWindows(conflict, excludedPid, logger, ct)
                : new ZapretConflictResolutionResult(
                    Cleared: !conflict.HasConflict,
                    Summary: Text.ZapretConflictCleared,
                    RemainingConflict: ZapretConflictSnapshot.Empty), ct);
    }

    [SupportedOSPlatform("windows")]
    private static ZapretConflictResolutionResult ResolveLiveWindows(
        ZapretConflictSnapshot conflict,
        int? excludedPid,
        ILogger? logger,
        CancellationToken ct)
    {
        var paths = ZapretServiceOwnership.Current();
        return ResolveCore(
            conflict,
            paths,
            pid => EnumerateLiveCompetingProcesses(pid, logger),
            WindowsServiceRegistration.Open,
            proc => TerminateVerifiedProcess(proc, logger),
            excludedPid,
            logger,
            ct);
    }

    internal static ZapretConflictSnapshot InspectCore(
        ZapretServiceOwnership paths,
        Func<int?, IReadOnlyList<ZapretConflictProcess>> enumerateProcesses,
        Func<string, bool, IWindowsRegistration?> openRegistration,
        int? excludedPid = null,
        ILogger? logger = null)
    {
        var processes = enumerateProcesses(excludedPid)
            .Where(p => !excludedPid.HasValue || p.Pid != excludedPid.Value)
            .ToList();
        var services = new List<ZapretConflictService>();
        var seenServices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var drivers = new List<ZapretConflictDriver>();
        bool hasProtectedSibling = false;

        foreach (var proc in processes)
        {
            if (IsProtectedSiblingPath(proc.ExecutablePath, paths))
                hasProtectedSibling = true;

            if (!string.IsNullOrWhiteSpace(proc.OwningServiceName) && seenServices.Add(proc.OwningServiceName))
            {
                try
                {
                    using var reg = openRegistration(proc.OwningServiceName, false);
                    var cfg = reg?.Config;
                    bool isActive = reg?.IsActive == true;
                    string? image = cfg?.Image;
                    bool isProtected = IsProtectedSystemOrVpnService(proc.OwningServiceName, image, paths);
                    if (IsProtectedSiblingPath(image, paths))
                        hasProtectedSibling = true;
                    bool canStop = isActive && cfg?.Type == ServiceWin32OwnProcess
                        && !string.IsNullOrWhiteSpace(image) && !isProtected;
                    services.Add(new ZapretConflictService(
                        proc.OwningServiceName,
                        proc.OwningServiceDisplayName ?? proc.OwningServiceName,
                        image,
                        isActive,
                        canStop));
                }
                catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException or IOException)
                {
                    logger?.Debug(ex, "[ZapretConflict] Could not query owning service {Service}", proc.OwningServiceName);
                }
            }
        }

        // Always inspect the well-known "zapret" service if active.
        if (seenServices.Add(ZapretServiceOwnership.Service))
        {
            try
            {
                using var zapretSvc = openRegistration(ZapretServiceOwnership.Service, false);
                if (zapretSvc?.IsActive == true)
                {
                    var cfg = zapretSvc.Config;
                    bool isProtected = IsProtectedSystemOrVpnService(ZapretServiceOwnership.Service, cfg.Image, paths);
                    if (IsProtectedSiblingPath(cfg.Image, paths))
                        hasProtectedSibling = true;
                    services.Add(new ZapretConflictService(
                        ZapretServiceOwnership.Service,
                        ZapretServiceOwnership.Service,
                        cfg.Image,
                        IsActive: true,
                        CanStop: cfg.Type == ServiceWin32OwnProcess
                            && !string.IsNullOrWhiteSpace(cfg.Image) && !isProtected));
                }
            }
            catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException or IOException)
            {
                logger?.Debug(ex, "[ZapretConflict] Could not query zapret service");
            }
        }

        // Inspect foreign WinDivert kernel driver registrations (exact same ownership rule as HasDriverConflict).
        foreach (var driverName in ZapretServiceOwnership.DriverNames)
        {
            try
            {
                using var driver = openRegistration(driverName, false);
                var cfg = driver?.Config;
                if (cfg == null) continue;
                if (cfg.Type == 1 && paths.MatchesProtected(driverName, cfg.Image)) continue;
                if (IsProtectedSiblingPath(cfg.Image, paths))
                    hasProtectedSibling = true;
                drivers.Add(new ZapretConflictDriver(
                    driverName,
                    cfg.Image,
                    driver?.IsActive == true));
            }
            catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException or IOException)
            {
                logger?.Debug(ex, "[ZapretConflict] Could not inspect driver {Driver}", driverName);
                drivers.Add(new ZapretConflictDriver(driverName, null, IsActive: true));
            }
        }

        return new ZapretConflictSnapshot(processes, services, drivers, hasProtectedSibling);
    }

    internal static ZapretConflictResolutionResult ResolveCore(
        ZapretConflictSnapshot conflict,
        ZapretServiceOwnership paths,
        Func<int?, IReadOnlyList<ZapretConflictProcess>> enumerateProcesses,
        Func<string, bool, IWindowsRegistration?> openRegistration,
        Func<ZapretConflictProcess, bool> terminateProcess,
        int? excludedPid = null,
        ILogger? logger = null,
        CancellationToken ct = default)
    {
        if (!conflict.HasConflict)
            return new ZapretConflictResolutionResult(true, Text.ZapretConflictCleared, ZapretConflictSnapshot.Empty);

        if (conflict.HasProtectedVpnRouterConflict)
        {
            return new ZapretConflictResolutionResult(
                false,
                Text.ZapretConflictProtectedNotice,
                conflict);
        }

        // 1. Stop detected owning non-system Win32 own-process services (never delete third-party services).
        bool stoppedAnyService = false;
        var changedServices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var svc in conflict.Services.Where(s => s.CanStop))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var reg = openRegistration(svc.Name, true);
                if (reg?.IsActive != true) continue;
                var cfg = reg.Config;
                if (cfg.Type != ServiceWin32OwnProcess || !MatchesInspectedImage(svc.ImagePath, cfg.Image)
                    || IsProtectedSystemOrVpnService(svc.Name, cfg.Image, paths))
                {
                    changedServices.Add(svc.Name);
                    logger?.Information("[ZapretConflict] Service {Service} changed since inspection", svc.Name);
                    continue;
                }
                reg.Stop();
                stoppedAnyService = true;
                logger?.Information("[ZapretConflict] Stopped conflicting service {Service}", svc.Name);
            }
            catch (Exception ex)
            {
                logger?.Warning(ex, "[ZapretConflict] Failed to stop service {Service}", svc.Name);
            }
        }

        if (stoppedAnyService)
        {
            try { Thread.Sleep(300); } catch { }
        }

        // 2. Terminate any still-alive conflicting winws/winws2 processes (identity re-verified by caller).
        foreach (var proc in conflict.Processes)
        {
            ct.ThrowIfCancellationRequested();
            if (excludedPid.HasValue && proc.Pid == excludedPid.Value) continue;
            if (proc.OwningServiceName is { } name && changedServices.Contains(name)) continue;
            if (IsProtectedSiblingPath(proc.ExecutablePath, paths)) continue;
            try
            {
                terminateProcess(proc);
            }
            catch (Exception ex)
            {
                logger?.Warning(ex, "[ZapretConflict] Failed to terminate {Name} (PID {Pid})", proc.Name, proc.Pid);
            }
        }

        // 3. Stop and remove foreign WinDivert* kernel driver registrations.
        foreach (var entry in conflict.Drivers)
        {
            ct.ThrowIfCancellationRequested();
            var driverName = entry.Name;
            if (!ZapretServiceOwnership.DriverNames.Contains(driverName, StringComparer.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(entry.ImagePath)) continue;

            try
            {
                using var lookup = openRegistration(driverName, false);
                if (lookup == null || !IsConfirmedForeignDriver(entry, lookup.Config, paths))
                    continue;

                using var driver = openRegistration(driverName, true);
                if (driver == null) continue;
                var active = driver.IsActive;
                if (!IsConfirmedForeignDriver(entry, driver.Config, paths))
                    continue;

                if (active)
                {
                    driver.Stop();
                    logger?.Information("[ZapretConflict] Stopped foreign driver {Driver}", driverName);
                }

                // Re-check: stopping a delete-pending WinDivert registration may already remove it from SCM.
                if (!driver.IsActive && IsConfirmedForeignDriver(entry, driver.Config, paths))
                {
                    driver.Delete();
                    logger?.Information("[ZapretConflict] Deleted stopped foreign driver {Driver}", driverName);
                }
            }
            catch (Exception ex)
            {
                logger?.Warning(ex, "[ZapretConflict] Failed to release driver {Driver}", driverName);
            }
        }

        // 4. A read-only rescan reports new or remaining conflicts for a separate confirmation.
        var remaining = InspectCore(paths, enumerateProcesses, openRegistration, excludedPid, logger);
        if (!remaining.HasConflict)
            return new ZapretConflictResolutionResult(true, Text.ZapretConflictCleared, remaining);

        return new ZapretConflictResolutionResult(false, Text.ZapretConflictStillBlocked, remaining);
    }

    private static bool MatchesInspectedImage(string? inspected, string live) =>
        !string.IsNullOrWhiteSpace(inspected) && string.Equals(inspected, live, StringComparison.Ordinal);

    private static bool IsConfirmedForeignDriver(ZapretConflictDriver entry, ServiceConfig live, ZapretServiceOwnership paths) =>
        live.Type == 1 && MatchesInspectedImage(entry.ImagePath, live.Image)
        && !paths.MatchesProtected(entry.Name, live.Image) && !IsProtectedSiblingPath(live.Image, paths);

    internal static bool IsProtectedSystemOrVpnService(
        string serviceName,
        string? rawImagePath,
        ZapretServiceOwnership paths)
    {
        if (string.IsNullOrWhiteSpace(serviceName)) return true;

        // Never stop any VPNRouter main VPN service (Standard or Business).
        if (serviceName.StartsWith("VPNRouter", StringComparison.OrdinalIgnoreCase))
            return true;

        var exe = ExtractExecutablePath(rawImagePath);
        if (string.IsNullOrWhiteSpace(exe))
            return !serviceName.Equals(ZapretServiceOwnership.Service, StringComparison.OrdinalIgnoreCase);

        if (IsProtectedSiblingPath(exe, paths))
            return true;

        if (IsUnderWindowsSystemRoot(exe))
            return true;

        var fileName = Path.GetFileName(exe);
        if (fileName.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("services.exe", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("cmd.exe", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("pwsh.exe", StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    internal static bool IsProtectedSiblingPath(string? rawPath, ZapretServiceOwnership paths)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return false;
        var normalized = NormalizeDriverPath(rawPath) ?? ExtractExecutablePath(rawPath) ?? rawPath;
        return normalized.Contains("VPNRouterBusiness", StringComparison.OrdinalIgnoreCase);
    }

    internal static string? ExtractExecutablePath(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine)) return null;
        var trimmed = commandLine.Trim();
        if (trimmed.StartsWith('"'))
        {
            var end = trimmed.IndexOf('"', 1);
            return end > 1 ? trimmed[1..end] : trimmed.Trim('"');
        }
        var exeIdx = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0)
            return trimmed[..(exeIdx + 4)];
        var space = trimmed.IndexOf(' ');
        return space > 0 ? trimmed[..space] : trimmed;
    }

    internal static string? NormalizeDriverPath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return null;
        var value = rawPath.Trim();
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            value = value[1..^1];
        if (value.StartsWith(@"\??\", StringComparison.Ordinal) || value.StartsWith(@"\\?\", StringComparison.Ordinal))
            value = value[4..];
        return value;
    }

    private static bool IsUnderWindowsSystemRoot(string exePath)
    {
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!string.IsNullOrWhiteSpace(winDir) && ProcessOwnership.IsUnderDirectory(exePath, winDir))
            return true;
        return exePath.StartsWith(@"C:\Windows\", StringComparison.OrdinalIgnoreCase)
            || exePath.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase);
    }

    [SupportedOSPlatform("windows")]
    private static IReadOnlyList<ZapretConflictProcess> EnumerateLiveCompetingProcesses(
        int? excludedPid,
        ILogger? logger)
    {
        var result = new List<ZapretConflictProcess>();
        var parentByPid = SnapshotParentPids();
        var activeServicesByPid = EnumerateActiveOwnProcessServices(logger);
        var seenPids = new HashSet<int>();

        foreach (var procName in new[] { "winws", "winws2" })
        {
            Process[]? procs = null;
            try
            {
                procs = Process.GetProcessesByName(procName);
                foreach (var process in procs)
                {
                    if (excludedPid.HasValue && process.Id == excludedPid.Value) continue;
                    if (!seenPids.Add(process.Id)) continue;
                    try
                    {
                        if (process.HasExited) continue;
                    }
                    catch (InvalidOperationException)
                    {
                        continue;
                    }
                    catch (Win32Exception)
                    {
                        // Process is alive but status query denied; still report conflict.
                    }

                    long startedTicks = 0;
                    try { startedTicks = process.StartTime.ToUniversalTime().Ticks; }
                    catch { }

                    var exePath = ProcessOwnership.ImagePathOf(process);
                    var (svcName, svcDisplay) = FindOwningServiceInAncestors(
                        process.Id,
                        parentByPid,
                        activeServicesByPid);

                    result.Add(new ZapretConflictProcess(
                        process.Id,
                        startedTicks,
                        procName + ".exe",
                        exePath,
                        svcName,
                        svcDisplay));
                }
            }
            catch (Exception ex)
            {
                logger?.Debug(ex, "[ZapretConflict] Enumerating {Name} failed", procName);
            }
            finally
            {
                if (procs != null)
                {
                    foreach (var p in procs)
                    {
                        try { p.Dispose(); } catch { }
                    }
                }
            }
        }

        return result;
    }

    internal static (string? ServiceName, string? DisplayName) FindOwningServiceInAncestors(
        int pid,
        IReadOnlyDictionary<int, int> parentByPid,
        IReadOnlyDictionary<int, (string Name, string DisplayName)> activeServicesByPid)
    {
        var visited = new HashSet<int>();
        int current = pid;
        for (int depth = 0; depth <= MaxAncestorDepth && current > 0; depth++)
        {
            if (!visited.Add(current)) break;
            if (activeServicesByPid.TryGetValue(current, out var svc))
                return (svc.Name, svc.DisplayName);
            if (!parentByPid.TryGetValue(current, out var parent) || parent <= 0)
                break;
            current = parent;
        }
        return (null, null);
    }

    [SupportedOSPlatform("windows")]
    private static bool TerminateVerifiedProcess(ZapretConflictProcess target, ILogger? logger)
    {
        try
        {
            using var process = Process.GetProcessById(target.Pid);
            if (process.HasExited) return true;

            var name = process.ProcessName;
            if (!name.Equals("winws", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("winws2", StringComparison.OrdinalIgnoreCase))
                return false;

            if (target.StartedAtUtcTicks <= 0 || process.StartTime.ToUniversalTime().Ticks != target.StartedAtUtcTicks)
                return false;

            if (!string.IsNullOrWhiteSpace(target.ExecutablePath))
            {
                var livePath = ProcessOwnership.ImagePathOf(process);
                if (!ProcessOwnership.IsSamePath(livePath, target.ExecutablePath))
                    return false;
            }

            logger?.Information("[ZapretConflict] Terminating conflicting {Name} (PID {Pid})", target.Name, target.Pid);
            process.Kill();
            return process.WaitForExit(3000);
        }
        catch (ArgumentException)
        {
            return true; // Already exited.
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    [SupportedOSPlatform("windows")]
    private static Dictionary<int, int> SnapshotParentPids()
    {
        var map = new Dictionary<int, int>();
        var snapshot = Native.CreateToolhelp32Snapshot(Native.TH32CS_SNAPPROCESS, 0);
        if (snapshot == IntPtr.Zero || snapshot == Native.INVALID_HANDLE_VALUE)
            return map;
        try
        {
            var entry = new Native.PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf<Native.PROCESSENTRY32>() };
            if (Native.Process32First(snapshot, ref entry))
            {
                do
                {
                    if (entry.th32ProcessID > 0 && entry.th32ProcessID <= int.MaxValue
                        && entry.th32ParentProcessID <= int.MaxValue)
                    {
                        map[(int)entry.th32ProcessID] = (int)entry.th32ParentProcessID;
                    }
                }
                while (Native.Process32Next(snapshot, ref entry));
            }
        }
        finally
        {
            Native.CloseHandle(snapshot);
        }
        return map;
    }

    [SupportedOSPlatform("windows")]
    private static Dictionary<int, (string Name, string DisplayName)> EnumerateActiveOwnProcessServices(ILogger? logger)
    {
        var map = new Dictionary<int, (string Name, string DisplayName)>();
        var scm = Native.OpenSCManager(null, null, ScManagerConnect | ScManagerEnumerateService);
        if (scm == IntPtr.Zero) return map;
        try
        {
            uint resume = 0;
            EnumServicesStatusExW(
                scm,
                ScEnumProcessInfo,
                ServiceWin32OwnProcess,
                ServiceActive,
                IntPtr.Zero,
                0,
                out var bytesNeeded,
                out _,
                ref resume,
                null);

            if (bytesNeeded == 0)
            {
                var err = Marshal.GetLastWin32Error();
                if (err != 0 && err != ErrorMoreData)
                    logger?.Debug("[ZapretConflict] EnumServicesStatusExW sizing failed: {Error}", err);
                return map;
            }

            var buffer = Marshal.AllocHGlobal(checked((int)bytesNeeded));
            try
            {
                resume = 0;
                if (!EnumServicesStatusExW(
                    scm,
                    ScEnumProcessInfo,
                    ServiceWin32OwnProcess,
                    ServiceActive,
                    buffer,
                    bytesNeeded,
                    out _,
                    out var count,
                    ref resume,
                    null))
                {
                    return map;
                }

                int stride = Marshal.SizeOf<ENUM_SERVICE_STATUS_PROCESSW>();
                for (uint i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<ENUM_SERVICE_STATUS_PROCESSW>(
                        IntPtr.Add(buffer, checked((int)i * stride)));
                    var pid = item.ServiceStatusProcess.dwProcessId;
                    if (pid == 0 || pid > int.MaxValue) continue;
                    var name = item.lpServiceName ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var display = string.IsNullOrWhiteSpace(item.lpDisplayName) ? name : item.lpDisplayName;
                    map[(int)pid] = (name, display);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch (Exception ex)
        {
            logger?.Debug(ex, "[ZapretConflict] EnumerateActiveOwnProcessServices failed");
        }
        finally
        {
            Native.CloseServiceHandle(scm);
        }
        return map;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_STATUS_PROCESS
    {
        public uint dwServiceType;
        public uint dwCurrentState;
        public uint dwControlsAccepted;
        public uint dwWin32ExitCode;
        public uint dwServiceSpecificExitCode;
        public uint dwCheckPoint;
        public uint dwWaitHint;
        public uint dwProcessId;
        public uint dwServiceFlags;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ENUM_SERVICE_STATUS_PROCESSW
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpServiceName;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpDisplayName;
        public SERVICE_STATUS_PROCESS ServiceStatusProcess;
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool EnumServicesStatusExW(
        IntPtr hSCManager,
        uint infoLevel,
        uint dwServiceType,
        uint dwServiceState,
        IntPtr lpServices,
        uint cbBufSize,
        out uint pcbBytesNeeded,
        out uint lpServicesReturned,
        ref uint lpResumeHandle,
        string? pszGroupName);
}

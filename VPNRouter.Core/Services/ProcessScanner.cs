using System.Diagnostics;
#if PLATFORM_WINDOWS
using System.Management;
#endif
using System.Text.RegularExpressions;
using Serilog;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

public class ProcessScanner : IProcessScanner
{
    private readonly ILogger _logger;

    public ProcessScanner(ILogger? logger = null)
    {
        _logger = logger ?? Log.Logger;
    }

    public ScanResult ScanForProfile(Profile profile)
    {
        var found = NewScan(profile);
        if (SeedScan(profile, found, NormalizeName))
            ScanRunningProcesses(profile, found);
        var result = FinishScan(profile, found);

        _logger.Information("[ProcessScanner] Resolved {Count} process names for profile '{Profile}'",
            result.ProcessNames.Count, profile.Name);

        foreach (var name in result.ProcessNames)
            _logger.Debug("[ProcessScanner]   → {Name}", name);

        return result;
    }

    // Keep case variants distinct until exact bypass routes have been removed.
    internal static HashSet<string> NewScan(Profile profile) =>
        new(profile.DirectProcessNames is { Count: > 0 } ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);

    // Configured names take precedence over matches with different casing.
    // Without patterns or children, the process table cannot add a result.
    internal static bool SeedScan(Profile profile, HashSet<string> found, Func<string, string> normalize)
    {
        var needsSnapshot = false;
        foreach (var rule in profile.Processes)
        {
            found.Add(normalize(rule.Name));
            needsSnapshot |= rule.IncludeChildren || rule.ScanPatterns.Length > 0;
        }
        return needsSnapshot;
    }

    private void ScanRunningProcesses(Profile profile, HashSet<string> found)
    {
        if (OperatingSystem.IsWindows() && WindowsProcessSnapshot.TrySnapshotAll(out var snapshot))
        {
            ScanSnapshot(profile, found, snapshot);
            return;
        }

        var runningNow = new HashSet<string>(found.Comparer);
        var pidsByName = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);

        var allProcesses = Process.GetProcesses();
        try
        {
            foreach (var p in allProcesses)
            {
                try
                {
                    var exeName = p.ProcessName + ".exe";
                    runningNow.Add(exeName);
                    var pid = p.Id;
                    if (!pidsByName.TryGetValue(exeName, out var pids))
                    {
                        pids = new List<int>();
                        pidsByName[exeName] = pids;
                    }
                    pids.Add(pid);
                }
                catch { }
            }

            ApplyScanMatches(profile, found, runningNow, pidsByName, CollectDescendantNames);
        }
        finally
        {
            foreach (var p in allProcesses)
            {
                try { p.Dispose(); } catch { }
            }
        }
    }

    internal ScanResult ScanForProfileFromSnapshot(Profile profile, IReadOnlyList<WindowsProcessSnapshot.Entry> snapshot)
    {
        var found = NewScan(profile);
        if (SeedScan(profile, found, NormalizeName))
            ScanSnapshot(profile, found, snapshot);
        return FinishScan(profile, found);
    }

    private void ScanSnapshot(Profile profile, HashSet<string> found, IReadOnlyList<WindowsProcessSnapshot.Entry> snapshot)
    {
        var runningNow = new HashSet<string>(found.Comparer);
        var pidsByName = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in snapshot)
        {
            // Skip PID 0 ("[System Process]") and invalid entries; matches WMI pid <= 0 exclusion
            // and prevents "*.exe" patterns from emitting "[System Process].exe".
            if (entry.Pid <= 0 || string.IsNullOrEmpty(entry.ExeFile)) continue;

            // Match Process.ProcessName + ".exe" exactly (e.g. "Game.EXE" -> "Game.exe")
            // so case-sensitive DirectProcessNames bypasses match baseline behavior.
            var exeName = WindowsProcessSnapshot.NormalizeToExeName(entry.ExeFile);
            runningNow.Add(exeName);
            if (!pidsByName.TryGetValue(exeName, out var pids))
            {
                pids = new List<int>();
                pidsByName[exeName] = pids;
            }
            pids.Add(entry.Pid);
        }

        ApplyScanMatches(profile, found, runningNow, pidsByName,
            rootPids => WindowsProcessSnapshot.CollectDescendantNames(rootPids, snapshot));
    }

    private void ApplyScanMatches(
        Profile profile,
        HashSet<string> found,
        HashSet<string> runningNow,
        Dictionary<string, List<int>> pidsByName,
        Func<HashSet<int>, IEnumerable<string>> collectDescendants)
    {
        foreach (var rule in profile.Processes)
        {
            foreach (var pattern in rule.ScanPatterns)
            {
                found.Add(NormalizeName(pattern));

                var regex = BuildPatternRegex(pattern);
                try
                {
                    foreach (var name in runningNow)
                    {
                        if (regex.IsMatch(name))
                            found.Add(NormalizeName(name));
                    }
                }
                catch (RegexMatchTimeoutException)
                {
                    _logger.Warning("[ProcessScanner] scan_pattern '{Pattern}' exceeded the {Ms}ms match timeout — skipping it (check the profile for a catastrophic wildcard)", pattern, PatternMatchTimeoutMs);
                }
            }
        }

        var childRules = profile.Processes
            .Where(r => r.IncludeChildren)
            .ToList();

        if (childRules.Count > 0)
        {
            var rootPids = new HashSet<int>();
            foreach (var rule in childRules)
            {
                if (pidsByName.TryGetValue(NormalizeName(rule.Name), out var pids))
                {
                    foreach (var pid in pids)
                        rootPids.Add(pid);
                }
            }
            if (rootPids.Count > 0)
            {
                foreach (var childName in collectDescendants(rootPids))
                    found.Add(NormalizeName(childName));
            }
        }
    }

    internal static ScanResult FinishScan(Profile profile, HashSet<string> found)
    {
        // A legacy opt-out removes a profile entry. In bypass mode a
        // different rule may still discover that process on the VPN.
        if (profile.DirectProcessNames == null && profile.ExcludedProcessNames is { Count: > 0 } excluded)
            found.RemoveWhere(name => excluded.Contains(VpnEngine.StripExeSuffix(name)));
        var names = profile.DirectProcessNames is { Count: > 0 } direct
            ? found.Where(name => !direct.Contains(name)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : found.ToList();
        return new ScanResult { ProcessNames = names, ScannedAt = DateTime.Now };
    }

    internal static string PlatformName(string name) =>
        OperatingSystem.IsWindows() ? NormalizeName(name) : VpnEngine.StripExeSuffix(name);

    internal static ScanResult ConfiguredNames(Profile profile)
    {
        // A failed scan cannot discover running children or wildcard matches.
        // Exact pattern entries can still name protected peers in bypass mode.
        var found = NewScan(profile);
        IEnumerable<string> names = profile.Processes.Select(rule => rule.Name);
        if (profile.DirectProcessNames != null)
            names = names.Concat(profile.Processes.SelectMany(rule => rule.ScanPatterns));
        foreach (var name in names)
            if (!name.Contains('*') && !name.Contains('?')) found.Add(PlatformName(name));
        return FinishScan(profile, found);
    }

    public static bool MatchesPattern(string processName, string pattern)
    {
        try
        {
            return BuildPatternRegex(pattern).IsMatch(processName);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private IEnumerable<string> CollectDescendantNames(HashSet<int> rootPids)
    {
#if PLATFORM_WINDOWS
        var nameByPid = new Dictionary<int, string>();
        var childrenByParent = new Dictionary<int, List<int>>();

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT ProcessId, ParentProcessId, Name FROM Win32_Process");
            using var results = searcher.Get();
            foreach (ManagementObject obj in results)
            {
                using (obj)
                {
                    int pid, parent;
                    string name;
                    try
                    {
                        pid = Convert.ToInt32(obj["ProcessId"]);
                        parent = Convert.ToInt32(obj["ParentProcessId"]);
                        name = obj["Name"]?.ToString() ?? string.Empty;
                    }
                    catch { continue; }

                    if (pid <= 0) continue;
                    nameByPid[pid] = name;
                    if (!childrenByParent.TryGetValue(parent, out var list))
                    {
                        list = new List<int>();
                        childrenByParent[parent] = list;
                    }
                    list.Add(pid);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[ProcessScanner] WMI snapshot failed — returning empty descendant list");
            yield break;
        }

        var visited = new HashSet<int>();
        var queue = new Queue<int>();
        foreach (var root in rootPids)
            if (visited.Add(root))
                queue.Enqueue(root);

        while (queue.Count > 0)
        {
            var pid = queue.Dequeue();
            if (childrenByParent.TryGetValue(pid, out var kids))
            {
                foreach (var k in kids)
                {
                    if (!visited.Add(k)) continue;
                    if (nameByPid.TryGetValue(k, out var kname) && !string.IsNullOrEmpty(kname))
                        yield return kname;
                    queue.Enqueue(k);
                }
            }
        }
#else
        yield break;
#endif
    }

    private const int PatternMatchTimeoutMs = ProcessPatternRegexCache.MatchTimeoutMilliseconds;

    private static Regex BuildPatternRegex(string pattern) =>
        ProcessPatternRegexCache.Get(pattern);

    internal static string NormalizeName(string name)
    {
        name = name.Trim();
        if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && !name.Contains('*') && !name.Contains('?'))
            name += ".exe";
        return name;
    }
}

public class ScanResult
{
    public List<string> ProcessNames { get; init; } = new();
    public DateTime ScannedAt { get; init; }
}

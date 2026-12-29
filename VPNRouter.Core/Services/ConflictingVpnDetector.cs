using System.ComponentModel;
using System.Diagnostics;
using Serilog;

namespace VPNRouter.Core.Services;

public static class ConflictingVpnDetector
{
    public static readonly IReadOnlyList<string> KnownVpnProcessNames = new[]
    {
        "xraycore",
        "openvpn",
        "openvpnconnect",
        "hiddify",
        "qv2ray",
        "nekoray",
        "nekobox",
    };

    public static readonly IReadOnlyList<string> CoexistingVpnProcessNames = new[]
    {
        "wireguard",
        "amneziavpn",
    };

    public sealed record ConflictingProcessInfo(string ProcessName, int Pid, string FullPath);

    /// <summary>
    /// Linux: another TUN interface already carries a full-tunnel route (mihomo, sing-box,
    /// OpenVPN and similar). Split routes such as Tailscale's are not reported.
    /// </summary>
    public static List<string> DetectForeignFullTunnelTun(string ownInterface, ILogger? logger = null)
    {
        var found = new List<string>();
        if (!OperatingSystem.IsLinux())
            return found;
        try
        {
            using var proc = Process.Start(new ProcessStartInfo("ip", "-o route show table all")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            });
            if (proc == null)
                return found;
            var output = proc.StandardOutput.ReadToEndAsync();
            if (!proc.WaitForExit(3000) || !output.Wait(1000))
            {
                try { proc.Kill(); } catch { }
                return found;
            }
            foreach (var dev in ParseFullTunnelDevices(output.Result))
            {
                if (dev != ownInterface && File.Exists($"/sys/class/net/{dev}/tun_flags") && !found.Contains(dev))
                    found.Add(dev);
            }
        }
        catch (Exception ex)
        {
            logger?.Debug(ex, "[ConflictingVpnDetector] Route probe failed — skipping");
        }
        return found;
    }

    internal static IEnumerable<string> ParseFullTunnelDevices(string routes)
    {
        foreach (var line in routes.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var tokens = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0)
                continue;
            var dst = tokens[0] is "unicast" && tokens.Length > 1 ? tokens[1] : tokens[0];
            if (dst is not ("default" or "0.0.0.0/0" or "0.0.0.0/1" or "128.0.0.0/1"))
                continue;
            for (var i = 0; i + 1 < tokens.Length; i++)
                if (tokens[i] == "dev")
                    yield return tokens[i + 1];
        }
    }

    public static List<ConflictingProcessInfo> DetectConflictingVpnProcesses(ILogger? logger = null)
        => DetectByNames(KnownVpnProcessNames, "ConflictingVpnDetector", logger);

    public static List<ConflictingProcessInfo> DetectCoexistingVpnProcesses(ILogger? logger = null)
        => DetectByNames(CoexistingVpnProcessNames, "CoexistingVpnDetector", logger);

    private static List<ConflictingProcessInfo> DetectByNames(
        IReadOnlyList<string> names, string logTag, ILogger? logger)
    {
        var matches = new List<ConflictingProcessInfo>();

        if (!OperatingSystem.IsWindows())
            return matches;

        var matchedEntries = new List<(string TargetName, int Pid)>();
        if (WindowsProcessSnapshot.TryEnumerate(entry =>
            {
                if (entry.Pid <= 0)
                    return true;
                foreach (var name in names)
                {
                    if (WindowsProcessSnapshot.MatchesProcessName(entry.ExeFile, name))
                    {
                        matchedEntries.Add((name, entry.Pid));
                        break;
                    }
                }
                return true;
            }))
        {
            return DetectBySnapshotMatches(
                matchedEntries,
                logTag,
                logger,
                WindowsProcessSnapshot.InspectLiveProcess,
                DetectByNamesManaged);
        }

        DetectByNamesManaged(names, logTag, logger, matches, seenPids: null);
        return matches;
    }

    internal static List<ConflictingProcessInfo> DetectBySnapshotMatches(
        IReadOnlyList<(string TargetName, int Pid)> matchedEntries,
        string logTag,
        ILogger? logger,
        WindowsProcessSnapshot.InspectProcessDelegate inspectProcess,
        Action<IEnumerable<string>, string, ILogger?, List<ConflictingProcessInfo>, HashSet<int>?> fallbackManaged)
    {
        var matches = new List<ConflictingProcessInfo>();
        HashSet<string>? unverifiedNames = null;
        HashSet<int>? seenPids = null;

        foreach (var (name, pid) in matchedEntries)
        {
            try
            {
                var identity = inspectProcess(pid, name, out var imagePath);
                if (identity == WindowsProcessSnapshot.ProcessIdentityCheck.NotMatchingOrGone)
                    continue;
                if (identity == WindowsProcessSnapshot.ProcessIdentityCheck.AccessDeniedUnverified)
                {
                    (unverifiedNames ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Add(name);
                    continue;
                }

                string fullPath = imagePath ?? "";
                (seenPids ??= new HashSet<int>()).Add(pid);
                matches.Add(new ConflictingProcessInfo(
                    ProcessName: name,
                    Pid: pid,
                    FullPath: fullPath));

                logger?.Information(
                    "[{LogTag}] Found: {ProcessName} (PID {Pid}, path {FullPath})",
                    logTag, name, pid, string.IsNullOrEmpty(fullPath) ? "<protected>" : fullPath);
            }
            catch (ArgumentException)
            {
                // Process exited between snapshot and lookup.
            }
            catch (Win32Exception ex)
            {
                logger?.Debug(ex,
                    "[{LogTag}] Access denied probing {Name} (PID {Pid}) — falling back to managed scan", logTag, name, pid);
                (unverifiedNames ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Add(name);
            }
            catch (Exception ex)
            {
                logger?.Debug(ex,
                    "[{LogTag}] Probe failed for {Name} (PID {Pid}) — skipping", logTag, name, pid);
            }
        }

        if (unverifiedNames != null)
            fallbackManaged(unverifiedNames, logTag, logger, matches, seenPids ??= new HashSet<int>());

        return matches;
    }

    private static void DetectByNamesManaged(
        IEnumerable<string> names,
        string logTag,
        ILogger? logger,
        List<ConflictingProcessInfo> matches,
        HashSet<int>? seenPids)
    {
        foreach (var name in names)
        {
            Process[]? procs = null;
            try
            {
                procs = Process.GetProcessesByName(name);
                foreach (var p in procs)
                {
                    if (seenPids != null && !seenPids.Add(p.Id))
                        continue;

                    string fullPath = "";
                    try { fullPath = p.MainModule?.FileName ?? ""; }
                    catch { }

                    matches.Add(new ConflictingProcessInfo(
                        ProcessName: name,
                        Pid: p.Id,
                        FullPath: fullPath));

                    logger?.Information(
                        "[{LogTag}] Found: {ProcessName} (PID {Pid}, path {FullPath})",
                        logTag, name, p.Id, string.IsNullOrEmpty(fullPath) ? "<protected>" : fullPath);
                }
            }
            catch (Exception ex)
            {
                logger?.Debug(ex,
                    "[{LogTag}] Probe failed for {Name} — skipping", logTag, name);
            }
            finally
            {
                if (procs != null)
                    foreach (var p in procs) p.Dispose();
            }
        }
    }
}

public class ConflictingVpnException : Exception
{
    public IReadOnlyList<ConflictingVpnDetector.ConflictingProcessInfo> Conflicts { get; }

    public ConflictingVpnException(
        IReadOnlyList<ConflictingVpnDetector.ConflictingProcessInfo> conflicts,
        string message)
        : base(message)
    {
        Conflicts = conflicts;
    }
}

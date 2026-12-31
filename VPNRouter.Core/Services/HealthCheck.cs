using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services.Diagnostics;

namespace VPNRouter.Core.Services;

public static class HealthCheck
{
    public enum Level { Ok, Warn, Err, Info }

    internal enum Finding
    {
        Unknown, Installation, Settings, Migration, NewerSettings, CachedServers, EmptyFeed, MissingProfile,
        Profile, NoServers, InvalidSettings, FirstRun, InvalidCatalogue, Catalogue, Runtime, RuntimeMissing,
        RuntimePending, Privileges, Restricted, Polkit, Running, Stale, NoState, StateUnreadable, ActiveOwner,
        Stopped, MultipleProcesses, ProcessCheck, Folder, Timeouts, LogCheck, MtuSkipped, MtuProbe, MtuLimit,
        ServiceCheck, UserMode, ServiceOn, ServiceConflict, ServiceOff, SplitConflict, SplitAmnezia, SplitIdle,
        SplitNote, SplitCheck, GameTransport, TryServer, Voice, Privacy, LowMtu
    }

    public readonly record struct Result(Level Severity, string Message)
    {
        // Keep the original technical text for CLI and diagnostic exports.
        internal Finding Kind { get; init; }
        internal Result(Finding kind, Level severity, string message) : this(severity, message) => Kind = kind;
    }

    /// <param name="SkippedTunnelUp">No measurement: our TUN adapter is up, so a ping would measure the tunnel itself
    /// (TUN MTU minus 28) instead of the physical path, and every lowered MTU would look too large again.</param>
    public readonly record struct PathMtuProbeResult(int? BestPayload, bool PlainPingBlocked, bool SkippedTunnelUp = false);

    public static List<Result> RunAll() => RunAll(firstLaunchAsInfo: false);

    public static List<Result> RunAll(bool firstLaunchAsInfo)
    {
        var results = new List<Result>();
        var firstLaunch = firstLaunchAsInfo && !File.Exists(AppPaths.ConfigYamlPath);
        var parsedSettings = SingBoxFeatures.EmbeddedCore ? null : CheckConfigYaml(results, firstLaunch);
        CheckUserCatalogue(results);
        CheckSingBoxBinary(results);

#if !VPNROUTER_PLAY
        var receipt = UpdateChecker.CheckInstallReceipt(VPNRouter.Core.AppVersion.Version);
        if (!string.IsNullOrEmpty(receipt))
            results.Add(new(Finding.Installation, Level.Warn, receipt));
#endif

        CheckRecentProxyTimeouts(results);
        if (OperatingSystem.IsWindows() && parsedSettings != null)
            CheckPathMtu(results, parsedSettings.Tun?.Mtu ?? TunSettings.DefaultMtu);

        CheckLinuxPrivileges(results);
        CheckStateFile(results);
        CheckLockFile(results);
        CheckProcessInventory(results);
        CheckDirectories(results, firstLaunch);

        foreach (var advice in RunAdvice(parsedSettings))
        {
            var kind = advice.Action switch
            {
                HealthAdviceAction.ChangeTransport => Finding.GameTransport,
                HealthAdviceAction.ChangeServer => Finding.TryServer,
                HealthAdviceAction.TuneMtu => Finding.LowMtu,
                HealthAdviceAction.BypassApp when advice.Severity == HealthAdviceSeverity.Info => Finding.Privacy,
                HealthAdviceAction.BypassApp => Finding.Voice,
                _ => Finding.Unknown,
            };
            results.Add(new(kind, MapAdviceLevel(advice.Severity), FormatAdvice(advice)));
        }

        return results;
    }

    private static AppSettings? CheckConfigYaml(List<Result> results, bool firstLaunch)
    {
        AppSettings? parsedSettings = null;

        var configPath = AppPaths.ConfigYamlPath;
        if (File.Exists(configPath))
        {
            try
            {
                var yaml = File.ReadAllText(configPath);
                var settings = SettingsLoader.Parse(yaml);
                parsedSettings = settings;
                results.Add(new(Finding.Settings, Level.Ok, $"config.yaml parses (schema v{settings.SchemaVersion})"));

                if (settings.SchemaVersion < AppSettings.CurrentSchemaVersion)
                    results.Add(new(Finding.Migration, Level.Warn,
                        $"config.yaml is schema v{settings.SchemaVersion}, current is v{AppSettings.CurrentSchemaVersion} — will migrate on next normal launch"));
                else if (settings.SchemaVersion > AppSettings.CurrentSchemaVersion)
                    results.Add(new(Finding.NewerSettings, Level.Err,
                        $"config.yaml is schema v{settings.SchemaVersion} but this VPNRouter only knows up to v{AppSettings.CurrentSchemaVersion} — upgrade VPNRouter or revert config.yaml"));

                var mode = settings.App?.ConfigMode?.ToLowerInvariant() ?? "generated";
                var subscriptionServerCount = settings.App?.Subscriptions?
                    .Where(s => s.Enabled)
                    .Sum(s => s.Servers?.Count ?? 0) ?? 0;

                var hasLegacyVless = settings.Vless != null &&
                    (settings.Vless.Servers.Count > 0 || !string.IsNullOrWhiteSpace(settings.Vless.Server));

                switch (mode)
                {
                    case "subscribe":
                        if (subscriptionServerCount > 0)
                            results.Add(new(Finding.CachedServers, Level.Ok, $"subscription has {subscriptionServerCount} cached server(s)"));
                        else
                            results.Add(new(Finding.EmptyFeed, Level.Warn, "subscription has no cached servers — refresh via GUI/CLI or check subscription URL"));
                        break;

                    case "custom":
                        var customPath = VpnEngine.ResolveCustomConfigPath(settings);
                        if (string.IsNullOrWhiteSpace(customPath))
                            results.Add(new(Finding.MissingProfile, Level.Err, "config_mode=custom but the selected file is unavailable"));
                        else if (!File.Exists(customPath))
                            results.Add(new(Finding.MissingProfile, Level.Err, $"custom_config file not found: {customPath}"));
                        else
                            results.Add(new(Finding.Profile, Level.Ok, $"custom config at {customPath}"));
                        break;

                    default:
                        if (!hasLegacyVless)
                            results.Add(new(Finding.NoServers, Level.Warn, "VLESS config has no servers — VPN will not start"));
                        break;
                }
            }
            catch (Exception ex)
            {
                results.Add(new(Finding.InvalidSettings, Level.Err, $"config.yaml parse failed: {ex.Message}"));
            }
        }
        else
        {
            results.Add(firstLaunch
                ? new(Finding.FirstRun, Level.Info, "Not configured yet: add a subscription or a server")
                : new(Finding.FirstRun, Level.Warn, $"config.yaml missing at {configPath} (will be created on first launch)"));
        }

        return parsedSettings;
    }

    private static void CheckUserCatalogue(List<Result> results)
    {
        var userCatalogue = Path.Combine(AppPaths.ProfilesDir, "default.json");
        if (File.Exists(userCatalogue))
        {
            try
            {
                var json = File.ReadAllText(userCatalogue);
                var collection = JsonSerializer.Deserialize(
                    json, Json.AppJsonContext.Default.ProfileCollection);
                if (collection == null || collection.Profiles == null)
                {
                    results.Add(new(Finding.InvalidCatalogue, Level.Err,
                        $"user catalogue {userCatalogue} is empty/unparseable — will be quarantined on next launch"));
                }
                else
                {
                    results.Add(new(Finding.Catalogue, Level.Ok, $"user catalogue has {collection.Profiles.Count} profiles"));

                    var expected = new[] {
                        "Discord_Privacy", "Messengers", "AI_Tools", "Browsers",
                        "Work_Suite", "Streaming", "Gaming", "Privacy_Shell"
                    };
                    var present = collection.Profiles.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var missing = expected.Count(e => !present.Contains(e));
                    if (missing >= 3)
                        results.Add(new(Finding.InvalidCatalogue, Level.Warn,
                            $"user catalogue missing {missing}/{expected.Length} v2.22 standard groups — will be quarantined on next launch"));
                }
            }
            catch (Exception ex)
            {
                results.Add(new(Finding.InvalidCatalogue, Level.Err,
                    $"user catalogue {userCatalogue}: {ex.Message} — will be quarantined"));
            }
        }
        else
        {
            results.Add(new(Finding.Catalogue, Level.Ok, "no user catalogue override (using bundled — recommended)"));
        }
    }

    internal static void CheckSingBoxBinary(List<Result> results)
    {
        if (SingBoxFeatures.EmbeddedCore)
        {
            results.Add(new(Finding.Runtime, Level.Ok, "sing-box core is built into the app (libbox)"));
            return;
        }

        var policy = SingBoxRuntimePolicy.Current;
        if (policy != null)
        {
            try
            {
                policy.Authorize(SingBoxRuntimeOperation.Inspect);
                var path = policy.SelectedExecutablePath;
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    var size = new FileInfo(path).Length;
                    results.Add(new(Finding.Runtime, Level.Ok, $"sing-box at {path} ({size / 1024 / 1024} MB)"));
                }
                else
                    results.Add(new(Finding.RuntimeMissing, Level.Err, "sing-box binary missing or unavailable under runtime policy"));
            }
            catch
            {
                results.Add(new(Finding.RuntimeMissing, Level.Err, policy.UnavailabilityReason ?? "sing-box runtime policy validation failed"));
            }
            return;
        }

        var singboxPath = AppPaths.SingBoxExePath;
        if (!AppPaths.IsPackageRuntimeAllowed(singboxPath))
        {
            results.Add(new(Finding.RuntimeMissing, Level.Err, Localization.Strings.LinuxRuntimeNeedsRepair));
            return;
        }
        if (File.Exists(singboxPath))
        {
            var size = new FileInfo(singboxPath).Length;
            results.Add(new(Finding.Runtime, Level.Ok, $"sing-box at {singboxPath} ({size / 1024 / 1024} MB)"));
        }
        else
        {
            var bundled = Path.Combine(AppContext.BaseDirectory,
                OperatingSystem.IsWindows() ? "sing-box.exe" : "sing-box");
            if (File.Exists(bundled))
                results.Add(new(Finding.RuntimePending, Level.Warn,
                    $"sing-box not deployed to {singboxPath} — will be copied from bundle on first start"));
            else
                results.Add(new(Finding.RuntimeMissing, Level.Err,
                    $"sing-box not found at {singboxPath} OR bundled at {bundled}"));
        }
    }

    private static void CheckLinuxPrivileges(List<Result> results)
    {
        if (OperatingSystem.IsLinux())
        {
            if (SingBoxRuntimePolicy.Current is { } policy)
            {
                var reason = policy.UnavailabilityReason;
                results.Add(new(reason == null ? Finding.Privileges : Finding.RuntimeMissing, reason == null ? Level.Ok : Level.Err,
                    reason ?? "sing-box package has effective CAP_NET_ADMIN; normal-user TUN launch available"));
                return;
            }

            var blocker = LinuxRuntimeEnvironment.GetTunPrivilegeBlocker();
            if (blocker != null)
            {
                results.Add(new(Finding.Restricted, Level.Warn,
                    $"Linux sandbox blocks host TUN privileges ({blocker}). " +
                    "Run VPNRouter outside AppImage/bubblewrap."));
            }
            else if (LinuxRuntimeEnvironment.ResolvePkexec() != null)
            {
                results.Add(new(Finding.Privileges, Level.Ok, "pkexec / polkit available"));
            }
            else
            {
                results.Add(new(Finding.Polkit, Level.Warn,
                    "trusted pkexec not found — auto-update + " +
                    "elevated Stop will fail unless NOPASSWD sudoers is " +
                    "configured. Install policykit-1 (apt) or polkit (dnf)."));
            }
        }
    }

    private static void CheckStateFile(List<Result> results)
    {
        var statePath = AppPaths.StatePath;
        if (File.Exists(statePath))
        {
            try
            {
                var json = File.ReadAllText(statePath);
                using var state = JsonDocument.Parse(json);
                int pid = 0;
                if (state.RootElement.TryGetProperty("sing_box_pid", out var p1)
                    && p1.ValueKind == JsonValueKind.Number)
                {
                    pid = p1.GetInt32();
                }
                else if (state.RootElement.TryGetProperty("SingBoxPid", out var p2)
                    && p2.ValueKind == JsonValueKind.Number)
                {
                    pid = p2.GetInt32();
                }
                if (pid > 0)
                {
                    try
                    {
                        var proc = System.Diagnostics.Process.GetProcessById(pid);
                        if (!proc.HasExited)
                            results.Add(new(Finding.Running, Level.Ok, $"sing-box running (PID {pid})"));
                        else
                            results.Add(new(Finding.Stale, Level.Warn,
                                $"state.json references dead sing-box PID {pid} — orphan state"));
                        try { proc.Dispose(); } catch { }
                    }
                    catch (ArgumentException)
                    {
                        results.Add(new(Finding.Stale, Level.Warn,
                            $"state.json references dead sing-box PID {pid} — orphan state"));
                    }
                }
                else
                {
                    results.Add(new(Finding.NoState, Level.Ok, "state.json present but no sing-box PID recorded"));
                }
            }
            catch (Exception ex)
            {
                results.Add(new(Finding.StateUnreadable, Level.Warn, $"state.json parse error: {ex.Message}"));
            }
        }
        else
        {
            results.Add(new(Finding.NoState, Level.Ok, "no desktop running-state file"));
        }
    }

    private static void CheckLockFile(List<Result> results)
    {
        var lockPath = Path.Combine(AppPaths.DataDir, "running.lock");
        if (File.Exists(lockPath))
        {
            try
            {
                var lines = File.ReadAllLines(lockPath);
                if (lines.Length >= 1 && int.TryParse(lines[0].Trim(), out var pid))
                {
                    try
                    {
                        var p = System.Diagnostics.Process.GetProcessById(pid);
                        try { p.Dispose(); } catch { }
                        results.Add(new(Finding.ActiveOwner, Level.Ok, $"lockfile present, held by live PID {pid}"));
                    }
                    catch
                    {
                        results.Add(new(Finding.Stale, Level.Warn,
                            $"lockfile references dead PID {pid} — previous run did not shut down cleanly"));
                    }
                }
            }
            catch { }
        }
    }

    private static void CheckProcessInventory(List<Result> results)
    {
        try
        {
            var singboxProcs = Process.GetProcessesByName("sing-box");
            var singboxPids = string.Join(", ", singboxProcs.Select(p => p.Id));
            var singboxCount = singboxProcs.Length;
            foreach (var p in singboxProcs) { try { p.Dispose(); } catch { } }

            var appProcs = Process.GetProcessesByName("VPNRouter.App");
            var appCount = appProcs.Length;
            foreach (var p in appProcs) { try { p.Dispose(); } catch { } }

            if (singboxCount == 0)
                results.Add(new(Finding.Stopped, Level.Ok, "no sing-box process running"));
            else if (singboxCount == 1)
                results.Add(new(Finding.Running, Level.Ok, $"1 sing-box process running (PID {singboxPids})"));
            else
                results.Add(new(Finding.MultipleProcesses, Level.Warn,
                    $"{singboxCount} sing-box processes running (PIDs {singboxPids}) — multiple owners is unusual; one of them is likely orphaned"));

            if (OperatingSystem.IsWindows())
            {
                CheckWindowsServiceOwnership(results, singboxCount, appCount);
                CheckTrueSplitReadiness(results);
            }
        }
        catch (Exception ex)
        {
            results.Add(new(Finding.ProcessCheck, Level.Warn, $"process inventory check failed: {ex.Message}"));
        }
    }

    private static void CheckDirectories(List<Result> results, bool firstLaunch)
    {
        foreach (var dir in new[] { AppPaths.DataDir, AppPaths.LogsDir, AppPaths.CacheDir, AppPaths.BinDir, AppPaths.ProfilesDir })
        {
            if (!Directory.Exists(dir))
                results.Add(firstLaunch
                    ? new(Finding.FirstRun, Level.Info, "Not configured yet: add a subscription or a server")
                    : new(Finding.Folder, Level.Warn, $"directory missing: {dir} (will be created on first launch)"));
        }
    }

    public static List<HealthAdvice> RunAdvice(AppSettings? settings = null)
    {
        string? currentJson = null;
        string? singBoxLog = null;

        try
        {
            if (File.Exists(AppPaths.CurrentConfigPath))
                currentJson = File.ReadAllText(AppPaths.CurrentConfigPath);
            if (File.Exists(AppPaths.SingBoxLogPath))
                singBoxLog = DiagnosticsExporter.TailLines(AppPaths.SingBoxLogPath, 2_000);
        }
        catch
        {
        }

        return BuildAdvice(settings, currentJson, singBoxLog);
    }

    internal static List<HealthAdvice> BuildAdvice(
        AppSettings? settings,
        string? currentJson,
        string? singBoxLog)
    {
        var advice = new List<HealthAdvice>();
        var outbounds = ExtractOutboundTypes(currentJson ?? string.Empty);
        var log = singBoxLog ?? string.Empty;

        var hasRoblox = log.Contains("roblox", StringComparison.OrdinalIgnoreCase)
            || log.Contains("128.116.", StringComparison.OrdinalIgnoreCase);
        var proxyType = outbounds.TryGetValue("proxy", out var p) ? p : string.Empty;
        var udpType = outbounds.TryGetValue("proxy-udp", out var u) ? u : string.Empty;

        if (hasRoblox && string.Equals(proxyType, "vless", StringComparison.OrdinalIgnoreCase))
        {
            var action = string.IsNullOrWhiteSpace(udpType)
                ? "Switch to AWG/HY2/TUIC, or route Roblox directly if privacy mode allows it."
                : $"Try another UDP-native transport/server; Roblox UDP is currently using {udpType}.";
            advice.Add(new(
                HealthAdviceSeverity.Warning,
                "Roblox traffic is on a VLESS/TCP profile.",
                "Realtime games are sensitive to UDP relay loss and TCP head-of-line blocking.",
                action,
                HealthAdviceAction.ChangeTransport));
        }

        if (log.Contains("sing-box crashed", StringComparison.OrdinalIgnoreCase))
        {
            advice.Add(new(
                HealthAdviceSeverity.Warning,
                "sing-box crashed recently.",
                "A crashing core can break long Roblox/game sessions even when DNS and HTTPS look fine.",
                "Reconnect or switch server/transport before tuning MTU again.",
                HealthAdviceAction.ChangeServer));
        }

        if (!string.IsNullOrWhiteSpace(currentJson))
        {
            var endpoints = TryExtractProxyEndpointsFromCurrentJson(currentJson);
            if (endpoints.Count > 0 && CountProxyDialTimeouts(log, endpoints) >= 3)
            {
                advice.Add(new(
                    HealthAdviceSeverity.Warning,
                    "The active VPN endpoint has repeated dial timeouts.",
                    "Games and voice calls often disconnect when the selected endpoint stalls.",
                    "Switch server or transport before editing app lists or MTU.",
                    HealthAdviceAction.ChangeServer));
            }
        }

        if (CountDiscordDnsStalls(log) >= 2)
        {
            advice.Add(new(
                HealthAdviceSeverity.Warning,
                "Discord DNS/voice traffic is stalling through the VPN.",
                "The sing-box log shows repeated Discord DNS timeouts or multi-second resolves while Discord is routed via the tunnel.",
                "Switch server/transport, or move Discord to the direct/bypass app list if low voice latency matters more than hiding Discord from the ISP.",
                HealthAdviceAction.BypassApp));
        }

        if ((settings?.Tun?.Mtu ?? TunSettings.DefaultMtu) < 1332)
        {
            advice.Add(new(
                HealthAdviceSeverity.Warning,
                "TUN MTU is below 1332.",
                "This can help very narrow links, but may break Steam SDR-class games.",
                "Try 1350 or switch transport/server instead of going lower by default.",
                HealthAdviceAction.TuneMtu));
        }

        if (ConnectionIntent.Normalize(settings?.App?.ConnectionIntent) == ConnectionIntent.Privacy
            && hasRoblox)
        {
            advice.Add(new(
                HealthAdviceSeverity.Info,
                "Privacy intent is active.",
                "VPNRouter will not route Roblox directly by itself in this mode.",
                "If Roblox must work over direct internet, switch intent or add an explicit app exclusion.",
                HealthAdviceAction.BypassApp));
        }

        return advice;
    }

    private static Level MapAdviceLevel(HealthAdviceSeverity severity) => severity switch
    {
        HealthAdviceSeverity.Critical => Level.Err,
        HealthAdviceSeverity.Warning => Level.Warn,
        _ => Level.Ok
    };

    private static string FormatAdvice(HealthAdvice advice)
        => $"Advice: {advice.Problem} {advice.Why} {advice.ActionText}";

    internal static Dictionary<string, string> ExtractOutboundTypes(string json)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json)) return result;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("outbounds", out var outbounds) ||
                outbounds.ValueKind != JsonValueKind.Array)
                return result;

            foreach (var outbound in outbounds.EnumerateArray())
            {
                if (!outbound.TryGetProperty("tag", out var tagEl) ||
                    tagEl.ValueKind != JsonValueKind.String ||
                    !outbound.TryGetProperty("type", out var typeEl) ||
                    typeEl.ValueKind != JsonValueKind.String)
                    continue;

                var tag = tagEl.GetString();
                var type = typeEl.GetString();
                if (!string.IsNullOrWhiteSpace(tag) && !string.IsNullOrWhiteSpace(type))
                    result[tag] = type;
            }
        }
        catch (JsonException)
        {
            return result;
        }

        return result;
    }

    private static HashSet<string> TryExtractProxyEndpointsFromCurrentJson(string json)
    {
        try
        {
            return ExtractProxyEndpointsFromCurrentJson(json);
        }
        catch (JsonException)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static void CheckRecentProxyTimeouts(List<Result> results)
    {
        try
        {
            if (!File.Exists(AppPaths.CurrentConfigPath) || !File.Exists(AppPaths.SingBoxLogPath))
                return;

            var endpoints = ExtractProxyEndpointsFromCurrentJson(File.ReadAllText(AppPaths.CurrentConfigPath));
            if (endpoints.Count == 0)
                return;

            var log = DiagnosticsExporter.TailLines(AppPaths.SingBoxLogPath, 2_000);
            var timeoutCount = CountProxyDialTimeouts(log, endpoints);
            if (timeoutCount >= 3)
            {
                var sample = string.Join(", ", endpoints.Take(3));
                results.Add(new(Finding.Timeouts, Level.Warn,
                    $"recent sing-box log has {timeoutCount} timeout(s) dialing VPN endpoint {sample}. Games such as Roblox can disconnect; switch server/transport before tuning app lists or MTU."));
            }
        }
        catch (Exception ex)
        {
            results.Add(new(Finding.LogCheck, Level.Warn, $"proxy timeout log check failed: {ex.Message}"));
        }
    }

    internal static HashSet<string> ExtractProxyEndpointsFromCurrentJson(string json)
    {
        var endpoints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("outbounds", out var outbounds) ||
            outbounds.ValueKind != JsonValueKind.Array)
            return endpoints;

        foreach (var outbound in outbounds.EnumerateArray())
        {
            if (!outbound.TryGetProperty("server", out var serverEl) ||
                serverEl.ValueKind != JsonValueKind.String)
                continue;

            var server = serverEl.GetString();
            var port = ReadInt(outbound, "server_port") ?? ReadInt(outbound, "port");
            if (!string.IsNullOrWhiteSpace(server) && port is > 0)
                endpoints.Add($"{server}:{port}");
        }
        return endpoints;

        static int? ReadInt(JsonElement obj, string name)
        {
            if (!obj.TryGetProperty(name, out var el)) return null;
            return el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var n) ? n : null;
        }
    }

    internal static int CountProxyDialTimeouts(string log, IReadOnlySet<string> endpoints)
    {
        var count = 0;
        using var reader = new StringReader(log);
        while (reader.ReadLine() is { } line)
        {
            if (!line.Contains("i/o timeout", StringComparison.OrdinalIgnoreCase) ||
                !line.Contains("dial tcp", StringComparison.OrdinalIgnoreCase))
                continue;

            foreach (var endpoint in endpoints)
            {
                if (line.Contains(endpoint, StringComparison.OrdinalIgnoreCase))
                {
                    count++;
                    break;
                }
            }
        }
        return count;
    }

    internal static int CountDiscordDnsStalls(string log)
    {
        var count = 0;
        using var reader = new StringReader(log);
        while (reader.ReadLine() is { } line)
        {
            if (!line.Contains("dns:", StringComparison.OrdinalIgnoreCase) ||
                !line.Contains("discord", StringComparison.OrdinalIgnoreCase))
                continue;

            if (line.Contains("context deadline exceeded", StringComparison.OrdinalIgnoreCase) ||
                TryReadSingBoxDurationSeconds(line) >= 2)
                count++;
        }
        return count;
    }

    private static double TryReadSingBoxDurationSeconds(string line)
    {
        var close = line.IndexOf("] dns:", StringComparison.OrdinalIgnoreCase);
        if (close < 0) return 0;
        var s = line.LastIndexOf(' ', close);
        if (s < 0 || close - s < 3 || line[close - 1] != 's') return 0;
        return double.TryParse(line.AsSpan(s + 1, close - s - 2), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) ? seconds : 0;
    }

    [SupportedOSPlatform("windows")]
    private static void CheckPathMtu(List<Result> results, int configuredMtu)
    {
        try
        {
            var probe = ProbePathMtuPayload();
            if (probe.SkippedTunnelUp)
            {
                results.Add(new(Finding.MtuSkipped, Level.Ok, "MTU path probe skipped: the VPN tunnel is up and would be measured instead of the network. Disconnect to measure."));
                return;
            }
            var warning = BuildPathMtuWarning(configuredMtu, probe.BestPayload, probe.PlainPingBlocked);
            if (warning != null)
                results.Add(warning.Value);
        }
        catch (Exception ex)
        {
            results.Add(new(Finding.MtuProbe, Level.Warn, $"MTU probe failed: {ex.Message}"));
        }
    }

    [SupportedOSPlatform("windows")]
    public static PathMtuProbeResult ProbePathMtuPayload() => ProbePathMtuPayload(CancellationToken.None);

    [SupportedOSPlatform("windows")]
    internal static PathMtuProbeResult ProbePathMtuPayload(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (TunnelInterfaceUp())
            return new(null, false, SkippedTunnelUp: true);
        return PingPathMtu(new ProcessRunner(), ct);
    }

    internal static PathMtuProbeResult PingPathMtu(IProcessRunner runner, CancellationToken ct)
    {
        if (!PingOk(null))
            return new(null, true);

        foreach (var payload in new[] { 1420, 1400, 1380, 1360, 1350, 1340, 1332, 1320, 1310, 1300, 1280, 1260, 1240 })
        {
            if (PingOk(payload))
                return new(payload, false);
        }
        return new(null, false);

        bool PingOk(int? payload)
        {
            ct.ThrowIfCancellationRequested();
            List<string> args = ["-n", "1", "-w", "1000"];
            if (payload.HasValue)
                args.AddRange(["-f", "-l", payload.Value.ToString(CultureInfo.InvariantCulture)]);
            args.Add("8.8.8.8");

            var result = runner.RunAsync(new ProcessRequest("ping.exe", args, Timeout: TimeSpan.FromSeconds(2)), ct)
                .GetAwaiter().GetResult();
            ct.ThrowIfCancellationRequested();
            return !result.TimedOut && result.ExitCode == 0
                && result.Stdout.Contains("TTL=", StringComparison.OrdinalIgnoreCase)
                && !result.Stdout.Contains("fragmented", StringComparison.OrdinalIgnoreCase);
        }
    }

    private static bool TunnelInterfaceUp()
    {
        try
        {
            return System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .Any(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up
                          && IsOwnTunnelInterface(n.Name));
        }
        catch (System.Net.NetworkInformation.NetworkInformationException)
        {
            return false;
        }
    }

    internal static bool IsOwnTunnelInterface(string name)
        => name.Equals("VPNRouter-TUN", StringComparison.OrdinalIgnoreCase)
           || name.Equals("sing-box-tun", StringComparison.OrdinalIgnoreCase);

    internal static Result? BuildPathMtuWarning(int configuredMtu, int? bestPayload, bool plainPingBlocked)
    {
        if (plainPingBlocked)
            return new(Finding.MtuProbe, Level.Warn,
                "plain ping to 8.8.8.8 fails. If this says 'General failure', fix True Split/WFP driver state before measuring MTU.");

        if (bestPayload == null)
            return new(Finding.MtuProbe, Level.Warn,
                "IPv4 DF ping to 8.8.8.8 got no successful payload; ICMP may be blocked on this route.");

        var ipMtu = bestPayload.Value + 28;
        if (configuredMtu > ipMtu)
            return new(Finding.MtuLimit, Level.Warn,
                $"TUN MTU {configuredMtu} is above the IPv4 DF-ping result to 8.8.8.8, about {ipMtu} (largest payload {bestPayload}). This fixed target does not measure the VPN server path or IPv6. For Roblox disconnects try TUN MTU {bestPayload}, then 1320.");

        if (configuredMtu >= ipMtu - 8)
            return new(Finding.MtuLimit, Level.Warn,
                $"TUN MTU {configuredMtu} is close to the IPv4 DF-ping result to 8.8.8.8, about {ipMtu} (largest payload {bestPayload}). This fixed target does not measure the VPN server path or IPv6. If Roblox disconnects, try {bestPayload}, then 1320.");

        return null;
    }

    [SupportedOSPlatform("windows")]
    private static void CheckWindowsServiceOwnership(
        List<Result> results, int singboxCount, int appCount)
    {
        try
        {
            var psi = new ProcessStartInfo(WindowsServiceCommand.GetSystemScPath())
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("query");
            psi.ArgumentList.Add("VPNRouter");
            using var proc = Process.Start(psi);
            if (proc == null) return;
            if (!BoundedProcessOutput.TryWaitAndRead(proc, 3000, out var stdout, out _))
            {
                results.Add(new(Finding.ServiceCheck, Level.Warn, "could not query Windows Service: sc.exe timed out"));
                return;
            }

            if (proc.ExitCode != 0)
            {
                results.Add(new(Finding.UserMode, Level.Ok, "Windows Service not installed (running in user mode)"));
                return;
            }

            var running = stdout.Contains("RUNNING", StringComparison.OrdinalIgnoreCase);
            var stopped = stdout.Contains("STOPPED", StringComparison.OrdinalIgnoreCase);

            if (running)
            {
                results.Add(new(Finding.ServiceOn, Level.Ok, "Windows Service installed: RUNNING"));
                if (singboxCount > 0 && appCount > 0)
                    results.Add(new(Finding.ServiceConflict, Level.Warn,
                        "multi-owner state: Windows Service + GUI both running — disconnect button in GUI may not stop the tunnel; use 'sc stop VPNRouter' or restart the GUI (r20+ stops the Service automatically)"));
            }
            else if (stopped)
            {
                results.Add(new(Finding.ServiceOff, Level.Ok, "Windows Service installed: STOPPED"));
            }
            else
            {
                results.Add(new(Finding.ServiceCheck, Level.Warn,
                    "Windows Service installed but state is neither RUNNING nor STOPPED — see 'sc query VPNRouter'"));
            }
        }
        catch (Exception ex)
        {
            results.Add(new(Finding.ServiceCheck, Level.Warn, $"could not query Windows Service: {ex.Message}"));
        }
    }

    [SupportedOSPlatform("windows")]
    private static void CheckTrueSplitReadiness(List<Result> results)
    {
        try
        {
            var ownQuery = RunSc("query", "mullvad-split-tunnel");
            var ownConfig = RunSc("qc", "mullvad-split-tunnel");
            if (ownQuery.Exists)
            {
                var path = ExtractScValue(ownConfig.Output, "BINARY_PATH_NAME");
                var action = SplitTunnelPolicy.ClassifyServiceBinPath(
                    path,
                    Path.Combine(AppContext.BaseDirectory, "driver", "mullvad-split-tunnel.sys"));
                if (action == SplitTunnelDriverProtocol.ServiceCollisionAction.BailForeign)
                    results.Add(new(Finding.SplitConflict, Level.Warn,
                        $"True Split service name is owned by another install: {path}. VPNRouter will not take it over."));
                else if (ownQuery.Output.Contains("WIN32_EXIT_CODE", StringComparison.OrdinalIgnoreCase)
                         && ownQuery.Output.Contains("183", StringComparison.Ordinal))
                    results.Add(new(Finding.SplitConflict, Level.Warn,
                        "True Split driver service reports Win32ExitCode=183. Windows still has a driver object; close other VPNs and reboot before retrying True Split."));
            }

            var amneziaDriver = RunSc("query", "AmneziaVPNSplitTunnel");
            if (amneziaDriver.Running)
                results.Add(new(Finding.SplitAmnezia, Level.Warn,
                    "Amnezia split-tunnel kernel driver is RUNNING. True Split will not start until Amnezia split tunneling is disabled and Windows is rebooted."));
            else if (amneziaDriver.Exists)
                results.Add(new(Finding.SplitIdle, Level.Ok,
                    "Amnezia split-tunnel driver is installed but not running"));

            var amneziaService = RunSc("query", "AmneziaVPN-service");
            if (amneziaService.Running)
                results.Add(new(Finding.SplitAmnezia, Level.Warn,
                    "AmneziaVPN-service is RUNNING. If it auto-starts its split driver, stop it in Amnezia before retrying True Split."));

            results.Add(new(Finding.SplitNote, Level.Ok,
                "True Split note: if ping says 'General failure', this is a local Windows WFP/driver block, not MTU. Test MTU only after plain ping works, with True Split off or ordinary split."));
        }
        catch (Exception ex)
        {
            results.Add(new(Finding.SplitCheck, Level.Warn, $"True Split readiness check failed: {ex.Message}"));
        }
    }

    [SupportedOSPlatform("windows")]
    private static (bool Exists, bool Running, string Output) RunSc(string verb, string serviceName)
    {
        var psi = new ProcessStartInfo(WindowsServiceCommand.GetSystemScPath())
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add(verb);
        psi.ArgumentList.Add(serviceName);
        using var proc = Process.Start(psi);
        if (proc == null) return (false, false, "");
        if (!BoundedProcessOutput.TryWaitAndRead(proc, 3000, out var stdout, out var stderr))
            return (false, false, "");
        var output = stdout + stderr;
        return (proc.ExitCode == 0, output.Contains("RUNNING", StringComparison.OrdinalIgnoreCase), output);
    }

    private static string ExtractScValue(string output, string key)
    {
        foreach (var line in output.Replace("\r\n", "\n").Split('\n'))
        {
            var idx = line.IndexOf(':');
            if (idx < 0) continue;
            if (line[..idx].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                return line[(idx + 1)..].Trim();
        }
        return string.Empty;
    }

    public static string FormatReport(IReadOnlyList<Result> results)
    {
        var sb = new StringBuilder();
        sb.AppendLine("VPNRouter Health Check");
        sb.AppendLine($"Version:   {VPNRouter.Core.AppVersion.Version}");
        sb.AppendLine($"Time:      {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Data dir:  {AppPaths.DataDir}");
        sb.AppendLine($"OS:        {Environment.OSVersion}");
        sb.AppendLine();

        int warnings = 0, errors = 0;
        foreach (var r in results)
        {
            var tag = r.Severity switch
            {
                Level.Ok   => "[OK]  ",
                Level.Info => "[INFO]",
                Level.Warn => "[WARN]",
                Level.Err  => "[ERR] ",
                _          => "[?]   "
            };
            if (r.Severity == Level.Warn) warnings++;
            if (r.Severity == Level.Err)  errors++;
            sb.AppendLine($"{tag} {r.Message}");
        }

        sb.AppendLine();
        sb.AppendLine("──────────────────────────────────────────────────────");
        if (errors == 0 && warnings == 0)
            sb.AppendLine("All checks passed.");
        else
            sb.AppendLine($"Summary: {warnings} warning(s), {errors} error(s).");

        return sb.ToString();
    }
}

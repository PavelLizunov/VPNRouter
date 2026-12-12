using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using Serilog;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Services;

namespace VPNRouter.Core.Platform.Linux;

[SupportedOSPlatform("linux")]
public sealed class LinuxFirewallManager : IFirewallManager, ICommittedFirewallConfig, ISuperStrictFirewall
{
    private const string Nft = "nft";
    private const string TableName = "vpnrouter_ks";
    internal const string SuperStrictTableName = "vpnrouter_ss";
    internal const string SuperStrictBridgeTableName = "vpnrouter_ss_br";

    private readonly object _gate = new();
    private readonly IProcessRunner _runner;
    private readonly ILogger _logger;
    private readonly string _currentConfigPath;
    private readonly string _markerPath;
    private readonly string _rulesetPath;
    private readonly string _superStrictMarkerPath;
    private readonly string _superStrictRulesetPath;
    private readonly string _superStrictBridgeRulesetPath;
    private readonly Func<string, IReadOnlyList<string>> _resolveHost;
    private readonly Func<bool> _hasLinuxBridge;

    private bool _armed;
    private bool _loaded;
    private bool _superStrictLoaded;
    private List<string> _serverIps = new();
    private bool _disposed;

    internal IReadOnlyList<string> ServerIps { get { lock (_gate) { return _serverIps.ToArray(); } } }
    internal bool IsArmed { get { lock (_gate) { return _armed; } } }
    internal bool IsLoaded { get { lock (_gate) { return _loaded; } } }
    internal bool IsSuperStrictLoaded { get { lock (_gate) { return _superStrictLoaded; } } }

    public LinuxFirewallManager(
        ILogger? logger = null,
        IProcessRunner? runner = null,
        string? currentConfigPath = null,
        string? markerPath = null,
        Func<string, IReadOnlyList<string>>? hostResolver = null,
        string? rulesetPath = null,
        string? superStrictMarkerPath = null,
        string? superStrictRulesetPath = null,
        Func<bool>? hasLinuxBridge = null)
    {
        _logger = logger ?? Log.Logger;
        _runner = runner ?? new ProcessRunner();
        _currentConfigPath = currentConfigPath ?? AppPaths.CurrentConfigPath;
        _markerPath = markerPath ?? System.IO.Path.Combine(AppPaths.DataDir, "nft-killswitch-engaged.marker");
        _rulesetPath = rulesetPath ?? System.IO.Path.Combine(AppPaths.DataDir, "vpnrouter-nft-killswitch.conf");
        _superStrictMarkerPath = superStrictMarkerPath ?? System.IO.Path.Combine(AppPaths.DataDir, "nft-superstrict-engaged.marker");
        _superStrictRulesetPath = superStrictRulesetPath ?? System.IO.Path.Combine(AppPaths.DataDir, "vpnrouter-nft-superstrict.conf");
        _superStrictBridgeRulesetPath = _superStrictRulesetPath + ".bridge";
        _resolveHost = hostResolver ?? DefaultResolveHost;
        _hasLinuxBridge = hasLinuxBridge ?? DetectLinuxBridges;
    }

    public void CreateBlockRules(IEnumerable<string> processNames, bool isFullTunnel = true)
    {
        lock (_gate)
        {
            var names = (processNames ?? Enumerable.Empty<string>())
                .Where(n => !string.IsNullOrWhiteSpace(n)).ToList();

            if (!isFullTunnel)
            {
                _armed = false;
                _logger.Information(
                    "[LinuxFirewall] split tunnel ({N} routed app(s)) → nft kill-switch is full-tunnel-only " +
                    "on Linux (per-process blocking impossible with nft) — staying disarmed", names.Count);
                return;
            }

            _serverIps = ReadServerIps();
            _armed = true;
            _logger.Information(
                "[LinuxFirewall] Armed full-tunnel nft kill-switch (disabled until VPN failure). " +
                "Allow-list: lo + RFC1918/link-local + {Count} server IP(s)", _serverIps.Count);
        }
    }

    public void EnableBlockRules()
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (!_armed)
            {
                _logger.Warning(
                    "[LinuxFirewall] EnableBlockRules: not armed (split tunnel / no block_on_vpn_fail) — " +
                    "NOT blocking; traffic follows normal routing");
                return;
            }
            if (_loaded) return;

            var ruleset = BuildRuleset(_serverIps);
            try
            {
                var dir = System.IO.Path.GetDirectoryName(_rulesetPath);
                if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
                    System.IO.Directory.CreateDirectory(dir);
                AppPaths.WritePrivateText(_rulesetPath, ruleset);
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "[LinuxFirewall] failed to write nft ruleset file — NOT blocking");
                return;
            }

            var load = RunSudo(new[] { "-n", Nft, "-f", _rulesetPath });
            if (load.ok)
            {
                _loaded = true;
                WriteMarker();
                _logger.Information("[LinuxFirewall] nft kill-switch ENGAGED — blocking all egress except lo/LAN/server");
            }
            else
            {
                _logger.Warning(
                    "[LinuxFirewall] FAILED to load nft ruleset (nft missing, or no NOPASSWD sudoers grant for nft? {Err}) — " +
                    "NOT blocking; traffic follows normal routing", load.stderr?.Trim());
            }
        }
    }

    public void DisableBlockRules()
    {
        lock (_gate)
        {
            if (!_loaded) return;
            if (!DeleteTable())
            {
                _logger.Warning("[LinuxFirewall] failed to remove nft table — retaining kill-switch state for retry");
                return;
            }
            TryDeleteMarker();
            _loaded = false;
            _logger.Information("[LinuxFirewall] nft kill-switch lifted (table removed)");
        }
    }

    public void DeleteAllRules()
    {
        lock (_gate)
        {
            if (!DeleteTable())
            {
                _logger.Warning("[LinuxFirewall] DeleteAllRules: failed to remove nft table — retaining state for retry");
                return;
            }
            TryDeleteMarker();
            _loaded = false;
            _armed = false;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (_loaded)
            {
                try
                {
                    if (DeleteTable())
                    {
                        TryDeleteMarker();
                        _loaded = false;
                        _disposed = true;
                    }
                }
                catch
                {
                }
            }
            else
            {
                _disposed = true;
            }
        }
    }

    void ICommittedFirewallConfig.UpdateCommittedConfig(string configJson, bool enabledForFullTunnel)
        => UpdateCommittedConfig(configJson, enabledForFullTunnel);

    internal void UpdateCommittedConfig(string configJson, bool enabledForFullTunnel)
    {
        lock (_gate)
        {
            if (_disposed) return;

            if (!enabledForFullTunnel)
            {
                _armed = false;
                DisableBlockRules();
                return;
            }

            List<string> candidateIps;
            try
            {
                candidateIps = ParseServerIps(configJson);
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "[LinuxFirewall] Failed to parse committed config JSON — retaining prior server IP list");
                return;
            }

            _armed = true;

            if (!_loaded)
            {
                _serverIps = candidateIps;
                _logger.Information("[LinuxFirewall] Updated committed server IP cache ({Count} IPs; ruleset not loaded)", _serverIps.Count);
                return;
            }

            var newRuleset = BuildRuleset(candidateIps);
            try
            {
                var dir = System.IO.Path.GetDirectoryName(_rulesetPath);
                if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
                    System.IO.Directory.CreateDirectory(dir);
                AppPaths.WritePrivateText(_rulesetPath, newRuleset);
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "[LinuxFirewall] Failed to write nft ruleset file during refresh — retaining prior configuration");
                return;
            }

            var load = RunSudo(new[] { "-n", Nft, "-f", _rulesetPath });
            if (load.ok)
            {
                _serverIps = candidateIps;
                _logger.Information("[LinuxFirewall] Refreshed live nft kill-switch ruleset with {Count} server IP(s)", _serverIps.Count);
            }
            else
            {
                _logger.Warning(
                    "[LinuxFirewall] Failed to refresh live nft ruleset ({Err}) — retaining prior firewall pass-list; live config already committed, cannot rollback",
                    load.stderr?.Trim());
            }
        }
    }

    private bool DeleteTable()
    {
        if (RunSudo(new[] { "-n", Nft, "delete", "table", "inet", TableName }).ok)
            return true;

        return IsTableAbsent();
    }

    private bool IsTableAbsent()
    {
        var (ok, stdout, _) = RunSudo(new[] { "-n", Nft, "-j", "list", "tables" });
        if (!ok || string.IsNullOrWhiteSpace(stdout))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(stdout);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("nftables", out var nftables) ||
                nftables.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            foreach (var elem in nftables.EnumerateArray())
            {
                if (elem.ValueKind != JsonValueKind.Object)
                    return false;

                var propCount = 0;
                JsonProperty singleProp = default;
                foreach (var prop in elem.EnumerateObject())
                {
                    propCount++;
                    if (propCount > 1)
                        return false;
                    singleProp = prop;
                }

                if (propCount == 0)
                    return false;

                if (singleProp.NameEquals("table"))
                {
                    var tbl = singleProp.Value;
                    if (tbl.ValueKind != JsonValueKind.Object)
                        return false;

                    if (!tbl.TryGetProperty("family", out var fam) ||
                        fam.ValueKind != JsonValueKind.String ||
                        string.IsNullOrWhiteSpace(fam.GetString()))
                    {
                        return false;
                    }

                    if (!tbl.TryGetProperty("name", out var name) ||
                        name.ValueKind != JsonValueKind.String ||
                        string.IsNullOrWhiteSpace(name.GetString()))
                    {
                        return false;
                    }

                    if (fam.ValueEquals("inet") && name.ValueEquals(TableName))
                    {
                        return false;
                    }

                    continue;
                }

                if (singleProp.NameEquals("metainfo"))
                {
                    if (singleProp.Value.ValueKind != JsonValueKind.Object)
                        return false;

                    continue;
                }

                return false;
            }

            _logger.Debug("[LinuxFirewall] nft table {Table} confirmed absent via table inventory", TableName);
            return true;
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "[LinuxFirewall] failed to parse nft table inventory JSON");
            return false;
        }
    }

    internal static string BuildRuleset(List<string> serverIps)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"add table inet {TableName}");
        sb.AppendLine($"flush table inet {TableName}");
        sb.AppendLine($"add chain inet {TableName} output {{ type filter hook output priority 0 ; policy drop ; }}");
        sb.AppendLine($"add rule inet {TableName} output oif \"lo\" accept");
        sb.AppendLine($"add rule inet {TableName} output ip daddr {{ 10.0.0.0/8, 172.16.0.0/12, 192.168.0.0/16, 169.254.0.0/16, 100.64.0.0/10 }} accept");
        sb.AppendLine($"add rule inet {TableName} output ip6 daddr {{ fe80::/10, fc00::/7 }} accept");
        var v4 = serverIps.Where(ip => !ip.Contains(':')).ToList();
        var v6 = serverIps.Where(ip => ip.Contains(':')).ToList();
        if (v4.Count > 0)
            sb.AppendLine($"add rule inet {TableName} output ip daddr {{ {string.Join(", ", v4)} }} accept");
        if (v6.Count > 0)
            sb.AppendLine($"add rule inet {TableName} output ip6 daddr {{ {string.Join(", ", v6)} }} accept");
        return sb.ToString();
    }

    public bool SupportsSuperStrict()
    {
        var (ok, stdout, _) = RunPrivilegedNft(new[] { "-j", "list", "tables" });
        return ok && !string.IsNullOrWhiteSpace(stdout);
    }

    public bool IsSuperStrictActive()
    {
        lock (_gate)
        {
            return _superStrictLoaded || System.IO.File.Exists(_superStrictMarkerPath);
        }
    }

    public SuperStrictGuardResult ApplySuperStrict(SuperStrictGuardSpec spec)
    {
        lock (_gate)
        {
            if (_disposed)
                return new SuperStrictGuardResult(false, false, "Firewall manager is disposed.");

            if (!IsValidLinuxInterfaceName(spec.TunInterfaceName))
                return new SuperStrictGuardResult(false, false, $"Invalid TUN interface name '{spec.TunInterfaceName}'.");

            var inetRuleset = BuildSuperStrictRuleset(spec);
            var bridgeRuleset = BuildSuperStrictBridgeRuleset();

            try
            {
                var dir = System.IO.Path.GetDirectoryName(_superStrictRulesetPath);
                if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
                    System.IO.Directory.CreateDirectory(dir);
                AppPaths.WritePrivateText(_superStrictRulesetPath, inetRuleset);
                AppPaths.WritePrivateText(_superStrictBridgeRulesetPath, bridgeRuleset);
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "[LinuxFirewall] Failed to write Super-strict nft ruleset");
                return new SuperStrictGuardResult(false, false, "Failed to stage Super-strict nftables ruleset.");
            }

            var loadInet = RunPrivilegedNft(new[] { "-f", _superStrictRulesetPath });
            if (!loadInet.ok)
            {
                var err = string.IsNullOrWhiteSpace(loadInet.stderr)
                    ? "Privileged nftables execution unavailable (requires root or NOPASSWD nft grant)."
                    : loadInet.stderr.Trim();
                _logger.Warning("[LinuxFirewall] Failed to load Super-strict inet nft ruleset: {Err}", err);
                return new SuperStrictGuardResult(false, false, err);
            }

            var loadBridge = RunPrivilegedNft(new[] { "-f", _superStrictBridgeRulesetPath });
            if (!loadBridge.ok)
            {
                if (_hasLinuxBridge())
                {
                    _logger.Error("[LinuxFirewall] Linux bridge interface detected but bridge nftables hook failed: {Err}",
                        loadBridge.stderr?.Trim());
                    return new SuperStrictGuardResult(true, false,
                        "Linux bridge detected, but bridge-level nftables enforcement could not be loaded.");
                }
                _logger.Warning("[LinuxFirewall] Bridge nftables table unavailable (no active Linux bridges detected): {Err}",
                    loadBridge.stderr?.Trim());
            }

            var verified = VerifySuperStrictActiveUnlocked();
            if (!verified)
            {
                _logger.Warning("[LinuxFirewall] Super-strict nftables table loaded but live kernel verification failed");
                return new SuperStrictGuardResult(true, false, "Could not verify active inet vpnrouter_ss nftables table.");
            }

            _superStrictLoaded = true;
            WriteSuperStrictMarker();
            _logger.Information(
                "[LinuxFirewall] Super-strict nft guard VERIFIED and ARMED (tun={Tun}, ipv6={Ipv6}, endpoints={Count})",
                spec.TunInterfaceName, spec.AllowIpv6InTun, spec.UnderlayEndpoints.Count);
            return new SuperStrictGuardResult(true, true);
        }
    }

    public bool VerifySuperStrictActive()
    {
        lock (_gate)
        {
            return VerifySuperStrictActiveUnlocked();
        }
    }

    public bool ReleaseSuperStrict()
    {
        lock (_gate)
        {
            var inetDeleted = DeleteNamedTable("inet", SuperStrictTableName);
            _ = DeleteNamedTable("bridge", SuperStrictBridgeTableName);
            if (!inetDeleted)
            {
                _logger.Warning("[LinuxFirewall] Failed to remove Super-strict nft table inet {Table}", SuperStrictTableName);
                return false;
            }
            TryDeleteSuperStrictMarker();
            _superStrictLoaded = false;
            _logger.Information("[LinuxFirewall] Super-strict nft guard released");
            return true;
        }
    }

    private bool VerifySuperStrictActiveUnlocked()
    {
        var (ok, stdout, _) = RunPrivilegedNft(new[] { "-j", "list", "table", "inet", SuperStrictTableName });
        if (!ok || string.IsNullOrWhiteSpace(stdout))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(stdout);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("nftables", out var items) ||
                items.ValueKind != JsonValueKind.Array)
                return false;

            bool hasOutputDrop = false;
            bool hasForwardDrop = false;
            foreach (var elem in items.EnumerateArray())
            {
                if (elem.ValueKind != JsonValueKind.Object ||
                    !elem.TryGetProperty("chain", out var chain) ||
                    chain.ValueKind != JsonValueKind.Object)
                    continue;
                var hook = chain.TryGetProperty("hook", out var h) && h.ValueKind == JsonValueKind.String ? h.GetString() : null;
                var policy = chain.TryGetProperty("policy", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                if (hook == "output" && policy == "drop") hasOutputDrop = true;
                if (hook == "forward" && policy == "drop") hasForwardDrop = true;
            }
            return hasOutputDrop && hasForwardDrop;
        }
        catch
        {
            return false;
        }
    }

    private bool DeleteNamedTable(string family, string tableName)
    {
        var del = RunPrivilegedNft(new[] { "delete", "table", family, tableName });
        if (del.ok) return true;
        if (del.stderr.Contains("No such file or directory", StringComparison.OrdinalIgnoreCase) ||
            del.stderr.Contains("does not exist", StringComparison.OrdinalIgnoreCase))
            return true;
        return IsNamedTableAbsent(family, tableName);
    }

    private bool IsNamedTableAbsent(string family, string tableName)
    {
        var (ok, stdout, _) = RunPrivilegedNft(new[] { "-j", "list", "tables" });
        if (!ok || string.IsNullOrWhiteSpace(stdout))
            return false;
        try
        {
            using var doc = JsonDocument.Parse(stdout);
            if (!doc.RootElement.TryGetProperty("nftables", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return false;
            foreach (var elem in arr.EnumerateArray())
            {
                if (elem.ValueKind != JsonValueKind.Object ||
                    !elem.TryGetProperty("table", out var tbl) ||
                    tbl.ValueKind != JsonValueKind.Object)
                    continue;
                var fam = tbl.TryGetProperty("family", out var f) ? f.GetString() : null;
                var name = tbl.TryGetProperty("name", out var n) ? n.GetString() : null;
                if (string.Equals(fam, family, StringComparison.Ordinal) &&
                    string.Equals(name, tableName, StringComparison.Ordinal))
                    return false;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    internal static bool IsValidLinuxInterfaceName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 15) return false;
        foreach (var c in name)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.'))
                return false;
        }
        return true;
    }

    internal static string BuildSuperStrictRuleset(SuperStrictGuardSpec spec)
    {
        if (!IsValidLinuxInterfaceName(spec.TunInterfaceName))
            throw new ArgumentException($"Invalid Linux interface name '{spec.TunInterfaceName}'.", nameof(spec));

        var tun = spec.TunInterfaceName;
        var tunFamilyGate = spec.AllowIpv6InTun ? string.Empty : "meta nfproto ipv4 ";
        var hasIpv6Endpoint = spec.UnderlayEndpoints.Any(e => e.Address.AddressFamily == AddressFamily.InterNetworkV6);

        var sb = new StringBuilder();
        sb.AppendLine($"add table inet {SuperStrictTableName}");
        sb.AppendLine($"flush table inet {SuperStrictTableName}");

        // INPUT: drop pre-existing physical flows and unsolicited LAN traffic.
        sb.AppendLine($"add chain inet {SuperStrictTableName} input {{ type filter hook input priority 0 ; policy drop ; }}");
        sb.AppendLine($"add rule inet {SuperStrictTableName} input iifname \"lo\" accept");
        sb.AppendLine($"add rule inet {SuperStrictTableName} input iifname \"{tun}\" {tunFamilyGate}accept");
        sb.AppendLine($"add rule inet {SuperStrictTableName} input udp sport 67 udp dport 68 accept");
        if (hasIpv6Endpoint)
        {
            sb.AppendLine($"add rule inet {SuperStrictTableName} input ip6 saddr fe80::/10 udp sport 547 udp dport 546 accept");
            sb.AppendLine($"add rule inet {SuperStrictTableName} input icmpv6 type {{ nd-router-advert, nd-neighbor-solicit, nd-neighbor-advert }} accept");
        }
        foreach (var ep in spec.UnderlayEndpoints)
            AppendNftEndpointRule(sb, "input", ep, isInput: true);

        // OUTPUT: drop all non-VPN host traffic including LAN/RFC1918 and direct DNS.
        sb.AppendLine($"add chain inet {SuperStrictTableName} output {{ type filter hook output priority 0 ; policy drop ; }}");
        sb.AppendLine($"add rule inet {SuperStrictTableName} output oifname \"lo\" accept");
        sb.AppendLine($"add rule inet {SuperStrictTableName} output oifname \"{tun}\" {tunFamilyGate}accept");
        sb.AppendLine($"add rule inet {SuperStrictTableName} output udp sport 68 udp dport 67 accept");
        if (hasIpv6Endpoint)
        {
            sb.AppendLine($"add rule inet {SuperStrictTableName} output ip6 daddr ff02::1:2 udp sport 546 udp dport 547 accept");
            sb.AppendLine($"add rule inet {SuperStrictTableName} output icmpv6 type {{ nd-router-solicit, nd-neighbor-solicit, nd-neighbor-advert }} accept");
        }
        foreach (var ep in spec.UnderlayEndpoints)
            AppendNftEndpointRule(sb, "output", ep, isInput: false);

        // FORWARD: force Docker containers and NAT VMs through TUN only; drop physical egress even across Docker firewall reloads.
        sb.AppendLine($"add chain inet {SuperStrictTableName} forward {{ type filter hook forward priority 0 ; policy drop ; }}");
        sb.AppendLine($"add rule inet {SuperStrictTableName} forward oifname \"{tun}\" {tunFamilyGate}accept");
        sb.AppendLine($"add rule inet {SuperStrictTableName} forward iifname \"{tun}\" {tunFamilyGate}ct state established,related accept");

        return sb.ToString();
    }

    internal static string BuildSuperStrictBridgeRuleset()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"add table bridge {SuperStrictBridgeTableName}");
        sb.AppendLine($"flush table bridge {SuperStrictBridgeTableName}");
        sb.AppendLine($"add chain bridge {SuperStrictBridgeTableName} forward {{ type filter hook forward priority 0 ; policy drop ; }}");
        return sb.ToString();
    }

    private static void AppendNftEndpointRule(StringBuilder sb, string chain, FirewallEndpoint ep, bool isInput)
    {
        var ipClause = ep.Address.AddressFamily == AddressFamily.InterNetworkV6
            ? (isInput ? $"ip6 saddr {ep.Address}" : $"ip6 daddr {ep.Address}")
            : (isInput ? $"ip saddr {ep.Address}" : $"ip daddr {ep.Address}");
        var stateSuffix = isInput ? " ct state established,related" : string.Empty;

        string PortExpr(string proto)
        {
            if (!ep.Port.HasValue)
                return $"meta l4proto {proto}";
            var dir = isInput ? "sport" : "dport";
            return ep.PortEnd.HasValue && ep.PortEnd.Value > ep.Port.Value
                ? $"{proto} {dir} {ep.Port.Value}-{ep.PortEnd.Value}"
                : $"{proto} {dir} {ep.Port.Value}";
        }

        if (ep.Transport is FirewallTransport.Tcp or FirewallTransport.TcpAndUdp)
            sb.AppendLine($"add rule inet {SuperStrictTableName} {chain} {ipClause} {PortExpr("tcp")}{stateSuffix} accept");
        if (ep.Transport is FirewallTransport.Udp or FirewallTransport.TcpAndUdp)
            sb.AppendLine($"add rule inet {SuperStrictTableName} {chain} {ipClause} {PortExpr("udp")}{stateSuffix} accept");
    }

    private void WriteSuperStrictMarker()
    {
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_superStrictMarkerPath)!);
            System.IO.File.WriteAllText(_superStrictMarkerPath, "engaged");
        }
        catch { }
    }

    private void TryDeleteSuperStrictMarker()
    {
        try { if (System.IO.File.Exists(_superStrictMarkerPath)) System.IO.File.Delete(_superStrictMarkerPath); }
        catch { }
    }

    private static bool DetectLinuxBridges()
    {
        try
        {
            if (!System.IO.Directory.Exists("/sys/class/net")) return false;
            foreach (var dir in System.IO.Directory.EnumerateDirectories("/sys/class/net"))
            {
                if (System.IO.Directory.Exists(System.IO.Path.Combine(dir, "bridge")))
                {
                    // Check if the bridge has at least one non-virtual / physical member interface.
                    var brif = System.IO.Path.Combine(dir, "brif");
                    if (System.IO.Directory.Exists(brif) && System.IO.Directory.EnumerateFileSystemEntries(brif).Any())
                        return true;
                }
            }
        }
        catch { }
        return false;
    }

    private (bool ok, string stdout, string stderr) RunPrivilegedNft(string[] nftArgs)
    {
        var args = new string[nftArgs.Length + 2];
        args[0] = "-n";
        args[1] = Nft;
        Array.Copy(nftArgs, 0, args, 2, nftArgs.Length);
        return RunSudo(args);
    }

    internal List<string> ParseServerIps(string configJson) =>
        UnixFirewallServerIps.Parse(configJson, _resolveHost, _logger, "LinuxFirewall");

    internal List<string> ReadServerIps()
    {
        try
        {
            if (!System.IO.File.Exists(_currentConfigPath)) return new List<string>();
            return ParseServerIps(System.IO.File.ReadAllText(_currentConfigPath));
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "[LinuxFirewall] could not read server IPs from {Path}", _currentConfigPath);
            return new List<string>();
        }
    }

    private IReadOnlyList<string> DefaultResolveHost(string host) =>
        UnixFirewallServerIps.ResolveHost(host, _logger, "LinuxFirewall");

    private void WriteMarker()
    {
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_markerPath)!);
            System.IO.File.WriteAllText(_markerPath, "engaged");
        }
        catch { }
    }

    private void TryDeleteMarker()
    {
        try { if (System.IO.File.Exists(_markerPath)) System.IO.File.Delete(_markerPath); }
        catch { }
    }

    internal void CleanupOrphanedRules(ILogger? logger)
    {
        lock (_gate)
        {
            var log = logger ?? _logger;
            try
            {
                if (!System.IO.File.Exists(_markerPath)) return;
                log.Warning("[LinuxFirewall] engaged kill-switch marker from a prior session found (hard kill?) — removing leftover nft table");
                var ok = DeleteTable();
                if (ok)
                {
                    TryDeleteMarker();
                    _loaded = false;
                    log.Information("[LinuxFirewall] orphan cleanup: nft table removed — egress restored");
                }
                else
                {
                    log.Warning("[LinuxFirewall] orphan cleanup: nft delete table failed (already gone, or no sudoers grant) — if the internet is blocked, run: sudo nft delete table inet {Table}", TableName);
                }
            }
            catch (Exception ex) { log.Warning(ex, "[LinuxFirewall] orphan cleanup failed"); }
        }
    }

    public static void TryCleanupOrphanedRulesSafe(ILogger? logger)
    {
        try { new LinuxFirewallManager(logger).CleanupOrphanedRules(logger); } catch { }
    }

    private (bool ok, string stdout, string stderr) RunSudo(string[] args)
    {
        try
        {
            var req = new ProcessRequest("/usr/bin/sudo", args, CaptureStdout: true, CaptureStderr: true);
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(10));
            var r = _runner.RunAsync(req, cts.Token).GetAwaiter().GetResult();
            var ok = r.ExitCode == 0 && !r.TimedOut;
            if (!ok)
                _logger.Debug("[LinuxFirewall] sudo {Args} exited {Code} (timedOut={TimedOut}): {Err}",
                    string.Join(' ', args), r.ExitCode, r.TimedOut, r.Stderr?.Trim());
            return (ok, r.Stdout ?? string.Empty, r.Stderr ?? string.Empty);
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "[LinuxFirewall] sudo run failed");
            return (false, string.Empty, string.Empty);
        }
    }
}

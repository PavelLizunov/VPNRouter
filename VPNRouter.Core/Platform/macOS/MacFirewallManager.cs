using System.Text;
using Serilog;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Services;

namespace VPNRouter.Core.Platform.macOS;

public sealed class MacFirewallManager : IFirewallManager, ICommittedFirewallConfig, ISuperStrictFirewall
{
    private const string DefaultPfConf = "/etc/pf.conf";

    internal const string Anchor = "com.vpnrouter/killswitch";

    private readonly object _gate = new();
    private readonly MacPrivilegedClient _privileged;
    private readonly ILogger _logger;
    private readonly string _currentConfigPath;
    private readonly string _pfConfPath;
    private readonly string _rulesPath;
    private readonly string _mainConfPath;
    private readonly Func<string, IReadOnlyList<string>> _resolveHost;

    private bool _armed;
    private bool _loaded;
    private bool _superStrictLoaded;
    private bool _anchorMode;
    private Func<string?>? _currentLaunch;
    private string? _boundLaunch;
    private MacFirewallSession? _session;
    private bool _releasePending;
    private List<string> _serverIps = new();
    private bool _disposed;

    internal IReadOnlyList<string> ServerIps { get { lock (_gate) { return _serverIps.ToArray(); } } }
    internal bool IsArmed { get { lock (_gate) { return _armed; } } }
    internal bool IsLoaded { get { lock (_gate) { return _loaded; } } }

    public MacFirewallManager(
        ILogger? logger = null,
        IProcessRunner? runner = null,
        string? currentConfigPath = null,
        Func<string, IReadOnlyList<string>>? hostResolver = null,
        string? pfConfPath = null,
        string? rulesPath = null,
        string? mainConfPath = null)
    {
        _logger = logger ?? Log.Logger;
        _privileged = new MacPrivilegedClient(runner ?? new ProcessRunner(), _logger);
        _currentConfigPath = currentConfigPath ?? AppPaths.CurrentConfigPath;
        _pfConfPath = pfConfPath ?? DefaultPfConf;
        _rulesPath = rulesPath ?? System.IO.Path.Combine(AppPaths.DataDir, "vpnrouter-pf-killswitch.conf");
        _mainConfPath = mainConfPath ?? System.IO.Path.Combine(AppPaths.DataDir, "vpnrouter-pf-main.conf");
        _resolveHost = hostResolver ?? DefaultResolveHost;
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
                    "[MacFirewall] split tunnel ({N} routed app(s)) → pf kill-switch is full-tunnel-only " +
                    "on macOS (per-process blocking impossible with pf) — staying disarmed", names.Count);
                return;
            }

            _serverIps = ReadServerIps();
            _armed = true;
            _logger.Information(
                "[MacFirewall] Armed full-tunnel pf kill-switch (disabled until VPN failure). " +
                "Allow-list: lo0 + RFC1918/link-local + {Count} server IP(s)", _serverIps.Count);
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
                    "[MacFirewall] EnableBlockRules: not armed (split tunnel / no block_on_vpn_fail) — " +
                    "NOT blocking; traffic follows normal routing");
                return;
            }
            if (ResolveSession() is not { } session)
            {
                _logger.Warning("[MacFirewall] No confirmed runtime session for the kill switch");
                return;
            }

            var rules = BuildRules(_serverIps);
            try
            {
                var dir = System.IO.Path.GetDirectoryName(_rulesPath);
                if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
                    System.IO.Directory.CreateDirectory(dir);
                AppPaths.WritePrivateText(_rulesPath, rules);
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "[MacFirewall] failed to write pf rules file — NOT blocking");
                return;
            }

            _releasePending = true;
            if (!_privileged.PfEnable(session))
            {
                _logger.Warning("[MacFirewall] Could not enable pf for the confirmed runtime session");
                ReleasePolicy();
                return;
            }

            _anchorMode = EnsureCarrier(session);
            var applied = _anchorMode
                ? _privileged.PfApplyAnchor(session, rules)
                : _privileged.PfApplyLegacy(session, rules);
            if (applied)
            {
                _loaded = true;
                _logger.Information("[MacFirewall] pf kill-switch engaged ({Mode})", _anchorMode ? "anchor" : "legacy");
            }
            else
            {
                _logger.Warning("[MacFirewall] Failed to load the pf kill switch");
                ReleasePolicy();
            }
        }
    }

    public void DisableBlockRules() => TryDisableBlockRules();

    internal bool TryDisableBlockRules()
    {
        lock (_gate)
            return ReleasePolicy();
    }

    public void DeleteAllRules()
    {
        lock (_gate)
        {
            _armed = false;
            ReleasePolicy();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _armed = false;
            _disposed = true;
            ReleasePolicy();
        }
    }

    internal void TrackRuntimeLaunch(Func<string?> currentLaunch)
    {
        lock (_gate)
            _currentLaunch = currentLaunch;
    }

    private MacFirewallSession? ResolveSession()
    {
        var launch = _currentLaunch?.Invoke();
        if (launch == null)
            return null;
        if (_boundLaunch != launch || !_session.HasValue)
        {
            _session = _privileged.ReadPfSession(launch);
            if (_session.HasValue)
                _boundLaunch = launch;
        }
        return _session;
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
                _logger.Warning(ex, "[MacFirewall] Failed to parse committed config JSON — retaining prior server IP list");
                return;
            }

            _armed = true;

            if (!_releasePending)
            {
                _serverIps = candidateIps;
                _logger.Information("[MacFirewall] Updated committed server IP cache ({Count} IPs; ruleset not loaded)", _serverIps.Count);
                return;
            }

            var newRules = BuildRules(candidateIps);
            try
            {
                var dir = System.IO.Path.GetDirectoryName(_rulesPath);
                if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
                    System.IO.Directory.CreateDirectory(dir);
                AppPaths.WritePrivateText(_rulesPath, newRules);
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "[MacFirewall] Failed to write pf rules file during refresh — retaining prior configuration");
                return;
            }

            var load = ResolveSession() is { } session &&
                _privileged.PfEnable(session) &&
                (_anchorMode
                    ? _privileged.PfApplyAnchor(session, newRules)
                    : _privileged.PfApplyLegacy(session, newRules));

            if (load)
            {
                _loaded = true;
                _serverIps = candidateIps;
                _logger.Information(
                    "[MacFirewall] Refreshed live pf kill-switch ({Mode}) with {Count} server IP(s)",
                    _anchorMode ? "anchor" : "legacy",
                    _serverIps.Count);
            }
            else
            {
                _logger.Warning(
                    "[MacFirewall] Failed to refresh live pf ruleset (privileged helper unavailable) — retaining prior firewall pass-list; live config already committed, cannot rollback");
            }
        }
    }

    private bool EnsureCarrier(MacFirewallSession session)
    {
        if (_privileged.TryGetPfStatus(out var status) &&
            status.Contains(Anchor, StringComparison.Ordinal))
            return true;

        // Keep the merged main ruleset as a user-visible diagnostic. Root reads
        // /etc/pf.conf itself through the helper; this file is never passed to
        // pfctl and is not part of the privilege boundary.
        try
        {
            var conf = System.IO.File.ReadAllText(_pfConfPath);
            var dir = System.IO.Path.GetDirectoryName(_mainConfPath);
            if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
                System.IO.Directory.CreateDirectory(dir);
            if (!conf.EndsWith('\n')) conf += "\n";
            AppPaths.WritePrivateText(_mainConfPath, conf + $"anchor \"{Anchor}\"\n");
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "[MacFirewall] could not write the merged pf diagnostics file");
        }

        var load = _privileged.PfApplyMain(session);
        if (!load)
            _logger.Warning("[MacFirewall] failed to load main ruleset with anchor carrier through the privileged helper");
        return load;
    }

    private bool ReleasePolicy()
    {
        if (!_releasePending)
            return true;

        if (ResolveSession() is not { } session || !_privileged.PfRelease(session))
        {
            _logger.Warning("[MacFirewall] Could not confirm pf policy release");
            return false;
        }

        _loaded = false;
        _releasePending = false;
        _logger.Information("[MacFirewall] pf kill-switch released");
        return true;
    }

    internal static string BuildRules(List<string> serverIps)
    {
        var sb = new StringBuilder();
        sb.AppendLine("block drop out all");
        sb.AppendLine("pass out quick on lo0 all");
        sb.AppendLine("pass out quick inet from any to 10.0.0.0/8");
        sb.AppendLine("pass out quick inet from any to 172.16.0.0/12");
        sb.AppendLine("pass out quick inet from any to 192.168.0.0/16");
        sb.AppendLine("pass out quick inet from any to 169.254.0.0/16");
        sb.AppendLine("pass out quick inet from any to 100.64.0.0/10");
        sb.AppendLine("pass out quick inet6 from any to fe80::/10");
        sb.AppendLine("pass out quick inet6 from any to fc00::/7");
        foreach (var ip in serverIps)
        {
            var family = ip.Contains(':') ? "inet6" : "inet";
            sb.AppendLine($"pass out quick {family} from any to {ip}");
        }
        return sb.ToString();
    }

    public bool SupportsSuperStrict() => _privileged.Probe().Ready;

    public bool IsSuperStrictActive()
    {
        lock (_gate)
        {
            return _superStrictLoaded || VerifySuperStrictActiveUnlocked();
        }
    }

    public SuperStrictGuardResult ApplySuperStrict(SuperStrictGuardSpec spec)
    {
        lock (_gate)
        {
            if (_disposed)
                return new SuperStrictGuardResult(false, false, "macOS firewall manager is disposed.");

            var rules = BuildSuperStrictRules(spec);
            try
            {
                var dir = System.IO.Path.GetDirectoryName(_rulesPath);
                if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
                    System.IO.Directory.CreateDirectory(dir);
                AppPaths.WritePrivateText(_rulesPath + ".superstrict", rules);
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "[MacFirewall] Could not write diagnostic Super-strict PF rules copy");
            }

            if (!_privileged.PfSuperStrictApply(rules))
            {
                _logger.Warning("[MacFirewall] Privileged helper failed to apply Super-strict PF rules");
                return new SuperStrictGuardResult(false, false,
                    "macOS privileged helper could not apply Super-strict PF rules. Re-run privileged setup or check permissions.");
            }

            var verified = VerifySuperStrictActiveUnlocked();
            if (!verified)
            {
                return new SuperStrictGuardResult(true, false,
                    "Super-strict PF anchor loaded, but kernel status verification failed.");
            }

            _superStrictLoaded = true;
            _logger.Information("[MacFirewall] Super-strict PF guard VERIFIED and ARMED (ipv6={Ipv6}, endpoints={Count})",
                spec.AllowIpv6InTun, spec.UnderlayEndpoints.Count);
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
            var released = _privileged.PfSuperStrictRelease();
            if (released)
            {
                _superStrictLoaded = false;
                _logger.Information("[MacFirewall] Super-strict PF guard released");
            }
            return released;
        }
    }

    private bool VerifySuperStrictActiveUnlocked()
    {
        if (!_privileged.TryGetPfSuperStrictStatus(out var output))
            return false;
        return output.Contains("block drop", StringComparison.OrdinalIgnoreCase);
    }

    internal static string BuildSuperStrictRules(SuperStrictGuardSpec spec)
    {
        var hasIpv6Endpoint = spec.UnderlayEndpoints.Any(e => e.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6);
        var sb = new StringBuilder();
        sb.AppendLine("block drop all");
        sb.AppendLine("pass quick on lo0 all");
        if (spec.BootstrapSourcePort is ushort sourcePort && sourcePort >= 1024)
            sb.AppendLine($"pass out quick inet proto tcp from any port {sourcePort} to {StrictFirstHopDns.Resolver} port 443");
        if (spec.AllowIpv6InTun)
        {
            sb.AppendLine("pass out quick on utun99 all");
            sb.AppendLine("pass in quick on utun99 all");
        }
        else
        {
            sb.AppendLine("pass out quick on utun99 inet all");
            sb.AppendLine("pass in quick on utun99 inet all");
        }
        sb.AppendLine("pass out quick inet proto udp from any port 68 to any port 67");
        sb.AppendLine("pass in quick inet proto udp from any port 67 to any port 68");
        if (hasIpv6Endpoint)
        {
            sb.AppendLine("pass out quick inet6 proto udp from any port 546 to ff02::1:2 port 547");
            sb.AppendLine("pass in quick inet6 proto udp from fe80::/10 port 547 to any port 546");
            sb.AppendLine("pass out quick inet6 proto icmp6 all icmp6-type { routersol, neighbrsol, neighbradv }");
            sb.AppendLine("pass in quick inet6 proto icmp6 all icmp6-type { routeradv, neighbrsol, neighbradv }");
        }
        foreach (var ep in spec.UnderlayEndpoints)
        {
            var family = ep.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? "inet6" : "inet";
            var portSuffix = string.Empty;
            if (ep.Port.HasValue)
            {
                portSuffix = ep.PortEnd.HasValue && ep.PortEnd.Value > ep.Port.Value
                    ? $" port {ep.Port.Value}:{ep.PortEnd.Value}"
                    : $" port {ep.Port.Value}";
            }
            if (ep.Transport is FirewallTransport.Tcp or FirewallTransport.TcpAndUdp)
                sb.AppendLine($"pass out quick {family} proto tcp from any to {ep.Address}{portSuffix}");
            if (ep.Transport is FirewallTransport.Udp or FirewallTransport.TcpAndUdp)
                sb.AppendLine($"pass out quick {family} proto udp from any to {ep.Address}{portSuffix}");
        }
        return sb.ToString();
    }

    internal List<string> ParseServerIps(string configJson) =>
        UnixFirewallServerIps.Parse(configJson, _resolveHost, _logger, "MacFirewall");

    internal List<string> ReadServerIps()
    {
        try
        {
            if (!System.IO.File.Exists(_currentConfigPath)) return new List<string>();
            return ParseServerIps(System.IO.File.ReadAllText(_currentConfigPath));
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "[MacFirewall] could not read server IPs from {Path}", _currentConfigPath);
            return new List<string>();
        }
    }

    private IReadOnlyList<string> DefaultResolveHost(string host) =>
        UnixFirewallServerIps.ResolveHost(host, _logger, "MacFirewall");

    internal void RecoverInactivePolicy()
    {
        lock (_gate)
        {
            if (_privileged.PfRecover())
            {
                _loaded = false;
                _releasePending = false;
            }
            else
                _logger.Warning("[MacFirewall] Could not recover inactive pf policy");
        }
    }

    public static void TryCleanupOrphanedRulesSafe(ILogger? logger)
    {
        try { new MacFirewallManager(logger).RecoverInactivePolicy(); }
        catch (Exception ex) { logger?.Warning(ex, "[MacFirewall] Firewall session recovery failed"); }
    }
}

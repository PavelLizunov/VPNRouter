using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

public class ValidationResult
{
    public bool IsValid => Errors.Count == 0;
    public List<string> Errors { get; init; } = new();
    public List<string> Warnings { get; init; } = new();
}

public static class LeakProtection
{
    public static ValidationResult ValidateAppSettings(AppSettings settings)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        if (settings == null)
        {
            errors.Add("AppSettings is null");
            return new ValidationResult { Errors = errors, Warnings = warnings };
        }

        var configMode = (settings.App?.ConfigMode ?? "generated").Trim();
        var isSubscribe = configMode.Equals("subscribe", StringComparison.OrdinalIgnoreCase);
        var isGenerated = configMode.Equals("generated", StringComparison.OrdinalIgnoreCase);

        var subs = settings.App?.Subscriptions ?? new List<SubscriptionEntry>();
        var enabledSubs = subs.Where(s => s != null && s.Enabled).ToList();
        var enabledSubsWithServers = enabledSubs
            .Where(s => s.Servers != null && s.Servers.Count > 0)
            .ToList();
        var manualServerCount = settings.Vless?.Servers?.Count ?? 0;
        var hasLegacyVlessServer = !string.IsNullOrWhiteSpace(settings.Vless?.Server);

        if (isSubscribe)
        {
            if (subs.Count == 0)
            {
                errors.Add(
                    "ConfigMode=subscribe but no subscriptions are registered. " +
                    "Either register a subscription URL (Subscribe tab) or switch ConfigMode " +
                    "back to 'generated'/'custom' before connecting.");
            }
            else if (enabledSubs.Count == 0)
            {
                errors.Add(
                    "ConfigMode=subscribe but every subscription is disabled. " +
                    "Enable at least one subscription before connecting.");
            }
            _ = enabledSubsWithServers;
            _ = manualServerCount;
            _ = hasLegacyVlessServer;
        }
        else if (isGenerated)
        {
            var hasActiveServer = !string.IsNullOrWhiteSpace(settings.Vless?.ActiveServer)
                || !string.IsNullOrWhiteSpace(settings.App?.ActiveSubscriptionServer);
            if (manualServerCount == 0 && !hasLegacyVlessServer
                && enabledSubsWithServers.Count == 0 && !hasActiveServer)
            {
                errors.Add(
                    "ConfigMode=generated but no VLESS server is configured. " +
                    "Add a server in the Servers tab or switch to subscribe mode.");
            }
        }

        return new ValidationResult { Errors = errors, Warnings = warnings };
    }

    public static ValidationResult ValidateConfig(SingBoxConfig config, AppSettings? settings = null)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        if (config.Outbounds == null)
        {
            if (string.Equals(settings?.App?.ConfigMode, "custom", StringComparison.OrdinalIgnoreCase))
                ValidateCustomModeProxyOutbound(config, errors);
            else
                errors.Add("[LeakProtection] config has no outbounds; traffic routing cannot be validated.");
            return new ValidationResult { Errors = errors, Warnings = warnings };
        }

        if (settings != null)
            ValidateOutboundServersScopeAware(config, settings, errors, warnings);

        ValidateDnsStrategyAndInbounds(config, errors);
        WarnAboutProxyProcessDnsPaths(config, warnings);
        WarnAboutRealityWithoutFlow(config, warnings);
        WarnAboutFullTunnelAndRoutingMode(config, settings, warnings);
        ValidateRequiredOutbounds(config, settings, warnings, errors);
        ValidateProxyOutbounds(config, errors);

        if (SuperStrictPolicy.IsEnabled(settings))
            ValidateSuperStrictGenerated(config, errors);

        return new ValidationResult { Errors = errors, Warnings = warnings };
    }

    private static void ValidateDnsStrategyAndInbounds(SingBoxConfig config, List<string> errors)
    {
        var dualStackDns = config.Dns.Strategy is "prefer_ipv4" or "prefer_ipv6";
        if (!dualStackDns && config.Dns.Strategy != "ipv4_only")
            errors.Add($"Unsupported dns.strategy '{config.Dns.Strategy}'");

        var hasTun = false;
        foreach (var inbound in config.Inbounds)
        {
            if (inbound.StrictRoute)
                errors.Add($"inbound '{inbound.Tag}': strict_route must be false to avoid dual stack errors");

            if (inbound.Address == null || inbound.Address.Count == 0)
                errors.Add($"inbound '{inbound.Tag}': address is missing");

            if (inbound.Type != "tun") continue;
            hasTun = true;
            if (dualStackDns && (inbound.Address == null ||
                !inbound.Address.Any(address => IsTunAddress(address, AddressFamily.InterNetwork, 32)) ||
                !inbound.Address.Any(address => IsTunAddress(address, AddressFamily.InterNetworkV6, 128)) ||
                inbound.Mtu < TunSettings.MinimumIpv6Mtu))
                errors.Add($"inbound '{inbound.Tag}': dns.strategy '{config.Dns.Strategy}' requires a dual-stack TUN with IPv6 MTU");
        }

        if (dualStackDns && !hasTun)
            errors.Add($"dns.strategy '{config.Dns.Strategy}' requires a dual-stack TUN");
    }

    private static bool IsTunAddress(string? address, AddressFamily family, int maxPrefix)
    {
        if (string.IsNullOrEmpty(address)) return false;
        var slash = address.IndexOf('/');
        return slash > 0 && IPAddress.TryParse(address.AsSpan(0, slash), out var host) &&
            host.AddressFamily == family && !host.IsIPv4MappedToIPv6 &&
            !IPAddress.IsLoopback(host) && !host.Equals(IPAddress.Any) && !host.Equals(IPAddress.IPv6Any) &&
            int.TryParse(address.AsSpan(slash + 1), out var prefix) && prefix >= 0 && prefix <= maxPrefix;
    }

    private static void WarnAboutProxyProcessDnsPaths(SingBoxConfig config, List<string> warnings)
    {
        var processesInRouteRules = config.Route.Rules
            .Where(r => r.ProcessName != null && r.ProcessName.Count > 0
                     && (r.Outbound == "proxy" || r.Outbound == "proxy-udp"))
            .SelectMany(r => r.ProcessName!)
            .Distinct()
            .ToList();

        var processesInDnsRules = config.Dns.Rules
            .Where(r => (r.Server == "vpn-dns" || r.Server == "local-dns") && r.Action == "route")
            .Where(r => r.ProcessName != null)
            .SelectMany(r => r.ProcessName!)
            .Distinct()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var proc in processesInRouteRules)
        {
            if (!processesInDnsRules.Contains(proc))
                warnings.Add($"Process '{proc}' is routed through proxy but has no DNS rule — DNS may leak");
        }

        foreach (var proc in config.Dns.Rules
                     .Where(r => r.Server == "local-dns" && r.Action == "route" && r.ProcessName != null)
                     .SelectMany(r => r.ProcessName!)
                     .Where(p => processesInRouteRules.Contains(p))
                     .Distinct())
            warnings.Add($"Process '{proc}' resolves DNS via local DoH (smart mode) — its DNS path " +
                         "leaves the tunnel (encrypted, but the resolver sees your real IP)");
    }

    private static void WarnAboutRealityWithoutFlow(SingBoxConfig config, List<string> warnings)
    {
        foreach (var o in config.Outbounds)
        {
            if ((o.Type ?? string.Empty).Equals("vless", StringComparison.OrdinalIgnoreCase)
                && o.Tls?.Reality?.Enabled == true
                && string.IsNullOrEmpty(o.Flow))
                warnings.Add($"VLESS+Reality outbound '{o.Tag}' has no flow — if the server expects " +
                             "xtls-rprx-vision the handshake will fail; verify the share-link includes &flow=");
        }
    }

    private static void WarnAboutFullTunnelAndRoutingMode(
        SingBoxConfig config, AppSettings? settings, List<string> warnings)
    {
        var isFullTunnel = config.Route.Final == "proxy";
        if (isFullTunnel)
        {
            if (config.Dns.Final != "vpn-dns")
                warnings.Add("Full tunnel mode: DNS final is not 'vpn-dns' — DNS may bypass VPN");
        }

        if (settings != null
            && !string.Equals(settings.App.ConfigMode, "custom", StringComparison.OrdinalIgnoreCase))
        {
            var isSuperStrict = SuperStrictPolicy.IsEnabled(settings);
            var routingMode = SuperStrictPolicy.EffectiveRoutingMode(settings).Trim().ToLowerInvariant();
            var isFull = isSuperStrict || routingMode == "full";
            var isExclude = !isSuperStrict && string.Equals(settings.App.RoutingAppsMode, "exclude",
                StringComparison.OrdinalIgnoreCase);
            var expectedFinal = (isFull || isExclude) ? "proxy" : "direct";
            if (config.Route.Final != expectedFinal)
                warnings.Add(
                    $"route.final is '{config.Route.Final}' but mode " +
                    $"({routingMode}/{(isExclude ? "exclude" : "include")}) expects " +
                    $"'{expectedFinal}' — possible routing inversion (traffic/DNS may leak)");
        }
    }

    private static void ValidateRequiredOutbounds(
        SingBoxConfig config, AppSettings? settings, List<string> warnings, List<string> errors)
    {
        var hasProxy = config.Outbounds.Any(o => o.Tag == "proxy")
            || (config.Endpoints?.Any(e => e.Tag == "proxy") ?? false);
        if (!hasProxy)
            errors.Add("No 'proxy' outbound defined");

        if (!SuperStrictPolicy.IsEnabled(settings))
        {
            if (!config.Outbounds.Any(o => o.Tag == "direct"))
                errors.Add("No 'direct' outbound defined");
        }

        var hasDnsHijack = config.Route.Rules.Any(r => r.Action == "hijack-dns");
        if (!hasDnsHijack)
            warnings.Add("No 'hijack-dns' route rule — DNS traffic may not be handled correctly");
    }

    private static void ValidateProxyOutbounds(SingBoxConfig config, List<string> errors)
    {
        foreach (var proxyTag in new[] { "proxy", "proxy-udp" })
        {
            var proxyOutbound = config.Outbounds.FirstOrDefault(o => o.Tag == proxyTag);
            if (proxyOutbound == null) continue;

            ValidateProxyOutbound(proxyOutbound, config, errors, proxyTag);
        }

        var proxyEndpoint = config.Endpoints?.FirstOrDefault(e => e.Tag == "proxy");
        if (proxyEndpoint != null)
            ValidateProxyEndpoint(proxyEndpoint, errors);
    }

    private static void ValidateProxyEndpoint(SingBoxEndpoint ep, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(ep.PrivateKey))
            errors.Add("AWG 'proxy' endpoint: private_key is empty");
        if (ep.Address == null || ep.Address.Count == 0 || ep.Address.All(string.IsNullOrWhiteSpace))
            errors.Add("AWG 'proxy' endpoint: no local tunnel address");
        if (ep.Peers == null || ep.Peers.Count == 0)
        {
            errors.Add("AWG 'proxy' endpoint: no peers (nothing to route through)");
            return;
        }
        for (var i = 0; i < ep.Peers.Count; i++)
        {
            var p = ep.Peers[i];
            if (string.IsNullOrWhiteSpace(p.PublicKey))
                errors.Add($"AWG 'proxy' endpoint peer[{i}]: public_key is empty");
            if (string.IsNullOrWhiteSpace(p.Address))
                errors.Add($"AWG 'proxy' endpoint peer[{i}]: endpoint address is empty (can't dial the server)");
            if (p.Port <= 0 || p.Port > 65535)
                errors.Add($"AWG 'proxy' endpoint peer[{i}]: invalid port {p.Port}");
        }
    }

    private static void ValidateProxyOutbound(
        SingBoxOutbound outbound,
        SingBoxConfig config,
        List<string> errors,
        string proxyTag, int depth = 0)
    {
        if (outbound.Type is "urltest" or "selector")
        {
            if (depth > 1)
            {
                errors.Add("Invalid nested proxy group");
                return;
            }
            if (outbound.Outbounds == null || outbound.Outbounds.Count < 2)
                errors.Add($"urltest outbound '{proxyTag}': must have at least 2 child outbounds");

            var outboundTags = config.Outbounds.Select(o => o.Tag).ToHashSet();
            foreach (var childTag in outbound.Outbounds ?? new())
            {
                if (!outboundTags.Contains(childTag))
                {
                    errors.Add($"urltest '{proxyTag}' references non-existent outbound '{childTag}'");
                    continue;
                }
                var child = config.Outbounds.First(o => o.Tag == childTag);
                if (child.Type is "direct" or "block" or "dns")
                    errors.Add("Proxy group contains a non-VPN outbound");
                else
                    ValidateProxyOutbound(child, config, errors, childTag, depth + 1);
            }
            return;
        }

        ValidateConcreteOutbound(outbound, errors);
    }

    private static void ValidateConcreteOutbound(SingBoxOutbound o, List<string> errors)
    {
        var type = (o.Type ?? string.Empty).ToLowerInvariant();
        switch (type)
        {
            case "vless":
                ValidateVlessOutbound(o, errors);
                break;
            case "vmess":
                ValidateVmessOutbound(o, errors);
                break;
            case "hysteria2":
                ValidateHysteria2Outbound(o, errors);
                break;
            case "tuic":
                ValidateTuicOutbound(o, errors);
                break;
            case "shadowsocks":
                ValidateShadowsocksOutbound(o, errors);
                break;
            case "mieru":
                if (string.IsNullOrWhiteSpace(o.Server) || string.IsNullOrWhiteSpace(o.Username) ||
                    string.IsNullOrWhiteSpace(o.Password) || o.MieruPortBindings is not { Count: 1 } bindings ||
                    bindings[0].Port is < 1 or > 65535 || bindings[0].Transport is not ("tcp" or "udp"))
                    errors.Add("Mieru outbound requires an endpoint, credentials and a port binding");
                break;
            case "trusttunnel":
                if (string.IsNullOrWhiteSpace(o.Server) || o.ServerPort is null or < 1 or > 65535 ||
                    string.IsNullOrWhiteSpace(o.Username) || string.IsNullOrWhiteSpace(o.Password) ||
                    o.Tls is not { Enabled: true, Insecure: false })
                    errors.Add("TrustTunnel outbound requires an endpoint, credentials and verified TLS");
                break;
            default:
                if (string.IsNullOrWhiteSpace(o.Server))
                    errors.Add($"{o.Type} outbound '{o.Tag}': server is empty");
                if (o.ServerPort is null or <= 0)
                    errors.Add($"{o.Type} outbound '{o.Tag}': server_port is invalid");
                break;
        }
    }

    private static void ValidateVlessOutbound(SingBoxOutbound vless, List<string> errors)
    {
        var label = $"VLESS outbound '{vless.Tag}'";
        if (string.IsNullOrWhiteSpace(vless.Server))
            errors.Add($"{label}: server is empty");
        if (string.IsNullOrWhiteSpace(vless.Uuid))
            errors.Add($"{label}: uuid is empty");
        if (vless.ServerPort is null or <= 0)
            errors.Add($"{label}: server_port is invalid");
        if (vless.Tls?.Reality?.Enabled == true
            && !VlessUriParser.IsValidRealityPublicKey(vless.Tls.Reality.PublicKey))
            errors.Add($"{label}: reality public_key is missing or not a 32-byte base64url key");
    }

    private static void ValidateVmessOutbound(SingBoxOutbound vmess, List<string> errors)
    {
        var label = $"VMess outbound '{vmess.Tag}'";
        if (string.IsNullOrWhiteSpace(vmess.Server))
            errors.Add($"{label}: server is empty");
        if (!Guid.TryParse(vmess.Uuid, out _))
            errors.Add($"{label}: uuid is invalid");
        if (vmess.ServerPort is null or <= 0 or > 65535)
            errors.Add($"{label}: server_port is invalid");
        if (vmess.AlterId is int alterId && alterId != 0)
            errors.Add($"{label}: alter_id must be 0 (AEAD only)");
        if (!VmessUriParser.TryNormalizeAeadSecurity(vmess.VmessSecurity, out _))
            errors.Add($"{label}: security must be an AEAD cipher");
    }

    private static void ValidateHysteria2Outbound(SingBoxOutbound hy2, List<string> errors)
    {
        var label = $"Hysteria2 outbound '{hy2.Tag}'";
        if (string.IsNullOrWhiteSpace(hy2.Server))
            errors.Add($"{label}: server is empty");
        if (string.IsNullOrWhiteSpace(hy2.Password))
            errors.Add($"{label}: password is empty");
        if (hy2.ServerPort is null or <= 0)
            errors.Add($"{label}: server_port is invalid");
    }

    private static void ValidateTuicOutbound(SingBoxOutbound tuic, List<string> errors)
    {
        var label = $"TUIC outbound '{tuic.Tag}'";
        if (string.IsNullOrWhiteSpace(tuic.Server))
            errors.Add($"{label}: server is empty");
        if (string.IsNullOrWhiteSpace(tuic.Uuid))
            errors.Add($"{label}: uuid is empty");
        if (tuic.ServerPort is null or <= 0)
            errors.Add($"{label}: server_port is invalid");
    }

    private static void ValidateShadowsocksOutbound(SingBoxOutbound ss, List<string> errors)
    {
        var label = $"Shadowsocks outbound '{ss.Tag}'";
        if (string.IsNullOrWhiteSpace(ss.Server))
            errors.Add($"{label}: server is empty");
        if (string.IsNullOrWhiteSpace(ss.Method))
            errors.Add($"{label}: method (cipher) is empty");
        if (string.IsNullOrWhiteSpace(ss.Password))
            errors.Add($"{label}: password is empty");
        else if (!string.IsNullOrWhiteSpace(ss.Method)
                 && ss.Method!.StartsWith("2022-blake3-", StringComparison.OrdinalIgnoreCase)
                 && !IsValidSs2022Key(ss.Method, ss.Password))
            errors.Add($"{label}: SS2022 key for '{ss.Method}' is not valid base64 of the required length");
        if (ss.ServerPort is null or <= 0)
            errors.Add($"{label}: server_port is invalid");
    }

    internal static bool IsValidSs2022Key(string method, string? password)
    {
        if (string.IsNullOrEmpty(password)) return false;
        var need = method.Contains("aes-128", StringComparison.OrdinalIgnoreCase) ? 16 : 32;
        var parts = password!.Split(':');
        foreach (var part in parts)
        {
            if (string.IsNullOrEmpty(part)) return false;
            if (!VlessUriParser.TryDecodeBase64Url(part, out var raw) || raw.Length != need)
                return false;
        }
        return true;
    }

    private static void ValidateOutboundServersScopeAware(
        SingBoxConfig config, AppSettings settings,
        List<string> errors, List<string> warnings)
    {
        if (config == null)
            return;

        var configMode = (settings.App?.ConfigMode ?? "generated").Trim();
        var isCustom = configMode.Equals("custom", StringComparison.OrdinalIgnoreCase);

        if (isCustom)
        {
            ValidateCustomModeProxyOutbound(config, errors);
            return;
        }

        var allowed = BuildScopedAllowedServers(settings, out var hasEnabledSubsWithServers);

        if (config.Outbounds != null)
        {
            foreach (var ob in config.Outbounds)
            {
                if (!IsProxyLikeOutbound(ob))
                    continue;

                var server = ob.Server?.Trim();
                if (string.IsNullOrEmpty(server))
                    continue;

                if (IsLoopbackServer(server))
                    continue;

                var port = ob.ServerPort ?? 0;
                var uuid = ob.Uuid?.Trim() ?? string.Empty;

                if (!IsAllowed(allowed, server, port, uuid))
                {
                    if (hasEnabledSubsWithServers)
                    {
                        errors.Add(
                            $"[LeakProtection] Outbound '{ob.Tag}' points to " +
                            $"{server}:{port} which is not in the active subscription " +
                            $"scope (subscription={true}). Possible legacy vless.servers " +
                            $"leak — placeholder entries are shadowing live subscription " +
                            $"servers. Review config.yaml app.subscriptions[*].servers " +
                            $"and remove stale vless.servers entries.");
                    }
                    else
                    {
                        warnings.Add(
                            $"[LeakProtection] Outbound '{ob.Tag}' points to " +
                            $"{server}:{port} which is not in your VLESS server list. " +
                            $"Possible leak from stale configuration or placeholder.");
                    }
                }
            }
        }

        if (config.Endpoints != null)
        {
            foreach (var ep in config.Endpoints)
            {
                if (ep?.Peers == null)
                    continue;

                foreach (var p in ep.Peers)
                {
                    if (p == null)
                        continue;

                    var server = p.Address?.Trim();
                    if (string.IsNullOrEmpty(server))
                        continue;

                    if (IsLoopbackServer(server))
                        continue;

                    var port = p.Port;

                    if (!IsAllowed(allowed, server, port, string.Empty))
                    {
                        if (hasEnabledSubsWithServers)
                        {
                            errors.Add(
                                $"[LeakProtection] AWG endpoint '{ep.Tag}' peer points to " +
                                $"{server}:{port} which is not in the active subscription " +
                                $"scope (subscription={true}). Possible legacy vless.servers " +
                                $"leak — placeholder entries are shadowing live subscription " +
                                $"servers. Review config.yaml app.subscriptions[*].servers " +
                                $"and remove stale vless.servers entries.");
                        }
                        else
                        {
                            warnings.Add(
                                $"[LeakProtection] AWG endpoint '{ep.Tag}' peer points to " +
                                $"{server}:{port} which is not in your VLESS server list. " +
                                $"Possible leak from stale configuration or placeholder.");
                        }
                    }
                }
            }
        }
    }

    private static void ValidateCustomModeProxyOutbound(
        SingBoxConfig config, List<string> errors)
    {
        var proxy = config.Outbounds?.FirstOrDefault(o =>
            string.Equals(o.Tag, "proxy", StringComparison.OrdinalIgnoreCase));

        if (proxy == null)
        {
            errors.Add(
                "[LeakProtection] config_mode=custom but no 'proxy' outbound " +
                "exists in the pasted JSON. Traffic would route to 'direct' " +
                "silently. Add a proxy outbound or switch ConfigMode.");
            return;
        }

        var type = (proxy.Type ?? string.Empty).ToLowerInvariant();
        if (type == "selector" || type == "urltest")
            return;

        if (string.IsNullOrWhiteSpace(proxy.Server))
            errors.Add(
                "[LeakProtection] config_mode=custom: proxy outbound has an " +
                "empty 'server' field. Traffic would fail-to-direct silently.");
        if ((proxy.ServerPort ?? 0) <= 0)
            errors.Add(
                "[LeakProtection] config_mode=custom: proxy outbound has an " +
                "invalid 'server_port' (must be > 0).");
    }

    private static bool IsProxyLikeOutbound(SingBoxOutbound ob)
    {
        var type = (ob.Type ?? string.Empty).ToLowerInvariant();
        if (type == "direct" || type == "block" || type == "dns"
            || type == "selector" || type == "urltest")
            return false;

        if (string.Equals(ob.Tag, "dns-direct", StringComparison.OrdinalIgnoreCase))
            return false;

        return true;
    }

    private static bool IsLoopbackServer(string? server)
    {
        if (string.IsNullOrWhiteSpace(server))
            return false;

        var s = server.Trim();
        if (s.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            return true;

        return System.Net.IPAddress.TryParse(s, out var ip)
            && System.Net.IPAddress.IsLoopback(ip);
    }

    private static bool IsAllowed(
        List<VlessServerEntry> allowed, string server, int port, string uuid)
    {
        if (allowed.Count == 0)
            return false;

        foreach (var entry in allowed)
        {
            var entryServer = entry?.Server?.Trim();
            if (string.IsNullOrEmpty(entryServer))
                continue;

            if (!string.Equals(entryServer, server, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(DualStackRoutes.Alternate(entry!)?.Server, server, StringComparison.OrdinalIgnoreCase))
                continue;

            if (entry!.Port != port && port > 0 && entry.Port > 0)
                continue;

            var entryUuid = entry.Uuid?.Trim() ?? string.Empty;
            if (!string.IsNullOrEmpty(entryUuid)
                && !string.IsNullOrEmpty(uuid)
                && !string.Equals(entryUuid, uuid, StringComparison.OrdinalIgnoreCase))
                continue;

            return true;
        }

        return false;
    }

    internal static List<VlessServerEntry> BuildScopedAllowedServers(
        AppSettings settings, out bool hasEnabledSubsWithServers)
    {
        var subscriptionServers = new List<VlessServerEntry>();

        var subs = settings.App?.Subscriptions;
        if (subs != null)
        {
            foreach (var sub in subs)
            {
                if (sub == null || !sub.Enabled) continue;
                if (sub.Servers == null) continue;
                foreach (var s in sub.Servers)
                {
                    if (s != null && !string.IsNullOrWhiteSpace(s.Server))
                        subscriptionServers.Add(s);
                }
            }
        }

        var cached = settings.App?.SubscriptionServers;
        if (cached != null)
        {
            foreach (var s in cached)
            {
                if (s != null && !string.IsNullOrWhiteSpace(s.Server))
                    subscriptionServers.Add(s);
            }
        }

        hasEnabledSubsWithServers = subscriptionServers.Count > 0;

        var configMode = (settings.App?.ConfigMode ?? "generated").Trim();
        var isGenerated = configMode.Equals("generated", StringComparison.OrdinalIgnoreCase);

        if (hasEnabledSubsWithServers && !isGenerated)
            return subscriptionServers;

        if (hasEnabledSubsWithServers && isGenerated)
        {
            var union = new List<VlessServerEntry>(subscriptionServers);
            var manualForUnion = settings.Vless?.Servers;
            if (manualForUnion != null)
            {
                foreach (var s in manualForUnion)
                {
                    if (s == null || string.IsNullOrWhiteSpace(s.Server)) continue;
                    if (VlessServersResolver.IsPlaceholderEntry(s)) continue;
                    union.Add(s);
                }
            }
            return union;
        }

        var legacy = new List<VlessServerEntry>();

        var manual = settings.Vless?.Servers;
        if (manual != null)
        {
            foreach (var s in manual)
            {
                if (s != null && !string.IsNullOrWhiteSpace(s.Server))
                    legacy.Add(s);
            }
        }

        var legacyServer = settings.Vless?.Server;
        if (!string.IsNullOrWhiteSpace(legacyServer))
        {
            legacy.Add(new VlessServerEntry
            {
                Server = legacyServer!.Trim(),
                Port = settings.Vless?.Port ?? 0,
                Uuid = settings.Vless?.Uuid ?? string.Empty,
            });
        }

        return legacy;
    }

    private static void ValidateSuperStrictGenerated(SingBoxConfig config, List<string> errors)
    {
        if (config.Outbounds.Any(o => SuperStrictPolicy.IsDirectOutboundType(o.Type)))
            errors.Add("[SuperStrict] direct outbound is forbidden in Super-strict mode");

        if (!string.Equals(config.Route.Final, "proxy", StringComparison.Ordinal))
            errors.Add($"[SuperStrict] route.final must be 'proxy', got '{config.Route.Final}'");

        if (!string.Equals(config.Dns.Final, "vpn-dns", StringComparison.Ordinal))
            errors.Add($"[SuperStrict] dns.final must be 'vpn-dns', got '{config.Dns.Final}'");

        var validProxyTags = config.Outbounds
            .Where(o => !SuperStrictPolicy.IsDirectOutboundType(o.Type) && !SuperStrictPolicy.IsBlockOutboundType(o.Type))
            .Select(o => o.Tag)
            .Concat(config.Endpoints?.Select(e => e.Tag) ?? Enumerable.Empty<string>())
            .ToHashSet(StringComparer.Ordinal);

        foreach (var srv in config.Dns.Servers)
        {
            var type = srv.Type?.Trim().ToLowerInvariant() ?? string.Empty;
            if (type is "local" or "dhcp" or "hosts")
                errors.Add($"[SuperStrict] local/system DNS server '{srv.Tag}' is forbidden");
            else if (type is not ("fakeip" or "rcode") &&
                     (string.IsNullOrWhiteSpace(srv.Detour) || !validProxyTags.Contains(srv.Detour)))
                errors.Add($"[SuperStrict] DNS server '{srv.Tag}' must detour through a verified proxy outbound");
        }

        var hasPrivateReject = false;
        var seenRouteAction = false;
        foreach (var rule in config.Route.Rules)
        {
            var action = rule.Action?.Trim().ToLowerInvariant() ?? string.Empty;
            if (action is "direct" or "bypass" ||
                string.Equals(rule.Outbound, "direct", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(rule.Outbound, "dns-direct", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add("[SuperStrict] direct route rule is forbidden");
            }

            if (rule.IpIsPrivate == true)
            {
                if (action == "reject")
                    hasPrivateReject = true;
                else
                    errors.Add("[SuperStrict] ip_is_private rule must reject, not route");
            }

            if (action == "route")
                seenRouteAction = true;
            else if (action == "reject" && seenRouteAction)
                errors.Add("[SuperStrict] deny (reject) rule appears after an allow (route) rule");
        }

        if (!hasPrivateReject)
            errors.Add("[SuperStrict] missing ip_is_private reject rule (LAN must be blocked)");

        var seenDnsRoute = false;
        foreach (var dr in config.Dns.Rules)
        {
            var action = dr.Action?.Trim().ToLowerInvariant() ?? string.Empty;
            if (action == "route")
                seenDnsRoute = true;
            else if (action == "reject" && seenDnsRoute)
                errors.Add("[SuperStrict] DNS deny (reject) rule appears after a DNS route rule");
        }

        foreach (var inb in config.Inbounds)
        {
            if (!string.Equals(inb.Type, "tun", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var cidr in inb.RouteExcludeAddress ?? Enumerable.Empty<string>())
            {
                if (!SuperStrictPolicy.IsAllowedRouteExcludeInSuperStrict(cidr))
                    errors.Add($"[SuperStrict] TUN route_exclude_address '{cidr}' bypasses strict capture");
            }
        }
    }

    internal static ValidationResult ValidateSuperStrictCustomJson(JsonObject config, AppSettings? settings = null)
    {
        var errors = new List<string>();
        var validProxyTags = new HashSet<string>(StringComparer.Ordinal);

        if (config["outbounds"] is JsonArray outbounds)
        {
            foreach (var node in outbounds)
            {
                if (node is not JsonObject ob) continue;
                var type = StjNodeHelpers.AsString(ob["type"])?.Trim().ToLowerInvariant() ?? string.Empty;
                var tag = StjNodeHelpers.AsString(ob["tag"]) ?? string.Empty;
                if (SuperStrictPolicy.IsDirectOutboundType(type))
                    errors.Add($"[SuperStrict] custom config retains direct outbound '{tag}'");
                else if (!SuperStrictPolicy.IsBlockOutboundType(type) && type != "dns" && !string.IsNullOrWhiteSpace(tag))
                    validProxyTags.Add(tag);
            }
        }

        if (config["endpoints"] is JsonArray endpoints)
        {
            foreach (var node in endpoints)
            {
                if (node is not JsonObject ep) continue;
                var tag = StjNodeHelpers.AsString(ep["tag"]);
                if (!string.IsNullOrWhiteSpace(tag))
                    validProxyTags.Add(tag);
            }
        }

        if (validProxyTags.Count == 0)
            errors.Add("[SuperStrict] custom config has no verified proxy outbound or endpoint");

        if (config["route"] is not JsonObject route)
        {
            errors.Add("[SuperStrict] custom config missing route object");
        }
        else
        {
            var finalTag = StjNodeHelpers.AsString(route["final"]);
            if (string.IsNullOrWhiteSpace(finalTag) || !validProxyTags.Contains(finalTag))
                errors.Add($"[SuperStrict] route.final '{finalTag}' is not a verified proxy outbound");

            var hasPrivateReject = false;
            var hasHijackDns = false;
            var seenRoute = false;
            if (route["rules"] is JsonArray rules)
            {
                foreach (var node in rules)
                {
                    if (node is not JsonObject r) continue;
                    var action = StjNodeHelpers.AsString(r["action"])?.Trim().ToLowerInvariant() ?? string.Empty;
                    var ob = StjNodeHelpers.AsString(r["outbound"]);
                    if (action == "hijack-dns") hasHijackDns = true;
                    if (action is "direct" or "bypass")
                        errors.Add("[SuperStrict] custom config retains direct/bypass route rule");
                    if (r["ip_is_private"] is JsonValue piv && piv.TryGetValue<bool>(out var isPriv) && isPriv)
                    {
                        if (action == "reject") hasPrivateReject = true;
                        else errors.Add("[SuperStrict] custom config ip_is_private rule must reject");
                    }
                    if (action == "route")
                    {
                        seenRoute = true;
                        if (string.IsNullOrWhiteSpace(ob) || !validProxyTags.Contains(ob))
                            errors.Add($"[SuperStrict] custom route targets unverified outbound '{ob}'");
                    }
                    else if (action == "reject" && seenRoute)
                    {
                        errors.Add("[SuperStrict] custom config has reject rule after route rule");
                    }
                }
            }

            if (!hasHijackDns) errors.Add("[SuperStrict] custom config missing hijack-dns rule");
            if (!hasPrivateReject) errors.Add("[SuperStrict] custom config missing ip_is_private reject rule");
        }

        if (config["dns"] is not JsonObject dns)
        {
            errors.Add("[SuperStrict] custom config missing dns object");
        }
        else
        {
            var dnsTags = new HashSet<string>(StringComparer.Ordinal);
            if (dns["servers"] is JsonArray servers)
            {
                foreach (var node in servers)
                {
                    if (node is not JsonObject srv) continue;
                    var tag = StjNodeHelpers.AsString(srv["tag"]) ?? string.Empty;
                    var type = StjNodeHelpers.AsString(srv["type"])?.Trim().ToLowerInvariant() ?? string.Empty;
                    var addr = StjNodeHelpers.AsString(srv["address"])?.Trim().ToLowerInvariant() ?? string.Empty;
                    var detour = StjNodeHelpers.AsString(srv["detour"]);
                    if (type is "local" or "dhcp" or "hosts" || addr is "local" or "dhcp")
                    {
                        errors.Add($"[SuperStrict] custom config retains local DNS server '{tag}'");
                        continue;
                    }
                    var isVirtual = type is "fakeip" or "rcode" || addr == "fakeip" || addr.StartsWith("rcode://", StringComparison.Ordinal);
                    if (!isVirtual && (string.IsNullOrWhiteSpace(detour) || !validProxyTags.Contains(detour)))
                        errors.Add($"[SuperStrict] custom DNS server '{tag}' must detour through a verified proxy outbound");
                    if (!string.IsNullOrWhiteSpace(tag))
                        dnsTags.Add(tag);
                }
            }

            var finalDns = StjNodeHelpers.AsString(dns["final"]);
            if (string.IsNullOrWhiteSpace(finalDns) || !dnsTags.Contains(finalDns))
                errors.Add($"[SuperStrict] custom dns.final '{finalDns}' is not a verified proxy DNS server");
        }

        if (config["inbounds"] is JsonArray inbounds)
        {
            foreach (var node in inbounds)
            {
                if (node is not JsonObject inb) continue;
                if (!string.Equals(StjNodeHelpers.AsString(inb["type"]), "tun", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (inb["route_exclude_address"] is JsonArray excludes)
                {
                    foreach (var ex in excludes)
                    {
                        var cidr = StjNodeHelpers.AsString(ex);
                        if (!SuperStrictPolicy.IsAllowedRouteExcludeInSuperStrict(cidr))
                            errors.Add($"[SuperStrict] custom TUN excludes non-loopback CIDR '{cidr}'");
                    }
                }
            }
        }

        _ = settings;
        return new ValidationResult { Errors = errors };
    }
}

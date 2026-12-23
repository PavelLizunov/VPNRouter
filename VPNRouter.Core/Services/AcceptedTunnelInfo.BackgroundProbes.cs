using System.Text.Json;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

internal sealed partial class AcceptedTunnelInfo
{
    // Fail-closed policy for opt-in direct background HTTPS probes.
    // Even with IP_UNICAST_IF socket binding, OS hostname resolution still passes
    // through Windows Dnscache and sing-box TUN DNS hijacking while a tunnel is up.
    // Only an explicit generated/subscription split/include tunnel with verified
    // direct local DNS and no broad proxy/block rules permits background probes.
    internal static bool SettingsAllowDirectBackgroundProbes(AppSettings? settings)
    {
        if (settings?.App is not { } app) return false;
        if (SuperStrictPolicy.EffectiveDnsLeakLockdown(settings)) return false;
        if (app.StrictDns) return false;
        if (settings.Tun is not { StrictRoute: false }) return false;

        var configMode = app.ConfigMode?.Trim();
        if (!string.Equals(configMode, "generated", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(configMode, "subscribe", StringComparison.OrdinalIgnoreCase))
            return false;

        var routingMode = app.RoutingMode?.Trim();
        if (!string.Equals(routingMode, "split", StringComparison.OrdinalIgnoreCase))
            return false;

        var appsMode = app.RoutingAppsMode?.Trim();
        if (!string.Equals(appsMode, "include", StringComparison.OrdinalIgnoreCase))
            return false;

        if (HasSensitiveProcess(app.RoutingAppsInclude) || HasSensitiveProcess(settings.CustomApps))
            return false;

        if (HasDisallowedCustomRule(app.CustomRules))
            return false;

        return true;
    }

    private static bool EvaluateDirectBackgroundProbes(AppSettings settings, JsonElement root)
    {
        if (!SettingsAllowDirectBackgroundProbes(settings)) return false;
        if (root.ValueKind != JsonValueKind.Object) return false;

        if (!HasPermittedDirectProbeInbounds(root)) return false;
        if (!TryCollectDirectOutbounds(root, out var directOutbounds)) return false;
        if (!TryReadDnsServers(root, out var dns, out var dnsServers)) return false;
        if (!TryReadRoute(root, out var route, out var defaultDomainResolver)) return false;

        if (!route.TryGetProperty("final", out var routeFinalEl) || routeFinalEl.ValueKind != JsonValueKind.String ||
            routeFinalEl.GetString() is not { Length: > 0 } routeFinal || !directOutbounds.Contains(routeFinal))
            return false;

        if (!dns.TryGetProperty("final", out var dnsFinalEl) || dnsFinalEl.ValueKind != JsonValueKind.String ||
            dnsFinalEl.GetString() is not { Length: > 0 } dnsFinal)
            return false;

        if (!IsDirectDnsServer(dnsFinal, dnsServers, directOutbounds, defaultDomainResolver, new HashSet<string>(StringComparer.Ordinal)))
            return false;

        if (!IsDirectDnsServer(defaultDomainResolver, dnsServers, directOutbounds, defaultDomainResolver, new HashSet<string>(StringComparer.Ordinal)))
            return false;

        if (!AreDnsRulesPermitted(dns, dnsServers, directOutbounds, defaultDomainResolver))
            return false;

        if (!AreRouteRulesPermitted(route, directOutbounds))
            return false;

        return true;
    }

    private static bool HasPermittedDirectProbeInbounds(JsonElement root)
    {
        if (!root.TryGetProperty("inbounds", out var inbounds) || inbounds.ValueKind != JsonValueKind.Array ||
            inbounds.GetArrayLength() == 0)
            return false;

        foreach (var inbound in inbounds.EnumerateArray())
        {
            if (inbound.ValueKind != JsonValueKind.Object) return false;
            if (!inbound.TryGetProperty("type", out var typeEl) || typeEl.ValueKind != JsonValueKind.String ||
                !typeEl.ValueEquals("tun"))
                return false;
            if (inbound.TryGetProperty("strict_route", out var strictRoute) &&
                strictRoute.ValueKind != JsonValueKind.False)
                return false;
            if (inbound.TryGetProperty("auto_redirect", out var autoRedirect) &&
                autoRedirect.ValueKind != JsonValueKind.False)
                return false;
        }

        return true;
    }

    private static bool TryCollectDirectOutbounds(JsonElement root, out HashSet<string> directOutbounds)
    {
        directOutbounds = new HashSet<string>(StringComparer.Ordinal);
        if (!root.TryGetProperty("outbounds", out var outbounds) || outbounds.ValueKind != JsonValueKind.Array ||
            outbounds.GetArrayLength() == 0)
            return false;

        var seenTags = new HashSet<string>(StringComparer.Ordinal);
        foreach (var outbound in outbounds.EnumerateArray())
        {
            if (outbound.ValueKind != JsonValueKind.Object) return false;
            if (!outbound.TryGetProperty("tag", out var tagEl) || tagEl.ValueKind != JsonValueKind.String ||
                tagEl.GetString() is not { Length: > 0 } tag)
                return false;
            if (!seenTags.Add(tag)) return false;

            if (!outbound.TryGetProperty("type", out var typeEl) || typeEl.ValueKind != JsonValueKind.String)
                return false;
            if (!typeEl.ValueEquals("direct")) continue;

            if (HasNonNullProperty(outbound, "detour") ||
                HasNonNullProperty(outbound, "override_address") ||
                HasNonNullProperty(outbound, "override_port"))
                return false;

            directOutbounds.Add(tag);
        }

        if (root.TryGetProperty("endpoints", out var endpoints) && endpoints.ValueKind != JsonValueKind.Null)
        {
            if (endpoints.ValueKind != JsonValueKind.Array) return false;
            foreach (var endpoint in endpoints.EnumerateArray())
            {
                if (endpoint.ValueKind != JsonValueKind.Object) return false;
                if (endpoint.TryGetProperty("tag", out var epTagEl) && epTagEl.ValueKind == JsonValueKind.String &&
                    epTagEl.GetString() is { Length: > 0 } epTag && !seenTags.Add(epTag))
                    return false;
            }
        }

        return directOutbounds.Count > 0;
    }

    private static bool TryReadDnsServers(JsonElement root, out JsonElement dns, out Dictionary<string, JsonElement> dnsServers)
    {
        dns = default;
        dnsServers = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (!root.TryGetProperty("dns", out dns) || dns.ValueKind != JsonValueKind.Object)
            return false;

        if (dns.TryGetProperty("strategy", out var strategyEl) && strategyEl.ValueKind != JsonValueKind.Null)
        {
            if (strategyEl.ValueKind != JsonValueKind.String ||
                string.Equals(strategyEl.GetString(), "ipv6_only", StringComparison.OrdinalIgnoreCase))
                return false;
        }

        if (dns.TryGetProperty("fakeip", out var fakeip) && fakeip.ValueKind != JsonValueKind.Null)
        {
            if (fakeip.ValueKind != JsonValueKind.Object) return false;
            if (!fakeip.TryGetProperty("enabled", out var enabled) || enabled.ValueKind != JsonValueKind.False)
                return false;
        }

        if (!dns.TryGetProperty("servers", out var serversEl) || serversEl.ValueKind != JsonValueKind.Array ||
            serversEl.GetArrayLength() == 0)
            return false;

        foreach (var server in serversEl.EnumerateArray())
        {
            if (server.ValueKind != JsonValueKind.Object) return false;
            if (!server.TryGetProperty("tag", out var tagEl) || tagEl.ValueKind != JsonValueKind.String ||
                tagEl.GetString() is not { Length: > 0 } tag)
                return false;
            if (!dnsServers.TryAdd(tag, server)) return false;
        }

        return true;
    }

    private static bool TryReadRoute(JsonElement root, out JsonElement route, out string defaultDomainResolver)
    {
        route = default;
        defaultDomainResolver = string.Empty;
        if (!root.TryGetProperty("route", out route) || route.ValueKind != JsonValueKind.Object)
            return false;

        if (!route.TryGetProperty("auto_detect_interface", out var autoDetect) ||
            autoDetect.ValueKind != JsonValueKind.True)
            return false;

        if (HasNonNullProperty(route, "default_interface") || HasNonNullProperty(route, "default_mark"))
            return false;

        if (!route.TryGetProperty("default_domain_resolver", out var resolverEl) ||
            !TryReadDomainResolverTag(resolverEl, out defaultDomainResolver))
            return false;

        return true;
    }

    private static bool TryReadDomainResolverTag(JsonElement element, out string tag)
    {
        tag = string.Empty;
        if (element.ValueKind == JsonValueKind.String)
        {
            tag = element.GetString() ?? string.Empty;
            return tag.Length > 0;
        }

        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("strategy", out var strategyEl) && strategyEl.ValueKind != JsonValueKind.Null)
            {
                if (strategyEl.ValueKind != JsonValueKind.String ||
                    string.Equals(strategyEl.GetString(), "ipv6_only", StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            if (element.TryGetProperty("server", out var serverEl) && serverEl.ValueKind == JsonValueKind.String)
            {
                tag = serverEl.GetString() ?? string.Empty;
                return tag.Length > 0;
            }
        }

        return false;
    }

    private static bool IsDirectDnsServer(
        string tag,
        IReadOnlyDictionary<string, JsonElement> dnsServers,
        HashSet<string> directOutbounds,
        string defaultDomainResolver,
        HashSet<string> visited)
    {
        // Generated DNS can reference one bootstrap resolver. Reject longer chains.
        if (string.IsNullOrEmpty(tag) || visited.Count >= 2 || !visited.Add(tag))
            return false;

        try
        {
            if (!dnsServers.TryGetValue(tag, out var server))
                return false;

            if (!server.TryGetProperty("type", out var typeEl) || typeEl.ValueKind != JsonValueKind.String ||
                typeEl.GetString() is not { Length: > 0 } type)
                return false;

            bool hasDetour = HasNonNullProperty(server, "detour");
            if (hasDetour)
            {
                if (!server.TryGetProperty("detour", out var detourEl) || detourEl.ValueKind != JsonValueKind.String ||
                    detourEl.GetString() is not { Length: > 0 } detour || !directOutbounds.Contains(detour))
                    return false;
            }

            bool hasDomainResolver = HasNonNullProperty(server, "domain_resolver");
            if (hasDomainResolver)
            {
                if (!server.TryGetProperty("domain_resolver", out var resolverEl) ||
                    !TryReadDomainResolverTag(resolverEl, out var resolverTag) ||
                    !IsDirectDnsServer(resolverTag, dnsServers, directOutbounds, defaultDomainResolver, visited))
                    return false;
            }

            if (type == "local")
                return true;

            if (type is "https" or "tls" or "udp")
            {
                if (!hasDetour) return false;
                if (!server.TryGetProperty("server", out var hostEl) || hostEl.ValueKind != JsonValueKind.String ||
                    hostEl.GetString() is not { Length: > 0 } host)
                    return false;

                if (!hasDomainResolver && !ConfigGenerator.TryParseStrictIp(host, out _))
                {
                    if (!IsDirectDnsServer(defaultDomainResolver, dnsServers, directOutbounds, defaultDomainResolver, visited))
                        return false;
                }

                return true;
            }

            return false;
        }
        finally
        {
            visited.Remove(tag);
        }
    }

    private static bool AreDnsRulesPermitted(
        JsonElement dns,
        IReadOnlyDictionary<string, JsonElement> dnsServers,
        HashSet<string> directOutbounds,
        string defaultDomainResolver)
    {
        if (!dns.TryGetProperty("rules", out var rules) || rules.ValueKind != JsonValueKind.Array)
            return false;

        foreach (var rule in rules.EnumerateArray())
        {
            if (rule.ValueKind != JsonValueKind.Object) return false;
            if (HasNonFalseProperty(rule, "invert")) return false;
            if (HasNonNullProperty(rule, "type")) return false;

            string action = "route";
            if (rule.TryGetProperty("action", out var actionEl) && actionEl.ValueKind != JsonValueKind.Null)
            {
                if (actionEl.ValueKind != JsonValueKind.String || actionEl.GetString() is not { Length: > 0 } actionText)
                    return false;
                action = actionText;
            }

            if (action == "reject")
            {
                if (IsNonAddressDnsQueryTypeReject(rule) || IsGeneratedAdBlockReject(rule))
                    continue;
                return false;
            }

            if (action != "route")
                return false;

            if (!rule.TryGetProperty("server", out var serverEl) || serverEl.ValueKind != JsonValueKind.String ||
                serverEl.GetString() is not { Length: > 0 } serverTag)
                return false;

            if (IsDirectDnsServer(serverTag, dnsServers, directOutbounds, defaultDomainResolver, new HashSet<string>(StringComparer.Ordinal)))
            {
                if (!AllFieldsIn(rule, static name => name is "action" or "server" or "process_name"
                    or "rule_set" or "domain" or "domain_suffix" or "domain_keyword" or "query_type"))
                    return false;
                continue;
            }

            if (!AllFieldsIn(rule, static name => name is "action" or "server" or "process_name"))
                return false;
            if (!HasSafeProcessNameList(rule))
                return false;
        }

        return true;
    }

    private static bool AreRouteRulesPermitted(JsonElement route, HashSet<string> directOutbounds)
    {
        if (!route.TryGetProperty("rules", out var rules) || rules.ValueKind != JsonValueKind.Array)
            return false;

        foreach (var rule in rules.EnumerateArray())
        {
            if (rule.ValueKind != JsonValueKind.Object) return false;
            if (HasNonFalseProperty(rule, "invert")) return false;
            if (HasNonNullProperty(rule, "type")) return false;

            string action = "route";
            if (rule.TryGetProperty("action", out var actionEl) && actionEl.ValueKind != JsonValueKind.Null)
            {
                if (actionEl.ValueKind != JsonValueKind.String || actionEl.GetString() is not { Length: > 0 } actionText)
                    return false;
                action = actionText;
            }

            if (action == "sniff")
            {
                if (!AllFieldsIn(rule, static name => name is "action" or "timeout" or "sniffer"))
                    return false;
                continue;
            }

            if (action == "hijack-dns")
            {
                if (!rule.TryGetProperty("protocol", out var proto) || proto.ValueKind != JsonValueKind.String ||
                    !proto.ValueEquals("dns") ||
                    !AllFieldsIn(rule, static name => name is "action" or "protocol"))
                    return false;
                continue;
            }

            if (action == "reject")
            {
                if (IsGeneratedIcmpTunGuard(rule) || IsGeneratedAdBlockReject(rule) || IsProcessScopedReject(rule))
                    continue;
                return false;
            }

            if (action != "route")
                return false;

            if (!rule.TryGetProperty("outbound", out var outboundEl) || outboundEl.ValueKind != JsonValueKind.String ||
                outboundEl.GetString() is not { Length: > 0 } outbound)
                return false;

            if (directOutbounds.Contains(outbound))
            {
                if (!AllFieldsIn(rule, static name => name is "action" or "outbound" or "inbound" or "protocol"
                    or "process_name" or "network" or "ip_is_private" or "ip_version" or "rule_set"
                    or "domain" or "domain_suffix" or "domain_keyword" or "ip_cidr" or "port" or "port_range"))
                    return false;
                continue;
            }

            if (!AllFieldsIn(rule, static name => name is "action" or "outbound" or "process_name" or "network"))
                return false;
            if (!HasSafeProcessNameList(rule))
                return false;
        }

        return true;
    }

    private static bool IsNonAddressDnsQueryTypeReject(JsonElement rule)
    {
        if (!AllFieldsIn(rule, static name => name is "action" or "query_type"))
            return false;
        if (!rule.TryGetProperty("query_type", out var types) || types.ValueKind != JsonValueKind.Array ||
            types.GetArrayLength() == 0)
            return false;
        foreach (var item in types.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String) return false;
            var qt = item.GetString();
            if (!string.Equals(qt, "HTTPS", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(qt, "SVCB", StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    private static bool IsGeneratedAdBlockReject(JsonElement rule) =>
        ContainsOnlyString(rule, "rule_set", ConfigGenerator.AdBlockRuleSetTag) &&
        AllFieldsIn(rule, static name => name is "action" or "rule_set");

    private static bool IsGeneratedIcmpTunGuard(JsonElement rule)
    {
        if (!AllFieldsIn(rule, static name => name is "action" or "network" or "ip_cidr"))
            return false;
        if (!rule.TryGetProperty("network", out var network) || network.ValueKind != JsonValueKind.String ||
            !network.ValueEquals("icmp"))
            return false;
        if (!rule.TryGetProperty("ip_cidr", out var cidrs) || cidrs.ValueKind != JsonValueKind.Array ||
            cidrs.GetArrayLength() == 0)
            return false;
        foreach (var cidr in cidrs.EnumerateArray())
            if (cidr.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(cidr.GetString()))
                return false;
        return true;
    }

    private static bool IsProcessScopedReject(JsonElement rule) =>
        HasSafeProcessNameList(rule) &&
        AllFieldsIn(rule, static name => name is "action" or "process_name" or "network" or "port" or "protocol");

    private static bool HasSafeProcessNameList(JsonElement rule)
    {
        if (!rule.TryGetProperty("process_name", out var names) || names.ValueKind != JsonValueKind.Array ||
            names.GetArrayLength() == 0)
            return false;
        foreach (var item in names.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || IsProbeOrSystemDnsProcess(item.GetString()))
                return false;
        }
        return true;
    }

    private static bool HasSensitiveProcess(IEnumerable<string>? processes)
    {
        if (processes == null) return false;
        foreach (var name in processes)
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (IsProbeOrSystemDnsProcess(name)) return true;
        }
        return false;
    }

    private static bool IsProbeOrSystemDnsProcess(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return true;
        var trimmed = processName.Trim();
        if (trimmed is "*" or "*.exe") return true;
        var fileName = Path.GetFileName(trimmed.Replace('\\', '/'));
        return IsSensitiveProcessToken(trimmed) || IsSensitiveProcessToken(fileName);
    }

    private static bool IsSensitiveProcessToken(string name) =>
        name.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("svchost", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("system", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("vpnrouter.app.exe", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("vpnrouter.app", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("vpnrouter.exe", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("vpnrouter", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("sing-box.exe", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("sing-box", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("sing-box-lx.exe", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("sing-box-lx", StringComparison.OrdinalIgnoreCase);

    private static bool HasDisallowedCustomRule(IEnumerable<CustomRule>? rules)
    {
        if (rules == null) return false;
        foreach (var rule in rules)
        {
            if (rule == null || !rule.Enabled) continue;
            var action = rule.Action?.Trim();
            if (string.Equals(action, "direct", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.Equals(action, "proxy", StringComparison.OrdinalIgnoreCase))
                return true;

            var type = rule.Type?.Trim();
            if (!string.Equals(type, "process_name", StringComparison.OrdinalIgnoreCase))
                return true;

            var raw = rule.Value?.Trim();
            if (string.IsNullOrEmpty(raw)) return true;
            var tokens = raw.Split(',', StringSplitOptions.TrimEntries);
            foreach (var token in tokens)
                if (IsProbeOrSystemDnsProcess(token)) return true;
        }
        return false;
    }

    private static bool HasNonNullProperty(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null;

    private static bool HasNonFalseProperty(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind is not (JsonValueKind.False or JsonValueKind.Null);

    private static bool AllFieldsIn(JsonElement obj, Func<string, bool> predicate)
    {
        foreach (var property in obj.EnumerateObject())
            if (!predicate(property.Name))
                return false;
        return true;
    }
}

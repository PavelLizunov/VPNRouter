using System.Net;
using System.Text.Json.Nodes;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

public static partial class CustomConfigInjector
{
    private const string SuperStrictRemoteDnsTag = "vpnrouter-ss-dns";

    private static void ApplySuperStrictCustomPolicy(
        JsonObject config,
        AppSettings settings,
        string proxyTag,
        string? adBlockPath,
        Func<string, string, string?> resolveRuleSet)
    {
        var outbounds = config["outbounds"] as JsonArray;
        var endpoints = config["endpoints"] as JsonArray;

        var directTags = new HashSet<string>(StringComparer.Ordinal);
        var blockTags = new HashSet<string>(StringComparer.Ordinal);
        var validProxyTags = new HashSet<string>(StringComparer.Ordinal);

        if (outbounds != null)
        {
            foreach (var node in outbounds)
            {
                if (node is not JsonObject ob) continue;
                var type = StjNodeHelpers.AsString(ob["type"])?.Trim().ToLowerInvariant() ?? string.Empty;
                var tag = StjNodeHelpers.AsString(ob["tag"]);
                if (string.IsNullOrWhiteSpace(tag)) continue;

                if (SuperStrictPolicy.IsDirectOutboundType(type))
                    directTags.Add(tag);
                else if (SuperStrictPolicy.IsBlockOutboundType(type))
                    blockTags.Add(tag);
                else if (type != "dns")
                    validProxyTags.Add(tag);
            }
        }

        if (endpoints != null)
        {
            foreach (var node in endpoints)
            {
                if (node is not JsonObject ep) continue;
                var tag = StjNodeHelpers.AsString(ep["tag"]);
                if (!string.IsNullOrWhiteSpace(tag))
                    validProxyTags.Add(tag);
            }
        }

        // Strip direct/block references from selector/urltest groups and reject direct detours.
        if (outbounds != null)
        {
            foreach (var node in outbounds)
            {
                if (node is not JsonObject ob) continue;
                var type = StjNodeHelpers.AsString(ob["type"])?.Trim().ToLowerInvariant() ?? string.Empty;
                var tag = StjNodeHelpers.AsString(ob["tag"]) ?? string.Empty;

                if (SuperStrictPolicy.IsDirectOutboundType(type) || SuperStrictPolicy.IsBlockOutboundType(type))
                    continue;

                var detour = StjNodeHelpers.AsString(ob["detour"]);
                if (!string.IsNullOrWhiteSpace(detour) && directTags.Contains(detour))
                {
                    throw new InvalidOperationException(
                        $"Super-strict mode rejected custom config: outbound '{tag}' detours through direct outbound '{detour}'.");
                }

                if (type is "selector" or "urltest")
                {
                    if (ob["outbounds"] is not JsonArray groupMembers)
                    {
                        throw new InvalidOperationException(
                            $"Super-strict mode rejected custom config: group '{tag}' has no outbounds.");
                    }

                    for (int i = groupMembers.Count - 1; i >= 0; i--)
                    {
                        var member = StjNodeHelpers.AsString(groupMembers[i]);
                        if (string.IsNullOrWhiteSpace(member) || directTags.Contains(member) || blockTags.Contains(member))
                            groupMembers.RemoveAt(i);
                    }

                    if (groupMembers.Count == 0)
                    {
                        throw new InvalidOperationException(
                            $"Super-strict mode rejected custom config: group '{tag}' has no proxy outbounds after removing direct targets.");
                    }

                    var def = StjNodeHelpers.AsString(ob["default"]);
                    if (!string.IsNullOrWhiteSpace(def) && (directTags.Contains(def) || blockTags.Contains(def)))
                        ob["default"] = StjNodeHelpers.AsString(groupMembers[0]);
                }

                // Underlay outbounds will have hostnames pinned before launch; clear any direct domain_resolver.
                if (string.IsNullOrWhiteSpace(detour) && ob.ContainsKey("domain_resolver"))
                    ob.Remove("domain_resolver");
            }

            // Remove all direct, block, and dns outbounds so no route or DNS server can reach direct egress.
            for (int i = outbounds.Count - 1; i >= 0; i--)
            {
                if (outbounds[i] is not JsonObject ob) continue;
                var type = StjNodeHelpers.AsString(ob["type"])?.Trim().ToLowerInvariant() ?? string.Empty;
                if (SuperStrictPolicy.IsDirectOutboundType(type) ||
                    SuperStrictPolicy.IsBlockOutboundType(type) ||
                    type == "dns")
                {
                    outbounds.RemoveAt(i);
                }
            }
        }

        if (string.IsNullOrWhiteSpace(proxyTag) || !validProxyTags.Contains(proxyTag))
        {
            throw new InvalidOperationException(
                "Super-strict mode rejected custom config: no verified proxy outbound or endpoint is available.");
        }

        var allowIpv6 = settings.Tun.Ipv6Enabled && !settings.App.ForceIpv4Only;

        // Sanitize TUN inbounds: loopback-only excludes, remove package/uid/route capture exclusions.
        var tunAddresses = new List<string>();
        if (config["inbounds"] is JsonArray inbounds)
        {
            foreach (var node in inbounds)
            {
                if (node is not JsonObject inb) continue;
                if (!string.Equals(StjNodeHelpers.AsString(inb["type"]), "tun", StringComparison.OrdinalIgnoreCase))
                    continue;

                var loopbackExcludes = new JsonArray();
                foreach (var cidr in SuperStrictPolicy.LoopbackOnlyRouteExcludeAddress)
                    loopbackExcludes.Add(cidr);
                inb["route_exclude_address"] = loopbackExcludes;
                inb["strict_route"] = false;
                inb["auto_route"] = true;
                inb["interface_name"] = ConfigGenerator.GetTunInterfaceName(settings.Tun);
                inb.Remove("auto_redirect");
                inb.Remove("route_address");
                inb.Remove("route_address_set");
                inb.Remove("include_interface");
                inb.Remove("exclude_interface");
                inb.Remove("include_android_user");
                inb.Remove("exclude_package");
                inb.Remove("include_package");
                inb.Remove("exclude_uid");
                inb.Remove("include_uid");
                inb.Remove("exclude_uid_range");
                inb.Remove("include_uid_range");
                inb.Remove("route_exclude_address_set");

                if (inb["address"] is JsonArray addrArr)
                {
                    foreach (var a in addrArr)
                    {
                        var s = StjNodeHelpers.AsString(a);
                        if (!string.IsNullOrWhiteSpace(s))
                            tunAddresses.Add(s);
                    }
                }
                else if (inb["address"] is JsonValue addrVal)
                {
                    var s = StjNodeHelpers.AsString(addrVal);
                    if (!string.IsNullOrWhiteSpace(s))
                        tunAddresses.Add(s);
                }
            }
        }

        // Sanitize DNS: remove local/dhcp/direct servers and synthesize IP-literal proxy DNS.
        var (finalDnsTag, bootstrapDnsTag) = SanitizeSuperStrictDns(config, validProxyTags, directTags, proxyTag, allowIpv6);

        // Sanitize route rules with strict deny-before-allow ordering.
        var route = config["route"] as JsonObject ?? new JsonObject();
        config["route"] = route;
        if (OperatingSystem.IsLinux())
        {
            route["default_mark"] = SuperStrictPolicy.LinuxTransportMark;
            foreach (var transports in new[] { outbounds, endpoints })
            {
                if (transports == null) continue;
                foreach (var transport in transports.OfType<JsonObject>())
                    transport.Remove("routing_mark");
            }
        }

        var existingRules = route["rules"] as JsonArray ?? new JsonArray();
        var denyRules = new List<JsonObject>();
        var proxyRouteRules = new List<JsonObject>();
        var hasSniff = false;
        JsonObject? sniffRule = null;

        foreach (var item in existingRules)
        {
            if (item is not JsonObject rule) continue;
            var action = StjNodeHelpers.AsString(rule["action"])?.Trim().ToLowerInvariant();
            var outbound = StjNodeHelpers.AsString(rule["outbound"]);

            if (action == "sniff")
            {
                if (!hasSniff)
                {
                    hasSniff = true;
                    sniffRule = rule.DeepClone().AsObject();
                }
                continue;
            }

            if (action is "hijack-dns" or "direct" or "bypass")
                continue;

            if (action == "reject")
            {
                denyRules.Add(rule.DeepClone().AsObject());
                continue;
            }

            if (string.IsNullOrEmpty(action) || action == "route")
            {
                if (string.IsNullOrWhiteSpace(outbound))
                {
                    throw new InvalidOperationException(
                        "Super-strict mode rejected custom config: route rule is missing a verifiable outbound.");
                }
                if (directTags.Contains(outbound))
                    continue;
                if (blockTags.Contains(outbound))
                {
                    var converted = rule.DeepClone().AsObject();
                    converted.Remove("outbound");
                    converted["action"] = "reject";
                    denyRules.Add(converted);
                    continue;
                }
                if (!validProxyTags.Contains(outbound))
                {
                    throw new InvalidOperationException(
                        $"Super-strict mode rejected custom config: route rule references unknown outbound '{outbound}'.");
                }
                if (rule["ip_is_private"] is JsonValue piv && piv.TryGetValue<bool>(out var isPriv) && isPriv)
                    continue;

                var kept = rule.DeepClone().AsObject();
                kept["action"] = "route";
                proxyRouteRules.Add(kept);
                continue;
            }

            throw new InvalidOperationException(
                $"Super-strict mode rejected custom config: unsupported route action '{action}' cannot be verified fail-closed.");
        }

        // Apply AdBlock and user custom block rules into deny lists (fail-closed on missing rule-sets).
        var dnsDenyRules = new List<JsonObject>();
        if (settings.App.BlockAds)
        {
            if (string.IsNullOrWhiteSpace(adBlockPath))
                throw new InvalidOperationException("Super-strict mode requires a readable ad-block rule-set when ad blocking is enabled.");
            var adTag = RegisterAdBlockSet(route, adBlockPath);
            denyRules.Add(new JsonObject { ["rule_set"] = new JsonArray(adTag), ["action"] = "reject" });
            dnsDenyRules.Add(new JsonObject { ["rule_set"] = new JsonArray(adTag), ["action"] = "reject" });
        }

        if (settings.App.CustomRules?.Count > 0)
            AppendSuperStrictUserBlockRules(route, settings.App.CustomRules, resolveRuleSet, denyRules, dnsDenyRules);

        // Explicit denies (including protocol DNS and port 53) precede hijacking.
        // The catch-all private-address guard follows it so TUN DNS still works.
        var rebuiltRouteRules = new JsonArray();
        rebuiltRouteRules.Add(sniffRule ?? new JsonObject { ["action"] = "sniff", ["timeout"] = "300ms" });
        foreach (var deny in denyRules)
            rebuiltRouteRules.Add(deny);
        rebuiltRouteRules.Add(new JsonObject { ["protocol"] = "dns", ["action"] = "hijack-dns" });
        if (tunAddresses.Count > 0)
        {
            var tunArr = new JsonArray();
            foreach (var addr in tunAddresses) tunArr.Add(addr);
            rebuiltRouteRules.Add(new JsonObject
            {
                ["ip_cidr"] = tunArr,
                ["network"] = "icmp",
                ["action"] = "reject",
            });
        }

        rebuiltRouteRules.Add(new JsonObject { ["ip_is_private"] = true, ["action"] = "reject" });
        var mcastArr = new JsonArray();
        foreach (var cidr in SuperStrictPolicy.MulticastBroadcastCidrs) mcastArr.Add(cidr);
        rebuiltRouteRules.Add(new JsonObject { ["ip_cidr"] = mcastArr, ["action"] = "reject" });

        if (!allowIpv6)
            rebuiltRouteRules.Add(new JsonObject { ["ip_version"] = 6, ["action"] = "reject" });

        foreach (var proxyRule in proxyRouteRules)
            rebuiltRouteRules.Add(proxyRule);

        route["rules"] = rebuiltRouteRules;
        route["final"] = proxyTag;
        route["default_domain_resolver"] = bootstrapDnsTag;

        // Prepend DNS block rules after query_type rejections.
        if (dnsDenyRules.Count > 0 && config["dns"] is JsonObject dnsObj && dnsObj["rules"] is JsonArray dnsRules)
        {
            int insertAt = 0;
            while (insertAt < dnsRules.Count && dnsRules[insertAt] is JsonObject dr &&
                   string.Equals(StjNodeHelpers.AsString(dr["action"]), "reject", StringComparison.OrdinalIgnoreCase) &&
                   dr["query_type"] != null)
            {
                insertAt++;
            }
            for (int i = dnsDenyRules.Count - 1; i >= 0; i--)
                dnsRules.Insert(insertAt, dnsDenyRules[i]);
        }

        // Remove any remote rule_set download_detour pointing to direct.
        if (route["rule_set"] is JsonArray ruleSets)
        {
            foreach (var rsNode in ruleSets)
            {
                if (rsNode is not JsonObject rs) continue;
                var dd = StjNodeHelpers.AsString(rs["download_detour"]);
                if (string.Equals(StjNodeHelpers.AsString(rs["type"]), "remote", StringComparison.OrdinalIgnoreCase) &&
                    (string.IsNullOrWhiteSpace(dd) || directTags.Contains(dd)))
                {
                    rs["download_detour"] = proxyTag;
                }
            }
        }

        // Final fail-closed graph verification.
        var validation = LeakProtection.ValidateSuperStrictCustomJson(config, settings);
        if (!validation.IsValid)
        {
            throw new InvalidOperationException(
                "Super-strict custom config verification failed: " + string.Join("; ", validation.Errors));
        }

        _ = finalDnsTag;
    }

    private static (string FinalDnsTag, string BootstrapDnsTag) SanitizeSuperStrictDns(
        JsonObject config,
        HashSet<string> validProxyTags,
        HashSet<string> directTags,
        string proxyTag,
        bool allowIpv6)
    {
        var dns = config["dns"] as JsonObject ?? new JsonObject();
        config["dns"] = dns;

        var servers = dns["servers"] as JsonArray ?? new JsonArray();
        dns["servers"] = servers;

        var keptServers = new List<JsonObject>();
        var keptTags = new HashSet<string>(StringComparer.Ordinal);
        string? existingIpLiteralProxyDns = null;
        string? existingProxyDns = null;

        foreach (var node in servers)
        {
            if (node is not JsonObject srv) continue;
            var tag = StjNodeHelpers.AsString(srv["tag"]);
            var type = StjNodeHelpers.AsString(srv["type"])?.Trim().ToLowerInvariant() ?? string.Empty;
            var addr = StjNodeHelpers.AsString(srv["address"])?.Trim().ToLowerInvariant() ?? string.Empty;
            var detour = StjNodeHelpers.AsString(srv["detour"]);

            if (type is "local" or "dhcp" or "hosts" || addr is "local" or "dhcp")
                continue;
            if (!string.IsNullOrWhiteSpace(detour) && directTags.Contains(detour))
                continue;

            bool isVirtual = type is "fakeip" or "rcode" || addr == "fakeip" || addr.StartsWith("rcode://", StringComparison.Ordinal);
            if (!isVirtual)
            {
                if (string.IsNullOrWhiteSpace(detour) || !validProxyTags.Contains(detour))
                    continue;
            }

            if (string.IsNullOrWhiteSpace(tag))
                continue;

            var clone = srv.DeepClone().AsObject();
            keptServers.Add(clone);
            keptTags.Add(tag);

            if (!isVirtual)
            {
                existingProxyDns ??= tag;
                var serverHost = StjNodeHelpers.AsString(clone["server"]);
                if (!string.IsNullOrWhiteSpace(serverHost) && IPAddress.TryParse(serverHost.Trim(), out _))
                    existingIpLiteralProxyDns ??= tag;
            }
        }

        string bootstrapTag;
        if (existingIpLiteralProxyDns != null)
        {
            bootstrapTag = existingIpLiteralProxyDns;
        }
        else
        {
            bootstrapTag = SuperStrictRemoteDnsTag;
            int suffix = 2;
            while (keptTags.Contains(bootstrapTag))
                bootstrapTag = $"{SuperStrictRemoteDnsTag}-{suffix++}";

            var synth = new JsonObject
            {
                ["tag"] = bootstrapTag,
                ["type"] = "https",
                ["server"] = ConfigGenerator.DefaultVpnBootstrapDohServer,
                ["server_port"] = 443,
                ["path"] = ConfigGenerator.DefaultDirectDohPath,
                ["detour"] = proxyTag,
            };
            keptServers.Add(synth);
            keptTags.Add(bootstrapTag);
            existingProxyDns ??= bootstrapTag;
        }

        // Rewire domain_resolver on surviving hostname-based proxy DNS servers to IP-literal tunnel DNS.
        foreach (var srv in keptServers)
        {
            var tag = StjNodeHelpers.AsString(srv["tag"]);
            var host = StjNodeHelpers.AsString(srv["server"]);
            if (!string.IsNullOrWhiteSpace(host) && IPAddress.TryParse(host.Trim(), out _))
            {
                srv.Remove("domain_resolver");
            }
            else if (!string.Equals(tag, bootstrapTag, StringComparison.Ordinal) &&
                     srv["type"] is JsonValue tv &&
                     StjNodeHelpers.AsString(tv) is not ("fakeip" or "rcode"))
            {
                srv["domain_resolver"] = bootstrapTag;
            }
        }

        var rebuiltServers = new JsonArray();
        foreach (var s in keptServers) rebuiltServers.Add(s);
        dns["servers"] = rebuiltServers;

        var oldFinal = StjNodeHelpers.AsString(dns["final"]);
        var finalTag = !string.IsNullOrWhiteSpace(oldFinal) && keptTags.Contains(oldFinal)
            ? oldFinal
            : existingProxyDns ?? bootstrapTag;
        dns["final"] = finalTag;
        dns["strategy"] = allowIpv6 ? "prefer_ipv4" : "ipv4_only";

        // Sanitize dns.rules: keep reject rules first, drop rules targeting removed servers or direct outbounds.
        var oldRules = dns["rules"] as JsonArray ?? new JsonArray();
        var rejectDnsRules = new List<JsonObject>();
        var routeDnsRules = new List<JsonObject>();

        foreach (var node in oldRules)
        {
            if (node is not JsonObject rule) continue;
            var action = StjNodeHelpers.AsString(rule["action"])?.Trim().ToLowerInvariant();
            if (action == "reject")
            {
                rejectDnsRules.Add(rule.DeepClone().AsObject());
                continue;
            }

            if (rule["outbound"] != null)
                continue;

            var srv = StjNodeHelpers.AsString(rule["server"]);
            if (string.IsNullOrWhiteSpace(srv) || !keptTags.Contains(srv))
                continue;

            routeDnsRules.Add(rule.DeepClone().AsObject());
        }

        var rebuiltRules = new JsonArray();
        rebuiltRules.Add(new JsonObject
        {
            ["query_type"] = new JsonArray("HTTPS", "SVCB"),
            ["action"] = "reject",
        });
        if (!allowIpv6)
        {
            rebuiltRules.Add(new JsonObject
            {
                ["query_type"] = new JsonArray("AAAA"),
                ["action"] = "reject",
            });
        }
        foreach (var r in rejectDnsRules) rebuiltRules.Add(r);
        foreach (var r in routeDnsRules) rebuiltRules.Add(r);
        dns["rules"] = rebuiltRules;

        return (finalTag, bootstrapTag);
    }

    private static void AppendSuperStrictUserBlockRules(
        JsonObject route,
        List<CustomRule> rules,
        Func<string, string, string?> resolveRuleSet,
        List<JsonObject> denyRules,
        List<JsonObject> dnsDenyRules)
    {
        var ruleSets = (route["rule_set"] ??= new JsonArray()).AsArray();
        var available = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var existing in ruleSets.OfType<JsonObject>())
        {
            var tag = StjNodeHelpers.AsString(existing["tag"]);
            if (!string.IsNullOrWhiteSpace(tag))
                available[tag] = true;
        }

        bool Register(string type, string tag)
        {
            if (available.TryGetValue(tag, out var found))
                return found;
            var filename = tag + ".srs";
            var upstreamFile = filename["user-".Length..];
            var url = $"https://raw.githubusercontent.com/SagerNet/sing-{type.ToLowerInvariant()}/rule-set/{upstreamFile}";
            var path = resolveRuleSet(url, filename);
            found = !string.IsNullOrEmpty(path);
            available.Add(tag, found);
            if (found)
            {
                ruleSets.Add(new JsonObject
                {
                    ["type"] = "local",
                    ["tag"] = tag,
                    ["format"] = "binary",
                    ["path"] = path,
                });
            }
            return found;
        }

        foreach (var rule in rules)
        {
            if (!rule.Enabled) continue;
            if (!string.Equals(rule.Action?.Trim(), "block", StringComparison.OrdinalIgnoreCase))
                continue;

            var built = ConfigGenerator.BuildCustomRouteRule(rule)
                ?? throw new InvalidOperationException("Invalid enabled custom block rule in Super-strict mode.");

            if (built.RuleSet is { } requested)
            {
                var registered = new List<string>();
                foreach (var tag in requested)
                {
                    if (Register(rule.Type, tag))
                        registered.Add(tag);
                    else
                        throw new InvalidOperationException($"Custom block rule requires unavailable rule-set '{tag}'.");
                }
                built.RuleSet = registered;
            }

            var jsonRule = new JsonObject { ["action"] = "reject" };
            if (built.Domain != null) jsonRule["domain"] = ToJsonArray(built.Domain);
            if (built.DomainSuffix != null) jsonRule["domain_suffix"] = ToJsonArray(built.DomainSuffix);
            if (built.DomainKeyword != null) jsonRule["domain_keyword"] = ToJsonArray(built.DomainKeyword);
            if (built.IpCidr != null) jsonRule["ip_cidr"] = ToJsonArray(built.IpCidr);
            if (built.Port != null) jsonRule["port"] = ToJsonIntArray(built.Port);
            if (built.PortRange != null) jsonRule["port_range"] = ToJsonArray(built.PortRange);
            if (built.Network != null) jsonRule["network"] = built.Network;
            if (built.ProcessName != null) jsonRule["process_name"] = ToJsonArray(built.ProcessName);
            if (built.RuleSet != null) jsonRule["rule_set"] = ToJsonArray(built.RuleSet);
            denyRules.Add(jsonRule);

            var normType = (rule.Type ?? "domain_suffix").Trim().ToLowerInvariant();
            if (normType is "domain" or "domain_suffix" or "domain_keyword" or "geosite")
            {
                var dnsRule = new JsonObject { ["action"] = "reject" };
                if (built.Domain != null) dnsRule["domain"] = ToJsonArray(built.Domain);
                if (built.DomainSuffix != null) dnsRule["domain_suffix"] = ToJsonArray(built.DomainSuffix);
                if (built.DomainKeyword != null) dnsRule["domain_keyword"] = ToJsonArray(built.DomainKeyword);
                if (built.RuleSet != null) dnsRule["rule_set"] = ToJsonArray(built.RuleSet);
                dnsDenyRules.Add(dnsRule);
            }
        }
    }

    private static JsonArray ToJsonArray(IEnumerable<string> values)
    {
        var arr = new JsonArray();
        foreach (var v in values) arr.Add(v);
        return arr;
    }

    private static JsonArray ToJsonIntArray(IEnumerable<int> values)
    {
        var arr = new JsonArray();
        foreach (var v in values) arr.Add(v);
        return arr;
    }
}

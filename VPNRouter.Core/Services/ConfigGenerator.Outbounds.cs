using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

public static partial class ConfigGenerator
{
    internal static IReadOnlyList<SingBoxOutbound> BuildDnsttProxyPair(VlessServerEntry server)
    {
        if (!SingBoxFeatures.DnsttAvailable || server.Dnstt is not { } profile ||
            !string.Equals(server.Protocol, "dnstt", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("DNSTT requires a compatible core and a complete profile.");

        return
        [
            new() { Type = "dnstt", Tag = "dnstt-transport", Server = server.Server, ServerPort = server.Port,
                DnsttDomain = profile.Domain, DnsttPublicKey = profile.NoiseKey },
            new() { Type = "ssh", Tag = "proxy", Server = "127.0.0.1", ServerPort = 22054,
                Detour = "dnstt-transport", SshUser = "vpnctldnstt", SshHostKey = [profile.SshHostKey],
                SshPrivateKey = profile.SshPrivateKey.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList(),
                SourceServer = server },
        ];
    }

    private static List<SingBoxOutbound> BuildOutbounds(AppSettings settings, out bool hasUdpProxy,
        out List<SingBoxEndpoint>? endpoints,
        out bool proxyIsUdpNativeOutbound,
        Func<VlessServerEntry, bool>? isServerAlive = null)
    {
        endpoints = null;
        proxyIsUdpNativeOutbound = false;
        var servers = VlessServersResolver.GetActiveServers(settings);
        var hasRequestedChain = servers.Any(s => !string.IsNullOrEmpty(s.DetourVia));

        servers = FilterUnavailableServers(servers);

        if (settings.Vless.AutoSelectBestServer && servers.Count > 1 && !hasRequestedChain)
            servers = NarrowByServerHealth(servers);

        if (servers.Count == 0)
        {
            if (SubscriptionServerPreference.For(settings.App) != null)
                throw new InvalidOperationException(Localization.Strings.SmpSelectionUnavailable);
            throw new InvalidOperationException(
                "ConfigGenerator: no active VLESS servers — refusing to generate sing-box config " +
                "with route rules pointing at a missing 'proxy' outbound. " +
                "Caller must populate settings.Vless.Servers (via VlessServersResolver.Resolve) " +
                "before calling Generate(). " +
                "See plans/vpnrouter-v2.28-flow-mismatch.md for context.");
        }

        var chainedTargets = servers.Where(s => !string.IsNullOrEmpty(s.DetourVia)).ToList();
        if (hasRequestedChain && chainedTargets.Count == 0)
        {
            throw new InvalidOperationException(
                "ConfigGenerator: the selected chained target is unavailable on this build — refusing a direct fallback.");
        }

        var isSuperStrict = SuperStrictPolicy.IsEnabled(settings);

        if (chainedTargets.Count > 0)
        {
            var chainedOutbounds = BuildChainedOutbounds(servers, chainedTargets, isSuperStrict);
            hasUdpProxy = false;
            endpoints = null;
            proxyIsUdpNativeOutbound = false;
            return chainedOutbounds;
        }

        // A TurnRelay row is a hop only. It never joins a normal proxy pool, and a
        // selection that resolves to nothing else fails closed instead of dialing it.
        servers = servers.Where(server => !server.IsTurnRelay).ToList();
        if (servers.Count == 0)
            throw new InvalidOperationException(
                "ConfigGenerator: the selected TurnRelay row is a chain entry only — select a VLESS target that detours through it.");

        if (servers.Any(server => server.Dnstt != null || string.Equals(server.Protocol, "dnstt", StringComparison.OrdinalIgnoreCase)))
        {
            if (servers.Count != 1)
                throw new InvalidOperationException("DNSTT requires one explicitly selected profile.");
            hasUdpProxy = false;
            endpoints = null;
            return FinalizeOutbounds([.. BuildDnsttProxyPair(servers[0])], isSuperStrict);
        }

        var awgActiveEntry = PickActiveServer(servers, settings.Vless.ActiveServer, fallbackToFirstOnMiss: true);
        var awgActive = awgActiveEntry != null && IsAwg(awgActiveEntry) ? awgActiveEntry : null;
        if (awgActive != null)
        {
            endpoints = new List<SingBoxEndpoint> { BuildAmneziaWgEndpoint(awgActive, "proxy") };
            hasUdpProxy = false;
            return FinalizeOutbounds(new List<SingBoxOutbound>(), isSuperStrict);
        }

        servers = servers.Where(s => !IsAwg(s)).ToList();

        var outbounds = new List<SingBoxOutbound>();

        var udpSibling = FindNaiveUdpSibling(servers, settings.Vless.Servers, isServerAlive);
        var tcpNaiveServers = udpSibling != null
            ? servers.Where(NaivePairing.IsNaive).ToList()
            : new List<VlessServerEntry>();
        var selected = PickActiveServer(servers, settings.Vless.ActiveServer, fallbackToFirstOnMiss: false);
        var preferred = settings.Vless.AutoSelectBestServer ? selected : null;
        var udpNativeActive = selected != null && IsUdpNativeProtocol(selected) ? selected : null;

        if (udpNativeActive != null)
        {
            // Auto-select wraps the servers of the same protocol in a urltest group (Hysteria2 with Hysteria2, TUIC with TUIC); without it the chosen server is used alone.
            var udpPool = settings.Vless.AutoSelectBestServer
                ? servers.Where(s => string.Equals(s.Protocol, udpNativeActive.Protocol, StringComparison.OrdinalIgnoreCase)).ToList()
                : new List<VlessServerEntry>();
            if (!udpPool.Contains(udpNativeActive)) udpPool.Insert(0, udpNativeActive);
            AddOutboundGroup(outbounds, udpPool, "proxy", "vless", preferred);
            hasUdpProxy = false;
            proxyIsUdpNativeOutbound = true;
        }
        else if (udpSibling != null && tcpNaiveServers.Count > 0)
        {
            AddOutboundGroup(outbounds, tcpNaiveServers, "proxy", "vless", preferred);
            AddOutboundGroup(outbounds, new List<VlessServerEntry> { udpSibling }, "proxy-udp", "vless-udp");
            hasUdpProxy = true;
        }
        else
        {
            var flowServers = servers.Where(s => !string.IsNullOrEmpty(s.Flow)).ToList();
            var noFlowServers = servers.Where(s => string.IsNullOrEmpty(s.Flow)).ToList();
            if (isServerAlive != null)
                noFlowServers = noFlowServers.Where(isServerAlive).ToList();
            hasUdpProxy = flowServers.Count > 0 && noFlowServers.Count > 0;

            if (hasUdpProxy)
            {
                AddOutboundGroup(outbounds, flowServers, "proxy", "vless", preferred);
                AddOutboundGroup(outbounds, noFlowServers, "proxy-udp", "vless-udp", preferred);
            }
            else
            {
                AddOutboundGroup(outbounds, servers, "proxy", "vless", preferred);
            }
        }

        return FinalizeOutbounds(outbounds, isSuperStrict);
    }

    // Keep the original VPN as the safe default while the controller tests IPv6.
    // Never expand a shared entry hop: only an exit owns a route selector.
    private static void ExpandDualStackRoutes(List<SingBoxOutbound> outbounds)
    {
        int count = outbounds.Count;
        for (int i = 0; i < count; i++)
        {
            var original = outbounds[i];
            if (original.Tag == "chain-entry" || original.Type != "vless" ||
                original.SourceServer is not { DirectIpv6: not null } row ||
                DualStackRoutes.Alternate(row) is not { } alternate) continue;

            var tag = original.Tag;
            var prefix = $"vpnrouter-path-{i}";
            original.Tag = prefix + "-base";
            var direct = BuildVlessOutbound(alternate, prefix + "-ipv6");
            direct.SourceServer = row;
            if (original.DomainResolver == null) direct.DomainResolver = null;
            outbounds[i] = new SingBoxOutbound
            {
                Type = "selector", Tag = tag, Outbounds = [original.Tag, direct.Tag],
                SourceServer = row, InterruptExistConnections = false
            };
            outbounds.Add(original);
            outbounds.Add(direct);
        }
    }

    internal static IEnumerable<SingBoxOutbound> VerificationChain(VlessServerEntry target)
    {
        if (target.PairHop is not { } upstream || DualStackRoutes.Alternate(target) == null ||
            !string.IsNullOrEmpty(upstream.DetourVia) ||
            !string.Equals(upstream.OutboundId, target.DetourVia, StringComparison.OrdinalIgnoreCase) ||
            !SubscriptionChainSelection.IsUsableChainUpstream(upstream))
            throw new InvalidOperationException(DeepVerifyConstants.DetourNote);
        return BuildChainedOutbounds([target, upstream], [target], isSuperStrict: true);
    }

    private static List<SingBoxOutbound> FinalizeOutbounds(List<SingBoxOutbound> outbounds, bool isSuperStrict)
    {
        if (isSuperStrict)
        {
            foreach (var outbound in outbounds)
                outbound.DomainResolver = null;
            return outbounds;
        }

        outbounds.Add(new SingBoxOutbound { Type = "direct", Tag = "direct" });
        outbounds.Add(new SingBoxOutbound { Type = "direct", Tag = "dns-direct", UdpFragment = true });
        return outbounds;
    }

    private static bool IsAwg(VlessServerEntry server) =>
        "amneziawg".Equals(server.Protocol, StringComparison.OrdinalIgnoreCase)
        || "awg".Equals(server.Protocol, StringComparison.OrdinalIgnoreCase);

    private static bool IsUdpNativeProtocol(VlessServerEntry server) =>
        "hysteria2".Equals(server.Protocol, StringComparison.OrdinalIgnoreCase)
        || "tuic".Equals(server.Protocol, StringComparison.OrdinalIgnoreCase)
        || ("mieru".Equals(server.Protocol, StringComparison.OrdinalIgnoreCase) && server.Mieru?.Transport == "udp")
        || ("trusttunnel".Equals(server.Protocol, StringComparison.OrdinalIgnoreCase) &&
            server.TrustTunnel is { Quic: true, Udp: true });

    private static VlessServerEntry? PickActiveServer(
        List<VlessServerEntry> servers, string? activeName, bool fallbackToFirstOnMiss)
    {
        if (string.IsNullOrEmpty(activeName))
            return servers.FirstOrDefault();
        var match = servers.FirstOrDefault(s =>
            string.Equals(s.Name, activeName, StringComparison.OrdinalIgnoreCase));
        return match ?? (fallbackToFirstOnMiss ? servers.FirstOrDefault() : null);
    }

    internal static bool IsServerRuntimeAvailable(VlessServerEntry server) =>
        !server.IsRetiredDnsTunnel() &&
        (!string.Equals(server.Protocol, "naive", StringComparison.OrdinalIgnoreCase) || ServerUriParser.NaiveRuntimeAvailable) &&
        (!IsAwg(server) || SingBoxFeatures.AwgAvailable) &&
        (!server.IsTurnRelay || SingBoxFeatures.TurnRelayAvailable) &&
        (!string.Equals(server.Protocol, "trusttunnel", StringComparison.OrdinalIgnoreCase) || SingBoxFeatures.TrustTunnelAvailable) &&
        (!string.Equals(server.Protocol, "mieru", StringComparison.OrdinalIgnoreCase) || SingBoxFeatures.MieruAvailable) &&
        (!string.Equals(server.Transport?.Type, "xhttp", StringComparison.OrdinalIgnoreCase) || SingBoxFeatures.XhttpAvailable);

    private static List<VlessServerEntry> FilterUnavailableServers(List<VlessServerEntry> servers) =>
        servers.Where(IsServerRuntimeAvailable).ToList();

    private static List<VlessServerEntry> NarrowByServerHealth(List<VlessServerEntry> servers)
    {
        var records = servers
            .Select(s => (Server: s, Rec: ServerHealthStore.GetFreshRecord(s)))
            .ToList();

        var kept = records
            .Where(r => r.Rec?.Verdict != ServerHealthVerdict.ProtocolHandshakeBlockedLikely)
            .Select(r => r.Server).ToList();
        if (kept.Count >= 1 && kept.Count < servers.Count)
            servers = kept;

        var grouped = records
            .Where(r => !string.IsNullOrEmpty(r.Rec?.ProviderKey))
            .Select(r => (r.Rec!.ProviderKey!, r.Rec.Verdict));
        var highRisk = ServerHealthClassifier.AnalyzeProviderRisk(grouped)
            .Where(p => p.HighRisk)
            .Select(p => p.Asn)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (highRisk.Count > 0)
        {
            var survivors = servers.Where(s =>
            {
                var rec = records.FirstOrDefault(r => ReferenceEquals(r.Server, s)).Rec;
                return rec?.ProviderKey is null || !highRisk.Contains(rec.ProviderKey);
            }).ToList();
            if (survivors.Count >= 1 && survivors.Count < servers.Count)
                servers = survivors;
        }

        return servers;
    }

    private static List<SingBoxOutbound> BuildChainedOutbounds(
        List<VlessServerEntry> servers, List<VlessServerEntry> chainedTargets, bool isSuperStrict = false)
    {
        if (chainedTargets.Count != 1)
        {
            throw new InvalidOperationException(
                "ConfigGenerator: expected exactly one chained target in active servers.");
        }

        var target = chainedTargets[0];
        var targetProto = (target.Protocol ?? "vless").ToLowerInvariant();
        if ((targetProto != "vless" && targetProto != "vmess")
            || "xhttp".Equals(target.Transport?.Type, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "ConfigGenerator: chained target uses unsupported protocol/transport — use VLESS or VMess.");
        }

        var targetTls = target.Tls;
        if (targetProto == "vmess"
            && (targetTls is null || !targetTls.Enabled || string.IsNullOrWhiteSpace(targetTls.ServerName)))
        {
            throw new InvalidOperationException(
                "ConfigGenerator: chained VMess target requires TLS with a server name.");
        }

        var upstreams = servers.Where(s =>
            string.IsNullOrEmpty(s.DetourVia) &&
            !string.IsNullOrEmpty(s.OutboundId) &&
            string.Equals(s.OutboundId, target.DetourVia, StringComparison.OrdinalIgnoreCase)).ToList();

        if (upstreams.Count != 1)
        {
            throw new InvalidOperationException(
                "ConfigGenerator: chained target references an absent or non-unique upstream in active servers.");
        }

        var upstream = upstreams[0];
        var upstreamProto = (upstream.Protocol ?? "vless").ToLowerInvariant();
        if (!upstream.IsTurnRelay &&
            (upstreamProto != "vless" || "xhttp".Equals(upstream.Transport?.Type, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException(
                "ConfigGenerator: chained upstream uses unsupported protocol/transport — only VLESS and TurnRelay are supported.");
        }

        if ((upstream.IsTurnRelay || targetProto == "vmess") &&
            !SubscriptionChainSelection.IsUsableChainUpstream(upstream))
        {
            throw new InvalidOperationException(
                "ConfigGenerator: chained target references an unusable upstream.");
        }

        var upstreamOutbound = upstream.IsTurnRelay
            ? BuildTurnRelayOutbound(upstream, "chain-entry")
            : BuildVlessOutbound(upstream, "chain-entry");
        var targetOutbound = BuildVlessOutbound(target, "proxy");
        targetOutbound.Detour = "chain-entry";

        return FinalizeOutbounds(new List<SingBoxOutbound>
        {
            targetOutbound,
            upstreamOutbound,
        }, isSuperStrict);
    }
}

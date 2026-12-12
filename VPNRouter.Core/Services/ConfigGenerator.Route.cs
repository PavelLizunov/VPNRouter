using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

public static partial class ConfigGenerator
{
    private static SingBoxRoute BuildRoute(Profile profile, List<string> processes, List<string> tunAddresses,
        string routingMode = "split", bool hasUdpProxy = false, bool isExcludeMode = false,
        bool blockQuicOnTcpProxy = true,
        bool proxyIsUdpNative = false, bool tcpOnlyProxy = false,
        bool isSuperStrict = false, bool allowIpv6 = false, string defaultDomainResolver = "local-dns")
    {
        var isFullTunnel = isSuperStrict || (routingMode ?? "split").Equals("full", StringComparison.OrdinalIgnoreCase);

        var rules = new List<RouteRule>
        {
            new() { Action = "sniff", Timeout = "300ms" },
        };

        rules.Add(new RouteRule { Protocol = "dns", Action = "hijack-dns" });

        // The virtual peer is not a LAN host. Direct ICMP forwarding to it
        // re-enters this TUN and recursively allocates raw sockets in sing-box.
        // DNS must still reach hijack-dns before this infrastructure guard.
        rules.Add(new RouteRule { IpCidr = [..tunAddresses], Network = "icmp", Action = "reject", IsInfrastructure = true });

        if (isSuperStrict)
        {
            // Local LAN, private subnets, multicast/discovery and unsupported IPv6 are closed in Super-strict mode.
            rules.Add(new RouteRule
            {
                IpIsPrivate      = true,
                Action           = "reject",
                IsInfrastructure = true
            });
            rules.Add(new RouteRule
            {
                IpCidr           = new List<string>(SuperStrictPolicy.MulticastBroadcastCidrs),
                Action           = "reject",
                IsInfrastructure = true
            });
            if (!allowIpv6)
            {
                rules.Add(new RouteRule
                {
                    IpVersion        = 6,
                    Action           = "reject",
                    IsInfrastructure = true
                });
            }
        }
        else
        {
            rules.Add(new RouteRule
            {
                IpIsPrivate = true,
                Action      = "route",
                Outbound    = "direct"
            });
        }

        bool excludeApps = !isFullTunnel && isExcludeMode;
        if (excludeApps)
            AddPerAppRoutingRules(rules, processes, isFullTunnel, isExcludeMode, hasUdpProxy);

        if (blockQuicOnTcpProxy && !hasUdpProxy && !proxyIsUdpNative)
            AddQuicRejectRules(rules, processes, isFullTunnel, isExcludeMode);

        if (tcpOnlyProxy && !isFullTunnel && !isExcludeMode && processes.Count > 0)
            rules.Add(new RouteRule { Network = "udp", ProcessName = processes.ToList(), Action = "reject" });

        if (!excludeApps)
            AddPerAppRoutingRules(rules, processes, isFullTunnel, isExcludeMode, hasUdpProxy);

        if (tcpOnlyProxy && (isFullTunnel || isExcludeMode))
            rules.Add(new RouteRule { Network = "udp", Action = "reject" });

        string finalOutbound;
        if (isFullTunnel)
            finalOutbound = "proxy";
        else if (isExcludeMode)
            finalOutbound = "proxy";
        else
            finalOutbound = "direct";

        return new SingBoxRoute
        {
            Rules                   = rules,
            Final                   = finalOutbound,
            AutoDetectInterface     = true,
            DefaultMark             = isSuperStrict && OperatingSystem.IsLinux() ? SuperStrictPolicy.LinuxTransportMark : null,
            DefaultDomainResolver   = defaultDomainResolver
        };
    }

    private static void AddQuicRejectRules(
        List<RouteRule> rules, List<string> processes, bool isFullTunnel, bool isExcludeMode)
    {
        if (isFullTunnel || isExcludeMode)
        {
            rules.Add(new RouteRule { Network = "udp", Port = new List<int> { 443 }, Action = "reject" });
            rules.Add(new RouteRule { Protocol = "quic", Action = "reject" });
        }
        else if (processes.Count > 0)
        {
            rules.Add(new RouteRule
            {
                ProcessName = processes.ToList(),
                Network     = "udp",
                Port        = new List<int> { 443 },
                Action      = "reject"
            });
            rules.Add(new RouteRule
            {
                ProcessName = processes.ToList(),
                Protocol    = "quic",
                Action      = "reject"
            });
        }
    }

    private static void AddPerAppRoutingRules(
        List<RouteRule> rules, List<string> processes, bool isFullTunnel, bool isExcludeMode, bool hasUdpProxy)
    {
        if (!isFullTunnel && processes.Count > 0)
        {
            var perAppOutbound = isExcludeMode ? "direct" : "proxy";
            if (hasUdpProxy && !isExcludeMode)
            {
                rules.Add(new RouteRule
                {
                    ProcessName = processes.ToList(),
                    Network     = "udp",
                    Action      = "route",
                    Outbound    = "proxy-udp"
                });
                rules.Add(new RouteRule
                {
                    ProcessName = processes.ToList(),
                    Network     = "tcp",
                    Action      = "route",
                    Outbound    = "proxy"
                });
            }
            else
            {
                rules.Add(new RouteRule
                {
                    ProcessName = processes.ToList(),
                    Action      = "route",
                    Outbound    = perAppOutbound
                });
            }
        }
        if ((isFullTunnel || isExcludeMode) && hasUdpProxy)
        {
            rules.Add(new RouteRule
            {
                Network  = "udp",
                Action   = "route",
                Outbound = "proxy-udp"
            });
        }
    }
}

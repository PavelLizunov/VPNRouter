using System.Net;
using System.Net.Sockets;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

public enum SuperStrictStatus
{
    Off,
    Protected,
    NetworkBlocked,
    Unverified,
}

public sealed class SuperStrictGuardUnavailableException : InvalidOperationException
{
    public SuperStrictGuardUnavailableException(string message) : base(message) { }
    public SuperStrictGuardUnavailableException(string message, Exception innerException) : base(message, innerException) { }
}

public static class SuperStrictPolicy
{
    // SO_MARK on sing-box dial sockets distinguishes the first hop from app traffic to the same IP.
    internal const int LinuxTransportMark = 0x565052;

    public static readonly string[] LoopbackOnlyRouteExcludeAddress =
    {
        "127.0.0.0/8",
        "::1/128",
    };

    public static readonly string[] MulticastBroadcastCidrs =
    {
        "224.0.0.0/4",
        "255.255.255.255/32",
        "ff00::/8",
    };

    public static bool IsEnabled(AppSettings? settings) =>
        settings?.App?.SuperStrictMode == true;

    public static string EffectiveRoutingMode(AppSettings settings) =>
        IsEnabled(settings) ? "full" : (settings.App.RoutingMode ?? "split");

    public static bool EffectiveBypassRussianTraffic(AppSettings settings) =>
        !IsEnabled(settings) && settings.App.BypassRussianTraffic;

    public static bool EffectiveStrictDns(AppSettings settings, bool? strictDnsOverride) =>
        IsEnabled(settings) || (strictDnsOverride ?? settings.App.StrictDns);

    public static bool EffectiveResolveLanViaSystemDns(AppSettings settings) =>
        !IsEnabled(settings) && settings.App.ResolveLanViaSystemDns;

    public static bool EffectiveStrictHealthInterval(AppSettings settings) =>
        IsEnabled(settings) || settings.App.StrictMode;

    public static bool EffectiveBlockOnVpnFail(AppSettings? settings, Profile? profile) =>
        IsEnabled(settings) || profile?.BlockOnVpnFail == true;

    public static bool EffectiveDnsLeakLockdown(AppSettings? settings) =>
        IsEnabled(settings) || settings?.App?.DnsLeakLockdown == true;

    public static List<string> GetEffectiveRouteExcludeAddress(AppSettings settings)
    {
        if (IsEnabled(settings))
            return new List<string>(LoopbackOnlyRouteExcludeAddress);

        return settings.Tun.GetEffectiveRouteExcludeAddress();
    }

    public static SuperStrictStatus EvaluateStatus(bool enabled, bool guardVerified, bool tunnelServing)
    {
        if (!enabled)
            return SuperStrictStatus.Off;
        if (!guardVerified)
            return SuperStrictStatus.Unverified;
        return tunnelServing ? SuperStrictStatus.Protected : SuperStrictStatus.NetworkBlocked;
    }

    public static string ToProtocolState(SuperStrictStatus status) => status switch
    {
        SuperStrictStatus.Off => "off",
        SuperStrictStatus.Protected => "protected",
        SuperStrictStatus.NetworkBlocked => "network_blocked",
        SuperStrictStatus.Unverified => "unverified",
        _ => "off",
    };

    public static bool IsLoopbackCidr(string? cidr)
    {
        if (string.IsNullOrWhiteSpace(cidr)) return false;
        var trimmed = cidr.Trim();
        var slash = trimmed.IndexOf('/');
        var addrPart = slash >= 0 ? trimmed[..slash] : trimmed;
        if (!IPAddress.TryParse(addrPart, out var ip))
            return false;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = ip.GetAddressBytes();
            if (bytes[0] != 127) return false;
            if (slash < 0) return true;
            return int.TryParse(trimmed[(slash + 1)..], out var prefix) && prefix >= 8 && prefix <= 32;
        }
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (!IPAddress.IsLoopback(ip)) return false;
            if (slash < 0) return true;
            return int.TryParse(trimmed[(slash + 1)..], out var prefix) && prefix == 128;
        }
        return false;
    }

    public static bool IsAllowedRouteExcludeInSuperStrict(string? cidr) =>
        IsLoopbackCidr(cidr);

    public static bool SupportsIpv6Traffic(AppSettings settings, List<SingBoxEndpoint>? endpoints)
    {
        if (!settings.Tun.Ipv6Enabled || settings.App.ForceIpv4Only)
            return false;

        if (endpoints is { Count: > 0 })
        {
            var hasV6Address = endpoints.Any(ep =>
                ep.Address.Any(a => a.Contains(':', StringComparison.Ordinal)));
            var hasV6Allowed = endpoints.Any(ep =>
                ep.Peers.Any(p => p.AllowedIps.Any(ip => ip.Contains(':', StringComparison.Ordinal))));
            if (!hasV6Address || !hasV6Allowed)
                return false;
        }

        return true;
    }

    public static bool IsTcpOnlyProxy(
        List<SingBoxOutbound> outbounds,
        List<SingBoxEndpoint>? endpoints,
        bool hasUdpProxy)
    {
        if (endpoints is { Count: > 0 } || hasUdpProxy)
            return false;

        if (outbounds.Any(o => string.Equals(o.Tag, "dnstt-transport", StringComparison.OrdinalIgnoreCase)
            || string.Equals(o.Type, "dnstt", StringComparison.OrdinalIgnoreCase)))
            return true;

        var concreteProxies = outbounds
            .Where(o => !IsNonTransportOutboundType(o.Type))
            .ToList();

        if (concreteProxies.Count > 0 &&
            concreteProxies.All(o => string.Equals(o.Type, "naive", StringComparison.OrdinalIgnoreCase) && o.Quic != true))
            return true;

        return false;
    }

    internal static bool IsNonTransportOutboundType(string? type)
    {
        if (string.IsNullOrWhiteSpace(type)) return true;
        return type.Trim().ToLowerInvariant() switch
        {
            "direct" or "block" or "dns" or "selector" or "urltest" => true,
            _ => false,
        };
    }

    internal static bool IsDirectOutboundType(string? type) =>
        string.Equals(type?.Trim(), "direct", StringComparison.OrdinalIgnoreCase);

    internal static bool IsBlockOutboundType(string? type) =>
        string.Equals(type?.Trim(), "block", StringComparison.OrdinalIgnoreCase)
        || string.Equals(type?.Trim(), "reject", StringComparison.OrdinalIgnoreCase);
}

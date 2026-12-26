using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

internal sealed record ConnectionReportTarget
{
    public string Node { get; }
    public string Protocol { get; }
    public string Route { get; }

    private ConnectionReportTarget(string node, string protocol, string route)
    {
        Node = node;
        Protocol = protocol;
        Route = route;
    }

    internal static ConnectionReportTarget? TryCreate(string? feedUrl, VlessServerEntry? row, bool viaIpv6)
    {
        if (feedUrl == null || row is null || !SubscriptionAssistantClient.IsEligible(feedUrl)) return null;
        if (row.IsRetiredDnsTunnel() || !VlessServersResolver.IsUsableRow(row)) return null;
        if (VlessServersResolver.IsPlaceholderEntry(row)) return null;
        if (row.RequiresSingleOutbound() || row.IsTurnRelay) return null;
        if (row.Port is < 1 or > 65535) return null;
        var server = row.Server;
        if (string.IsNullOrWhiteSpace(server) || server.Any(char.IsWhiteSpace)) return null;
        if (!IPAddress.TryParse(server, out var address) ||
            address.AddressFamily != AddressFamily.InterNetwork || address.ToString() != server ||
            !IsPublicIPv4(address.GetAddressBytes()))
            return null;
        if (viaIpv6 && !IsUsablePairedIPv6(row.DirectIpv6)) return null;

        var route = viaIpv6 ? "ipv6" : !string.IsNullOrEmpty(row.DetourVia) ? "relay" : "direct";
        return new ConnectionReportTarget(NodeFor(address), MapProtocol(row), route);
    }

    internal static ConnectionReportTarget? FromVerifiedFeed(
        SubscriptionEntry feed, VlessServerEntry row, bool viaIpv6) =>
        feed.Enabled && feed.Servers?.Contains(row) == true && ReportSubscriptionOrigin.Shared.IsVerified(feed)
            ? TryCreate(feed.Url, row, viaIpv6) : null;

    internal static ConnectionReportTarget? FromSubscription(
        AppSettings settings, string? feedId, string? rowKey, bool viaIpv6)
    {
        if (settings?.App is not { } app) return null;
        if (string.IsNullOrWhiteSpace(feedId) || string.IsNullOrWhiteSpace(rowKey)) return null;
        if (!string.Equals((app.ConfigMode ?? string.Empty).Trim(), "subscribe", StringComparison.OrdinalIgnoreCase))
            return null;
        if (app.Subscriptions is null) return null;

        SubscriptionEntry? feed = null;
        foreach (var candidate in app.Subscriptions)
        {
            if (candidate is null || !string.Equals(candidate.Id, feedId, StringComparison.Ordinal)) continue;
            if (feed is not null) return null;
            feed = candidate;
        }
        if (feed is not { Enabled: true, CacheRejected: false, Servers: not null }) return null;

        VlessServerEntry? row = null;
        foreach (var candidate in feed.Servers)
        {
            if (candidate is null) continue;
            var key = RowKeyOf(candidate);
            if (key is null || !string.Equals(key, rowKey, StringComparison.Ordinal)) continue;
            if (row is not null) return null;
            row = candidate;
        }
        return row is null ? null : FromVerifiedFeed(feed, row, viaIpv6);
    }

    private static string MapProtocol(VlessServerEntry row)
    {
        var protocol = (row.Protocol ?? string.Empty).Trim().ToLowerInvariant();
        var transport = (row.Transport?.Type ?? "tcp").Trim().ToLowerInvariant();
        if (transport.Length == 0) transport = "tcp";

        if (protocol is "hysteria2" or "hy2") return "hysteria2";
        if (protocol == "tuic") return "tuic";
        if (protocol == "wireguard") return "wireguard";
        if (protocol != "vless") return "other";

        if (transport is "grpc" or "ws" or "xhttp") return transport;
        var security = (row.Security ?? "reality").Trim().ToLowerInvariant();
        return transport == "tcp" && (security is "" or "none" or "tls" or "reality")
            ? "vless" : "other";
    }

    internal static string NodeFor(IPAddress address)
    {
        var canonical = address.ToString();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexStringLower(hash);
    }

    internal static bool IsPublicIPv4(byte[] bytes)
    {
        if (bytes.Length != 4) return false;
        var a = bytes[0];
        var b = bytes[1];
        var c = bytes[2];
        if ((a is 0 or 10 or 127) || a >= 224) return false;
        if (a == 100 && b is >= 64 and <= 127) return false;
        if (a == 169 && b == 254) return false;
        if (a == 172 && b is >= 16 and <= 31) return false;
        if (a == 192 && b == 0 && (c is 0 or 2)) return false;
        if (a == 192 && b == 88 && c == 99) return false;
        if (a == 192 && b == 168) return false;
        if (a == 198 && (b is 18 or 19)) return false;
        if (a == 198 && b == 51 && c == 100) return false;
        if (a == 203 && b == 0 && c == 113) return false;
        return true;
    }

    private static bool IsUsablePairedIPv6(string? host) =>
        !string.IsNullOrEmpty(host) && !host.Any(char.IsWhiteSpace) &&
        !host.Contains('%') && !host.Contains('[') &&
        IPAddress.TryParse(host, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6 &&
        !ip.IsIPv4MappedToIPv6 && !ip.IsIPv6Multicast && !ip.IsIPv6LinkLocal &&
        !IPAddress.IsLoopback(ip) && !ip.Equals(IPAddress.IPv6Any);

    private static string? RowKeyOf(VlessServerEntry row)
    {
        try { return SubscriptionEntry.RowKey(row); }
        catch (Exception) { return null; }
    }
}

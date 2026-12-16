using System.Net;
using System.Net.Sockets;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

// A pair is meaningful only inside the original, ordered feed. Never run this over
// the flattened VLESS pool or reconstruct a detour from a host or display name.
internal static class DualStackRoutes
{
    internal static void Fold(List<VlessServerEntry> rows)
    {
        int kept = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            var primary = rows[i];
            if (kept != i) rows[kept] = primary;
            kept++;
            if (primary != null && primary.DirectIpv6 == null && i + 1 < rows.Count &&
                rows[i + 1] is { } alternate && IsAlternate(primary, alternate))
            {
                primary.DirectIpv6 = alternate.Server;
                i++;
            }
        }
        if (kept < rows.Count) rows.RemoveRange(kept, rows.Count - kept);
        BindHops(rows);
    }

    internal static void BindHops(List<VlessServerEntry> rows)
    {
        if (!rows.Any(row => row is { DirectIpv6: not null, DetourVia.Length: > 0 })) return;
        var byId = rows.Where(row => row != null && !string.IsNullOrEmpty(row.OutboundId))
            .ToLookup(row => row.OutboundId, StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (row?.DirectIpv6 == null || string.IsNullOrEmpty(row.DetourVia)) continue;
            var hops = byId[row.DetourVia].Take(2).ToArray();
            row.PairHop = hops is [var hop] && string.IsNullOrEmpty(hop.DetourVia)
                && SubscriptionChainSelection.IsUsableChainUpstream(hop) ? hop : null;
        }
    }

    private static bool IsAlternate(VlessServerEntry row, VlessServerEntry other)
    {
        if (other.DirectIpv6 != null || !string.IsNullOrEmpty(other.OutboundId) ||
            !string.IsNullOrEmpty(other.DetourVia) || !IsAddress(other.Server) ||
            AlternateName(row) is not { } name || name != other.Name) return false;

        var template = row.CopyRoute();
        template.Server = other.Server;
        // OutboundKey excludes only the label and opaque chain identifiers.
        return SubscriptionEntry.OutboundKey(template) == SubscriptionEntry.OutboundKey(other);
    }

    private static bool IsAddress(string? host) =>
        !string.IsNullOrEmpty(host) && !host.Contains('%') && !host.Contains('[') &&
        IPAddress.TryParse(host, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6 &&
        !ip.IsIPv4MappedToIPv6 && !ip.IsIPv6Multicast && !ip.IsIPv6LinkLocal &&
        !IPAddress.IsLoopback(ip) && !ip.Equals(IPAddress.IPv6Any);

    private static string? AlternateName(VlessServerEntry row)
    {
        if (!string.Equals(row.Protocol, "vless", StringComparison.OrdinalIgnoreCase) ||
            row.Port is < 1 or > 65535 || !Guid.TryParse(row.Uuid, out _) ||
            Uri.CheckHostName(row.Server) is not (UriHostNameType.IPv4 or UriHostNameType.Dns) ||
            row.IsTurnRelay || row.Dnstt != null || row.IsDnsTunnel || string.IsNullOrEmpty(row.Name))
            return null;

        string[] markers;
        if (row.Security == "reality" && row.Reality is { Enabled: true } reality &&
            !string.IsNullOrWhiteSpace(reality.ServerName) &&
            VlessUriParser.IsValidRealityPublicKey(reality.PublicKey) && VlessUriParser.IsValidRealityShortId(reality.ShortId))
            markers = [" VLESS ~"];
        else if (row.Security == "tls" && row.Transport?.Type == "grpc" &&
            row.Tls is { Enabled: true, Insecure: false } tls && !string.IsNullOrWhiteSpace(tls.ServerName) &&
            string.IsNullOrEmpty(row.DetourVia))
            markers = [" VLESS gRPC ~", " gRPC ~"];
        else return null;

        foreach (var marker in markers)
        {
            int index = row.Name.LastIndexOf(marker, StringComparison.Ordinal);
            if (index > 0 && index + marker.Length < row.Name.Length)
                return row.Name.Insert(index, " IPv6");
        }
        return null;
    }

    internal static VlessServerEntry? Alternate(VlessServerEntry row)
    {
        if (!IsAddress(row.DirectIpv6) || AlternateName(row) is not { } name) return null;
        var alternate = row.CopyRoute();
        alternate.Name = name;
        alternate.Server = row.DirectIpv6!;
        alternate.DirectIpv6 = null;
        alternate.PairHop = null;
        alternate.DetourVia = alternate.OutboundId = string.Empty;
        return alternate;
    }

    internal static bool MatchesAlternate(VlessServerEntry row, string? key, string? name) =>
        Alternate(row) is { } alternate && (key != null
            ? key == SubscriptionEntry.RowKey(alternate)
            : name == alternate.Name);

    internal static void Normalize(AppSettings settings)
    {
        var app = settings.App;
        foreach (var feed in app.Subscriptions ?? [])
        {
            if (feed?.Servers == null) continue;
            int count = feed.Servers.Count;
            Fold(feed.Servers);
            if (feed.Servers.Count != count) feed.LastServerCount = feed.Servers.Count;
            foreach (var row in feed.Servers)
            {
                if (row?.DirectIpv6 == null) continue;
                if (app.SubscriptionPreference is { RowKey: not null } pin && pin.FeedId == feed.Id &&
                    MatchesAlternate(row, pin.RowKey, null))
                    app.SubscriptionPreference = pin with { RowKey = SubscriptionEntry.RowKey(row) };

                if ((app.ActiveSubscriptionId == feed.Id || app.ActiveSubscriptionId == null && feed.Enabled) &&
                    MatchesAlternate(row, app.ActiveSubscriptionRow, app.ActiveSubscriptionServer))
                {
                    app.ActiveSubscriptionId = feed.Id;
                    app.ActiveSubscriptionServer = row.Name;
                    app.ActiveSubscriptionRow = SubscriptionEntry.RowKey(row);
                }
            }
        }
    }
}

using System.Net;
using System.Net.Sockets;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

// Strictly vetted direct VLESS REALITY IPv4 candidate from an official subscription.
// Never includes third-party feeds, manual/custom/free configs, relays, or IPv6 alternates.
internal sealed record BackgroundProbeTarget
{
    public string Node { get; }
    public string Protocol => "vless";
    public string Route => "direct";
    internal VlessServerEntry ProbeServer { get; }

    private BackgroundProbeTarget(string node, VlessServerEntry probeServer)
    {
        Node = node;
        ProbeServer = probeServer;
    }

    internal static BackgroundProbeTarget? TryCreate(string? feedUrl, VlessServerEntry? row)
    {
        if (feedUrl == null || row is null || !SubscriptionAssistantClient.IsEligible(feedUrl)) return null;
        if (row.IsRetiredDnsTunnel() || !VlessServersResolver.IsUsableRow(row)) return null;
        if (VlessServersResolver.IsPlaceholderEntry(row) || PlaceholderDefense.Inspect(row) != null) return null;
        if (row.RequiresSingleOutbound() || row.IsTurnRelay) return null;
        // Never bypass mandatory relays or chained hops.
        if (!string.IsNullOrEmpty(row.DetourVia) || row.PairHop != null) return null;

        var protocol = (row.Protocol ?? string.Empty).Trim();
        if (!string.Equals(protocol, "vless", StringComparison.OrdinalIgnoreCase)) return null;

        var transport = (row.Transport?.Type ?? "tcp").Trim();
        if (transport.Length > 0 && !string.Equals(transport, "tcp", StringComparison.OrdinalIgnoreCase)) return null;

        var security = (row.Security ?? string.Empty).Trim();
        if (!string.Equals(security, "reality", StringComparison.OrdinalIgnoreCase)) return null;
        if (row.Reality is not { Enabled: true } reality) return null;
        if (string.IsNullOrWhiteSpace(reality.ServerName)) return null;
        if (!VlessUriParser.IsValidRealityPublicKey(reality.PublicKey) ||
            !VlessUriParser.IsValidRealityShortId(reality.ShortId))
            return null;
        if (!Guid.TryParse(row.Uuid, out _)) return null;

        if (row.Port is < 1 or > 65535) return null;
        var server = row.Server;
        if (string.IsNullOrWhiteSpace(server) || server.Any(char.IsWhiteSpace)) return null;
        if (!IPAddress.TryParse(server, out var address) ||
            address.AddressFamily != AddressFamily.InterNetwork ||
            address.ToString() != server ||
            !ConnectionReportTarget.IsPublicIPv4(address.GetAddressBytes()))
            return null;

        // Clone via OriginalRoute so any folded DirectIpv6 alternate is excluded and
        // the user's live subscription row is never mutated.
        var clone = row.OriginalRoute();
        if (ReferenceEquals(clone, row))
            clone = row.CopyRoute();
        clone.DirectIpv6 = null;
        clone.PairHop = null;

        return new BackgroundProbeTarget(ConnectionReportTarget.NodeFor(address), clone);
    }

    internal static IReadOnlyList<BackgroundProbeTarget> CollectFromSettings(
        AppSettings? settings, SubscriptionRejectionJournal? journal = null)
        => CollectFromFeeds(settings?.App?.Subscriptions, journal);

    internal static IReadOnlyList<BackgroundProbeTarget> CollectFromFeeds(
        IReadOnlyList<SubscriptionEntry>? feeds, SubscriptionRejectionJournal? journal)
    {
        if (feeds is not { Count: > 0 }) return Array.Empty<BackgroundProbeTarget>();

        var seenNodes = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<BackgroundProbeTarget>();
        foreach (var feed in feeds)
        {
            if (feed is not { Enabled: true, CacheRejected: false, Servers: not null }) continue;
            if (!SubscriptionAssistantClient.IsEligible(feed.Url)) continue;
            if (IsFeedRevoked(journal, feed)) continue;

            foreach (var row in feed.Servers)
            {
                if (TryCreate(feed.Url, row) is not { } target) continue;
                if (seenNodes.Add(target.Node))
                    result.Add(target);
            }
        }
        return result;
    }

    private static bool IsFeedRevoked(SubscriptionRejectionJournal? journal, SubscriptionEntry feed)
    {
        if (journal == null) return false;
        try { return journal.IsCacheRevoked(feed.Url, feed.LastRefreshedAt); }
        catch { return true; }
    }
}

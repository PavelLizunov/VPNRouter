using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

// A pin deliberately ignores the alternate address. A verified exit must also
// match its registration, direct alternative and resolved entry hop.
internal sealed class AutomaticExitRoutes
{
    internal sealed class Route(SubscriptionEntry feed, VlessServerEntry row, string key)
    {
        internal string FeedId { get; } = feed.Id;
        internal string RowKey { get; } = key;
        internal (string Url, DateTimeOffset? Generation) Cache { get; } = (feed.Url, feed.LastRefreshedAt);
        // RowKey already covers every field on an unpaired direct exit.
        private readonly string? _route = ExtraRoute(row);

        private static string? ExtraRoute(VlessServerEntry server) =>
            server.DirectIpv6 == null && string.IsNullOrEmpty(server.DetourVia) ? null :
                SubscriptionEntry.RouteKey(server, server.PairHop is { } hop ? [hop] : []);

        internal bool Matches(Route current) => FeedId == current.FeedId && RowKey == current.RowKey &&
            Cache.Url == current.Cache.Url && (Cache.Generation == null || current.Cache.Generation >= Cache.Generation) &&
            _route == current._route;

        internal bool Matches(VlessServerEntry shown) => SubscriptionEntry.RowKey(shown) == RowKey &&
            ExtraRoute(shown) == _route;
    }

    private readonly Dictionary<(string Feed, string Row), Route?> _routes = new();

    internal AutomaticExitRoutes(IEnumerable<SubscriptionEntry> feeds, string? name = null)
    {
        foreach (var group in feeds.GroupBy(feed => feed.Id))
        {
            if (string.IsNullOrEmpty(group.Key) || group.Count() != 1) continue;
            var feed = group.First();
            if (!feed.Enabled || feed.CacheRejected) continue;
            ILookup<string, VlessServerEntry>? byId = null;
            foreach (var row in feed.Servers)
            {
                if (name != null && row.Name != name) continue;
                var key = SubscriptionEntry.RowKey(row);
                var id = (feed.Id, key);
                if (!_routes.TryAdd(id, null))
                {
                    _routes[id] = null;
                    continue;
                }
                if (row.IsRetiredDnsTunnel() || !SubscriptionServerPreference.CanAutoSelect(row)) continue;
                if (!string.IsNullOrEmpty(row.DetourVia))
                {
                    byId ??= feed.Servers.Where(s => !string.IsNullOrEmpty(s.OutboundId))
                        .ToLookup(s => s.OutboundId, StringComparer.OrdinalIgnoreCase);
                    var hops = byId[row.DetourVia].Take(2).ToArray();
                    if (hops is not [var hop] || !ReferenceEquals(row.PairHop, hop) ||
                        !string.IsNullOrEmpty(hop.DetourVia) || !SubscriptionChainSelection.IsUsableChainUpstream(hop)) continue;
                }
                _routes[id] = new(feed, row, key);
            }
        }
    }

    internal Route? Find(string? feed, string? row) =>
        feed != null && row != null ? _routes.GetValueOrDefault((feed, row)) : null;
}

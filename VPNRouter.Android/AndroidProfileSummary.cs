using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Android;

// Do not use the regular storage getters here. A diagnostic export must not
// quarantine data or turn a read error into an apparently empty profile.
internal readonly record struct AndroidProfileSummary(int? Standalone, int? Subscriptions, int? CachedRows)
{
    internal static AndroidProfileSummary Read(string? servers, string? subscriptions, bool hasLegacyUrl,
        JsonSerializerOptions options)
    {
        var rows = StorageBlobRecovery.LoadOrRecover(servers,
            json => JsonSerializer.Deserialize<List<VlessServerEntry>>(json, options));
        var feeds = StorageBlobRecovery.LoadOrRecover(subscriptions,
            json => JsonSerializer.Deserialize<List<SubscriptionEntry>>(json, options));
        int? rowCount = rows.ShouldRecover ? null : rows.Value?.Count(r => r != null) ?? 0;
        if (feeds.ShouldRecover) return new(rowCount, null, null);
        if (!feeds.Loaded && hasLegacyUrl) return new(0, 1, rowCount);
        int subscriptionsCount = 0, cachedRows = 0;
        foreach (var feed in feeds.Value ?? [])
        {
            if (feed == null) continue;
            var count = feed.Servers?.Count(row => row != null) ?? 0;
            if (AndroidSubscriptionRefresh.IsManualServerList(feed)) rowCount += count;
            else
            {
                subscriptionsCount++;
                cachedRows += count;
            }
        }
        return new(rowCount, subscriptionsCount, cachedRows);
    }

    internal string Describe() =>
        $"Standalone servers: {Standalone?.ToString() ?? "unavailable"}\n" +
        $"Subscriptions: {Subscriptions?.ToString() ?? "unavailable"}\n" +
        $"Cached subscription servers: {CachedRows?.ToString() ?? "unavailable"}";
}

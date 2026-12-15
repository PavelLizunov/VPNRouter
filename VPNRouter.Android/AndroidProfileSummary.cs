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
        var saved = AndroidSubscriptionRefresh.NormalizeSubscriptions(feeds.Value);
        return new(rowCount, saved.Count, saved.Sum(feed => feed.Servers?.Count(r => r != null) ?? 0));
    }

    internal string Describe() =>
        $"Standalone servers: {Standalone?.ToString() ?? "unavailable"}\n" +
        $"Subscriptions: {Subscriptions?.ToString() ?? "unavailable"}\n" +
        $"Cached subscription servers: {CachedRows?.ToString() ?? "unavailable"}";
}

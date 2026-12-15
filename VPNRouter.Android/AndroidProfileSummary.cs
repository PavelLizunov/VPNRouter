using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Android;

// Do not use the regular storage getters here. A diagnostic export must not
// quarantine data or turn a read error into an apparently empty profile.
internal readonly record struct AndroidProfileSummary(int? Standalone, int? Subscriptions, int? CachedRows, int? Enabled)
{
    internal static AndroidProfileSummary Read(string? servers, string? subscriptions, bool hasLegacyUrl,
        JsonSerializerOptions options)
    {
        var rows = StorageBlobRecovery.LoadOrRecover(servers,
            json => JsonSerializer.Deserialize<List<VlessServerEntry>>(json, options));
        var feeds = StorageBlobRecovery.LoadOrRecover(subscriptions,
            json => JsonSerializer.Deserialize<List<SubscriptionEntry>>(json, options));
        int? rowCount = rows.ShouldRecover ? null : rows.Value?.Count(r => r != null) ?? 0;
        if (feeds.ShouldRecover) return new(rowCount, null, null, null);
        if (!feeds.Loaded && hasLegacyUrl) return new(0, 1, rowCount, 1);
        int subscriptionsCount = 0, cachedRows = 0, enabled = 0;
        foreach (var feed in feeds.Value ?? [])
        {
            if (feed == null) continue;
            var count = feed.Servers?.Count(row => row != null) ?? 0;
            if (AndroidSubscriptionRefresh.IsManualServerList(feed)) rowCount += count;
            else
            {
                subscriptionsCount++;
                if (feed.Enabled) enabled++;
                cachedRows += count;
            }
        }
        return new(rowCount, subscriptionsCount, cachedRows, enabled);
    }

    internal string Describe() =>
        $"Standalone servers: {Standalone?.ToString() ?? "unavailable"}\n" +
        $"Subscriptions: {Subscriptions?.ToString() ?? "unavailable"}\n" +
        $"Enabled subscriptions: {Enabled?.ToString() ?? "unavailable"}\n" +
        $"Cached subscription servers: {CachedRows?.ToString() ?? "unavailable"}";
}

internal readonly record struct AndroidPreferenceSummary(string? Channel, string? Mode, int? AppCount)
{
    internal static AndroidPreferenceSummary Read(string? channel, string? mode, string? packages, JsonSerializerOptions options)
    {
        var list = StorageBlobRecovery.LoadOrRecover(packages,
            json => JsonSerializer.Deserialize<List<string>>(json, options),
            values => values.All(value => !string.IsNullOrWhiteSpace(value)));
        var normalized = PerAppFilterMode.Normalize(mode);
        var validMode = string.IsNullOrWhiteSpace(mode) || string.Equals(normalized, mode, StringComparison.OrdinalIgnoreCase);
        var updateChannel = string.IsNullOrWhiteSpace(channel) ? "stable" : channel.ToLowerInvariant() switch
        {
            "stable" => "stable",
            "experimental" => "experimental",
            _ => null,
        };
        return new(updateChannel, validMode ? normalized : null, list.ShouldRecover ? null : list.Value?.Distinct().Count() ?? 0);
    }

    internal string Describe(bool play) =>
        $"Update channel: {(play ? "Google Play" : Channel ?? "unavailable")}\n" +
        $"Saved app filter: {Mode ?? "unavailable"}\n" +
        $"Selected apps: {AppCount?.ToString() ?? "unavailable"}";
}

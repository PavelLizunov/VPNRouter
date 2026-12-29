using Serilog;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

public static class VlessServersResolver
{
    // Service and CLI startup flatten unscoped subscriptions into generated
    // settings. Only a projected cache identifies that origin after copying.
    internal static bool UsesSubscription(AppSettings settings)
    {
        var mode = settings.App.ConfigMode?.Trim();
        return string.Equals(mode, "subscribe", StringComparison.OrdinalIgnoreCase) ||
            (string.Equals(mode, "generated", StringComparison.OrdinalIgnoreCase) &&
             settings.ProjectedSubscriptionCaches is { Count: > 0 });
    }

    public static List<VlessServerEntry> Resolve(AppSettings settings, ILogger? logger = null)
    {
        var configMode = (settings.App.ConfigMode ?? "generated").Trim();
        var isSubscribe = configMode.Equals("subscribe", StringComparison.OrdinalIgnoreCase);
        var isGenerated = configMode.Equals("generated", StringComparison.OrdinalIgnoreCase);

        DualStackRoutes.Normalize(settings);
        SubscriptionServerPreference.PreserveManualAwg(settings);
        var subscriptionAggregated = (settings.App.Subscriptions ?? new())
            .Where(s => s != null && s.Enabled && s.Servers != null)
            .SelectMany(s => s.Servers)
            .Where(IsUsableRow)
            .ToList();

        // Listing a mixed cache remains useful even when its saved selection is retired.
        // Leave that selection and the unfiltered cache available to the startup guard.
        if (HasRetiredSelection(settings))
            return isSubscribe || (isGenerated && !HasActiveManualServer(settings))
                ? subscriptionAggregated
                : settings.Vless.GetEffectiveServers().Where(IsUsableRow).ToList();

        if (SubscriptionServerPreference.For(settings.App) is { } preference)
        {
            settings.Vless.ActiveServerRow = null;
            settings.Vless.Servers = subscriptionAggregated;
            if (preference.Preferred(settings.App) is not { } chosen) return [];

            settings.App.ActiveSubscriptionId = chosen.Feed.Id;
            settings.App.ActiveSubscriptionRow = SubscriptionEntry.RowKey(chosen.Server);
            settings.App.ActiveSubscriptionServer = settings.Vless.ActiveServer = chosen.Server.Name;
            PrioritizeSelectedRow(settings, subscriptionAggregated);
            return subscriptionAggregated;
        }

        var hasActiveSubscriptionServers = subscriptionAggregated.Count > 0;

        if (hasActiveSubscriptionServers
            && (isSubscribe || (isGenerated && !HasActiveManualServer(settings))))
        {
            settings.Vless.ActiveServerRow = null;
            if (isSubscribe || string.IsNullOrEmpty(settings.Vless.ActiveServer))
                PrioritizeSelectedRow(settings, subscriptionAggregated);
            settings.Vless.Servers = subscriptionAggregated;
            if (isGenerated) RememberSubscriptionSources(settings);

            if (!string.IsNullOrEmpty(settings.App.ActiveSubscriptionServer)
                && (isSubscribe || string.IsNullOrEmpty(settings.Vless.ActiveServer)))
            {
                settings.Vless.ActiveServer = settings.App.ActiveSubscriptionServer;
            }

            if (!string.IsNullOrEmpty(settings.Vless.ActiveServer))
            {
                var oldActive = settings.Vless.ActiveServer;
                var matchByName = subscriptionAggregated.Any(s =>
                    !string.IsNullOrEmpty(s.Name)
                    && s.Name.Equals(oldActive, StringComparison.OrdinalIgnoreCase));

                if (!matchByName)
                {
                    var newActive = (subscriptionAggregated.FirstOrDefault(s => !s.IsTurnRelay)
                        ?? subscriptionAggregated[0]).Name;
                    logger?.Warning(
                        "[VlessServersResolver] Active server outside subscription scope, using first available server");
                    settings.Vless.ActiveServer = newActive;
                    settings.App.ActiveSubscriptionServer = newActive;
                }
            }

            logger?.Information(
                "[VlessServersResolver] Aggregated {Count} server(s) from {Subs} active subscription(s) " +
                "(mode: {Mode})",
                subscriptionAggregated.Count,
                settings.App.Subscriptions?.Count(s => s != null && s.Enabled) ?? 0,
                isSubscribe ? "subscribe" : "generated");

            return subscriptionAggregated;
        }

        if (isSubscribe && HasRejectedSubscriptionCache(settings.App)) return [];

        if (isSubscribe)
        {
            logger?.Warning(
                "[VlessServersResolver] config_mode=subscribe but no enabled subscription has servers. " +
                "Falling back to manually-configured Vless.Servers / Vless.Server.");
        }

        var effective = settings.Vless.GetEffectiveServers();
        var manual = effective.Where(IsUsableRow).ToList();

        if (manual.Count != (settings.Vless.Servers?.Count ?? 0))
            settings.Vless.Servers = effective.Where(row => row?.IsRetiredDnsTunnel() == true || IsUsableRow(row)).ToList();

        if (manual.Count > 0)
        {
            logger?.Debug(
                "[VlessServersResolver] Using {Count} manually-configured VLESS server(s)",
                manual.Count);
        }

        return manual;
    }

    // Older consumers resolve names (or an unnamed selection) from the flattened list.
    // Only move the chosen row in that projection. The registered feeds keep their own order and detour data.
    internal static void PrioritizeSelectedRow(AppSettings settings, List<VlessServerEntry> pool)
    {
        var app = settings.App;
        if (app.ActiveSubscriptionId == null || app.ActiveSubscriptionRow == null) return;
        var feed = app.Subscriptions.FirstOrDefault(s => s.Enabled && s.Id == app.ActiveSubscriptionId);
        var row = feed?.FindExactRow(app.ActiveSubscriptionServer, app.ActiveSubscriptionRow);
        if (row == null || !pool.Contains(row)) return;
        settings.Vless.ActiveServer = row.Name;
        var preceding = pool.TakeWhile(other => !ReferenceEquals(other, row));
        if (preceding.Any(other => string.IsNullOrEmpty(row.Name) || settings.Vless.AutoSelectBestServer ||
                string.Equals(other.Name, row.Name, StringComparison.OrdinalIgnoreCase) || other.Server == row.Server))
        {
            pool.Remove(row);
            pool.Insert(0, row);
        }
    }

    internal static bool IsPlaceholderEntry(VlessServerEntry entry) =>
        PlaceholderDefense.LayerA_ResolverScopeGuard.IsPlaceholderEntry(entry);

    internal static bool IsUsableRow(VlessServerEntry? row) =>
        row != null && !row.IsRetiredDnsTunnel() && !string.IsNullOrWhiteSpace(row.Server) && row.Server != "your.server.com";

    internal static bool HasRetiredManualSelection(VlessConfig config) =>
        FindRetiredRow(config.GetEffectiveServers(), config.ActiveServer, config.ActiveServerRow) != null;

    internal static bool HasRetiredSubscriptionSelection(AppConfig app, string? fallbackName = null) =>
        FindRetiredSubscriptionSelection(app, fallbackName) != null;

    internal static (SubscriptionEntry? Feed, VlessServerEntry Row)? FindRetiredSubscriptionSelection(
        AppConfig app, string? fallbackName = null)
    {
        var feeds = app.Subscriptions?.Where(feed => feed is { Servers: not null }).ToList() ?? [];
        var preference = SubscriptionServerPreference.For(app);
        if (preference?.IsManualPin() == true)
        {
            var feed = feeds.FirstOrDefault(feed => feed.Id == preference.FeedId);
            var pinned = feed?.Servers.Find(row => row?.IsRetiredDnsTunnel() == true &&
                SubscriptionEntry.RowKey(row) == preference.RowKey);
            return pinned == null ? null : (feed, pinned);
        }

        var source = feeds.FirstOrDefault(feed => feed.Id == app.ActiveSubscriptionId);
        var pool = source?.Servers ??
            (app.Subscriptions is not { Count: > 0 } ? app.SubscriptionServers :
                feeds.Where(feed => feed.Enabled).SelectMany(feed => feed.Servers).ToList()) ?? [];
        var name = string.IsNullOrEmpty(app.ActiveSubscriptionServer) ? fallbackName : app.ActiveSubscriptionServer;
        // Before migration a retired namesake must not hide an exact AWG subscription row.
        var retired = FindRetiredRow(pool, name, app.ActiveSubscriptionRow,
            matchImportedAwg: preference == null && !app.ActiveSubscriptionSuggested &&
                (source != null || string.IsNullOrEmpty(app.ActiveSubscriptionId)) &&
                string.Equals(app.ConfigMode?.Trim(), "subscribe", StringComparison.OrdinalIgnoreCase));
        return retired == null ? null :
            (source ?? feeds.FirstOrDefault(feed => feed.Enabled && feed.Servers.Contains(retired)), retired);
    }

    private static VlessServerEntry? FindRetiredRow(IEnumerable<VlessServerEntry> rows, string? name, string? key,
        bool matchImportedAwg = false)
    {
        var pool = rows.Where(row => row != null).ToList();
        var retired = pool.Where(row => row.IsRetiredDnsTunnel()).ToList();
        if (retired.Count == 0) return null;

        if (key != null && pool.FirstOrDefault(row => matchImportedAwg
                ? SubscriptionEntry.MatchesSavedRowKey(row, key)
                : SubscriptionEntry.RowKey(row) == key) is { } exact)
            return exact.IsRetiredDnsTunnel() ? exact : null;

        // A legacy name cannot distinguish two rows with the same label.
        var named = retired.Find(row => !string.IsNullOrEmpty(name) &&
            string.Equals(row.Name, name, StringComparison.OrdinalIgnoreCase));
        if (named != null || !string.IsNullOrEmpty(name) || key != null) return named;
        return pool.Any(row => IsUsableRow(row) && !row.IsTurnRelay) ? null : retired[0];
    }

    internal static bool HasRetiredSelection(AppSettings settings)
    {
        var mode = settings.App.ConfigMode?.Trim();
        if (string.Equals(mode, "custom", StringComparison.OrdinalIgnoreCase)) return false;
        if (string.Equals(mode, "subscribe", StringComparison.OrdinalIgnoreCase))
        {
            var hasSubscriptionRows = settings.App.Subscriptions is { Count: > 0 } feeds
                ? feeds.Any(feed => feed is { Enabled: true, Servers: not null } && feed.Servers.Any(IsUsableRow))
                : !string.IsNullOrEmpty(settings.App.SubscriptionUrl) &&
                    settings.App.SubscriptionServers?.Any(IsUsableRow) == true;
            return HasRetiredSubscriptionSelection(settings.App, settings.Vless?.ActiveServer) ||
                (SubscriptionServerPreference.For(settings.App) == null && !hasSubscriptionRows &&
                    settings.Vless is { } fallback && HasRetiredManualSelection(fallback));
        }

        return (settings.Vless is { } manual && HasRetiredManualSelection(manual)) ||
            (!HasActiveManualServer(settings) && HasRetiredSubscriptionSelection(settings.App, settings.Vless?.ActiveServer));
    }

    internal static void ThrowIfRetiredSelection(AppSettings settings)
    {
        if (HasRetiredSelection(settings))
            throw new InvalidOperationException(Localization.Strings.RetiredDnsTunnelSelection);
    }

    internal static bool HasActiveManualServer(AppSettings settings)
    {
        var entry = settings.Vless?.FindConfiguredActiveServer(settings.Vless.GetEffectiveServers());
        return entry != null && !IsPlaceholderEntry(entry);
    }

    internal static void RememberSubscriptionSources(AppSettings settings) =>
        settings.ProjectedSubscriptionCaches = settings.App.Subscriptions
            .Where(feed => feed is { Enabled: true, Servers.Count: > 0 })
            .Select(feed => (feed.Url, feed.LastRefreshedAt)).ToArray();

    internal static bool HasRejectedSubscriptionCache(AppConfig app) =>
        string.Equals(app.ConfigMode?.Trim(), "subscribe", StringComparison.OrdinalIgnoreCase) &&
        app.Subscriptions.Any(feed => feed is { Enabled: true, CacheRejected: true });

    internal static List<VlessServerEntry> GetActiveServers(AppSettings settings)
    {
        if (HasRetiredSelection(settings)) return [];
        var preference = SubscriptionServerPreference.For(settings.App);
        if (preference == null)
        {
            if (HasRejectedSubscriptionCache(settings.App) && Resolve(settings).Count == 0) return [];
            return settings.Vless?.GetActiveServers(settings.Vless.GetEffectiveServers()
                .Where(row => row != null && !row.IsRetiredDnsTunnel()).ToList()) ?? [];
        }
        if (preference.Preferred(settings.App) is not { } chosen) return [];

        // Select one exit per connection. Naive UDP pairing can still use the full resolved pool.
        return VlessConfig.WithRequiredHop(chosen.Server, chosen.Feed.Servers);
    }

    public static string? DescribeEmptyReason(AppSettings settings)
    {
        if (HasRetiredSelection(settings)) return Localization.Strings.RetiredDnsTunnelSelection;

        if (SubscriptionServerPreference.For(settings.App) is { } preference &&
            preference.Preferred(settings.App) == null)
            return Localization.Strings.SmpSelectionUnavailable;

        var configMode = (settings.App.ConfigMode ?? "generated").Trim();
        var isSubscribe = configMode.Equals("subscribe", StringComparison.OrdinalIgnoreCase);

        if (isSubscribe)
        {
            if (settings.App.Subscriptions == null || settings.App.Subscriptions.Count == 0)
                return "Subscribe mode is selected but no subscription URLs are configured. Add a subscription in the Subscribe tab.";

            var enabled = settings.App.Subscriptions.Where(s => s != null && s.Enabled).ToList();
            if (enabled.Count == 0)
                return "Subscribe mode is selected but every subscription is disabled. Enable at least one subscription.";

            var withServers = enabled.Where(s => s.Servers != null && s.Servers.Count > 0).ToList();
            if (withServers.Count == 0)
                return "Subscribe mode: no subscription has fetched any servers yet. Click 'Refresh All' on the Subscribe tab — if it fails, check the subscription URL.";
        }

        if ((settings.Vless.Servers == null || settings.Vless.Servers.Count == 0)
            && string.IsNullOrWhiteSpace(settings.Vless.Server))
        {
            return "VLESS server is not configured. Add a server manually in the Servers tab, or enable a subscription.";
        }

        return null;
    }
}

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

public static class SubscriptionResolver
{
    public static Task<int> ResolveAsync(
        AppSettings settings,
        bool refreshFromNetwork,
        ILogger? logger = null,
        CancellationToken ct = default) => ResolveAsync(settings, refreshFromNetwork, logger, ct, null);

    internal static async Task<int> ResolveAsync(AppSettings settings, bool refreshFromNetwork, ILogger? logger,
        CancellationToken ct, SubscriptionRejectionJournal? journal)
    {
        if (settings == null) throw new ArgumentNullException(nameof(settings));
        if (VlessServersResolver.HasRetiredSelection(settings))
            throw new UnsupportedServerOptionException(ServerUriParser.RetiredDnsTunnelOption);

        var isSubscribe = settings.App.ConfigMode?.Trim().Equals("subscribe", StringComparison.OrdinalIgnoreCase) == true;
        if (!isSubscribe) return 0;

        if (settings.App.Subscriptions.Count == 0
            && !string.IsNullOrEmpty(settings.App.SubscriptionUrl))
        {
            settings.App.Subscriptions.Add(new SubscriptionEntry
            {
                Name = "Default",
                Url = settings.App.SubscriptionUrl,
                Enabled = true,
                Servers = settings.App.SubscriptionServers ?? new()
            });
            logger?.Information("[SubscriptionResolver] Migrated legacy SubscriptionUrl to Subscriptions list");
        }

        DualStackRoutes.Normalize(settings);
        SubscriptionServerPreference.PreserveManualAwg(settings);
        journal?.RetireRevokedCaches(settings);
        if (refreshFromNetwork && settings.App.Subscriptions.Count > 0)
        {
            var enabled = settings.App.Subscriptions.Where(s => s.Enabled).ToList();
            if (enabled.Count > 0)
            {
                logger?.Information("[SubscriptionResolver] Refreshing {Count} subscription(s)...", enabled.Count);
                var rejections = new SubscriptionCacheUpdate.RejectionScope(settings.App, settings.App.Subscriptions);
                SubscriptionChainSelection? chain;
                VlessServerEntry? selected;
                string? rejection;
                bool published;
                try
                {
                    var updates = await Task.WhenAll(enabled.Select(s => SubscriptionCacheUpdate.FetchAsync(s, logger, ct, journal, rejections)));
                    ct.ThrowIfCancellationRequested();
                    chain = SubscriptionChainSelection.Capture(settings.App);
                    rejection = updates.Select(update => update.RejectedOption).FirstOrDefault(option => option != null);
                    published = SubscriptionCacheUpdate.TryPublish(updates, settings.App.Subscriptions, chain, out selected,
                        settings.App, rejections);
                }
                finally
                {
                    rejections.Retire(settings, settings.App.Subscriptions);
                    if (rejections.RejectedProjection() is { } previous)
                        previous.RemoveMirrors(settings.Vless, rejections.RetainedProjection(settings.App, settings.App.Subscriptions));
                }
                if (!published)
                {
                    if (rejection != null) throw SubscriptionFetcher.CreateRejection(rejection);
                    logger?.Warning("[SubscriptionResolver] Rejected feed replacement, retaining the registered cache");
                    if (chain != null)
                        selected = chain.Match(enabled.FirstOrDefault(s => s.Id == chain.FeedId),
                            enabled.SelectMany(s => s.Servers)) ?? throw new UnsupportedSubscriptionChainException();
                }
                if (rejection != null && (chain != null && selected == null ||
                    VlessSecurityOptions.IsRejection(rejection) && chain == null &&
                        SubscriptionServerPreference.For(settings.App) is { } current &&
                        current.Preferred(settings.App) == null ||
                    !HasSubscriptionExit(settings.App)))
                {
                    if (selected == null) chain?.KeepUnavailablePin(settings.App);
                    throw SubscriptionFetcher.CreateRejection(rejection);
                }
                if (selected != null)
                {
                    chain!.RebindPin(settings.App, settings.App.Subscriptions, selected);
                    settings.App.ActiveSubscriptionServer = selected.Name;
                    settings.App.ActiveSubscriptionRow = SubscriptionEntry.RowKey(selected);
                    settings.App.ActiveSubscriptionId = chain!.FeedId;
                }
            }
        }

        journal?.RetireRevokedCaches(settings);
        if (journal?.HasRevokedManualFallback(settings) == true)
            throw new UnsupportedServerOptionException("previously rejected subscription cache");
        if (VlessServersResolver.HasRejectedSubscriptionCache(settings.App) &&
            (!HasSubscriptionExit(settings.App) ||
            SubscriptionServerPreference.For(settings.App) is { } pin && pin.Preferred(settings.App) == null))
            throw new UnsupportedServerOptionException("previously rejected subscription cache");

        // The generated-mode migration is for legacy selections. Keep subscription ownership
        // for scoped preferences during service startup, settings copies and recovery.
        if (SubscriptionServerPreference.For(settings.App) != null)
            return VlessServersResolver.Resolve(settings, logger).Count;

        var sources = settings.App.Subscriptions.Where(feed => feed.Enabled && feed.Servers.Count > 0).ToList();
        var aggregated = sources.SelectMany(feed => feed.Servers).Where(VlessServersResolver.IsUsableRow).ToList();

        if (aggregated.Count > 0)
        {
            VlessServersResolver.PrioritizeSelectedRow(settings, aggregated);
            settings.Vless.Servers = aggregated;
            settings.Vless.ActiveServer = settings.App.ActiveSubscriptionServer;
            settings.Vless.ActiveServerRow = null;
            VlessServersResolver.RememberSubscriptionSources(settings);
            settings.App.ConfigMode = "generated";
            logger?.Information("[SubscriptionResolver] Aggregated {Count} servers", aggregated.Count);
        }

        return aggregated.Count;
    }

    private static bool HasSubscriptionExit(AppConfig app) => app.Subscriptions.Any(feed =>
        feed.Enabled && feed.Servers.Any(row => !row.IsTurnRelay && !row.IsRetiredDnsTunnel()));
}

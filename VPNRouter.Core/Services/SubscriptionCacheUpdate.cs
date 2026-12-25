using System.Collections.Concurrent;
using Serilog;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

internal sealed record SubscriptionCacheUpdate(SubscriptionEntry Origin, List<VlessServerEntry> PreviousRows,
    SubscriptionEntry Candidate, bool Failed, string? RejectedOption = null, DateTimeOffset? PreviousRefreshedAt = null)
{
    internal ProviderAutoHints.Snapshot? Hints { get; init; }

    // Capture generations before starting any request. A delayed response must never
    // retire a cache that another refresh published while that request was in flight.
    internal sealed class RejectionScope(AppConfig app, IEnumerable<SubscriptionEntry> feeds)
    {
        private readonly ILookup<string, (DateTimeOffset? Generation, List<VlessServerEntry> Rows)> _caches = feeds
            .Select(feed => (Url: feed.Url, Generation: feed.LastRefreshedAt, Rows: feed.Servers))
            .Append((Url: app.SubscriptionUrl, Generation: (DateTimeOffset?)null, Rows: app.SubscriptionServers))
            .Where(cache => !string.IsNullOrWhiteSpace(cache.Url))
            .ToLookup(cache => cache.Url.Trim(), cache => (cache.Generation, cache.Rows), StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, string> _rejected = new(StringComparer.Ordinal);

        internal void Record(SubscriptionCacheUpdate update, SubscriptionRejectionJournal? journal)
        {
            if (update.RejectedOption is not { } option) return;
            var url = update.Candidate.Url.Trim();
            _rejected.TryAdd(url, option);
            journal?.RecordEvictions(url, _caches[url].Select(cache => cache.Generation)
                .Append(update.PreviousRefreshedAt), option);
        }

        internal bool Revokes(SubscriptionEntry feed) => Revokes(feed.Url, feed.LastRefreshedAt);

        private bool Revokes(string? url, DateTimeOffset? generation) => !string.IsNullOrWhiteSpace(url) &&
            _rejected.ContainsKey(url.Trim()) && _caches[url.Trim()].Any(cache => cache.Generation == generation);

        internal bool Retire(AppSettings settings, IReadOnlyList<SubscriptionEntry> feeds) =>
            SubscriptionRejectionJournal.RetireCaches(settings, feeds, Revokes,
                Revokes(settings.App.SubscriptionUrl, null));

        internal string? RejectedOption => _rejected.Values.FirstOrDefault();
        internal bool HasRejections => !_rejected.IsEmpty;

        internal SubscriptionCacheProjection RetainedProjection(AppConfig app, IEnumerable<SubscriptionEntry> feeds) =>
            SubscriptionCacheProjection.FromRegistered(app, feeds, feed => !Revokes(feed),
                includeLegacy: !Revokes(app.SubscriptionUrl, null));

        internal SubscriptionCacheProjection? RejectedProjection() => !HasRejections
            ? null
            : new(_rejected.Keys.SelectMany(url => _caches[url]).Select(cache => cache.Rows));
    }

    internal static Task<SubscriptionCacheUpdate> FetchAsync(SubscriptionEntry origin, ILogger? logger,
        CancellationToken ct, SubscriptionRejectionJournal? journal = null) =>
        FetchAsync(origin, logger, ct, journal, null);

    internal static async Task<SubscriptionCacheUpdate> FetchAsync(SubscriptionEntry origin, ILogger? logger,
        CancellationToken ct, SubscriptionRejectionJournal? journal, RejectionScope? rejections)
    {
        var previous = origin.Servers;
        var previousRefreshedAt = origin.LastRefreshedAt;
        // RefreshEntryAsync replaces the list and updates metadata. Keep those writes detached until
        // the selected chain has been checked against the proposed contents of every enabled feed.
        var candidate = new SubscriptionEntry
        {
            Id = origin.Id, Url = origin.Url, Enabled = origin.Enabled, Servers = previous,
            UserInfo = origin.UserInfo, LastRefreshedAt = origin.LastRefreshedAt, LastServerCount = origin.LastServerCount,
            CacheRejected = origin.CacheRejected
        };
        SubscriptionCacheUpdate update;
        try
        {
            ProviderAutoHints.Snapshot? hints = null;
            var (count, rejectedOption) = await SubscriptionFetcher.RefreshEntryWithRejectionAsync(
                candidate, logger, ct, snapshot => hints = snapshot);
            ct.ThrowIfCancellationRequested();
            update = new(origin, previous, candidate, count == 0, rejectedOption, previousRefreshedAt) { Hints = hints };
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            logger?.Warning("[Subscription] Could not refresh a registered feed");
            return new(origin, previous, candidate, true, PreviousRefreshedAt: previousRefreshedAt);
        }
        if (rejections == null) journal?.Record(update);
        else rejections.Record(update, journal);
        return update;
    }

    internal static bool TryPublish(IReadOnlyList<SubscriptionCacheUpdate> updates, IReadOnlyList<SubscriptionEntry> feeds,
        SubscriptionChainSelection? chain, out VlessServerEntry? successor, AppConfig? app = null, RejectionScope? rejections = null)
    {
        successor = null;
        if (updates.Any(u => !feeds.Contains(u.Origin) || u.Origin.Id != u.Candidate.Id ||
            u.Origin.Url != u.Candidate.Url || u.Origin.Enabled != u.Candidate.Enabled ||
            (!ReferenceEquals(u.Origin.Servers, u.PreviousRows) ||
                rejections != null && u.Origin.LastRefreshedAt != u.PreviousRefreshedAt))) return false;

        if (chain != null)
        {
            var replacements = updates.ToDictionary(u => u.Origin, u => u.Candidate);
            var proposed = feeds.Where(f => f.Enabled).Select(f => replacements.GetValueOrDefault(f, f))
                .Where(feed => rejections?.Revokes(feed) != true).ToList();
            successor = chain.Match(proposed.FirstOrDefault(f => f.Id == chain.FeedId), proposed.SelectMany(f => f.Servers));
            if (successor == null && !updates.Any(update => update.RejectedOption != null)) return false;
        }
        var legacyPin = app == null || !updates.Any(update => VlessSecurityOptions.IsRejection(update.RejectedOption))
            ? null : CaptureLegacyVlessPin(app, feeds);
        foreach (var update in updates)
        {
            var source = update.Origin;
            var candidate = update.Candidate;
            source.Servers = candidate.Servers;
            source.UserInfo = candidate.UserInfo;
            source.LastRefreshedAt = candidate.LastRefreshedAt;
            source.LastServerCount = candidate.LastServerCount;
            source.CacheRejected = candidate.CacheRejected;
            ProviderAutoHints.Shared.Publish(update.Hints);
        }
        if (app != null && legacyPin != null && updates.Any(update => update.Origin.Id == legacyPin.FeedId &&
            VlessSecurityOptions.IsRejection(update.RejectedOption)) && legacyPin.Preferred(app, feeds) == null)
            app.SubscriptionPreference = legacyPin;
        return true;
    }

    internal static SubscriptionServerPreference? CaptureLegacyVlessPin(AppConfig app, IEnumerable<SubscriptionEntry> feeds,
        string? fallbackName = null)
    {
        if (!string.Equals(app.ConfigMode?.Trim(), "subscribe", StringComparison.OrdinalIgnoreCase) ||
            app.SubscriptionPreference != null) return null;
        var name = string.IsNullOrEmpty(app.ActiveSubscriptionServer) ? fallbackName : app.ActiveSubscriptionServer;
        if (string.IsNullOrEmpty(name) && app.ActiveSubscriptionRow == null) return null;

        foreach (var feed in feeds.Where(feed => feed.Enabled &&
            (string.IsNullOrEmpty(app.ActiveSubscriptionId) || feed.Id == app.ActiveSubscriptionId)))
        {
            var row = app.ActiveSubscriptionRow != null
                ? feed.FindExactRow(name, app.ActiveSubscriptionRow)
                : feed.Servers.FirstOrDefault(candidate => string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
            if (row is null) continue;
            return row.IsRetiredDnsTunnel() || row.IsTurnRelay ||
                !string.Equals(row.Protocol ?? "vless", "vless", StringComparison.OrdinalIgnoreCase)
                ? null :
                new() { FeedId = feed.Id, RowKey = SubscriptionEntry.RowKey(row) };
        }
        return null;
    }
}

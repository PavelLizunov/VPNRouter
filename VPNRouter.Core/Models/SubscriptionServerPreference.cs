using VPNRouter.Core.Services;
using YamlDotNet.Serialization;

namespace VPNRouter.Core.Models;

public sealed record SubscriptionServerPreference
{
    [YamlMember(Alias = "category", DefaultValuesHandling = DefaultValuesHandling.OmitNull)]
    public string? CategoryName { get; set; }

    [YamlMember(Alias = "automatic", DefaultValuesHandling = DefaultValuesHandling.OmitDefaults)]
    public bool Automatic { get; set; }

    [YamlMember(Alias = "feed_id", DefaultValuesHandling = DefaultValuesHandling.OmitNull)]
    public string? FeedId { get; set; }

    [YamlMember(Alias = "row_key", DefaultValuesHandling = DefaultValuesHandling.OmitNull)]
    public string? RowKey { get; set; }

    internal static SubscriptionServerPreference InCategory(ProtocolGroup category) =>
        new() { CategoryName = category.ToString() };

    internal ProtocolGroup? GetCategory() =>
        Enum.TryParse<ProtocolGroup>(CategoryName, out var group) && Enum.IsDefined(group) ? group : null;

    internal bool IsAutomatic() => Automatic && CategoryName == null;

    internal bool IsManualPin() => !Automatic && CategoryName == null;

    internal static SubscriptionServerPreference? For(AppConfig app) =>
        string.Equals(app.ConfigMode?.Trim(), "subscribe", StringComparison.OrdinalIgnoreCase)
            ? app.SubscriptionPreference
            : null;

    // Resolve old manual selections against the cache that the user saw, before replacing it.
    // A name alone cannot disambiguate AWG peers, even across protocols or subscriptions.
    internal static void PreserveManualAwg(AppSettings settings)
    {
        var app = settings.App;
        if (app.SubscriptionPreference != null || app.ActiveSubscriptionSuggested || settings.Vless.AutoSelectBestServer ||
            !string.Equals(app.ConfigMode?.Trim(), "subscribe", StringComparison.OrdinalIgnoreCase) ||
            (string.IsNullOrEmpty(app.ActiveSubscriptionServer) && app.ActiveSubscriptionRow == null)) return;

        var scoped = !string.IsNullOrEmpty(app.ActiveSubscriptionId);
        if ((!scoped || app.Subscriptions.Any(feed => feed.Id == app.ActiveSubscriptionId)) &&
            VlessServersResolver.HasRetiredSubscriptionSelection(app, settings.Vless.ActiveServer)) return;

        // A copy in another feed can identify a missing choice, never replace its source.
        bool OtherFeedHasAwg(bool allowName) => scoped && app.Subscriptions
            .Where(feed => feed.Enabled && feed.Id != app.ActiveSubscriptionId)
            .SelectMany(feed => feed.Servers)
            .Any(row => row.Awg != null && (SubscriptionEntry.MatchesSavedRowKey(row, app.ActiveSubscriptionRow) ||
                allowName && !string.IsNullOrEmpty(app.ActiveSubscriptionServer) &&
                string.Equals(row.Name, app.ActiveSubscriptionServer, StringComparison.OrdinalIgnoreCase)));

        var pool = app.Subscriptions
            .Where(feed => scoped ? feed.Id == app.ActiveSubscriptionId : feed.Enabled)
            .SelectMany(feed => feed.Servers, (feed, row) => (Feed: feed, Row: row));
        var matches = pool.Where(item =>
            string.Equals(item.Row.Name, app.ActiveSubscriptionServer, StringComparison.OrdinalIgnoreCase)).ToList();
        if (app.ActiveSubscriptionRow is { } key)
        {
            // Row keys already include the name. Older clients can leave its separate copy stale.
            var exact = pool.Where(item => item.Row.Awg != null && SubscriptionEntry.MatchesSavedRowKey(item.Row, key)).ToList();
            if (exact.Count == 0)
            {
                if (matches.Any(item => SubscriptionEntry.RowKey(item.Row) == key)) return;
                if (!matches.Any(item => item.Row.Awg != null) && !OtherFeedHasAwg(matches.Count == 0)) return;
            }
            matches = exact;
        }
        else if (!matches.Any(item => item.Row.Awg != null) &&
            (matches.Count != 0 || !OtherFeedHasAwg(allowName: true))) return;

        // Retain the source even for a name-only tie. Reopening the same link must not reset it.
        var source = matches.Count > 0 && matches.All(item => item.Feed == matches[0].Feed)
            ? matches[0].Feed.Id : app.ActiveSubscriptionId;
        app.SubscriptionPreference = new()
        {
            FeedId = source,
            RowKey = matches.Count == 1 ? SubscriptionEntry.RowKey(matches[0].Row) : app.ActiveSubscriptionRow
        };
    }

    internal IEnumerable<(SubscriptionEntry Feed, VlessServerEntry Server)> Candidates(IEnumerable<SubscriptionEntry> subscriptions)
    {
        var category = GetCategory();
        if (CategoryName != null && category == null) yield break;
        var automatic = IsAutomatic();

        foreach (var feed in subscriptions.Where(feed => feed.Enabled))
        {
            if (!automatic && CategoryName == null && (RowKey == null || FeedId != feed.Id)) continue;
            foreach (var server in feed.Servers)
            {
                if (server.IsRetiredDnsTunnel()) continue;
                if (automatic
                    ? CanAutoSelect(server)
                    : category is { } group
                        ? ProtocolGroups.Of(server) == group && CanAutoSelect(server)
                        : !string.IsNullOrWhiteSpace(server.Server) && server.Server != "your.server.com" &&
                            SubscriptionEntry.MatchesSavedRowKey(server, RowKey))
                    yield return (feed, server);
            }
        }
    }

    internal static bool CanAutoSelect(VlessServerEntry server) =>
        server.Dnstt == null && !server.IsTurnRelay &&
        (string.IsNullOrEmpty(server.DetourVia) || server.PairHop != null && DualStackRoutes.Alternate(server) != null) &&
        !string.IsNullOrWhiteSpace(server.Server) && server.Port is > 0 and <= 65535 &&
        !VlessServersResolver.IsPlaceholderEntry(server) && ConfigGenerator.IsServerRuntimeAvailable(server);

    internal (SubscriptionEntry Feed, VlessServerEntry Server)? Preferred(
        AppConfig app, IEnumerable<SubscriptionEntry>? subscriptions = null)
    {
        var candidates = Candidates(subscriptions ?? app.Subscriptions).ToList();
        if (candidates.Count == 0) return null;

        var automatic = IsAutomatic();
        if (automatic && FeedId != null && RowKey != null)
        {
            var saved = candidates.FindIndex(row => row.Feed.Id == FeedId &&
                SubscriptionEntry.RowKey(row.Server) == RowKey);
            if (saved >= 0) return candidates[saved];
        }

        if ((CategoryName != null || automatic) && app.ActiveSubscriptionRow != null)
        {
            var active = candidates.FindIndex(row => row.Feed.Id == app.ActiveSubscriptionId &&
                row.Server.Name == app.ActiveSubscriptionServer &&
                SubscriptionEntry.RowKey(row.Server) == app.ActiveSubscriptionRow);
            if (active >= 0) return candidates[active];
        }

        return candidates[0];
    }
}

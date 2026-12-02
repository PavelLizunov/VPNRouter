using System.Text.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Android;

internal sealed record AndroidSimpleHomeSources(
    string Mode,
    bool HasSubscription,
    VlessServerEntry? Server,
    AndroidSubscriptionRefresh.FeedRow? Selected,
    IReadOnlyList<AndroidSubscriptionRefresh.FeedRow> Rows,
    bool HasRefreshableSubscriptions,
    bool HasOnlyHops,
    bool CanUseAssistant,
    SubscriptionEntry? AssistantSubscription)
{
    internal (string Id, string Url)? AssistantDraftOwner =>
        AssistantSubscription is { } feed ? (feed.Id, feed.Url) : null;

    internal static AndroidSimpleHomeSources Read(
        List<VlessServerEntry> standalone, List<SubscriptionEntry> feeds,
        Func<string, string?> read, JsonSerializerOptions options)
    {
        var mode = AndroidSubscriptionRefresh.ReadMode(read);
        var hasSubscription = AndroidSubscriptionRefresh.HasActiveSubscription(read, () => feeds);
        var selected = hasSubscription ? AndroidSubscriptionRefresh.FindFeedRow(feeds, read) : null;
        var server = mode != "subscribe" || selected == null
            ? AndroidSubscriptionRefresh.ResolveActiveServer(standalone, feeds, mode, read, null, options)
            : selected.Row;
        var rows = AndroidSubscriptionRefresh.EnabledFeedExits(feeds)
            .Where(row => !string.IsNullOrWhiteSpace(row.Row.Server)).ToArray();
        var id = read(AndroidSubscriptionRefresh.SelectedFeedId);
        var activeFeedId = selected?.Feed.Id;
        if (activeFeedId == null && hasSubscription)
        {
            var url = read(AndroidSubscriptionRefresh.SubscriptionUrl);
            activeFeedId = feeds.Find(feed => feed is { Enabled: true } && feed.Url == url &&
                (id == null || feed.Id == id))?.Id;
        }
        var eligible = feeds.Where(IsAssistantEligible).ToArray();
        return new(mode, hasSubscription || (mode == "subscribe" && server == null), server, selected, rows,
            feeds.Any(feed => feed is { Enabled: true } && !string.IsNullOrWhiteSpace(feed.Url)),
            AndroidSubscriptionRefresh.HasSingleHopOnlyFeed(feeds),
            eligible.Length > 0, PickAssistantFeed(eligible, activeFeedId));
    }

    private static bool IsAssistantEligible(SubscriptionEntry feed) =>
        feed is { Enabled: true } && SubscriptionAssistantClient.IsEligible(feed.Url);

    private static SubscriptionEntry? PickAssistantFeed(SubscriptionEntry[] eligible, string? activeId) =>
        eligible.FirstOrDefault(feed => feed.Id == activeId) ?? (eligible.Length == 1 ? eligible[0] : null);
}

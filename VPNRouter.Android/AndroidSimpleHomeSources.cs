using System.Text.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Android;

internal sealed record AndroidSimpleHomeSources(
    string Mode,
    bool EmptyCustomProfile,
    bool HasSubscription,
    VlessServerEntry? Server,
    AndroidSubscriptionRefresh.FeedRow? Selected,
    bool AutoPickSelected,
    VlessServerEntry? AutoPickedServer,
    IReadOnlyList<AndroidSubscriptionRefresh.FeedRow> Rows,
    bool HasRefreshableSubscriptions,
    int DisabledSubscriptionCount,
    bool HasOnlyHops,
    bool HasRetiredSelection,
    bool CanUseAssistant,
    SubscriptionEntry? AssistantSubscription)
{
    internal (string Id, string Url)? AssistantDraftOwner =>
        AssistantSubscription is { } feed ? (feed.Id, feed.Url) : null;

    internal static AndroidSimpleHomeSources Read(
        List<VlessServerEntry> standalone, List<SubscriptionEntry> feeds,
        Func<string, string?> read, JsonSerializerOptions options, bool legacyPin = false)
    {
        var mode = AndroidSubscriptionRefresh.ReadMode(read);
        var retired = AndroidSubscriptionRefresh.HasRetiredSelection(standalone, feeds, mode, read);
        var activeFeed = mode == "subscribe" ? AndroidSubscriptionRefresh.ActiveFeed(read, feeds) : null;
        var hasSubscription = activeFeed != null;
        var selected = hasSubscription ? AndroidSubscriptionRefresh.FindFeedRow(feeds, read) : null;
        var autoPickSelected = !retired && AndroidSubscriptionRefresh.IsAutoPickSelected(activeFeed, selected, read, legacyPin);
        var autoPickedServer = autoPickSelected && AndroidSubscriptionRefresh.HasAutoPickedRow(read) ? selected?.Row : null;
        var server = retired ? null : mode != "subscribe" || selected == null
            ? AndroidSubscriptionRefresh.ResolveActiveServer(standalone, feeds, mode, read, null, options)
            : selected.Row;
        var rows = AndroidSubscriptionRefresh.EnabledFeedExits(feeds)
            .Where(row => !string.IsNullOrWhiteSpace(row.Row.Server)).ToArray();
        var eligible = feeds.Where(IsAssistantEligible).ToArray();
        var emptyCustom = mode == "custom" && string.IsNullOrWhiteSpace(read(AndroidSubscriptionRefresh.CustomJson));
        return new(mode, emptyCustom, hasSubscription || (mode == "subscribe" && server == null), server, selected,
            autoPickSelected, autoPickedServer, rows,
            feeds.Any(feed => feed is { Enabled: true } && !string.IsNullOrWhiteSpace(feed.Url)),
            feeds.Count(feed => feed is { Enabled: false } && !string.IsNullOrWhiteSpace(feed.Url)),
            AndroidSubscriptionRefresh.HasSingleHopOnlyFeed(feeds), retired,
            eligible.Length > 0, PickAssistantFeed(eligible, activeFeed?.Id));
    }

    // A saved Auto winner orders the next search. It cannot authorize a new tunnel,
    // even on the same network or when a refresh leaves no eligible candidates.
    internal async Task<(bool Proceed, AndroidVerifiedNetwork? Network)> VerifyForConnectAsync(
        Func<Task<AndroidVerifiedNetwork?>> verify)
    {
        if (!AutoPickSelected) return (true, null);
        var network = await verify();
        return network is { Handle: > 0 } ? (true, network) : (false, null);
    }

    // Called under the service command monitor. An automatic choice is only a candidate
    // until the app has verified it on the current network, even with a restorable cache.
    internal bool TryStartFromTile(Func<bool> canRestore, Func<bool, string?> reserve,
        Action<string> restore, Action<string> verify)
    {
        if (HasRetiredSelection || (!AutoPickSelected && !canRestore()) || reserve(AutoPickSelected) is not { } command)
            return false;
        if (AutoPickSelected) verify(command);
        else restore(command);
        return true;
    }

    private static bool IsAssistantEligible(SubscriptionEntry feed) =>
        feed is { Enabled: true } && SubscriptionAssistantClient.IsEligible(feed.Url);

    private static SubscriptionEntry? PickAssistantFeed(SubscriptionEntry[] eligible, string? activeId) =>
        eligible.FirstOrDefault(feed => feed.Id == activeId) ?? (eligible.Length == 1 ? eligible[0] : null);
}

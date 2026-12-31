using System.Text.Json;
using VPNRouter.Android;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

[Trait("Category", "Unit")]
public sealed class AndroidSimpleHomeSourcesTests
{
    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    public void Read_distinguishes_a_saved_auto_winner_from_a_manual_or_legacy_pin(
        bool legacyPin, bool verified, bool expectedAuto)
    {
        var first = Server("Одинаковое имя", "first.example");
        var second = Server("Одинаковое имя", "second.example");
        var feed = Feed("active", "https://example.org/feed", first, second);
        var prefs = new Dictionary<string, string?>
        {
            [AndroidSubscriptionRefresh.ConfigMode] = "subscribe",
            [AndroidSubscriptionRefresh.SelectedFeedId] = feed.Id,
            [AndroidSubscriptionRefresh.SelectedFeedRow] = AndroidSubscriptionRefresh.RowIdentity(second),
            [AndroidSubscriptionRefresh.SubscriptionUrl] = feed.Url,
        };
        var migrated = AndroidSimpleHomeSources.Read([], [feed], prefs.GetValueOrDefault,
            JsonSerializerOptions.Default, legacyPin);
        Assert.Equal(!legacyPin, migrated.AutoPickSelected);
        Assert.Null(migrated.AutoPickedServer);
        if (!legacyPin) return;

        Assert.True(AndroidSubscriptionRefresh.SaveFeedSelection(feed, second, null, [feed],
            prefs.GetValueOrDefault, changes =>
            {
                foreach (var entry in changes) prefs[entry.Key] = entry.Value;
            }, JsonSerializerOptions.Default, requireVerifiedSource: verified));
        var reloaded = JsonSerializer.Deserialize<List<SubscriptionEntry>>(prefs[AndroidSubscriptionRefresh.Subscriptions]!)!;
        var home = AndroidSimpleHomeSources.Read([], reloaded, prefs.GetValueOrDefault,
            JsonSerializerOptions.Default, legacyPin: true);

        Assert.Equal(expectedAuto, home.AutoPickSelected);
        Assert.Equal(expectedAuto ? second.Server : null, home.AutoPickedServer?.Server);
        Assert.Equal(second.Server, home.Selected?.Row.Server);
    }

    private static AndroidSimpleHomeSources SavedChoice(bool auto)
    {
        var feed = Feed("active", "https://example.org/feed", Server("VPN", "a.example"));
        var prefs = new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = "old" };
        Assert.True(AndroidSubscriptionRefresh.SaveFeedSelection(feed, feed.Servers[0], null, [feed],
            prefs.GetValueOrDefault, changes =>
            {
                foreach (var entry in changes) prefs[entry.Key] = entry.Value;
            }, JsonSerializerOptions.Default, requireVerifiedSource: auto));
        return AndroidSimpleHomeSources.Read([], [feed], prefs.GetValueOrDefault, JsonSerializerOptions.Default, legacyPin: true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Connect_rechecks_a_saved_auto_winner_after_an_outage_but_preserves_manual_pins(bool auto)
    {
        var home = SavedChoice(auto);
        var uplink = new AndroidVerifiedNetwork(12, 3);
        int calls = 0;
        Task<AndroidVerifiedNetwork?> Probe() =>
            Task.FromResult<AndroidVerifiedNetwork?>(++calls == 2 ? null : uplink);

        var first = await home.VerifyForConnectAsync(Probe);
        var down = await home.VerifyForConnectAsync(Probe);
        var recovered = await home.VerifyForConnectAsync(Probe);

        Assert.True(first.Proceed && recovered.Proceed);
        Assert.Equal(!auto, down.Proceed);
        Assert.Null(down.Network);
        Assert.Equal(auto ? uplink : (AndroidVerifiedNetwork?)null, first.Network);
        Assert.Equal(first.Network, recovered.Network);
        Assert.Equal(auto ? 3 : 0, calls);
    }

    [Theory]
    [InlineData(true, true, "verify")]
    [InlineData(true, false, "verify")]
    [InlineData(false, true, "restore")]
    [InlineData(false, false, null)]
    public void Tile_reserves_a_fresh_command_and_only_restores_manual_pins(bool auto, bool cached, string? path)
    {
        var home = SavedChoice(auto);
        var calls = new List<string>();
        int reservations = 0;
        Assert.Equal(path != null, home.TryStartFromTile(() => cached, requireVerification =>
        {
            Assert.Equal(auto, requireVerification);
            return $"fresh-{++reservations}";
        }, command => calls.Add("restore-" + command), command => calls.Add("verify-" + command)));
        if (path == null) Assert.Empty(calls);
        else Assert.Equal(path + "-fresh-1", Assert.Single(calls));
        Assert.Equal(path == null ? 0 : 1, reservations);
        Assert.False(home.TryStartFromTile(() => true, _ => null, _ => Assert.Fail(), _ => Assert.Fail()));
    }

    [Fact]
    public void Read_tracks_the_exact_selected_feed_row_across_a_storage_reload()
    {
        var direct = Feed("first", "https://first.example/sub", Server("Daily", "first.example"));
        var selected = Feed("second", "https://second.example/sub", Server("Daily", "second.example"));
        selected.Servers.Add(Server("Stealth", "third.example", "xhttp"));
        var feeds = new List<SubscriptionEntry> { direct, selected };
        var prefs = new Dictionary<string, string?>();

        Assert.True(AndroidSubscriptionRefresh.SaveFeedSelection(selected, selected.Servers[0], null, feeds,
            prefs.GetValueOrDefault, changes =>
            {
                foreach (var entry in changes) prefs[entry.Key] = entry.Value;
            }, JsonSerializerOptions.Default));
        var reloaded = JsonSerializer.Deserialize<List<SubscriptionEntry>>(
            prefs[AndroidSubscriptionRefresh.Subscriptions]!)!;

        var home = AndroidSimpleHomeSources.Read([], reloaded, prefs.GetValueOrDefault, JsonSerializerOptions.Default);

        Assert.True(home.HasSubscription);
        Assert.Equal(selected.Id, home.Selected?.Feed.Id);
        Assert.Equal("second.example", home.Server?.Server);
        Assert.Equal(3, home.Rows.Count);
        Assert.Equal(new[] { ProtocolGroup.Daily, ProtocolGroup.StealthWeb },
            ProtocolGroups.Group(home.Rows, row => row.Row).Select(group => group.Key));
    }

    [Fact]
    public void Read_keeps_an_empty_active_feed_and_excludes_disabled_feed_rows()
    {
        var empty = Feed("empty", "https://example.org/empty");
        var disabled = Feed("disabled", "https://ninitux.com/sub/sample-disabled", Server("Hidden", "hidden.example"));
        disabled.Enabled = false;
        var prefs = new Dictionary<string, string?>
        {
            [AndroidSubscriptionRefresh.ConfigMode] = "subscribe",
            [AndroidSubscriptionRefresh.SubscriptionUrl] = empty.Url,
            [AndroidSubscriptionRefresh.SelectedFeedId] = empty.Id,
        };

        var home = AndroidSimpleHomeSources.Read([], [empty, disabled], prefs.GetValueOrDefault, JsonSerializerOptions.Default);

        Assert.True(home.HasSubscription);
        Assert.True(home.HasRefreshableSubscriptions);
        Assert.Equal(1, home.DisabledSubscriptionCount);
        Assert.False(home.CanUseAssistant);
        Assert.Null(home.Server);
        Assert.Empty(home.Rows);
    }

    [Fact]
    public void DisabledLinksRemainDiscoverableWithoutExposingTheirRowsOrEnablingThem()
    {
        var first = Feed("first", "first", Server("hidden", "hidden.example"));
        var second = Feed("second", "second");
        var manual = Feed("manual", "");
        first.Enabled = second.Enabled = manual.Enabled = false;
        var home = AndroidSimpleHomeSources.Read([], [first, second, manual], _ => null, JsonSerializerOptions.Default);

        Assert.Equal(2, home.DisabledSubscriptionCount);
        Assert.False(home.HasRefreshableSubscriptions);
        Assert.False(home.AutoPickSelected);
        Assert.Null(home.Server);
        Assert.Empty(home.Rows);
        Assert.False(first.Enabled);
        Assert.False(second.Enabled);
    }

    [Fact]
    public void Read_keeps_a_manual_selection_and_allows_enabled_subscription_actions()
    {
        var local = Server("Manual", "manual.example");
        var eligible = Feed("eligible", "https://ninitux.com/sub/sample-eligible", Server("Remote", "remote.example"));
        var prefs = new Dictionary<string, string?>
        {
            [AndroidSubscriptionRefresh.ConfigMode] = "manual",
            [AndroidSubscriptionRefresh.SelectedName] = local.Name,
        };

        var home = AndroidSimpleHomeSources.Read([local], [eligible], prefs.GetValueOrDefault, JsonSerializerOptions.Default);

        Assert.Equal("manual", home.Mode);
        Assert.Same(local, home.Server);
        Assert.False(home.HasSubscription);
        Assert.True(home.CanUseAssistant);
        Assert.Single(home.Rows);
        Assert.Same(eligible, home.AssistantSubscription);
    }

    [Fact]
    public void Read_does_not_show_a_saved_server_as_the_custom_config()
    {
        var local = Server("Manual", "manual.example");
        var prefs = new Dictionary<string, string?> { [AndroidSubscriptionRefresh.ConfigMode] = "custom" };

        var home = AndroidSimpleHomeSources.Read([local], [], prefs.GetValueOrDefault, JsonSerializerOptions.Default);

        Assert.Equal("custom", home.Mode);
        Assert.False(home.HasSubscription);
        Assert.Null(home.Server);
        Assert.False(home.CanUseAssistant);
    }

    [Fact]
    public void Read_uses_the_active_eligible_registration_even_when_its_cache_is_empty()
    {
        var first = Feed("first", "https://ninitux.com/sub/sample-first", Server("Remote", "remote.example"));
        var empty = Feed("second", "https://ninitux.com/sub/sample-second");
        var prefs = new Dictionary<string, string?>
        {
            [AndroidSubscriptionRefresh.ConfigMode] = "subscribe",
            [AndroidSubscriptionRefresh.SubscriptionUrl] = empty.Url,
            [AndroidSubscriptionRefresh.SelectedFeedId] = empty.Id,
        };

        var home = AndroidSimpleHomeSources.Read([], [first, empty], prefs.GetValueOrDefault, JsonSerializerOptions.Default);

        Assert.True(home.CanUseAssistant);
        Assert.Same(empty, home.AssistantSubscription);
        Assert.Null(home.Server);
    }

    [Fact]
    public void Read_shows_local_assistant_actions_with_multiple_eligible_feeds_and_no_active_feed()
    {
        var first = Feed("first", "https://ninitux.com/sub/sample-first");
        var second = Feed("second", "https://ninitux.com/sub/sample-second");

        var home = AndroidSimpleHomeSources.Read([], [first, second], _ => null, JsonSerializerOptions.Default);

        Assert.True(home.CanUseAssistant);
        Assert.Null(home.AssistantSubscription);
        Assert.Null(home.AssistantDraftOwner);
    }

    [Theory]
    [InlineData("original", "original", true, true)]
    [InlineData("other", "original", true, false)]
    [InlineData("original", "other", true, false)]
    [InlineData("original", "original", false, false)]
    public void Assistant_draft_owner_tracks_registration_and_url_across_feed_changes(
        string nextId, string nextPath, bool enabled, bool sameOwner)
    {
        var original = Feed("original", "https://ninitux.com/sub/original", Server("Old cache", "old.example"));
        var next = Feed(nextId, $"https://ninitux.com/sub/{nextPath}", Server("New cache", "new.example"));
        next.Enabled = enabled;
        var before = AndroidSimpleHomeSources.Read([], [original], _ => null, JsonSerializerOptions.Default);
        var after = AndroidSimpleHomeSources.Read([], [next], _ => null, JsonSerializerOptions.Default);

        Assert.Equal(original.Id, before.AssistantDraftOwner?.Id);
        Assert.Equal(original.Url, before.AssistantDraftOwner?.Url);
        Assert.Equal(sameOwner, before.AssistantDraftOwner == after.AssistantDraftOwner);
        if (!enabled) Assert.Null(after.AssistantDraftOwner);
    }

    private static VlessServerEntry Server(string name, string host, string? transport = null) => new()
    {
        Name = name, Server = host, Port = 443, Transport = new() { Type = transport ?? "tcp" },
    };

    private static SubscriptionEntry Feed(string id, string url, params VlessServerEntry[] rows) => new()
    {
        Id = id, Name = id, Url = url, Servers = [.. rows],
    };
}

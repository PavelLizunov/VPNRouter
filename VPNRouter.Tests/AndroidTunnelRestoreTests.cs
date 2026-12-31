using System.Text.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using static VPNRouter.Android.AndroidSubscriptionRefresh;

namespace VPNRouter.Tests;

[Trait("Category", "Unit")]
public sealed class AndroidTunnelRestoreTests
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Default;
    private const string FeedUrl = "https://feed.example.invalid/servers";
    private const string OtherUrl = "https://other.example.invalid/servers";

    [Theory]
    [InlineData("disable")]
    [InlineData("delete")]
    [InlineData("replace URL")]
    [InlineData("replace route")]
    public void RegistrationChange_RemovesTheSavedConfigAndItsSourceInTheSameWrite(string edit)
    {
        var route = Row("preferred.example.invalid");
        var feed = Feed("primary", FeedUrl, route);
        var fallback = Feed("fallback", OtherUrl, Row("fallback.example.invalid"));
        var prefs = new Preferences(feed, fallback);
        prefs.SavePreparedRoute(feed, route);
        Assert.True(prefs.Restorable);

        List<SubscriptionEntry> next = edit switch
        {
            "disable" => [new() { Id = feed.Id, Url = FeedUrl, Enabled = false, Servers = [route] }, fallback],
            "delete" => [fallback],
            "replace URL" => [Feed(feed.Id, FeedUrl + "/new", route), fallback],
            _ => [Feed(feed.Id, FeedUrl, Row("replacement.example.invalid")), fallback],
        };
        SaveRegistrations([feed, fallback], next, "subscribe", prefs.Read, prefs.Commit, Json);

        Assert.False(prefs.Restorable);
        Assert.Null(prefs.Read(LastGoodConfig));
        Assert.Null(prefs.Read(LastGoodSource));
        Assert.Null(prefs.Read("last_good_per_app_source_prefs"));
        Assert.NotNull(prefs.Read(Subscriptions));
    }

    [Theory]
    [InlineData(VpnConnectionState.Connecting, false)]
    [InlineData(VpnConnectionState.Connected, true)]
    [InlineData(VpnConnectionState.Connected, false)]
    public void ColdPinRespectsTheServiceStateAtCommit(VpnConnectionState state, bool live)
    {
        var a = Row("a.example.invalid");
        var b = Row("b.example.invalid");
        var feed = Feed("active", FeedUrl, a, b);
        var prefs = new Preferences(feed);
        prefs.SavePreparedRoute(feed, a);
        prefs.Values[UiCommand] = "start-a";
        // The picker saw Connecting. At monitor entry A may have finished, or its process may be gone.
        var snapshot = new VpnStateSnapshot(state, null, 1, DateTimeOffset.UnixEpoch);
        var saved = TrySaveFeedSelection(feed, b, null, [feed], prefs.Read,
            changes => { prefs.Commit(changes); return true; }, Json,
            hasConfirmedTunnel: TunnelStateResync.IsConfirmedConnected(snapshot, live));

        Assert.Equal(!live, saved);
        Assert.Equal(live ? 0 : 1, prefs.CommitCount);
        Assert.Equal(RowIdentity(live ? a : b), prefs.Read(SelectedFeedRow));
        Assert.Equal(live, prefs.Restorable);
        Assert.Equal(live, IsCurrentSelection("start-a", prefs.Read));
    }

    [Fact]
    public void SwitchingKeepsTheWorkingPinAndRestoreUntilTheCurrentReplacementIsAccepted()
    {
        var a = Row("a.example.invalid");
        var b = Row("b.example.invalid");
        var c = Row("c.example.invalid");
        var feed = Feed("active", FeedUrl, a, b, c);
        var prefs = new Preferences(feed);
        prefs.SavePreparedRoute(feed, a);
        prefs.Values[FeedSelection] = "auto";
        prefs.Values[UiCommand] = "switch-b";
        var first = ServerSwitch.Stage("switch-b", feed, b, [feed], prefs.Read, false, Json);
        Assert.NotNull(first);
        string? Project(string key) => first.Read(key, prefs.Read);
        var candidate = ResolveForConnect(first.Command, [], first.Feeds, ReadMode(Project), Project, prefs.Commit, Json);
        Assert.NotNull(candidate);
        Assert.Equal(b.Server, candidate.Server);
        Assert.Equal(first.Source, PreparePool(new VlessConfig(), candidate, [], first.Feeds, ReadMode(Project), Project, Json, false));
        Assert.True(first.IsCurrent(prefs.Read, false));

        // A refusal before activation has no saved selection or cache to roll back.
        Assert.Equal(RowIdentity(a), prefs.Read(SelectedFeedRow));
        Assert.True(HasAutoPickedRow(prefs.Read));
        Assert.True(prefs.Restorable);
        prefs.Values[UiCommand] = "switch-c";
        var next = ServerSwitch.Stage("switch-c", feed, c, [feed], prefs.Read, false, Json);
        Assert.NotNull(next);
        Assert.False(first.IsCurrent(prefs.Read, false));
        Assert.True(next.IsCurrent(prefs.Read, false));
        prefs.Commit(new Dictionary<string, string?>(next.Changes)
        {
            [LastGoodConfig] = "accepted", [LastGoodSource] = next.Source,
        });
        Assert.Equal(RowIdentity(c), prefs.Read(SelectedFeedRow));
        Assert.False(HasAutoPickedRow(prefs.Read));
        Assert.True(prefs.Restorable);
        Assert.False(first.IsCurrent(prefs.Read, false));
    }

    [Theory]
    [InlineData(ImportRevision)]
    [InlineData(SupersededSelection)]
    [InlineData(Subscriptions)]
    public void SwitchCannotPublishOverAConcurrentSelectionOrRefresh(string key)
    {
        var feed = Feed("active", FeedUrl, Row("a.example.invalid"), Row("b.example.invalid"));
        var prefs = new Preferences(feed);
        prefs.SavePreparedRoute(feed, feed.Servers[0]);
        prefs.Values[UiCommand] = "switch";
        var next = ServerSwitch.Stage("switch", feed, feed.Servers[1], [feed], prefs.Read, false, Json);
        Assert.NotNull(next);
        prefs.Values[key] = key == Subscriptions ? "[]" : "switch";
        Assert.False(next.IsCurrent(prefs.Read, false));
        Assert.Equal(RowIdentity(feed.Servers[0]), prefs.Read(SelectedFeedRow));
    }

    [Fact]
    public void SavedFeedRoute_RejectsChangedDetourEvenWhenTheSelectedRowStaysTheSame()
    {
        var row = Row("exit.example.invalid");
        row.DetourVia = "hop";
        var hop = Row("original-hop.example.invalid");
        hop.OutboundId = "hop";
        var feed = Feed("primary", FeedUrl, row, hop);
        var prefs = new Preferences(feed);
        prefs.SavePreparedRoute(feed, row);
        Assert.True(prefs.Restorable);

        hop.Server = "replacement-hop.example.invalid";
        prefs.Commit(new Dictionary<string, string?> { [Subscriptions] = JsonSerializer.Serialize(new[] { feed }) });

        Assert.False(prefs.Restorable);
        Assert.Null(prefs.Read(LastGoodConfig));
    }

    [Fact]
    public void ReloadedFeed_WithTheSameRouteAndANullEntry_KeepsItsRestoreIdentity()
    {
        var route = Row("preferred.example.invalid");
        var feed = Feed("primary", FeedUrl, route);
        var prefs = new Preferences(feed);
        prefs.SavePreparedRoute(feed, route);
        Assert.True(prefs.Restorable);

        var refreshedRoute = Row(route.Server);
        refreshedRoute.Name = "New label";
        SaveRegistrations([feed], [Feed(feed.Id, feed.Url, refreshedRoute)], "subscribe", prefs.Read, prefs.Commit, Json);
        prefs.Values[Subscriptions] = JsonSerializer.Serialize(new SubscriptionEntry?[] { null, Feed(feed.Id, feed.Url, refreshedRoute) }, Json);

        Assert.True(prefs.Restorable);
        Assert.Equal("{}", prefs.Read(LastGoodConfig));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DisablingAnUnselectedFeed_InvalidatesOnlyAConfigThatIncludesItsFallback(bool includesFallback)
    {
        var route = Row("preferred.example.invalid");
        var feed = Feed("primary", FeedUrl, route);
        var other = Feed("fallback", OtherUrl, Row("fallback.example.invalid"));
        var prefs = new Preferences(feed, other) { AutoSelect = includesFallback };
        prefs.SavePreparedRoute(feed, route);
        Assert.True(prefs.Restorable);

        var disabled = Feed(other.Id, other.Url, other.Servers[0]);
        disabled.Enabled = false;
        SaveRegistrations([feed, other], [feed, disabled], "subscribe", prefs.Read, prefs.Commit, Json);

        Assert.Equal(!includesFallback, prefs.Restorable);
    }

    [Fact]
    public void RestoreWithoutSourceIdentity_RequiresAFreshConnect()
    {
        var feed = Feed("primary", FeedUrl, Row("preferred.example.invalid"));
        var prefs = new Preferences(feed);
        prefs.SavePreparedRoute(feed, feed.Servers[0]);
        prefs.Values.Remove(LastGoodSource);

        Assert.False(prefs.Restorable);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectionResetClearsCustomAndRestoreStateButPreservesSubscriptions(bool legacy)
    {
        var route = Row("preferred.example.invalid");
        var prefs = new Preferences(Feed("primary", FeedUrl, route),
            Feed("secondary", OtherUrl, Row("second.example.invalid")));
        if (legacy)
        {
            prefs.Values.Remove(Subscriptions);
            prefs.Values[SubscriptionUrl] = FeedUrl;
        }
        prefs.Values["per_app_packages"] = "app.example";
        prefs.Values[ConfigMode] = "custom";
        prefs.Values[CustomJson] = "{}";
        prefs.Values[CustomName] = "My profile";
        prefs.Values[UiCommand] = "before-reset";
        prefs.Values[ImportRevision] = "before-reset";
        prefs.SaveCache(CustomRestoreSource("{}"));
        Assert.True(prefs.Restorable);

        ResetServerSelection(legacy ? [route] : [], prefs.Read, prefs.Commit, Json);

        Assert.Equal(1, prefs.CommitCount);
        Assert.Equal("subscribe", ReadMode(prefs.Read));
        Assert.Equal("subscribe", prefs.Read(ConfigMode));
        Assert.Null(prefs.Read(SelectedFeedId));
        Assert.Null(prefs.Read(SelectedFeedRow));
        Assert.Null(prefs.Read(SelectedName));
        Assert.Null(prefs.Read(SubscriptionUrl));
        Assert.Null(prefs.Read(CustomJson));
        Assert.Null(prefs.Read(CustomName));
        Assert.Null(prefs.Read(LastGoodConfig));
        Assert.Null(prefs.Read(LastGoodSource));
        Assert.False(IsCurrentSelection("before-reset", prefs.Read));
        Assert.NotEqual("before-reset", prefs.Read(ImportRevision));
        Assert.Equal("app.example", prefs.Read("per_app_packages"));
        var saved = JsonSerializer.Deserialize<List<SubscriptionEntry>>(prefs.Read(Subscriptions)!, Json)!;
        Assert.Equal(legacy ? 1 : 2, saved.Count);
        Assert.Same(saved[0], ActiveSubscription(prefs.Read, () => saved));
        Assert.Equal(FeedUrl, saved[0].Url);
        Assert.Equal(route.Server, Assert.Single(saved[0].Servers).Server);
        if (!legacy) Assert.Equal(OtherUrl, saved[1].Url);
    }

    [Theory]
    [InlineData("disabled")]
    [InlineData("rejected")]
    [InlineData("retired")]
    [InlineData("standalone")]
    [InlineData("none")]
    public void SelectionResetDoesNotCreateAnActiveSubscription(string scenario)
    {
        var row = Row("example.invalid");
        var feed = Feed("saved", FeedUrl);
        switch (scenario)
        {
            case "disabled": feed.Enabled = false; feed.Servers.Add(row); break;
            case "rejected": feed.CacheRejected = true; break;
            case "retired": row.Protocol = "dns-tunnel"; feed.Servers.Add(row); break;
            case "standalone": feed.Url = ""; feed.Name = "Manual"; feed.Servers.Add(row); break;
        }
        var prefs = scenario == "none" ? new Preferences() : new Preferences(feed);
        prefs.Values[ConfigMode] = "custom";
        var before = prefs.Read(Subscriptions);
        ResetServerSelection([], prefs.Read, prefs.Commit, Json);

        Assert.Equal("manual", ReadMode(prefs.Read));
        Assert.Null(prefs.Read(ConfigMode));
        Assert.Equal(before, prefs.Read(Subscriptions));
        Assert.Null(ActiveSubscription(prefs.Read, () => [feed]));
    }

    [Fact]
    public void SelectionResetRetriesEnabledEmptyFeedWithoutReusingAnOldBinding()
    {
        var disabled = Feed("old", FeedUrl);
        disabled.Enabled = false;
        var enabled = Feed("enabled", OtherUrl);
        var prefs = new Preferences(disabled, enabled);
        prefs.Values[ConfigMode] = "subscribe";
        prefs.Values[SubscriptionUrl] = disabled.Url;
        prefs.Values[SelectedFeedId] = disabled.Id;
        Assert.Null(ActiveSubscription(prefs.Read, () => [disabled, enabled]));

        ResetServerSelection([], prefs.Read, prefs.Commit, Json);

        Assert.Null(prefs.Read(SelectedFeedId));
        Assert.Null(prefs.Read(SubscriptionUrl));
        Assert.Same(enabled, ActiveSubscription(prefs.Read, () => [disabled, enabled]));
    }

    [Fact]
    public void DocumentWithNullSubscription_RejectsImportAndStorageRecoversSurvivingFeeds()
    {
        var feed = Feed("primary", FeedUrl, Row("preferred.example.invalid"));
        var doc = new ConfigShareDocument { Subscriptions = [null!, feed, null!] };
        var parsed = ConfigShareDocument.TryParse(ConfigShareDocument.Serialize(doc));
        Assert.False(parsed.Ok);
        Assert.Null(parsed.Document);
        Assert.Contains("null entry", parsed.Error);

        var stored = JsonSerializer.Deserialize<List<SubscriptionEntry>>(JsonSerializer.Serialize(doc.Subscriptions), Json);
        Assert.Equal(feed.Id, Assert.Single(NormalizeSubscriptions(stored)).Id);

        var prefs = new Preferences();
        ImportProfile(doc, prefs.Read, prefs.Commit, Json);
        var imported = JsonSerializer.Deserialize<List<SubscriptionEntry>>(prefs.Read(Subscriptions)!, Json);
        Assert.Equal(feed.Id, Assert.Single(imported!).Id);
    }

    private static VlessServerEntry Row(string hostname) => new() { Name = "Server", Server = hostname, Port = 443 };

    private static SubscriptionEntry Feed(string id, string url, params VlessServerEntry[] servers) =>
        new() { Id = id, Url = url, Servers = [.. servers] };

    private sealed class Preferences(params SubscriptionEntry[] feeds)
    {
        internal Dictionary<string, string?> Values { get; } = new()
        {
            [Subscriptions] = JsonSerializer.Serialize(feeds, Json),
        };

        internal bool AutoSelect { get; init; }
        internal bool Restorable => CanRestore(Read, AutoSelect, Json);
        internal int CommitCount { get; private set; }
        internal string? Read(string key) => Values.GetValueOrDefault(key);

        internal void SavePreparedRoute(SubscriptionEntry feed, VlessServerEntry row)
        {
            Values[ConfigMode] = "subscribe";
            Values[SelectedFeedId] = feed.Id;
            Values[SubscriptionUrl] = feed.Url;
            Values[SelectedFeedRow] = RowIdentity(row);
            var selected = ResolveActiveServer([], [.. feeds], "subscribe", Read, null, Json);
            Assert.NotNull(selected);
            SaveCache(PreparePool(new VlessConfig(), selected, [], [.. feeds], "subscribe", Read, Json, AutoSelect));
        }

        internal void SaveCache(string? source)
        {
            Assert.NotNull(source);
            Values[LastGoodSource] = source;
            Values[LastGoodConfig] = "{}";
            Values["last_good_per_app_source_prefs"] = "fixture";
        }

        internal void Commit(IReadOnlyDictionary<string, string?> changes)
        {
            foreach (var (key, value) in InvalidateRestore(changes, Read, AutoSelect, false, Json))
            {
                if (value == null) Values.Remove(key);
                else Values[key] = value;
            }
            CommitCount++;
        }
    }
}

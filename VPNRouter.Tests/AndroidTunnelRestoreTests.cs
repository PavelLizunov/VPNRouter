using System.Text.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using static VPNRouter.Android.AndroidSubscriptionRefresh;

namespace VPNRouter.Tests;

public sealed class AndroidTunnelRestoreTests
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Default;
    private const string FeedUrl = "https://feed.example.invalid/servers";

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
    public void RestoreWithoutSourceIdentity_RequiresAFreshConnect()
    {
        var feed = Feed("primary", FeedUrl, Row("preferred.example.invalid"));
        var prefs = new Preferences(feed);
        prefs.SavePreparedRoute(feed, feed.Servers[0]);
        prefs.Values.Remove(LastGoodSource);

        Assert.False(prefs.Restorable);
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

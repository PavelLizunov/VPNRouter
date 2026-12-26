using System.Text;
using System.Text.Json;
using VPNRouter.Android;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

[Collection(SubscriptionFetcherCollection.Name)]
public sealed class ProviderAutoHintsTests
{
    private const string Feed = "https://ninitux.com/sub/fixture-hints";
    private const string Code = "838c4c2573848f58e74332341a7ca6bc5cd86a8aec7d644137d53b4d597f10f5";
    private const string Earlier = $"v1;{Code}:vless:+";

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch.AddDays(1);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static VlessServerEntry Row(string ip = "8.8.8.8") =>
        new() { Name = ip, Server = ip, Port = 443, Uuid = "fixture" };

    [Fact]
    public void ExactRefreshAndNetworkAreRequiredEvenWhenResponsesShareATimestamp()
    {
        var clock = new Clock();
        var hints = new ProviderAutoHints(clock);
        var row = Row();
        var before = hints.Network;
        var empty = hints.Refreshed(Feed, before, null);
        var generation = hints.Refreshed(Feed, before, Earlier);
        var later = hints.Refreshed(Feed, before, $"v1;{Code}:vless:-");
        Assert.Equal(0, hints.Priority((Feed, empty), row));
        Assert.Equal(1, hints.Priority((Feed, generation), row));
        Assert.Equal(-1, hints.Priority((Feed, later), row));
        Assert.Equal(0, hints.Priority((Feed + "2", generation), row));
        Assert.Equal(0, hints.Priority((Feed, generation), Row("1.1.1.1")));
        Assert.Equal(0, new ProviderAutoHints(clock).Priority((Feed, generation), row));
        var feed = new SubscriptionEntry { Url = Feed, LastRefreshedAt = generation, CacheRejected = true };
        Assert.Equal(0, hints.Priority(feed, row));
        feed.CacheRejected = false;
        Assert.Equal(1, hints.Priority(feed, row));
        row.Transport = new() { Type = "ws" };
        Assert.Equal(0, hints.Priority(feed, row));
        row.Transport = new();
        row.DetourVia = "required";
        Assert.Equal(0, hints.Priority(feed, row));
        row.DetourVia = string.Empty;
        row.DirectIpv6 = "2001:db8::1";
        Assert.Equal(0, hints.Priority(feed, row));
        row.DirectIpv6 = null;
        clock.Now = generation.AddMinutes(5);
        Assert.Equal(0, hints.Priority(feed, row));
        feed.LastRefreshedAt = hints.Refreshed(Feed, before, Earlier);
        hints.NetworkChanged();
        Assert.Equal(0, hints.Priority(feed, row));
        feed.LastRefreshedAt = hints.Refreshed(Feed, before, Earlier);
        Assert.Equal(0, hints.Priority(feed, row));
        clock.Now = clock.Now.AddHours(-1);
        hints.Refreshed(Feed, hints.Network, Earlier);
        feed.LastRefreshedAt = hints.Refreshed(Feed, hints.Network, Earlier);
        Assert.Equal(1, hints.Priority(feed, row));
    }

    [Fact]
    public void InvalidOrDuplicateEvidenceDiscardsTheWholeHeader()
    {
        var hints = new ProviderAutoHints(new Clock());
        var bound = Earlier + string.Concat(Enumerable.Range(1, 47).Select(i => $";{i:x64}:tuic:-"));
        Assert.Equal(1, hints.Priority((Feed, hints.Refreshed(Feed, 0, bound)), Row()));
        foreach (var malformed in new[] {
            "", $"v2;{Code}:vless:+", Earlier + ";", Earlier + ", " + Earlier, Earlier + $";{Code}:vless:-",
            Earlier + $";{Code}:vless:+", Earlier + $";{Code}:vmess:+", Earlier + $";{Code}:ws:0",
            Earlier + $";{Code.ToUpperInvariant()}:ws:-", bound + $";{Code}:tuic:+", Earlier + new string('a', 4096)
        })
            Assert.Equal(0, hints.Priority((Feed, hints.Refreshed(Feed, 0, malformed)), Row()));
    }

    [Theory]
    [InlineData(Feed, Feed, true, true)]
    [InlineData(Feed, "https://ninitux.com/sub/other", true, false)]
    [InlineData(Feed, "https://example.invalid/sub/fixture-hints", true, false)]
    [InlineData(Feed, null, true, false)]
    [InlineData("https://other.invalid/sub/test", Feed, false, false)]
    [InlineData("http://ninitux.com/sub/test", Feed, false, false)]
    public async Task OnlyOfficialFeedsCarryHintsAcrossAndroidReload(string url, string? final, bool offered, bool used)
    {
        var id = Guid.NewGuid().ToString();
        string Link(string server) => $"vless://{id}@{server}:443?security=reality&type=tcp&sid=1234&sni=edge.example" +
            $"&pbk=AQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0eHyA#{server}";
        var body = string.Join("\n", Link("1.1.1.1"), Link("8.8.8.8"), Link("9.9.9.9"));
        var reply = new HttpResponse(200, new Dictionary<string, string>
        {
            ["x-vpnrouter-auto-hints"] = Earlier, ["subscription-userinfo"] = "total=1024"
        }, Encoding.UTF8.GetBytes(body), TimeSpan.Zero) { FinalUri = final == null ? null : new Uri(final) };
        var http = new FakeHttpClient().Setup(url, reply);
        var previous = SubscriptionFetcher.Http;
        var feed = new SubscriptionEntry { Url = url };
        try
        {
            SubscriptionFetcher.Http = http;
            Assert.Equal(3, await SubscriptionFetcher.RefreshEntryAsync(feed, ct: TestContext.Current.CancellationToken));
        }
        finally { SubscriptionFetcher.Http = previous; }
        var request = Assert.Single(http.SentRequests);
        Assert.Equal(offered, request.Headers!["X-VPNRouter-Capabilities"].Contains("auto-hints-v1", StringComparison.Ordinal));
        Assert.Equal("total=1024", feed.UserInfo);
        var json = JsonSerializer.Serialize(feed);
        Assert.DoesNotContain(Code, json, StringComparison.Ordinal);
        var reloaded = JsonSerializer.Deserialize<SubscriptionEntry>(json)!;
        var saved = AndroidSubscriptionRefresh.AutoPickSource.Capture("subscribe", url,
            new(reloaded, reloaded.Servers[2]), null, "off");
        string[] Order() => AndroidSubscriptionRefresh.AutoCandidates([reloaded], saved)
            .Select(choice => choice.Row.Server).ToArray();
        string[] normal = ["9.9.9.9", "1.1.1.1", "8.8.8.8"];
        Assert.Equal(used ? ["8.8.8.8", "9.9.9.9", "1.1.1.1"] : normal, Order());
        Assert.Equal(feed.Servers.Select(SubscriptionEntry.RowKey), reloaded.Servers.Select(SubscriptionEntry.RowKey));
        reloaded.Servers[2].DirectIpv6 = "2001:db8::1";
        Assert.Equal("9.9.9.9", Order()[0]);
        reloaded.Servers[2].DirectIpv6 = null;
        ProviderAutoHints.Shared.NetworkChanged();
        Assert.Equal(normal, Order());
    }

    [Fact]
    public async Task DetachedAndRedirectedResponsesCannotPromoteAnExit()
    {
        var token = TestContext.Current.CancellationToken;
        const string next = "https://other.invalid/feed";
        var body = Encoding.UTF8.GetBytes($"vless://{Guid.NewGuid()}@8.8.8.8:443?security=reality&type=tcp" +
            "&sid=1234&sni=edge.example&pbk=AQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0eHyA#one");
        var ok = new HttpResponse(200, new Dictionary<string, string> { [ProviderAutoHints.Header] = Earlier },
            body, TimeSpan.Zero) { FinalUri = new Uri(Feed) };
        var redirect = new HttpResponse(302, new Dictionary<string, string> { ["Location"] = next }, [], TimeSpan.Zero);
        var http = new FakeHttpClient().SetupSequence(Feed, ok, ok, redirect).Setup(next, ok);
        var previous = SubscriptionFetcher.Http;
        var hints = ProviderAutoHints.Shared;
        var feed = new SubscriptionEntry { Url = Feed };
        try
        {
            SubscriptionFetcher.Http = http;
            var detached = await SubscriptionCacheUpdate.FetchAsync(feed, null, token);
            Assert.False(SubscriptionCacheUpdate.TryPublish([detached], [], null, out _));
            Assert.Equal(0, hints.Priority(detached.Candidate, Row()));
            var update = await SubscriptionCacheUpdate.FetchAsync(feed, null, token);
            Assert.True(SubscriptionCacheUpdate.TryPublish([update], [feed], null, out _));
            Assert.Equal(1, hints.Priority(feed, Row()));
            var old = (feed.Url, feed.LastRefreshedAt);
            Assert.Equal(1, await SubscriptionFetcher.RefreshEntryAsync(feed, ct: token));
            Assert.DoesNotContain(ProviderAutoHints.Capability, http.SentRequests[^1].Headers!["X-VPNRouter-Capabilities"]);
            Assert.Equal(0, hints.Priority(old, Row()));
            Assert.Equal(0, hints.Priority(feed, Row()));
        }
        finally { SubscriptionFetcher.Http = previous; }
    }

    [Theory]
    [InlineData(ServerProbeStatus.Unknown)]
    [InlineData(ServerProbeStatus.Unreachable)]
    [InlineData(ServerProbeStatus.Ok)]
    public async Task FailoverProbesInHintOrderButUsesOriginalFallbackOrFastestVerified(ServerProbeStatus status)
    {
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        var feed = new SubscriptionEntry { Url = Feed, Servers = [Row("9.9.9.9"), Row("1.1.1.1"), Row()] };
        feed.LastRefreshedAt = ProviderAutoHints.Shared.Refreshed(Feed, ProviderAutoHints.Shared.Network, Earlier);
        settings.App.Subscriptions = [feed];
        settings.App.SubscriptionPreference = new()
        {
            Automatic = true, FeedId = feed.Id, RowKey = SubscriptionEntry.RowKey(feed.Servers[0])
        };
        var checkedIps = new List<string>();
        var engine = new AutoFailoverEngine(settings, new ConfigSanityCheck(), store: new InMemorySettingsStore())
        {
            ProbeCandidate = (row, _) =>
            {
                checkedIps.Add(row.Server);
                return Task.FromResult(new ServerProbeResult(status, row.Server == "8.8.8.8" ? 80 : 10, null));
            }
        };
        var result = await engine.HandleDeadConfigAsync("offline", TestContext.Current.CancellationToken);
        Assert.Equal(new[] { "8.8.8.8", "1.1.1.1" }, checkedIps);
        Assert.Equal("1.1.1.1", result.NewActiveServer);
    }

    [Fact]
    public async Task LocalExclusionsAndManualSelectionRemainStrongerThanTheHint()
    {
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.SuperStrictMode = true;
        var feed = new SubscriptionEntry { Url = Feed, Servers = [Row("9.9.9.9"), Row("1.1.1.1"), Row()] };
        feed.LastRefreshedAt = ProviderAutoHints.Shared.Refreshed(Feed, ProviderAutoHints.Shared.Network, Earlier);
        settings.App.Subscriptions = [feed];
        settings.App.SubscriptionPreference = new()
        {
            Automatic = true, FeedId = feed.Id, RowKey = SubscriptionEntry.RowKey(feed.Servers[0])
        };
        var probes = 0;
        var rejected = new Dictionary<(string Feed, string Row), long>();
        Task<SubscriptionServerPreference?> Pick() =>
            AutomaticExitMonitor.FindAlternativeAsync(settings, (_, _) =>
            {
                Interlocked.Increment(ref probes);
                throw new InvalidOperationException();
            }, TestContext.Current.CancellationToken, rejected);
        Assert.Equal("8.8.8.8", (await Pick())?.Preferred(settings.App)?.Server.Server);
        var hinted = (feed.Id, SubscriptionEntry.RowKey(feed.Servers[2]));
        rejected[hinted] = 1;
        Assert.Equal("1.1.1.1", (await Pick())?.Preferred(settings.App)?.Server.Server);
        rejected[(feed.Id, SubscriptionEntry.RowKey(feed.Servers[1]))] = 2;
        Assert.Equal("8.8.8.8", (await Pick())?.Preferred(settings.App)?.Server.Server);
        rejected[hinted] = 3;
        Assert.Equal("1.1.1.1", (await Pick())?.Preferred(settings.App)?.Server.Server);
        settings.App.SubscriptionPreference.Automatic = false;
        Assert.Null(await Pick());
        Assert.Equal(0, probes);
    }
}

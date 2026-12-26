using System.Text;
using System.Text.Json;
using VPNRouter.Android;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

[Collection(SubscriptionFetcherCollection.Name)]
public sealed class ReportSubscriptionOriginTests
{
    private const string Feed = "https://ninitux.com/sub/test-origin";
    private const string Mirror = "https://other.invalid/feed";

    [Theory]
    [InlineData(null, false)]
    [InlineData(Mirror, false)]
    [InlineData(Feed, true)]
    public async Task OnlyConfirmedFirstHopRowsAreReportableAfterPublicationAndReload(string? final, bool allowed)
    {
        var feed = new SubscriptionEntry { Url = Feed };
        var previous = SubscriptionFetcher.Http;
        try
        {
            SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, Reply(final));
            var update = await SubscriptionCacheUpdate.FetchAsync(feed, null, TestContext.Current.CancellationToken);
            Assert.True(SubscriptionCacheUpdate.TryPublish([update], [feed], null, out _));
            Assert.False(update.Failed);
            AssertEligibility(feed, allowed);

            var reloaded = JsonSerializer.Deserialize<SubscriptionEntry>(JsonSerializer.Serialize(feed))!;
            AssertEligibility(reloaded, allowed);
            Assert.False(new ReportSubscriptionOrigin().IsVerified(reloaded));
            if (!allowed) return;

            reloaded.Servers[0].Port++;
            AssertEligibility(reloaded, false);
            reloaded.Servers[0].Port--;
            reloaded.LastRefreshedAt = reloaded.LastRefreshedAt!.Value.AddTicks(1);
            AssertEligibility(reloaded, false);
        }
        finally { SubscriptionFetcher.Http = previous; }
    }

    [Fact]
    public async Task RedirectBackToOriginalUrlPreservesTheListButCannotInheritOrRestoreTrust()
    {
        var feed = new SubscriptionEntry { Url = Feed };
        var ok = Reply(Feed);
        var redirect = new HttpResponse(302, new Dictionary<string, string> { ["Location"] = Mirror }, [], TimeSpan.Zero);
        var http = new FakeHttpClient().SetupSequence(Feed, ok, redirect, ok).Setup(Mirror, ok);
        var previous = SubscriptionFetcher.Http;
        try
        {
            SubscriptionFetcher.Http = http;
            foreach (var allowed in new[] { true, false, true })
            {
                Assert.Equal(1, await SubscriptionFetcher.RefreshEntryAsync(feed, ct: TestContext.Current.CancellationToken));
                AssertEligibility(feed, allowed);
            }
            Assert.Equal(4, http.SentRequests.Count);
            Assert.DoesNotContain(ProviderAutoHints.Capability, http.SentRequests[2].Headers!["X-VPNRouter-Capabilities"]);
        }
        finally { SubscriptionFetcher.Http = previous; }
    }

    private static HttpResponse Reply(string? final)
    {
        var row = BackgroundProbeTargetTests.DirectReality("8.8.8.8");
        var uri = $"vless://{row.Uuid}@{row.Server}:443?security=reality&type=tcp&sid={row.Reality.ShortId}" +
            $"&sni=edge.example&pbk={row.Reality.PublicKey}#fixture";
        // Origin is verifiable even when the server returns no ordering hints.
        return new HttpResponse(200, new Dictionary<string, string>(), Encoding.UTF8.GetBytes(uri), TimeSpan.Zero)
        { FinalUri = final == null ? null : new Uri(final) };
    }

    private static void AssertEligibility(SubscriptionEntry feed, bool allowed)
    {
        var row = Assert.Single(feed.Servers);
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        var snapshot = SettingsLoader.Copy(settings);
        var manual = ConnectionReportTarget.FromSubscription(snapshot, feed.Id, SubscriptionEntry.RowKey(row), false);
        Assert.Equal(allowed, manual != null);
        Assert.Equal(allowed ? 1 : 0, BackgroundProbeTarget.CollectFromSettings(snapshot).Count);

        // Android must still build the ordinary connection for an untrusted cache.
        string? Read(string key) => key switch
        {
            AndroidSubscriptionRefresh.SubscriptionUrl => feed.Url,
            AndroidSubscriptionRefresh.SelectedFeedId => feed.Id,
            AndroidSubscriptionRefresh.SelectedFeedRow => AndroidSubscriptionRefresh.RowIdentity(row),
            _ => null
        };
        var feeds = new List<SubscriptionEntry> { feed };
        Assert.Same(row, AndroidSubscriptionRefresh.ResolveActiveServer([], feeds, "subscribe", Read, null, JsonSerializerOptions.Default));
        var observed = new List<ConnectionReportTarget?>();
        var capture = AndroidSubscriptionRefresh.CaptureSources(row, feeds, Read, observed.Add);
        capture(new SingBoxConfig { Outbounds = [ConfigGenerator.BuildVlessOutbound(row, "proxy")] });
        Assert.Equal(allowed, Assert.Single(observed) != null);
    }
}

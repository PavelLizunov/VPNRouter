using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SubscriptionFetcherCollection.Name)]
public sealed class SubscriptionRejectionJournalTests : IDisposable
{
    private const string Feed = "https://registered.invalid/sub";
    private const string Unsupported = "hy2://fixture@stale.invalid:443?insecure=1&pinSHA256=fixture#node";
    private const string Compatible = "hy2://fixture@good.invalid:443?sni=good.invalid#node";
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("vpnrouter-revocation-");
    private readonly IHttpClient _originalHttp = SubscriptionFetcher.Http;

    public void Dispose()
    {
        SubscriptionFetcher.Http = _originalHttp;
        _directory.Delete(recursive: true);
    }

    [Fact]
    public async Task CancelledFetchDoesNotRecordRejectionFromLateResponse()
    {
        var journal = new SubscriptionRejectionJournal(Path.Combine(_directory.FullName, "config.yaml"));
        var feed = new SubscriptionEntry { Url = Feed, LastRefreshedAt = DateTimeOffset.UnixEpoch };
        var http = new ControlledSubscriptionResponse(new FakeHttpClient().Setup(Feed, Unsupported), ignoreCancellation: true);
        SubscriptionFetcher.Http = http;
        using var cancellation = new CancellationTokenSource();
        var timeout = TimeSpan.FromSeconds(10);
        var ct = TestContext.Current.CancellationToken;

        var fetch = SubscriptionCacheUpdate.FetchAsync(feed, null, cancellation.Token, journal);
        try
        {
            await http.Request.WaitAsync(timeout, ct);
            cancellation.Cancel();
            http.Release();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fetch.WaitAsync(timeout, ct));
            Assert.False(journal.IsCacheRevoked(Feed, feed.LastRefreshedAt));
        }
        finally
        {
            http.Release();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RejectedCacheCannotReturnAfterReloadAnd503(bool legacy)
    {
        var path = Path.Combine(_directory.FullName, "config.yaml");
        var store = RealSettingsStore.Instance;
        var saved = new AppSettings().EnsureSane();
        saved.App.ConfigMode = " subscribe ";
        var stale = ServerUriParser.Parse("hy2://fixture@stale.invalid:443?insecure=1#node");
        if (legacy)
        {
            saved.App.SubscriptionUrl = Feed;
            saved.App.SubscriptionServers = [stale];
        }
        else saved.App.Subscriptions = [new SubscriptionEntry { Url = Feed, Servers = [stale], LastRefreshedAt = DateTimeOffset.UtcNow }];
        saved.Vless.Servers = [stale];
        store.Save(saved, path);

        var ct = TestContext.Current.CancellationToken;
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, "", statusCode: 503);
        var beforeRejection = store.Load(path);
        var journal = new SubscriptionRejectionJournal(path);
        Assert.Equal(1, await SubscriptionResolver.ResolveAsync(beforeRejection, true, null, ct, journal));
        Assert.Equal("stale.invalid", Assert.Single(VlessServersResolver.GetActiveServers(beforeRejection)).Server);

        var diskBefore = File.ReadAllText(path);
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, Unsupported);
        await Assert.ThrowsAsync<UnsupportedServerOptionException>(() =>
            SubscriptionResolver.ResolveAsync(store.Load(path), true, null, ct, journal));
        Assert.Equal(diskBefore, File.ReadAllText(path));
        var marker = Assert.Single(Directory.GetFiles(path + ".rejected-subscriptions"),
            file => Path.GetFileName(file) != ".spawn-order");
        Assert.Equal(64, Path.GetFileName(marker).Length);
        Assert.Equal(0L, new FileInfo(marker).Length);

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, "", statusCode: 503);
        var restarted = store.Load(path);
        Assert.Empty(VlessServersResolver.Resolve(restarted));
        Assert.Empty(VlessServersResolver.GetActiveServers(SettingsLoader.Copy(restarted)));
        await Assert.ThrowsAsync<UnsupportedServerOptionException>(() =>
            SubscriptionResolver.ResolveAsync(restarted, true, null, ct, new SubscriptionRejectionJournal(path)));

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, Compatible);
        var recovered = store.Load(path);
        Assert.Equal(1, await SubscriptionResolver.ResolveAsync(recovered, true, null, ct, journal));
        Assert.Equal("good.invalid", Assert.Single(VlessServersResolver.GetActiveServers(recovered)).Server);
        Assert.False(Assert.Single(recovered.App.Subscriptions).CacheRejected);
    }
}

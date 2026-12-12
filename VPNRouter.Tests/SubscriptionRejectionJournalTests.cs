using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SubscriptionFetcherCollection.Name)]
public sealed class SubscriptionRejectionJournalTests : IDisposable
{
    private const string Feed = "https://registered.invalid/sub";
    private const string Other = "https://neighbor.invalid/sub";
    private const string Unsupported = "hy2://fixture@stale.invalid:443?insecure=1&pinSHA256=fixture#node";
    private const string Compatible = "hy2://fixture@good.invalid:443?sni=good.invalid#node";
    private const string StaleDirect = "vless://00000000-0000-4000-8000-000000000001@stale.invalid:443?security=none#old";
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

    [Fact]
    public void SpawnOrderContendsAcrossJournalInstancesWithoutChangingRejectionRevision()
    {
        var path = Path.Combine(_directory.FullName, "config.yaml");
        var launcher = new SubscriptionRejectionJournal(path);
        var writer = new SubscriptionRejectionJournal(path);
        var feed = new SubscriptionEntry { Url = Feed };
        var revision = launcher.CaptureRevision();

        using (launcher.EnterSpawnOrder())
        {
            Assert.Throws<IOException>(() => writer.EnterSpawnOrder(TimeSpan.Zero));
            Assert.Equal(revision, writer.CaptureRevision());
        }

        writer.Record(new(feed, [], feed, true, "Hysteria2 pinSHA256"));
        using var next = launcher.EnterSpawnOrder(TimeSpan.Zero);
        Assert.True(launcher.IsCacheRevoked(Feed, null));
        Assert.NotEqual(revision, launcher.CaptureRevision());
    }

    [Fact]
    public void AcceptedAdmissionKeepsItsGenerationButSkipsAlreadyClearedFeeds()
    {
        var journal = new SubscriptionRejectionJournal(Path.Combine(_directory.FullName, "config.yaml"));
        var settings = new AppSettings().EnsureSane();
        settings.App.ConfigMode = " subscribe ";
        var rejected = new SubscriptionEntry { Url = Feed, CacheRejected = true };
        var accepted = new SubscriptionEntry { Url = Other, LastRefreshedAt = DateTimeOffset.UtcNow };
        settings.App.Subscriptions = [rejected, accepted];
        journal.Record(new(rejected, [], rejected, true, "Hysteria2 pinSHA256"));

        var admitted = journal.CaptureAdmission(settings);
        Assert.True(admitted());
        var replacement = new SubscriptionEntry { Url = Other, LastRefreshedAt = accepted.LastRefreshedAt!.Value.AddTicks(1) };
        settings.App.Subscriptions = [rejected, replacement];
        journal.Record(new(accepted, [], accepted, true, "Hysteria2 pinSHA256", accepted.LastRefreshedAt));

        Assert.False(admitted());
        Assert.True(journal.CaptureAdmission(settings)());
    }

    [Fact]
    public void RetireRevokedCaches_KeepsRetiredSelectionWithoutRetainingRevokedPayload()
    {
        var journal = new SubscriptionRejectionJournal(Path.Combine(_directory.FullName, "config.yaml"));
        var retired = new VlessServerEntry { Name = "node", Protocol = "dns-tunnel", Server = "retired.invalid" };
        var stale = ServerUriParser.Parse(StaleDirect);
        var supported = ServerUriParser.Parse(Compatible);
        var feed = new SubscriptionEntry { Url = Feed, Servers = [retired, stale] };
        var neighbor = new SubscriptionEntry { Url = Other, Servers = [supported] };
        var settings = new AppSettings
        {
            App = new()
            {
                ConfigMode = "subscribe", Subscriptions = [feed, neighbor],
                ActiveSubscriptionId = feed.Id, ActiveSubscriptionServer = retired.Name,
            },
        };
        journal.RecordEvictions(Feed, [null], "fixture");

        Assert.True(journal.RetireRevokedCaches(settings));
        Assert.Same(retired, Assert.Single(feed.Servers));
        Assert.False(journal.HasRevokedCache(settings));
        Assert.False(journal.RetireRevokedCaches(settings));
        Assert.Same(supported, Assert.Single(VlessServersResolver.Resolve(settings)));
        Assert.Empty(VlessServersResolver.GetActiveServers(settings));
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

    [Fact]
    public async Task VlessSecurityRejectionRevokesTheOldLaunchAndRetainsTheUnavailableLegacyPin()
    {
        const string oldUri = "vless://00000000-0000-4000-8000-000000000001@old.invalid:443?security=none#same";
        const string siblingUri = "vless://00000000-0000-4000-8000-000000000002@new.invalid:443?security=none#same";
        var old = ServerUriParser.Parse(oldUri);
        var sibling = ServerUriParser.Parse(siblingUri);
        var feed = new SubscriptionEntry { Url = Feed, Servers = [old] };
        var neighbour = new SubscriptionEntry { Url = Other, Servers = [sibling] };
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed, neighbour];
        settings.App.ActiveSubscriptionId = feed.Id;
        settings.App.ActiveSubscriptionServer = old.Name;
        settings.Vless.Servers = [old];
        var reopened = SettingsLoader.Copy(settings);
        var journal = new SubscriptionRejectionJournal(Path.Combine(_directory.FullName, "vless-security.yaml"));
        var mayLaunch = journal.CaptureAdmission(settings);
        Assert.True(mayLaunch());
        SubscriptionFetcher.Http = new FakeHttpClient()
            .Setup(Feed, oldUri.Replace("#", "&pqv=synthetic-verification#", StringComparison.Ordinal) + "\n" + siblingUri)
            .Setup(Other, "", statusCode: 503);
        var ct = TestContext.Current.CancellationToken;

        var error = await Assert.ThrowsAsync<UnsupportedServerOptionException>(() =>
            SubscriptionResolver.ResolveAsync(settings, true, null, ct, journal));
        Assert.Equal("VLESS pqv", error.Option);
        Assert.Equal(sibling.Server, Assert.Single(feed.Servers).Server);
        Assert.Equal(SubscriptionEntry.RowKey(old), settings.App.SubscriptionPreference?.RowKey);
        Assert.Empty(VlessServersResolver.GetActiveServers(settings));
        Assert.Throws<TunnelLaunchRejectedException>(() => SubscriptionRejectionJournal.AdmitSpawn(journal, mayLaunch));
        Assert.True(journal.CaptureAdmission(settings)());

        Assert.True(journal.RetireRevokedCaches(reopened));
        Assert.Equal(SubscriptionEntry.RowKey(old), reopened.App.SubscriptionPreference?.RowKey);
        Assert.Empty(VlessServersResolver.GetActiveServers(reopened));
    }

    [Fact]
    public async Task RejectionIsRecordedBeforeAnotherFeedIsCancelled()
    {
        var path = Path.Combine(_directory.FullName, "config.yaml");
        var settings = new AppSettings().EnsureSane();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions =
        [
            new() { Url = Feed, Servers = [ServerUriParser.Parse(StaleDirect)] },
            new() { Url = Other }
        ];
        RealSettingsStore.Instance.Save(settings, path);
        var journal = new SubscriptionRejectionJournal(path);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var http = new PendingNeighbor(new FakeHttpClient().Setup(Feed, Unsupported));
        SubscriptionFetcher.Http = http;
        var resolving = SubscriptionResolver.ResolveAsync(settings, true, null, cancellation.Token, journal);
        try
        {
            await http.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellation.Token);
            Assert.Empty(RealSettingsStore.Instance.Load(path).App.Subscriptions[0].Servers);
        }
        finally { cancellation.Cancel(); }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => resolving);

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, "", statusCode: 503).Setup(Other, "", statusCode: 503);
        await Assert.ThrowsAsync<UnsupportedServerOptionException>(() =>
            SubscriptionResolver.ResolveAsync(RealSettingsStore.Instance.Load(path), true, null,
                TestContext.Current.CancellationToken, new SubscriptionRejectionJournal(path)));
    }

    [Fact]
    public async Task FailedJournalWriteStillStopsTheNextAttemptInTheSameProcess()
    {
        var path = Path.Combine(_directory.FullName, "config.yaml");
        File.WriteAllText(path + ".rejected-subscriptions", "fixture blocks directory creation");
        var settings = new AppSettings().EnsureSane();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [new() { Url = Feed, Servers = [ServerUriParser.Parse(StaleDirect)] }];
        var ct = TestContext.Current.CancellationToken;
        var feed = Assert.Single(settings.App.Subscriptions);
        Assert.Throws<UnsupportedServerOptionException>(() => new SubscriptionRejectionJournal(path)
            .Record(new(feed, feed.Servers, feed, true, "Hysteria2 pinSHA256")));

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, "", statusCode: 503);
        await Assert.ThrowsAsync<UnsupportedServerOptionException>(() =>
            SubscriptionResolver.ResolveAsync(settings, true, null, ct, new SubscriptionRejectionJournal(path)));
        Assert.Empty(Assert.Single(settings.App.Subscriptions).Servers);
    }

    [Fact]
    public async Task LegacyProjectionStillChecksOriginalGenerationAtSpawnAfter503()
    {
        var path = Path.Combine(_directory.FullName, "cli-config.yaml");
        var store = RealSettingsStore.Instance;
        var saved = new AppSettings().EnsureSane();
        saved.App.ConfigMode = "subscribe";
        saved.App.SubscriptionUrl = Feed;
        saved.App.SubscriptionServers = [ServerUriParser.Parse(StaleDirect)];
        store.Save(saved, path);
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, "", statusCode: 503);
        var settings = store.Load(path);
        var launcher = new SubscriptionRejectionJournal(path);
        Assert.Equal(1, await SubscriptionResolver.ResolveAsync(settings, true, null,
            TestContext.Current.CancellationToken, launcher));
        Assert.Equal("generated", settings.App.ConfigMode);
        var accepted = launcher.CaptureAdmission(SettingsLoader.Copy(settings));
        Assert.True(accepted());

        var feed = Assert.Single(settings.App.Subscriptions);
        new SubscriptionRejectionJournal(path).Record(new(feed, [], feed, true, "Hysteria2 pinSHA256"));

        Assert.Throws<TunnelLaunchRejectedException>(() => SubscriptionRejectionJournal.AdmitSpawn(launcher, accepted));
        Assert.False(launcher.CaptureAdmission(settings)());
    }

    [Fact]
    public void DisabledFeedRejectionDoesNotBarEnabledNeighbor()
    {
        var journal = new SubscriptionRejectionJournal(Path.Combine(_directory.FullName, "config.yaml"));
        var settings = new AppSettings().EnsureSane();
        settings.App.ConfigMode = "subscribe";
        var disabled = new SubscriptionEntry { Url = Feed, Enabled = false, Servers = [ServerUriParser.Parse(StaleDirect)] };
        var enabled = new SubscriptionEntry { Url = Other, Servers = [ServerUriParser.Parse(Compatible)] };
        settings.App.Subscriptions = [disabled, enabled];
        journal.Record(new(disabled, [], disabled, true, "Hysteria2 pinSHA256"));

        Assert.False(journal.RetireRevokedCaches(settings));
        Assert.True(journal.CaptureAdmission(settings)());
        disabled.Enabled = true;
        Assert.False(journal.CaptureAdmission(settings)());
    }

    [Fact]
    public void GeneratedMirrorCapturesLegacyGenerationBesideDifferentSameUrlCache()
    {
        var path = Path.Combine(_directory.FullName, "config.yaml");
        var journal = new SubscriptionRejectionJournal(path);
        var settings = new AppSettings().EnsureSane();
        settings.App.ConfigMode = "generated";
        var legacy = ServerUriParser.Parse(StaleDirect);
        var registered = ServerUriParser.Parse(Compatible);
        var generation = DateTimeOffset.UtcNow;
        settings.App.SubscriptionUrl = Feed;
        settings.App.SubscriptionServers = [legacy];
        settings.App.Subscriptions = [new() { Url = Feed, Servers = [registered], LastRefreshedAt = generation }];
        settings.Vless.Servers = [legacy];
        settings.Vless.ActiveServer = legacy.Name;
        settings.Vless.ActiveServerRow = SubscriptionEntry.RowKey(legacy);
        SettingsLoader.Save(settings, path);

        var admitted = journal.CaptureAdmission(SettingsLoader.Load(path));
        Assert.True(admitted());
        journal.RecordEvictions(Feed, [generation], "fixture");
        Assert.True(admitted());
        Assert.True(journal.CaptureAdmission(SettingsLoader.Load(path))());

        journal.RecordEvictions(Feed, [null], "fixture");
        Assert.False(admitted());
        Assert.False(new SubscriptionRejectionJournal(path).CaptureAdmission(SettingsLoader.Load(path))());
    }

    [Theory]
    [InlineData("flow")]
    [InlineData("reality")]
    public void ScalarWithDistinctPreservedFieldsDoesNotMatchLegacyMirror(string difference)
    {
        var scalar = new VlessConfig { Server = "exit.invalid", Uuid = Guid.NewGuid().ToString() };
        var feedRow = scalar.GetLegacyScalarServer()!;
        feedRow.Transport = new() { Type = "ws", Path = "/feed" };
        var source = new SubscriptionCacheProjection([[feedRow]]);
        Assert.NotNull(source.LegacyMirrorKeys(scalar));

        if (difference == "flow") scalar.Flow = "xtls-rprx-vision";
        else scalar.Reality = new VlessRealityConfig { ServerName = "independent.invalid" };

        Assert.Null(source.LegacyMirrorKeys(scalar));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisabledRevokedGenerationCannotReturnThroughManualFallback(bool scalar)
    {
        var journal = new SubscriptionRejectionJournal(Path.Combine(_directory.FullName, "config.yaml"));
        var settings = new AppSettings().EnsureSane();
        settings.App.ConfigMode = " subscribe ";
        var cached = ServerUriParser.Parse(StaleDirect);
        var disabled = new SubscriptionEntry { Url = Feed, Enabled = false, Servers = [cached], LastRefreshedAt = DateTimeOffset.UtcNow };
        var enabled = new SubscriptionEntry { Url = Other };
        settings.App.Subscriptions = [disabled, enabled];
        if (scalar)
        {
            settings.Vless.Server = cached.Server;
            settings.Vless.Port = cached.Port;
            settings.Vless.Uuid = cached.Uuid;
            settings.Vless.Security = cached.Security;
        }
        else
        {
            var detached = ServerUriParser.Parse(StaleDirect);
            detached.Name = "legacy copy";
            settings.Vless.Servers = [detached];
        }

        var admitted = journal.CaptureAdmission(settings);
        Assert.True(admitted());
        journal.Record(new(disabled, disabled.Servers, disabled, true, "Hysteria2 pinSHA256", disabled.LastRefreshedAt));
        Assert.False(admitted());
        Assert.False(journal.CaptureAdmission(settings)());

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Other, "", statusCode: 503);
        var ct = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<UnsupportedServerOptionException>(() =>
            SubscriptionResolver.ResolveAsync(SettingsLoader.Copy(settings), true, null, ct, journal));

        var manual = SettingsLoader.Copy(settings);
        var unrelated = ServerUriParser.Parse(Compatible);
        manual.Vless.Servers = [unrelated];
        Assert.True(journal.CaptureAdmission(manual)());
        Assert.Equal(0, await SubscriptionResolver.ResolveAsync(manual, true, null, ct, journal));
        Assert.Equal(unrelated.Server, Assert.Single(VlessServersResolver.Resolve(manual)).Server);

        enabled.Servers = [unrelated];
        Assert.True(journal.CaptureAdmission(settings)());
        Assert.Equal(1, await SubscriptionResolver.ResolveAsync(settings, true, null, ct, journal));
        Assert.Equal(unrelated.Server, Assert.Single(VlessServersResolver.GetActiveServers(settings)).Server);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OmittedNativeChainRetiresOldProjectionEvenWhenAnotherRowImports(bool mixed)
    {
        const string omitted = """
            proxies:
              - name: old
                type: vless
                server: stale.invalid
                port: 443
                uuid: 00000000-0000-4000-8000-000000000001
                dialer-proxy: missing
            """;
        const string safe = """
              - name: independent
                type: vless
                server: good.invalid
                port: 443
                uuid: 00000000-0000-4000-8000-000000000002
            """;
        var path = Path.Combine(_directory.FullName, "config.yaml");
        var store = RealSettingsStore.Instance;
        var stale = ServerUriParser.Parse(StaleDirect);
        var saved = new AppSettings().EnsureSane();
        saved.App.ConfigMode = "subscribe";
        saved.App.Subscriptions = [new SubscriptionEntry { Url = Feed, Servers = [stale] }];
        saved.Vless.Servers = [stale];
        store.Save(saved, path);
        var ct = TestContext.Current.CancellationToken;
        var journal = new SubscriptionRejectionJournal(path);
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, mixed ? omitted + "\n" + safe : omitted);

        var refreshed = store.Load(path);
        if (mixed)
        {
            Assert.Equal(1, await SubscriptionResolver.ResolveAsync(refreshed, true, null, ct, journal));
            Assert.Equal("good.invalid", Assert.Single(VlessServersResolver.GetActiveServers(refreshed)).Server);
            Assert.True(journal.CaptureAdmission(refreshed)());
        }
        else
        {
            await Assert.ThrowsAsync<UnsupportedSubscriptionChainException>(() =>
                SubscriptionResolver.ResolveAsync(refreshed, true, null, ct, journal));
            Assert.Empty(VlessServersResolver.Resolve(refreshed));
        }
        Assert.True(journal.IsCacheRevoked(Feed, null));

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, "", statusCode: 503);
        var restarted = store.Load(path);
        await Assert.ThrowsAsync<UnsupportedServerOptionException>(() =>
            SubscriptionResolver.ResolveAsync(restarted, true, null, ct, new SubscriptionRejectionJournal(path)));
        Assert.Empty(VlessServersResolver.GetActiveServers(restarted));
    }

    [Fact]
    public async Task MixedResponseKeepsCompatibleRowsAndOfflineNeighbor()
    {
        var path = Path.Combine(_directory.FullName, "config.yaml");
        var store = RealSettingsStore.Instance;
        var settings = new AppSettings().EnsureSane();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions =
        [
            new SubscriptionEntry { Url = Feed, Servers = [ServerUriParser.Parse(StaleDirect)] },
            new SubscriptionEntry { Url = Other, Servers = [ServerUriParser.Parse(Compatible.Replace("good.invalid", "neighbor.invalid"))] }
        ];
        store.Save(settings, path);
        var journal = new SubscriptionRejectionJournal(path);
        var ct = TestContext.Current.CancellationToken;
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, Unsupported + "\n" + Compatible)
            .Setup(Other, "", statusCode: 503);
        var current = store.Load(path);
        Assert.Equal(2, await SubscriptionResolver.ResolveAsync(current, true, null, ct, journal));
        Assert.Equal(new[] { "good.invalid", "neighbor.invalid" }, current.Vless.Servers.Select(row => row.Server));

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, "", statusCode: 503).Setup(Other, "", statusCode: 503);
        var restarted = store.Load(path);
        Assert.Equal(1, await SubscriptionResolver.ResolveAsync(restarted, true, null, ct, journal));
        Assert.Equal("neighbor.invalid", Assert.Single(restarted.Vless.Servers).Server);

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, Compatible).Setup(Other, "", statusCode: 503);
        var recovered = store.Load(path);
        Assert.Equal(2, await SubscriptionResolver.ResolveAsync(recovered, true, null, ct, journal));
        Assert.False(recovered.App.Subscriptions.Single(feed => feed.Url == Feed).CacheRejected);
        Assert.Equal(new[] { "good.invalid", "neighbor.invalid" }, recovered.Vless.Servers.Select(row => row.Server).Order());
    }

    [Fact]
    public async Task MixedResponseRevokesEachKnownGenerationOfTheSameUrl()
    {
        const string rejected = "vless://00000000-0000-4000-8000-000000000001@stale.invalid:443?security=none&pqv=synthetic#old";
        var path = Path.Combine(_directory.FullName, "duplicate.yaml");
        var journal = new SubscriptionRejectionJournal(path);
        var settings = new AppSettings().EnsureSane();
        settings.App.ConfigMode = "subscribe";
        var first = DateTimeOffset.UtcNow.AddDays(-2);
        var second = first.AddDays(1);
        settings.App.Subscriptions =
        [
            new() { Url = Feed, LastRefreshedAt = first, Servers = [ServerUriParser.Parse(StaleDirect)] },
            new() { Url = Feed, LastRefreshedAt = second, Servers = [ServerUriParser.Parse(StaleDirect)] }
        ];
        var store = RealSettingsStore.Instance;
        store.Save(settings, path);
        var before = journal.CaptureAdmission(settings);
        var ct = TestContext.Current.CancellationToken;
        var unavailable = Response("", 503);
        SubscriptionFetcher.Http = new FakeHttpClient().SetupSequence(Feed, Response(rejected + "\n" + Compatible, 200), unavailable);

        Assert.Equal(1, await SubscriptionResolver.ResolveAsync(settings, true, null, ct, journal));
        Assert.Equal("good.invalid", Assert.Single(VlessServersResolver.GetActiveServers(settings)).Server);
        Assert.True(journal.IsCacheRevoked(Feed, first));
        Assert.True(journal.IsCacheRevoked(Feed, second));
        Assert.False(before());
        Assert.True(journal.CaptureAdmission(settings)());

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, unavailable);
        var reopened = store.Load(path);
        await Assert.ThrowsAsync<UnsupportedServerOptionException>(() =>
            SubscriptionResolver.ResolveAsync(reopened, true, null, ct, journal));
        Assert.All(reopened.App.Subscriptions, feed => Assert.Empty(feed.Servers));
        Assert.Empty(VlessServersResolver.GetActiveServers(reopened));
    }

    private static HttpResponse Response(string body, int status) =>
        new(status, new Dictionary<string, string>(), System.Text.Encoding.UTF8.GetBytes(body), TimeSpan.Zero);

    private sealed class PendingNeighbor(IHttpClient firstFeed) : IHttpClient
    {
        internal TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<HttpResponse> SendAsync(HttpRequest request, CancellationToken ct = default)
        {
            if (request.Uri.AbsoluteUri != Other) return await firstFeed.SendAsync(request, ct);
            Waiting.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException();
        }

        public Task<IHttpStreamingResponse> SendStreamingAsync(HttpRequest request, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }
}

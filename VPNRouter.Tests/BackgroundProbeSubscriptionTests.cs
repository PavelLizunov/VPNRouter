using Avalonia.Headless.XUnit;
using Serilog;
using VPNRouter.App.ViewModels;
using VPNRouter.App.ViewModels.Internals;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

[Collection(SubscriptionFetcherCollection.Name)]
public sealed class BackgroundProbeSubscriptionTests : IDisposable
{
    private const string OfficialFeedA = "https://ninitux.com/sub/test-probe-a";
    private const string OfficialFeedB = "https://ninitux.com/sub/test-probe-b";
    private const string ThirdPartyFeed = "https://other.example/sub/test-probe";
    private const string UnsupportedOptionLine = "hy2://fixture@unsupported.invalid:443?insecure=1&pinSHA256=fixture";
    private const string Node8888 = "838c4c2573848f58e74332341a7ca6bc5cd86a8aec7d644137d53b4d597f10f5";
    private const string Node1111 = "f1412386aa8db2579aff2636cb9511cacc5fd9880ecab60c048508fbe26ee4d9";
    private static readonly string ValidRealityKey = Convert.ToBase64String(
        Enumerable.Range(1, 32).Select(i => (byte)i).ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private readonly IHttpClient _previousHttp = SubscriptionFetcher.Http;

    public BackgroundProbeSubscriptionTests() => SubscriptionFetcher.Http = new FakeHttpClient();
    public void Dispose() => SubscriptionFetcher.Http = _previousHttp;

    private static string DirectRealityUri(string ip, int port = 443) =>
        $"vless://11111111-2222-3333-4444-555555555555@{ip}:{port}?encryption=none&type=tcp&security=reality&sni=www.cloudflare.com&pbk={ValidRealityKey}&sid=a1b2c3d4#Node-{ip}";

    private static HttpResponse DirectResponse(string url, string ip) =>
        new(200, new Dictionary<string, string>(), System.Text.Encoding.UTF8.GetBytes(DirectRealityUri(ip)), TimeSpan.Zero)
        { FinalUri = new Uri(url) };

    private static string[] Nodes(BackgroundProbeEnvironment environment) =>
        environment.Candidates.Select(candidate => candidate.Node).ToArray();

    private static AppSettings SubscribeSettings(params SubscriptionEntry[] feeds)
    {
        var settings = new AppSettings();
        settings.App.UiMode = "simple";
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [.. feeds];
        foreach (var feed in feeds) ReportSubscriptionOrigin.Shared.Remember(feed);
        if (feeds.FirstOrDefault(feed => feed.Enabled && feed.Servers.Count > 0) is { } active)
        {
            var first = active.Servers[0];
            settings.App.ActiveSubscriptionId = active.Id;
            settings.App.ActiveSubscriptionServer = first.Name;
            settings.App.ActiveSubscriptionRow = SubscriptionEntry.RowKey(first);
        }
        return settings;
    }

    private static SubscriptionEntry OfficialFeed(string id, string url, DateTimeOffset? refreshedAt, params string[] ips) => new()
    {
        Id = id,
        Name = id,
        Url = url,
        Enabled = true,
        LastRefreshedAt = refreshedAt,
        Servers = ips.Select(ip => BackgroundProbeTargetTests.DirectReality(ip)).ToList(),
        LastServerCount = ips.Length,
    };

    private sealed class ProbeViewModelHarness : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("vpnrouter-probe-sub-");
        private readonly Serilog.Core.Logger _logger = new LoggerConfiguration().CreateLogger();

        public InMemorySettingsStore Store { get; } = new();
        public BackgroundProbes Probes { get; }
        public MainWindowViewModel Vm { get; }
        public string JournalPath => Path.Combine(_directory.FullName, "config.yaml");

        public ProbeViewModelHarness(AppSettings initialSettings, bool probesEnabled = true)
        {
            Store.Save(initialSettings, AppPaths.ConfigYamlPath);
            Probes = new BackgroundProbes(
                readConsent: () => probesEnabled,
                writeConsent: _ => true,
                readEnvironment: () => new BackgroundProbeEnvironment(false, null, 0, null, Array.Empty<BackgroundProbeTarget>()),
                checkControl: (_, _) => Task.FromResult(false),
                probeTarget: (_, _, _, _) => Task.FromResult(BackgroundProbeOutcome.Skipped),
                postReport: (_, _, _) => Task.FromResult(false),
                platformSupported: true,
                autoStartLoop: false);
            try
            {
                Vm = new MainWindowViewModel(Store, _logger, backgroundProbes: Probes);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            try { Vm?.Dispose(); }
            finally
            {
                Probes.Dispose();
                _logger.Dispose();
                _directory.Delete(recursive: true);
            }
        }
    }

    [Fact]
    public void CollectFromSettingsSkipsJournalRevokedCacheAndAdmitsFreshGeneration()
    {
        var directory = Directory.CreateTempSubdirectory("vpnrouter-probe-collect-");
        try
        {
            var journalPath = Path.Combine(directory.FullName, "config.yaml");
            var journal = new SubscriptionRejectionJournal(journalPath);
            var feedA = OfficialFeed("feed-a", OfficialFeedA, DateTimeOffset.UnixEpoch, "8.8.8.8");
            var feedB = OfficialFeed("feed-b", OfficialFeedB, DateTimeOffset.UnixEpoch, "1.1.1.1");
            var settings = SubscribeSettings(feedA, feedB);

            Assert.Equal(new[] { Node8888, Node1111 },
                BackgroundProbeTarget.CollectFromSettings(settings, journal).Select(target => target.Node).ToArray());

            journal.RecordEvictions(OfficialFeedA, [feedA.LastRefreshedAt], "test-revocation");

            Assert.Equal(new[] { Node1111 },
                BackgroundProbeTarget.CollectFromSettings(settings, journal).Select(target => target.Node).ToArray());

            feedA.LastRefreshedAt = DateTimeOffset.UnixEpoch.AddHours(1);
            ReportSubscriptionOrigin.Shared.Remember(feedA);

            Assert.Equal(new[] { Node8888, Node1111 },
                BackgroundProbeTarget.CollectFromSettings(settings, journal).Select(target => target.Node).ToArray());
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void CollectFromSettingsFailsClosedOnUnpersistedRevocationAndUnreadableJournal()
    {
        var directory = Directory.CreateTempSubdirectory("vpnrouter-probe-failclosed-");
        try
        {
            var blockedPath = Path.Combine(directory.FullName, "blocked.yaml");
            File.WriteAllText(blockedPath + ".rejected-subscriptions", "blocks journal directory creation");
            var blockedJournal = new SubscriptionRejectionJournal(blockedPath);
            var feed = OfficialFeed("feed-a", OfficialFeedA, DateTimeOffset.UnixEpoch, "8.8.8.8");
            var settings = SubscribeSettings(feed);

            Assert.Throws<UnsupportedServerOptionException>(() =>
                blockedJournal.RecordEvictions(OfficialFeedA, [feed.LastRefreshedAt], "test-unpersisted"));
            Assert.Empty(BackgroundProbeTarget.CollectFromSettings(settings, blockedJournal));

            feed.LastRefreshedAt = DateTimeOffset.UnixEpoch.AddHours(1);
            ReportSubscriptionOrigin.Shared.Remember(feed);
            Assert.Equal(new[] { Node8888 },
                BackgroundProbeTarget.CollectFromSettings(settings, blockedJournal).Select(target => target.Node).ToArray());

            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            {
                var lockedPath = Path.Combine(directory.FullName, "locked.yaml");
                var lockedDir = lockedPath + ".rejected-subscriptions";
                Directory.CreateDirectory(lockedDir);
                var lockedJournal = new SubscriptionRejectionJournal(lockedPath);
                try
                {
                    File.SetUnixFileMode(lockedDir, UnixFileMode.None);
                    var threw = false;
                    try { _ = lockedJournal.IsCacheRevoked(OfficialFeedA, feed.LastRefreshedAt); }
                    catch { threw = true; }
                    if (threw)
                        Assert.Empty(BackgroundProbeTarget.CollectFromSettings(settings, lockedJournal));
                }
                finally
                {
                    File.SetUnixFileMode(lockedDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    [AvaloniaFact]
    public async Task SaveSimpleLinkUpdatesProbeSnapshotOnRefreshAndImport()
    {
        var settings = SubscribeSettings(OfficialFeed("feed-a", OfficialFeedA, DateTimeOffset.UnixEpoch));
        using var harness = new ProbeViewModelHarness(settings);
        Assert.Empty(harness.Vm.ReadBackgroundProbeEnvironment().Candidates);

        SubscriptionFetcher.Http = new FakeHttpClient()
            .Setup(OfficialFeedA, DirectResponse(OfficialFeedA, "8.8.8.8"))
            .Setup(OfficialFeedB, DirectResponse(OfficialFeedB, "1.1.1.1"));

        var refreshed = await harness.Vm.SaveSimpleLinkDetailedAsync(OfficialFeedA, () => true);
        Assert.Null(refreshed.Error);
        var envAfterRefresh = harness.Vm.ReadBackgroundProbeEnvironment();
        Assert.Equal(new[] { Node8888 }, Nodes(envAfterRefresh));
        Assert.True(envAfterRefresh.SettingsRevision > 0);

        var imported = await harness.Vm.SaveSimpleLinkDetailedAsync(OfficialFeedB, () => true);
        Assert.Null(imported.Error);
        var envAfterImport = harness.Vm.ReadBackgroundProbeEnvironment();
        Assert.Equal(new[] { Node8888, Node1111 }, Nodes(envAfterImport));
        Assert.True(envAfterImport.SettingsRevision > envAfterRefresh.SettingsRevision);
    }

    [AvaloniaFact]
    public async Task SimpleModeReplaceViaConnectClearsOldCandidatesEvenWhenFetchFails()
    {
        var settings = SubscribeSettings(OfficialFeed("feed-a", OfficialFeedA, DateTimeOffset.UnixEpoch, "8.8.8.8"));
        using var harness = new ProbeViewModelHarness(settings);
        Assert.Equal(new[] { Node8888 }, Nodes(harness.Vm.ReadBackgroundProbeEnvironment()));

        var started = false;
        harness.Vm.SimpleTunnelStart = (_, _, _) =>
        {
            started = true;
            return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.StartTaskCompleted));
        };

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(ThirdPartyFeed, "", statusCode: 503);
        harness.Vm.SmpInput = ThirdPartyFeed;
        await harness.Vm.SmpToggleConnectCommand.ExecuteAsync(null);

        Assert.False(started);
        Assert.Empty(harness.Vm.ReadBackgroundProbeEnvironment().Candidates);

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(OfficialFeedB, DirectResponse(OfficialFeedB, "1.1.1.1"));
        harness.Vm.SimpleProbe = (rows, _) => Task.FromResult(
            rows.Select(row => new ServerLiveness(row, Alive: true, LatencyMs: 15)).ToList());
        harness.Vm.CategoryProbe = (_, _, _) => Task.FromResult(new DeepVerifyResult(true, 15, null, null));
        harness.Vm.SmpInput = OfficialFeedB;
        await harness.Vm.SmpToggleConnectCommand.ExecuteAsync(null);

        Assert.Equal(new[] { Node1111 }, Nodes(harness.Vm.ReadBackgroundProbeEnvironment()));
    }

    [AvaloniaFact]
    public void DisablingOrRemovingSubscriptionEvictsProbeCandidatesImmediately()
    {
        var settings = SubscribeSettings(
            OfficialFeed("feed-a", OfficialFeedA, DateTimeOffset.UnixEpoch, "8.8.8.8"),
            OfficialFeed("feed-b", OfficialFeedB, DateTimeOffset.UnixEpoch, "1.1.1.1"));
        using var harness = new ProbeViewModelHarness(settings);

        var initial = harness.Vm.ReadBackgroundProbeEnvironment();
        Assert.Equal(new[] { Node8888, Node1111 }, Nodes(initial));

        harness.Vm.Subscriptions[0].Enabled = false;
        var afterDisable = harness.Vm.ReadBackgroundProbeEnvironment();
        Assert.Equal(new[] { Node1111 }, Nodes(afterDisable));
        Assert.True(afterDisable.SettingsRevision > initial.SettingsRevision);

        harness.Vm.RemoveSubscriptionCommand.Execute(harness.Vm.Subscriptions[1]);
        Assert.Empty(harness.Vm.ReadBackgroundProbeEnvironment().Candidates);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeferredRefreshReadsPublishedRowsWithoutReplacingTheActiveList(bool enabled)
    {
        var settings = SubscribeSettings(OfficialFeed("feed-a", OfficialFeedA, DateTimeOffset.UnixEpoch, "8.8.8.8"));
        using var harness = new ProbeViewModelHarness(settings, enabled);
        var journal = new SubscriptionRejectionJournal(harness.JournalPath);
        harness.Vm.OverrideRejectionJournal = journal;
        harness.Vm.IsConnected = true;
        harness.Vm.SubscriptionRefreshReconnect = _ => Task.CompletedTask;

        var activeList = settings.App.Subscriptions;
        var initial = harness.Vm.ReadBackgroundProbeEnvironment();
        Assert.Equal(enabled ? new[] { Node8888 } : Array.Empty<string>(), Nodes(initial));
        var saves = harness.Store.SaveCount;

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(OfficialFeedA, UnsupportedOptionLine);
        await harness.Vm.RefreshAllSubscriptionsCommand.ExecuteAsync(null);

        Assert.Equal(saves, harness.Store.SaveCount);
        Assert.True(journal.IsCacheRevoked(OfficialFeedA, DateTimeOffset.UnixEpoch));
        Assert.Empty(harness.Vm.ReadBackgroundProbeEnvironment().Candidates);

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(OfficialFeedA, DirectResponse(OfficialFeedA, "1.1.1.1"));
        await harness.Vm.RefreshAllSubscriptionsCommand.ExecuteAsync(null);

        Assert.Equal(saves, harness.Store.SaveCount);
        Assert.Same(activeList, settings.App.Subscriptions);
        var afterFresh = harness.Vm.ReadBackgroundProbeEnvironment();
        Assert.Equal(enabled ? new[] { Node1111 } : Array.Empty<string>(), Nodes(afterFresh));
        if (enabled) Assert.True(afterFresh.SettingsRevision > initial.SettingsRevision);
    }

    [AvaloniaFact]
    public async Task ExternalRevocationBlocksProbesAndFreshRefreshReAdmitsCandidates()
    {
        var settings = SubscribeSettings(OfficialFeed("feed-a", OfficialFeedA, DateTimeOffset.UnixEpoch, "8.8.8.8"));
        using var harness = new ProbeViewModelHarness(settings);
        harness.Vm.OverrideRejectionJournal = new SubscriptionRejectionJournal(harness.JournalPath);

        Assert.Equal(new[] { Node8888 }, Nodes(harness.Vm.ReadBackgroundProbeEnvironment()));

        new SubscriptionRejectionJournal(harness.JournalPath)
            .RecordEvictions(OfficialFeedA, [DateTimeOffset.UnixEpoch], "external-revocation");

        Assert.Empty(harness.Vm.ReadBackgroundProbeEnvironment().Candidates);
        harness.Vm.RefreshBackgroundProbeConfigSnapshot();
        Assert.Empty(harness.Vm.ReadBackgroundProbeEnvironment().Candidates);

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(OfficialFeedA, DirectResponse(OfficialFeedA, "1.1.1.1"));
        await harness.Vm.RefreshAllSubscriptionsCommand.ExecuteAsync(null);

        Assert.Equal(new[] { Node1111 }, Nodes(harness.Vm.ReadBackgroundProbeEnvironment()));
    }

    [AvaloniaFact]
    public async Task VerifiedSelectionRollbackRefreshesProbeSnapshotAfterRevocation()
    {
        var settings = SubscribeSettings(OfficialFeed("feed-a", OfficialFeedA, DateTimeOffset.UnixEpoch, "8.8.8.8"));
        using var harness = new ProbeViewModelHarness(settings);
        harness.Vm.OverrideRejectionJournal = new SubscriptionRejectionJournal(harness.JournalPath);
        harness.Vm.CategoryProbe = (_, _, _) => Task.FromResult(new DeepVerifyResult(true, 20, null, null));

        Assert.Equal(new[] { Node8888 }, Nodes(harness.Vm.ReadBackgroundProbeEnvironment()));

        harness.Store.BeforeConditionalPublish = () => new SubscriptionRejectionJournal(harness.JournalPath)
            .RecordEvictions(OfficialFeedA, [DateTimeOffset.UnixEpoch], "rollback-revocation");

        var picked = await harness.Vm.ConfirmVerifiedServerAsync(TestContext.Current.CancellationToken);

        Assert.Null(picked);
        Assert.Empty(harness.Vm.ReadBackgroundProbeEnvironment().Candidates);
    }
}

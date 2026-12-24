using System.Text;
using System.Text.Json;
using VPNRouter.Android;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

[Collection(SubscriptionFetcherCollection.Name)]
public class AndroidSubscriptionRefreshTests
{
    private const string Feed = "https://fixture.invalid/feed";
    private const string FreshUri = "vless://00000000-0000-4000-8000-000000000003@fresh.invalid:443?security=none#fresh";
    private const string OldTargetUri = "vless://00000000-0000-4000-8000-000000000001@exit.invalid:443?security=none#old%20target";
    private const string UnsupportedBody = """
        {"outbounds":[{"type":"vless","tag":"old target","server":"exit.invalid","server_port":443,
                       "uuid":"00000000-0000-4000-8000-000000000001","detour":"unavailable"}]}
        """;

    [Theory]
    [InlineData("null")]
    [InlineData("{")]
    public void EditNeverTreatsDamagedRegistrationsAsAnEmptyList(string damaged)
    {
        using var prefs = new PreferenceFile(new() { [AndroidSubscriptionRefresh.Subscriptions] = damaged });
        Assert.ThrowsAny<JsonException>(() => prefs.Add(new SubscriptionEntry { Url = Feed }));
        Assert.Equal(0, prefs.CommitCount);
        Assert.Equal(damaged, prefs.Read(AndroidSubscriptionRefresh.Subscriptions));
    }

    [Fact]
    public void FailedCommitCannotReportASavedDraft()
    {
        using var prefs = new PreferenceFile(new());
        var draft = new SubscriptionEntry { Url = Feed, Enabled = false };
        Assert.Throws<IOException>(() => AndroidSubscriptionRefresh.EditRegistrations(
            feeds => { feeds.Add(draft); return true; }, draft.Id, prefs.Read,
            changes =>
            {
                Assert.Equal(draft.Id, changes[AndroidSubscriptionRefresh.PendingInputId]);
                Assert.Contains(AndroidSubscriptionRefresh.Subscriptions, changes.Keys);
                throw new IOException();
            }, JsonSerializerOptions.Default));
        Assert.Null(prefs.RetryInput);
        Assert.Empty(prefs.Feeds);
    }

    [Theory]
    [InlineData(200, false, false)]
    [InlineData(503, false, false)]
    [InlineData(200, true, false)]
    [InlineData(200, false, true)]
    public async Task ColdConnect_refreshes_the_active_registration_before_resolving_the_exact_pin(
        int status, bool rejected, bool superseded)
    {
        var first = VlessUriParser.Parse(OldTargetUri);
        var secondUri = FreshUri.Replace("#fresh", "#old%20target", StringComparison.Ordinal);
        var second = VlessUriParser.Parse(secondUri);
        var feed = new SubscriptionEntry { Id = "active", Url = Feed, Servers = [first, second] };
        var other = new SubscriptionEntry { Id = "other", Url = Feed, Servers = [first] };
        using var prefs = new PreferenceFile(new()
        {
            [AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(new[] { other, feed }),
        });
        prefs.Select(feed, second);
        const string command = "connect";
        prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = command });
        var active = Assert.IsType<SubscriptionEntry>(AndroidSubscriptionRefresh.ActiveSubscription(prefs.Read, () => prefs.Feeds));
        Assert.Equal(feed.Id, active.Id);

        var body = rejected ? UnsupportedBody : $"{secondUri}\n{OldTargetUri}";
        var reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var previous = SubscriptionFetcher.Http;
        SubscriptionFetcher.Http = superseded ? new OrderedHttp(_ => reply.Task) : new FakeHttpClient().Setup(Feed, body, status);
        try
        {
            var refresh = AndroidSubscriptionRefresh.RefreshAsync(active, prefs.ImportRevision, (updated, reject, revision) =>
                AndroidSubscriptionRefresh.Save(updated, reject, null, prefs.Read, prefs.Commit,
                    JsonSerializerOptions.Default, revision));
            if (superseded)
            {
                prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = "stop" });
                reply.SetResult(body);
            }
            if (rejected)
                await Assert.ThrowsAsync<UnsupportedSubscriptionChainException>(() => refresh);
            else
                Assert.Equal(status == 200 ? 2 : 0, await refresh);
        }
        finally
        {
            reply.TrySetResult(body);
            SubscriptionFetcher.Http = previous;
        }

        Assert.Equal(rejected || superseded ? null : second.Server, prefs.Resolve(command)?.Server);
        if (!rejected && !superseded)
        {
            var cache = prefs.Feeds.Single(f => f.Id == active.Id);
            Assert.Equal(status == 200 ? second.Server : first.Server, cache.Servers[0].Server);
        }
    }

    [Theory]
    [InlineData("all-rejected", true)]
    [InlineData("all-rejected", false)]
    [InlineData("mixed", true)]
    [InlineData("mixed", false)]
    [InlineData("transient", true)]
    public async Task ColdConnectSecurityRejectionEvictsLegacyProjectionsWithoutRebindingPins(string result, bool exact)
    {
        const string command = "connect";
        var old = VlessUriParser.Parse(OldTargetUri);
        var feed = new SubscriptionEntry { Id = "active", Url = Feed, Servers = [old] };
        using var prefs = new PreferenceFile(new()
        {
            [AndroidSubscriptionRefresh.ConfigMode] = "subscribe",
            [AndroidSubscriptionRefresh.SubscriptionUrl] = Feed,
            [AndroidSubscriptionRefresh.SelectedName] = old.Name!,
            [AndroidSubscriptionRefresh.UiCommand] = command,
            [AndroidSubscriptionRefresh.StandaloneServers] = JsonSerializer.Serialize(new[] { old }),
            [AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(new[] { feed })
        });
        if (exact)
        {
            prefs.Select(feed, old);
            prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = "new-connect" });
        }
        var connect = exact ? "new-connect" : command;
        var pending = exact ? Assert.IsType<VlessServerEntry>(prefs.Resolve(connect)) : null;
        var answer = OldTargetUri.Replace("#", "&encryption=synthetic-cipher#", StringComparison.Ordinal);
        if (result == "mixed") answer += "\n" + FreshUri.Replace("#fresh", "#old%20target", StringComparison.Ordinal);
        var http = SubscriptionFetcher.Http;
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, answer, statusCode: result == "transient" ? 503 : 200);
        try
        {
            var active = Assert.IsType<SubscriptionEntry>(AndroidSubscriptionRefresh.ActiveSubscription(prefs.Read, () => prefs.Feeds));
            var refresh = AndroidSubscriptionRefresh.RefreshAsync(active, prefs.ImportRevision, (updated, rejected, revision) =>
                AndroidSubscriptionRefresh.Save(updated, rejected, null, prefs.Read, prefs.Commit, JsonSerializerOptions.Default, revision));
            if (result == "all-rejected")
                Assert.Equal("VLESS encryption", (await Assert.ThrowsAsync<UnsupportedServerOptionException>(() => refresh)).Option);
            else
                Assert.Equal(result == "mixed" ? 1 : 0, await refresh);

            var saved = Assert.Single(prefs.Feeds);
            if (result == "transient")
            {
                Assert.Equal(old.Server, prefs.GeneratePrimary(Assert.IsType<VlessServerEntry>(prefs.Resolve(connect))));
                Assert.False(saved.CacheRejected);
                return;
            }

            Assert.True(saved.CacheRejected);
            Assert.Empty(prefs.Standalone);
            Assert.Null(prefs.Resolve(connect));
            Assert.Equal(AndroidSubscriptionRefresh.RowIdentity(old), prefs.Read(AndroidSubscriptionRefresh.SelectedFeedRow));
            if (pending != null) Assert.Throws<InvalidOperationException>(() => prefs.Prepare(pending));
            if (result == "mixed")
            {
                var sibling = Assert.Single(saved.Servers);
                Assert.Equal(old.Name, sibling.Name);
                prefs.Select(saved, sibling);
                prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = "supported-connect" });
                Assert.Equal("fresh.invalid", prefs.GeneratePrimary(Assert.IsType<VlessServerEntry>(prefs.Resolve("supported-connect"))));
            }
            else
            {
                Assert.Empty(saved.Servers);
                Assert.Null(prefs.Read(AndroidSubscriptionRefresh.SelectedName));
            }
        }
        finally { SubscriptionFetcher.Http = http; }
    }

    private sealed class OrderedHttp(Func<int, Task<string>> reply, int status = 200) : IHttpClient
    {
        private int _requests;

        public async Task<HttpResponse> SendAsync(HttpRequest request, CancellationToken ct = default)
        {
            var body = await reply(Interlocked.Increment(ref _requests));
            return new HttpResponse(status, new Dictionary<string, string>(), Encoding.UTF8.GetBytes(body), TimeSpan.Zero);
        }

        public Task<IHttpStreamingResponse> SendStreamingAsync(HttpRequest request, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    // Models the Android preference boundary. Every read reopens the file.
    private sealed class PreferenceFile : IDisposable
    {
        private readonly string _path = Path.GetTempFileName();

        public PreferenceFile(Dictionary<string, string> initial)
        {
            initial.TryAdd(AndroidSubscriptionRefresh.UiCommand, "qr-command");
            File.WriteAllText(_path, JsonSerializer.Serialize(initial));
        }

        public List<SubscriptionEntry> Feeds => JsonSerializer.Deserialize<List<SubscriptionEntry>>(Read("subscriptions_json") ?? "[]")!;
        public List<VlessServerEntry> Standalone => JsonSerializer.Deserialize<List<VlessServerEntry>>(Read("servers_json") ?? "[]")!;
        public string? ImportRevision => Read(AndroidSubscriptionRefresh.ImportRevision);
        private string Mode => AndroidSubscriptionRefresh.ReadMode(Read);
        public void Select(SubscriptionEntry source, VlessServerEntry row) =>
            Assert.True(AndroidSubscriptionRefresh.SaveFeedSelection(source, row, null, Feeds, Read, Commit, JsonSerializerOptions.Default));
        public void Edit(List<SubscriptionEntry> next) => AndroidSubscriptionRefresh.SaveRegistrations(Feeds, next,
            Mode, Read, Commit, JsonSerializerOptions.Default);
        public bool Change(Func<List<SubscriptionEntry>, bool> edit, string? draftId = null) =>
            AndroidSubscriptionRefresh.EditRegistrations(edit, draftId, Read, Commit, JsonSerializerOptions.Default);
        public bool Add(SubscriptionEntry entry, bool asDraft = false) =>
            Change(feeds => { feeds.Add(entry); return true; }, asDraft ? entry.Id : null);
        public string? RetryInput =>
            AndroidSubscriptionRefresh.RetryInput(Read(AndroidSubscriptionRefresh.PendingInputId), Feeds);
        public string SimpleInput => AndroidSubscriptionRefresh.SavedServerInput(Mode, Read, () => Feeds);
        public string? SubscriptionToRefresh(string input) =>
            AndroidSubscriptionRefresh.SubscriptionToRefresh(input, Mode, Read, () => Feeds);
        public VlessConfig Prepare(VlessServerEntry selected)
        {
            var config = new VlessConfig();
            AndroidSubscriptionRefresh.PreparePool(config, selected, Standalone, Feeds, Mode, Read, JsonSerializerOptions.Default);
            return config;
        }

        public (SingBoxConfig Config, string Sources) PrepareConnect(string command, bool usePool,
            Action<ConnectionReportTarget?>? captureTarget = null)
        {
            var selected = Assert.IsType<VlessServerEntry>(Resolve(command));
            var feeds = Feeds;
            var config = new VlessConfig();
            AndroidSubscriptionRefresh.PreparePool(config, selected, Standalone, feeds, Mode, Read,
                JsonSerializerOptions.Default, autoSelect: usePool);
            var describe = AndroidSubscriptionRefresh.CaptureSources(config.Servers[0], feeds, Read, captureTarget);
            var generated = Generate(config);
            return (generated, describe(generated));
        }
        public void SaveRefresh(SubscriptionEntry feed, bool rejected) => AndroidSubscriptionRefresh.Save(
            feed, rejected, null, Read, Commit, JsonSerializerOptions.Default, ImportRevision);
        public bool SavePrepared(string command, string sources) =>
            AndroidSubscriptionRefresh.SavePreparedConnect(command, sources, () => Feeds, Read, Commit);
        public void SaveLastGood(string? sources, string config) => Commit(new Dictionary<string, string?>
        {
            [AndroidSubscriptionRefresh.LastGoodConfig] = config,
            [AndroidSubscriptionRefresh.LastGoodSources] = sources,
            [AndroidSubscriptionRefresh.LastGoodRevision] = "revision",
        });
        public string? GeneratePrimary(VlessServerEntry selected) => GenerateMembers(Prepare(selected)).First();

        public static SingBoxConfig Generate(VlessConfig prepared)
        {
            var settings = new AppSettings { Vless = prepared };
            settings.App.BypassRussianTraffic = false;
            settings.App.RoutingMode = "full";
            return ConfigGenerator.Generate(new Profile { Name = "AndroidDefault" }, [], settings,
                strictDnsOverride: false, isServerAlive: null, resolveRuleSet: (_, _) => null);
        }

        public static List<string?> GenerateMembers(VlessConfig prepared)
        {
            var config = Generate(prepared);
            var proxy = config.Outbounds.Single(row => row.Tag == "proxy");
            return proxy.Type == "urltest"
                ? proxy.Outbounds!.Select(tag => config.Outbounds.Single(row => row.Tag == tag).Server).ToList()
                : [proxy.Server];
        }
        public VlessServerEntry? Resolve() => AndroidSubscriptionRefresh.ResolveActiveServer(Standalone, Feeds,
            Mode, Read, Commit, JsonSerializerOptions.Default);
        public VlessServerEntry? Resolve(string command) => AndroidSubscriptionRefresh.ResolveForConnect(command, Standalone, Feeds,
            Mode, Read, Commit, JsonSerializerOptions.Default);

        public string Contents => File.ReadAllText(_path);
        public int CommitCount { get; private set; }
        public Dictionary<string, string> Reload() => JsonSerializer.Deserialize<Dictionary<string, string>>(Contents)!;
        public string? Read(string key) => Reload().GetValueOrDefault(key);

        public void Commit(IReadOnlyDictionary<string, string?> changes)
        {
            var values = Reload();
            foreach (var (key, value) in changes)
            {
                if (value is null) values.Remove(key);
                else values[key] = value;
            }
            File.WriteAllText(_path, JsonSerializer.Serialize(values));
            CommitCount++;
        }

        public void Dispose() => File.Delete(_path);
    }
}

using Avalonia.Headless.XUnit;
using VPNRouter.App.ViewModels;
using VPNRouter.App.ViewModels.Internals;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SubscriptionFetcherCollection.Name)]
public sealed class SubscriptionChainRefreshTests : IDisposable
{
    private const string Feed = "https://chain.invalid/feed";
    private const string Uuid = "00000000-0000-4000-8000-000000000001";
    private readonly IHttpClient _previousHttp = SubscriptionFetcher.Http;

    public SubscriptionChainRefreshTests() => SubscriptionFetcher.Http = new FakeHttpClient();
    public void Dispose() => SubscriptionFetcher.Http = _previousHttp;

    private static string Exit(string id = "") =>
        $"vless://{Uuid}@exit.invalid:443?security=none{(id.Length == 0 ? "" : "&detour=" + id)}#node";

    private static string Hop(string id, int port) =>
        $"vless://{Uuid}@hop.invalid:{port}?security=none&outbound={id}#upstream";

    private static AppSettings SavedChain()
    {
        var feed = new SubscriptionEntry { Url = Feed, Name = "registered" };
        var selected = ServerUriParser.Parse(Exit("old"));
        feed.Servers = [ServerUriParser.Parse(Exit()), selected, ServerUriParser.Parse(Hop("old", 443))];
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        settings.App.ActiveSubscriptionServer = selected.Name;
        settings.App.ActiveSubscriptionId = feed.Id;
        settings.App.ActiveSubscriptionRow = SubscriptionEntry.RowKey(selected);
        return settings;
    }

    private static string Body(string scenario) => scenario switch
    {
        "changed" => string.Join("\n", Exit(), Exit("fresh"), Hop("fresh", 8443)),
        "equivalent" => string.Join("\n", Exit(), Exit("fresh"), Hop("fresh", 443), Exit("another"), Hop("another", 9443)),
        "bad-reality" => string.Join("\n", Exit(), Exit("fresh"), Hop("fresh", 8443).Replace("security=none", "security=reality&pbk=short")),
        "ambiguous" => string.Join("\n", Exit(), Exit("fresh"), Hop("fresh", 8443), Exit("another"), Hop("another", 9443)),
        "reused-id" => string.Join("\n", Exit(), Exit("old"), Hop("old", 8443), Exit("another"), Hop("another", 9443)),
        "missing-hop" => string.Join("\n", Exit(), Exit("old")),
        "duplicate-hop" => string.Join("\n", Exit(), Exit("fresh"), Hop("fresh", 8443), Hop("fresh", 9443)),
        "cross-feed" => string.Join("\n", Exit(), Exit("fresh")),
        "removed" => Exit(),
        _ => throw new ArgumentOutOfRangeException(nameof(scenario))
    };

    private static void CheckChain(AppSettings settings, bool updated, int? port = null)
    {
        var feed = settings.App.Subscriptions.Single(s => s.Url == Feed);
        var expected = updated ? "fresh" : "old";
        Assert.Equal(feed.Id, settings.App.ActiveSubscriptionId);
        var registered = feed.FindExactRow(settings.App.ActiveSubscriptionServer, settings.App.ActiveSubscriptionRow);
        Assert.Equal(expected, registered?.DetourVia);
        Assert.Contains(feed.Servers, row => row.Name == "node" && row.DetourVia.Length == 0);
        var active = settings.Vless.GetActiveServers();
        Assert.Equal(new[] { "exit.invalid", "hop.invalid" }, active.Select(s => s.Server));
        Assert.Equal(expected, active[0].DetourVia);
        Assert.Equal(expected, active[1].OutboundId);
        Assert.Equal(port ?? (updated ? 8443 : 443), active[1].Port);
    }

    private static AppSettings Recovery(InMemorySettingsStore store)
    {
        var settings = SettingsLoader.Copy(store.Load(AppPaths.ConfigYamlPath));
        VlessServersResolver.Resolve(settings);
        return settings;
    }

    private static MainWindowViewModel Editor(InMemorySettingsStore store) => new(store)
    {
        CategoryProbe = (_, _, _) => Task.FromResult(DeepVerifyResult.Failed("no verified fixture")),
    };

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RefreshCannotPublishAfterATunnelTransitionStarts(bool apply)
    {
        var store = new InMemorySettingsStore();
        store.Save(SavedChain(), AppPaths.ConfigYamlPath);
        using var vm = Editor(store);
        var source = Assert.Single(vm.Subscriptions);
        var original = source.UnderlyingEntry.Servers;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var http = new FakeHttpClient().Setup(Feed, Body("changed"));
        SubscriptionFetcher.Http = new WaitForEdit(http, entered, release.Task);

        var ct = TestContext.Current.CancellationToken;
        var running = vm.RefreshSubscriptionCommand.ExecuteAsync(source);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            if (apply) vm.IsApplying = true;
            else vm.IsConnecting = true;
            await vm.RefreshAllSubscriptionsCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(5), ct);
            vm.IsApplying = false;
            vm.IsConnecting = false;
        }
        finally
        {
            release.TrySetResult();
            await running.WaitAsync(TimeSpan.FromSeconds(5), ct);
        }

        Assert.Single(http.SentRequests);
        Assert.Same(original, source.UnderlyingEntry.Servers);
        Assert.False(source.LastRefreshFailed);
        Assert.False(source.IsRefreshing);
        CheckChain(Recovery(store), false);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AlreadyOpenGuiDoesNotStartFromAnExternallyRevokedCacheOn503(bool legacy)
    {
        var settings = SavedChain();
        settings.App.UiMode = "simple";
        var feed = Assert.Single(settings.App.Subscriptions);
        if (legacy)
        {
            settings.App.SubscriptionUrl = feed.Url;
            settings.App.SubscriptionServers = feed.Servers;
            settings.App.Subscriptions = [];
            settings.App.ActiveSubscriptionId = null;
        }
        else feed.LastRefreshedAt = DateTimeOffset.UtcNow;
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = Editor(store);
        vm.SmpInput = Feed;
        Assert.NotEmpty(vm.SubscriptionServers);

        var temporary = Directory.CreateTempSubdirectory("vpnrouter-open-editor-");
        try
        {
            var path = Path.Combine(temporary.FullName, "config.yaml");
            vm.OverrideRejectionJournal = new SubscriptionRejectionJournal(path);
            new SubscriptionRejectionJournal(path).Record(new(feed, feed.Servers, feed, true,
                "Hysteria2 pinSHA256", feed.LastRefreshedAt));
            var http = new FakeHttpClient().Setup(Feed, "", statusCode: 503);
            SubscriptionFetcher.Http = http;
            var started = false;
            vm.SimpleTunnelStart = (_, _, _) =>
            {
                started = true;
                return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
            };

            await vm.SmpToggleConnectCommand.ExecuteAsync(null);

            Assert.Single(http.SentRequests);
            Assert.False(started);
            Assert.NotEmpty(vm.SmpErrorText);
        }
        finally { temporary.Delete(recursive: true); }
    }

    private sealed class WaitForEdit(IHttpClient http, TaskCompletionSource entered, Task release) : IHttpClient
    {
        public async Task<HttpResponse> SendAsync(HttpRequest request, CancellationToken ct = default)
        {
            entered.TrySetResult();
            await release.WaitAsync(ct);
            return await http.SendAsync(request, ct);
        }

        public Task<IHttpStreamingResponse> SendStreamingAsync(HttpRequest request, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }
}

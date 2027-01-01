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
    private const string Other = "https://other.invalid/feed";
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
    [InlineData("silent", "changed")]
    [InlineData("silent", "equivalent")]
    [InlineData("silent", "ambiguous")]
    [InlineData("silent", "removed")]
    [InlineData("silent", "missing-hop")]
    [InlineData("one", "changed")]
    [InlineData("one", "ambiguous")]
    [InlineData("all", "changed")]
    [InlineData("all", "removed")]
    [InlineData("sync", "changed")]
    [InlineData("sync", "removed")]
    public async Task LiveRefreshOnlyReconnectsToAnUnambiguousReplacement(string command, string scenario)
    {
        var store = new InMemorySettingsStore();
        store.Save(SavedChain(), AppPaths.ConfigYamlPath);
        var http = new FakeHttpClient().Setup(Feed, Body(scenario));
        SubscriptionFetcher.Http = http;
        var reconnects = new List<AppSettings>();
        using var vm = Editor(store);
        vm.IsConnected = true;
        vm.SubscriptionRefreshReconnect = _ =>
        {
            reconnects.Add(Recovery(store));
            return Task.CompletedTask;
        };
        var source = Assert.Single(vm.Subscriptions);
        var originalRows = source.UnderlyingEntry.Servers;
        Assert.Equal("old", vm.SelectedSubscriptionServer?.SourceEntry.DetourVia);
        switch (command)
        {
            case "silent": await vm.RefreshSubscriptionSilentAsync(); break;
            case "one": await vm.RefreshSubscriptionCommand.ExecuteAsync(source); break;
            case "all": await vm.RefreshAllSubscriptionsCommand.ExecuteAsync(null); break;
            case "sync":
                vm.SubscriptionUrl = Feed;
                await vm.SyncSubscriptionCommand.ExecuteAsync(null);
                break;
        }

        var updated = scenario is "changed" or "equivalent";
        Assert.Single(http.SentRequests);
        Assert.True(vm.IsConnected);
        Assert.False(vm.IsConnecting);
        Assert.False(source.IsRefreshing);
        Assert.Equal(!updated, source.LastRefreshFailed);
        if (scenario == "changed") CheckChain(Assert.Single(reconnects), true);
        else Assert.Empty(reconnects);
        if (!updated) Assert.Same(originalRows, source.UnderlyingEntry.Servers);
        CheckChain(Recovery(store), updated, scenario == "equivalent" ? 443 : null);
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("ambiguous")]
    [InlineData("reused-id")]
    [InlineData("removed")]
    [InlineData("missing-hop")]
    [InlineData("duplicate-hop")]
    [InlineData("bad-reality")]
    [InlineData("cross-feed")]
    public async Task ResolverRetainsTheSelectedExitAndItsLocallyOwnedUniqueHop(string scenario)
    {
        var settings = SavedChain();
        var http = new FakeHttpClient().Setup(Feed, Body(scenario));
        if (scenario == "cross-feed")
        {
            settings.App.Subscriptions.Add(new SubscriptionEntry { Url = Other });
            http.Setup(Other, Hop("fresh", 8443));
        }
        SubscriptionFetcher.Http = http;

        await SubscriptionResolver.ResolveAsync(settings, refreshFromNetwork: true, ct: TestContext.Current.CancellationToken);

        Assert.Equal(settings.App.Subscriptions.Count, http.SentRequests.Count);
        CheckChain(settings, scenario == "changed");
        if (scenario == "cross-feed") Assert.Empty(settings.App.Subscriptions[1].Servers);
    }

    [AvaloniaFact]
    public async Task SimpleConnectKeepsARequiredDetourWhenOnlyTheDirectSiblingWouldWinTheProbe()
    {
        var store = new InMemorySettingsStore();
        store.Save(SavedChain(), AppPaths.ConfigYamlPath);
        using var vm = Editor(store);
        var probeCalls = 0;
        vm.SimpleProbe = (rows, _) =>
        {
            probeCalls++;
            return Task.FromResult(rows.Select(row => new ServerLiveness(row, row.DetourVia.Length == 0, 1)).ToList());
        };
        AppSettings? started = null;
        vm.SimpleTunnelStart = (settings, _, _) =>
        {
            started = settings;
            return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
        };

        await vm.SmpToggleConnectCommand.ExecuteAsync(null);

        Assert.Equal(0, probeCalls);
        Assert.NotNull(started);
        CheckChain(started, false);
        Assert.Single(((FakeHttpClient)SubscriptionFetcher.Http).SentRequests);
    }

    [AvaloniaFact]
    public async Task ExplicitDirectChoiceDuringRefreshIsKeptAfterReload()
    {
        var store = new InMemorySettingsStore();
        store.Save(SavedChain(), AppPaths.ConfigYamlPath);
        using var vm = Editor(store);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SubscriptionFetcher.Http = new WaitForEdit(new FakeHttpClient().Setup(Feed, Body("removed")), entered, release.Task);
        var command = vm.RefreshAllSubscriptionsCommand.ExecuteAsync(null);
        var ct = TestContext.Current.CancellationToken;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            vm.SelectedSubscriptionServer = vm.SubscriptionServers.Single(s => s.Name == "node" && s.SourceEntry.DetourVia.Length == 0);
        }
        finally
        {
            release.TrySetResult();
            await command.WaitAsync(TimeSpan.FromSeconds(5), ct);
        }

        Assert.False(Assert.Single(vm.Subscriptions).LastRefreshFailed);
        var recovered = Recovery(store);
        Assert.Empty(Assert.Single(recovered.Vless.GetActiveServers()).DetourVia);
        Assert.Equal(SubscriptionEntry.RowKey(ServerUriParser.Parse(Exit())), recovered.App.ActiveSubscriptionRow);
    }

    [AvaloniaFact]
    public async Task RefreshAllSkipsTheFeedAlreadyBeingRefreshedAndUpdatesTheOthers()
    {
        var settings = SavedChain();
        settings.App.Subscriptions.Add(new SubscriptionEntry { Url = Other, Name = "other" });
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = Editor(store);
        var source = vm.Subscriptions.Single(s => s.Url == Feed);
        var other = vm.Subscriptions.Single(s => s.Url == Other);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var http = new FakeHttpClient().Setup(Feed, Body("changed")).Setup(Other, Hop("other", 9443));
        SubscriptionFetcher.Http = new WaitForEdit(http, entered, release.Task);

        var ct = TestContext.Current.CancellationToken;
        var first = vm.RefreshSubscriptionCommand.ExecuteAsync(source);
        Task all = Task.CompletedTask;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            all = vm.RefreshAllSubscriptionsCommand.ExecuteAsync(null);
        }
        finally
        {
            release.TrySetResult();
            await Task.WhenAll(first, all).WaitAsync(TimeSpan.FromSeconds(5), ct);
        }

        Assert.Equal(1, http.SentRequests.Count(request => request.Uri.AbsoluteUri == Feed));
        Assert.Equal(1, http.SentRequests.Count(request => request.Uri.AbsoluteUri == Other));
        Assert.All(vm.Subscriptions, subscription => Assert.False(subscription.LastRefreshFailed));
        Assert.Equal(9443, Assert.Single(other.UnderlyingEntry.Servers).Port);
        CheckChain(Recovery(store), true);
    }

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

    [AvaloniaFact]
    public async Task SimpleLinkSaveValidatesBeforeChangingTheSavedSourceAndDoesNotReconnect()
    {
        var settings = SavedChain();
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = Editor(store);
        vm.IsConnected = true;
        var selection = vm.SelectedSubscriptionServer;
        var before = store.SaveCount;
        var http = new FakeHttpClient().Setup(Other, "not a subscription");
        SubscriptionFetcher.Http = http;

        Assert.NotNull(await vm.SaveSimpleLinkAsync("https://", () => true));
        Assert.NotNull(await vm.SaveSimpleLinkAsync("vless://bad", () => true));
        Assert.Empty(http.SentRequests);
        Assert.NotNull(await vm.SaveSimpleLinkAsync(Other, () => true));
        Assert.Single(http.SentRequests);
        Assert.Equal(before, store.SaveCount);
        Assert.Equal(Feed, vm.SimpleSavedLink);
        Assert.Same(selection, vm.SelectedSubscriptionServer);
        CheckChain(Recovery(store), false);

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Other, Exit());
        Assert.Null(await vm.SaveSimpleLinkAsync(Other, () => true));
        Assert.Equal(before + 1, store.SaveCount);
        Assert.Equal(Other, vm.SimpleSavedLink);
        var saved = Recovery(store).App;
        Assert.Equal(new[] { Feed, Other }, saved.Subscriptions.Select(feed => feed.Url));
        Assert.Equal(3, saved.Subscriptions[0].Servers.Count);
        Assert.Equal(saved.Subscriptions[1].Id, saved.ActiveSubscriptionId);
        Assert.Equal(saved.Subscriptions[1].Id, vm.SelectedSubscriptionServer?.SubscriptionId);
        Assert.True(vm.IsConnected);
        Assert.False(vm.IsConnecting);
        Assert.True(vm.HasPendingAppChanges);
    }

    [AvaloniaFact]
    public async Task SavingADifferentFeedReplacesTheRetiredLegacySelection()
    {
        var retired = new VlessServerEntry { Name = "node", Server = "retired.invalid", Protocol = "dns-tunnel" };
        var original = new SubscriptionEntry { Url = Feed, Servers = [retired] };
        var settings = new AppSettings
        {
            App = new()
            {
                ConfigMode = "subscribe", UiMode = "simple", Subscriptions = [original],
                ActiveSubscriptionServer = retired.Name,
            },
        };
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Other, Exit());
        using var vm = Editor(store);
        Assert.Null(vm.SelectedSubscriptionServer);
        Assert.Equal(Feed, vm.SimpleSavedLink);

        Assert.Null(await vm.SaveSimpleLinkAsync(Other, () => true));
        var saved = Recovery(store);
        var selectedFeed = Assert.Single(saved.App.Subscriptions, feed => feed.Url == Other);
        Assert.Equal(selectedFeed.Id, saved.App.ActiveSubscriptionId);
        Assert.Equal(selectedFeed.Id, vm.SelectedSubscriptionServer?.SubscriptionId);
        Assert.Equal("retired.invalid", Assert.Single(saved.App.Subscriptions.Single(feed => feed.Id == original.Id).Servers).Server);

        vm.SimpleProbe = (rows, _) => Task.FromResult(rows.Select(row => new ServerLiveness(row, Alive: true, LatencyMs: 12)).ToList());
        var launches = new List<string>();
        vm.SimpleTunnelStart = (submission, _, _) =>
        {
            launches.Add(Assert.Single(VlessServersResolver.GetActiveServers(submission)).Server);
            return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
        };
        await vm.SmpToggleConnectCommand.ExecuteAsync(null);
        Assert.Equal("exit.invalid", Assert.Single(launches));
    }

    [AvaloniaFact]
    public void SubscriptionListShowsTheHostOnceAndKeepsLinkDetailsInTheEditor()
    {
        const string url = "https://example.invalid/private/fixture?value=hidden";
        var feed = new SubscriptionViewModel(new SubscriptionEntry { Name = url, Url = url });
        Assert.Equal("example.invalid", feed.DisplayName);
        Assert.False(feed.ShowSourceHost);
        feed.Name = "Office";
        Assert.Equal("Office", feed.DisplayName);
        Assert.True(feed.ShowSourceHost);
        Assert.Equal("example.invalid", feed.SourceHost);
        Assert.Equal(url, feed.ToEntry().Url);
        feed.Url = string.Empty;
        Assert.False(feed.ShowSourceHost);
    }

    [AvaloniaFact]
    public async Task QuickAddKeepsManualRowsAndSelectsTheExactNewExitAcrossConnectAndReload()
    {
        var firstLink = Exit().Replace("exit.invalid", "original.invalid");
        var settings = new AppSettings();
        settings.App.ConfigMode = "generated";
        settings.Vless.Servers = [ServerUriParser.Parse(firstLink)];
        settings.Vless.ActiveServer = "node";
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using (var vm = Editor(store))
        {
            Assert.Null(await vm.SaveSimpleLinkAsync(Exit(), () => true));
            Assert.Equal(new[] { "original.invalid", "exit.invalid" }, vm.Servers.Select(row => row.Server));
            Assert.Equal("exit.invalid", vm.SelectedServer?.Server);
            Assert.False(vm.IsConnecting);
            Assert.Null(await vm.SaveSimpleLinkAsync(Exit(), () => true));
            Assert.Equal(2, vm.Servers.Count);
            var starts = new List<AppSettings>();
            vm.SimpleTunnelStart = (submission, _, _) =>
            {
                starts.Add(submission);
                return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
            };
            await vm.SmpToggleConnectCommand.ExecuteAsync(null);
            Assert.Equal("exit.invalid", Assert.Single(VlessServersResolver.GetActiveServers(Assert.Single(starts))).Server);
            Assert.Equal(2, vm.Servers.Count);
        }

        using var reloaded = Editor(store);
        Assert.Equal("exit.invalid", reloaded.SelectedServer?.Server);
        Assert.Equal(2, reloaded.Servers.Count);
        Assert.Null(await reloaded.SaveSimpleLinkAsync(firstLink, () => true));
        Assert.Equal("original.invalid", reloaded.SelectedServer?.Server);
        Assert.Equal(2, reloaded.Servers.Count);
    }

    [AvaloniaFact]
    public async Task ConflictingManualIdLeavesTheStoredListAndSelectionAlone()
    {
        var store = new InMemorySettingsStore();
        using var vm = Editor(store);
        Assert.Null(await vm.SaveSimpleLinkAsync(Hop("shared", 443), () => true));
        var original = Assert.Single(vm.Servers);
        var writes = store.SaveCount;
        Assert.NotNull(await vm.SaveSimpleLinkAsync(Hop("shared", 8443), () => true));
        Assert.Same(original, Assert.Single(vm.Servers));
        Assert.Same(original, vm.SelectedServer);
        Assert.Equal(writes, store.SaveCount);
        Assert.Equal(443, Assert.Single(Recovery(store).Vless.Servers).Port);
    }

    [AvaloniaFact]
    public async Task SimpleDirectLinkSurvivesYamlRoundTripForTheSameServerOnly()
    {
        var store = new InMemorySettingsStore();
        store.Save(SavedChain(), AppPaths.ConfigYamlPath);
        using (var vm = Editor(store))
        {
            Assert.Null(await vm.SaveSimpleLinkAsync(Exit(), () => true));
            Assert.Equal(Exit(), vm.SimpleSavedLink);
            Assert.False(vm.IsConnecting);
        }

        var persisted = SettingsLoader.Copy(store.Load(AppPaths.ConfigYamlPath));
        persisted.App.ConfigMode = "Generated";
        store.Save(persisted, AppPaths.ConfigYamlPath);
        using (var reopened = Editor(store)) Assert.Equal(Exit(), reopened.SimpleSavedLink);

        persisted.Vless.Servers[0].Server = "edited.invalid";
        store.Save(persisted, AppPaths.ConfigYamlPath);
        using var edited = Editor(store);
        Assert.True(edited.SimpleUsesDirectLink);
        Assert.Empty(edited.SimpleSavedLink);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SimpleLinkSaveDiscardsAnOldResponseAfterTheDraftOrSelectionChanges(bool editDraft)
    {
        var store = new InMemorySettingsStore();
        store.Save(SavedChain(), AppPaths.ConfigYamlPath);
        using var vm = Editor(store);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var http = new FakeHttpClient().Setup(Other, Exit());
        SubscriptionFetcher.Http = new WaitForEdit(http, entered, release.Task);
        var ct = TestContext.Current.CancellationToken;
        var current = true;
        var saving = vm.SaveSimpleLinkAsync(Other, () => current);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            Assert.NotNull(await vm.SaveSimpleLinkAsync(Other, () => true));
            if (editDraft) current = false;
            else vm.ConfirmSimpleServer(vm.SubscriptionServers.First());
        }
        finally { release.TrySetResult(); }

        var before = store.SaveCount;
        var selection = vm.SelectedSubscriptionServer;
        Assert.NotNull(await saving.WaitAsync(TimeSpan.FromSeconds(5), ct));
        Assert.Single(http.SentRequests);
        Assert.Equal(before, store.SaveCount);
        Assert.Equal(Feed, vm.SimpleSavedLink);
        Assert.Same(selection, vm.SelectedSubscriptionServer);
    }

    [AvaloniaFact]
    public async Task SimpleConnectWithAnEmptyFeedDoesNotDuplicateItsManualRefresh()
    {
        var settings = SavedChain();
        settings.App.Subscriptions.Single().Servers = [];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = Editor(store);
        vm.SmpInput = Feed;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var http = new FakeHttpClient().Setup(Feed, Hop("fresh", 8443));
        SubscriptionFetcher.Http = new WaitForEdit(http, entered, release.Task);

        var ct = TestContext.Current.CancellationToken;
        var refreshing = vm.RefreshAllSubscriptionsCommand.ExecuteAsync(null);
        Task connecting = Task.CompletedTask;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            Assert.False(vm.SmpCanConnect);
            connecting = vm.SmpToggleConnectCommand.ExecuteAsync(null);
            Assert.False(vm.IsConnecting);
        }
        finally
        {
            release.TrySetResult();
            await Task.WhenAll(refreshing, connecting).WaitAsync(TimeSpan.FromSeconds(5), ct);
        }

        Assert.True(vm.SmpCanConnect);
        Assert.False(vm.IsConnected);
        Assert.Single(http.SentRequests);
        Assert.Equal(8443, Assert.Single(vm.SubscriptionServers).SourceEntry.Port);
    }

    [AvaloniaFact]
    public async Task SimpleConnectCannotRaceARejectionOrFallBackOnTheNextClick()
    {
        var settings = SavedChain();
        settings.App.UiMode = "simple";
        var oldKey = settings.App.ActiveSubscriptionRow;
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = Editor(store);
        vm.SmpInput = Feed;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rejectedBody = Exit() + "\nhy2://fixture@hop.invalid:443?insecure=1&pinSHA256=fixture";
        var http = new FakeHttpClient().Setup(Feed, rejectedBody);
        SubscriptionFetcher.Http = new WaitForEdit(http, entered, release.Task);
        var started = false;
        vm.SimpleProbe = (rows, _) => Task.FromResult(rows.Select(row => new ServerLiveness(row, Alive: true, LatencyMs: 12)).ToList());
        vm.SimpleTunnelStart = (_, _, _) =>
        {
            started = true;
            return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
        };

        var ct = TestContext.Current.CancellationToken;
        var refreshing = vm.RefreshAllSubscriptionsCommand.ExecuteAsync(null);
        Task connecting = Task.CompletedTask;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            Assert.NotEmpty(vm.SubscriptionServers);
            Assert.False(vm.SmpCanConnect);
            connecting = vm.SmpToggleConnectCommand.ExecuteAsync(null);
            Assert.False(vm.IsConnecting);
        }
        finally
        {
            release.TrySetResult();
            await Task.WhenAll(refreshing, connecting).WaitAsync(TimeSpan.FromSeconds(5), ct);
        }

        Assert.False(started);
        Assert.Single(http.SentRequests);
        var saved = SettingsLoader.Copy(store.Load(AppPaths.ConfigYamlPath));
        Assert.Equal(oldKey, saved.App.SubscriptionPreference?.RowKey);
        Assert.Single(saved.App.Subscriptions.Single().Servers);

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, "", statusCode: 503);
        await vm.SmpToggleConnectCommand.ExecuteAsync(null);
        Assert.False(started);
        Assert.NotEmpty(vm.SmpErrorText);

        store.Save(saved, AppPaths.ConfigYamlPath);
        using var reopened = Editor(store);
        reopened.SmpInput = Feed;
        reopened.SimpleProbe = vm.SimpleProbe;
        reopened.SimpleTunnelStart = vm.SimpleTunnelStart;
        await reopened.SmpToggleConnectCommand.ExecuteAsync(null);
        Assert.False(started);
        Assert.NotEmpty(reopened.SmpErrorText);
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

    [AvaloniaTheory]
    [InlineData("quit")]
    [InlineData("same-cached")]
    [InlineData("same-refreshed")]
    public async Task GuiPreservesAnUnavailablePinForWhitespacePaddedSubscribeMode(string action)
    {
        var settings = SavedChain();
        settings.App.UiMode = "simple";
        settings.App.ConfigMode = " subscribe ";
        var feed = Assert.Single(settings.App.Subscriptions);
        var pinned = new SubscriptionServerPreference { FeedId = feed.Id, RowKey = settings.App.ActiveSubscriptionRow! };
        settings.App.SubscriptionPreference = pinned;
        feed.Servers = action == "same-refreshed" ? [] : [feed.Servers[0]];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using (var editor = Editor(store))
        {
            Assert.True(editor.IsSubscribeMode);
            Assert.Equal(Feed, editor.SimpleSavedLink);
            if (action != "quit")
            {
                var http = new FakeHttpClient().Setup(Feed, Exit());
                SubscriptionFetcher.Http = http;
                var saves = store.SaveCount;
                var result = await editor.SaveSimpleLinkDetailedAsync(Feed, () => true);
                Assert.Null(result.Error);
                Assert.Equal(pinned, editor.SimpleServerPreference);
                Assert.Null(editor.SelectedSubscriptionServer);
                Assert.Equal(action == "same-refreshed" ? saves + 1 : saves, store.SaveCount);
                Assert.Equal(action == "same-refreshed" ? 1 : 0, http.SentRequests.Count);
            }
            Assert.True(editor.TryPrepareQuit());
        }

        using var reopened = Editor(store);
        Assert.Equal(pinned, reopened.SimpleServerPreference);
        Assert.Null(reopened.SelectedSubscriptionServer);
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, "", statusCode: 503);
        var started = false;
        reopened.SimpleTunnelStart = (_, _, _) =>
        {
            started = true;
            return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
        };
        await reopened.SmpToggleConnectCommand.ExecuteAsync(null);
        Assert.False(started);
    }

    [AvaloniaFact]
    public async Task RevocationDuringSimpleProbeDoesNotStartTheSubmittedTunnel()
    {
        var settings = SavedChain();
        settings.App.UiMode = "simple";
        var feed = Assert.Single(settings.App.Subscriptions);
        var direct = ServerUriParser.Parse(Exit());
        feed.Servers = [direct];
        settings.App.ActiveSubscriptionRow = SubscriptionEntry.RowKey(direct);
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = Editor(store);
        vm.SmpInput = Feed;
        var temporary = Directory.CreateTempSubdirectory("vpnrouter-submit-revocation-");
        try
        {
            var path = Path.Combine(temporary.FullName, "config.yaml");
            vm.OverrideRejectionJournal = new SubscriptionRejectionJournal(path);
            SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, "", statusCode: 503);
            var probed = false;
            vm.SimpleProbe = (rows, _) =>
            {
                probed = true;
                new SubscriptionRejectionJournal(path).Record(new(feed, feed.Servers, feed, true,
                    "Hysteria2 pinSHA256", feed.LastRefreshedAt));
                return Task.FromResult(rows.Select(row => new ServerLiveness(row, Alive: true, LatencyMs: 12)).ToList());
            };
            var started = false;
            vm.SimpleTunnelStart = (_, _, _) =>
            {
                started = true;
                return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
            };

            await vm.SmpToggleConnectCommand.ExecuteAsync(null);

            Assert.True(probed);
            Assert.False(started);
            Assert.NotEmpty(vm.SmpErrorText);
        }
        finally { temporary.Delete(recursive: true); }
    }

    [AvaloniaFact]
    public async Task ConnectedRejectionAndSubsequentRefreshDoNotSubmitServiceSettings()
    {
        var store = new InMemorySettingsStore();
        store.Save(SavedChain(), AppPaths.ConfigYamlPath);
        using var vm = Editor(store);
        vm.IsConnected = true;
        Assert.NotNull(vm.SelectedSubscriptionServer);
        var saves = store.SaveCount;
        var reconnects = 0;
        vm.SubscriptionRefreshReconnect = _ =>
        {
            reconnects++;
            return Task.CompletedTask;
        };

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed,
            Body("changed") + "\nhy2://fixture@unsupported.invalid:443?insecure=1&pinSHA256=fixture");
        await vm.RefreshAllSubscriptionsCommand.ExecuteAsync(null);
        Assert.Equal(8443, vm.SubscriptionServers.Single(row => row.SourceEntry.OutboundId == "fresh").SourceEntry.Port);

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, Body("changed").Replace("8443", "9443"));
        await vm.RefreshAllSubscriptionsCommand.ExecuteAsync(null);
        Assert.Equal(9443, vm.SubscriptionServers.Single(row => row.SourceEntry.OutboundId == "fresh").SourceEntry.Port);
        Assert.Equal(saves, store.SaveCount);
        Assert.Equal(0, reconnects);
        Assert.True(vm.IsConnected);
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

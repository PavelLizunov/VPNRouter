using System.Text.Json;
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
    private const string RotatedUuid = "00000000-0000-4000-8000-000000000002";
    private const string RealityKey = "AQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0eHyA";
    private readonly IHttpClient _previousHttp = SubscriptionFetcher.Http;

    public SubscriptionChainRefreshTests() => SubscriptionFetcher.Http = new FakeHttpClient();
    public void Dispose() => SubscriptionFetcher.Http = _previousHttp;

    private static string Exit(string id = "") =>
        $"vless://{Uuid}@exit.invalid:443?security=none{(id.Length == 0 ? "" : "&detour=" + id)}#node";

    private static string Hop(string id, int port) =>
        $"vless://{Uuid}@hop.invalid:{port}?security=none&outbound={id}#upstream";

    private static string RealityUri(string server, string binding) =>
        $"vless://{Uuid}@{server}:443?security=reality&sni=tls.invalid&pbk={RealityKey}&{binding}";

    private static string DirectUri(string protocol, string server, string name, string? outbound = null,
        string? credential = null, bool changedOptions = false) =>
        protocol == "awg"
            ? $"awg://{(changedOptions ? "OTHERPEER" : "PEER")}@{server}:51820" +
                $"?private_key={credential ?? "PRIV"}&address=10.13.13.2/32#{name}"
            : "vmess://" + Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new
            {
                v = "2", add = server, port = "443", id = credential ?? Uuid, aid = "0", net = "tcp", ps = name,
                outbound = outbound ?? string.Empty, tls = changedOptions ? "tls" : string.Empty,
            }));

    private static AppSettings SelectedSettings(VlessServerEntry selected, bool pinned, params VlessServerEntry[] siblings)
    {
        var feed = new SubscriptionEntry { Url = Feed, Servers = [selected, .. siblings] };
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        settings.App.ActiveSubscriptionId = feed.Id;
        settings.App.ActiveSubscriptionServer = selected.Name;
        settings.App.ActiveSubscriptionRow = SubscriptionEntry.RowKey(selected);
        if (pinned)
            settings.App.SubscriptionPreference = new() { FeedId = feed.Id, RowKey = settings.App.ActiveSubscriptionRow };
        return settings;
    }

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

    private static MainWindowViewModel Editor(InMemorySettingsStore store) => new(store);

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

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(true, "xudp")]
    public async Task DirectVlessRenameRetainsTheSelectedTransportAndPersistedPin(bool pinned, string? newEncoding)
    {
        var raw = $"vless://{Uuid}@exit.invalid:443?security=tls&type=tcp#first";
        var grpc = $"vless://{Uuid}@exit.invalid:443?security=tls&type=grpc&serviceName=service#old";
        var selected = ServerUriParser.Parse(grpc);
        var feed = new SubscriptionEntry { Url = Feed, Servers = [ServerUriParser.Parse(raw), selected] };
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        settings.App.ActiveSubscriptionId = feed.Id;
        settings.App.ActiveSubscriptionServer = selected.Name;
        settings.App.ActiveSubscriptionRow = SubscriptionEntry.RowKey(selected);
        if (pinned)
            settings.App.SubscriptionPreference = new SubscriptionServerPreference
            {
                FeedId = feed.Id, RowKey = settings.App.ActiveSubscriptionRow
            };
        var encodingQuery = newEncoding == null ? string.Empty : $"&packetEncoding={newEncoding}";
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed,
            raw + "\n" + grpc.Replace("#old", $"{encodingQuery}#new"));

        await SubscriptionResolver.ResolveAsync(settings, refreshFromNetwork: true, ct: TestContext.Current.CancellationToken);

        var reloaded = SettingsLoader.Copy(settings);
        VlessServersResolver.Resolve(reloaded);
        Assert.Equal("new", reloaded.App.ActiveSubscriptionServer);
        var successor = reloaded.App.Subscriptions[0].FindExactRow(reloaded.App.ActiveSubscriptionServer,
            reloaded.App.ActiveSubscriptionRow);
        Assert.Equal("grpc", successor?.Transport.Type);
        Assert.Equal("service", successor?.Transport.Path);
        Assert.Equal(newEncoding, successor?.PacketEncoding);
        if (pinned) Assert.Equal(reloaded.App.ActiveSubscriptionRow, reloaded.App.SubscriptionPreference?.RowKey);
    }

    [Theory]
    [InlineData("awg", false)]
    [InlineData("awg", true)]
    [InlineData("vmess", false)]
    [InlineData("vmess", true)]
    public async Task DirectRenamePreservesNonFirstSelectionAndPin(string protocol, bool pinned)
    {
        var previousAwg = SingBoxFeatures.OverrideAwg;
        SingBoxFeatures.OverrideAwg = true;
        try
        {
            var first = DirectUri(protocol, "first.invalid", "first");
            var selected = ServerUriParser.Parse(DirectUri(protocol, "selected.invalid", "old"));
            var settings = SelectedSettings(selected, pinned);
            var feed = Assert.Single(settings.App.Subscriptions);
            feed.Servers.Insert(0, ServerUriParser.Parse(first));
            var foreign = new SubscriptionEntry { Url = Other };
            settings.App.Subscriptions.Add(foreign);
            SubscriptionFetcher.Http = new FakeHttpClient()
                .Setup(Feed, first + "\n" + DirectUri(protocol, selected.Server, "new"))
                .Setup(Other, DirectUri(protocol, selected.Server, "foreign"));

            await SubscriptionResolver.ResolveAsync(settings, refreshFromNetwork: true,
                ct: TestContext.Current.CancellationToken);

            var successor = feed.Servers[1];
            Assert.Equal("new", successor.Name);
            Assert.Equal(SubscriptionEntry.RouteKey(selected, feed.Servers), SubscriptionEntry.RouteKey(successor, feed.Servers));
            Assert.Equal(feed.Id, settings.App.ActiveSubscriptionId);
            Assert.Equal(SubscriptionEntry.RowKey(successor), settings.App.ActiveSubscriptionRow);
            Assert.Equal("new", settings.Vless.ActiveServer);
            Assert.Equal("foreign", Assert.Single(foreign.Servers).Name);
            if (pinned) Assert.Equal(settings.App.ActiveSubscriptionRow, settings.App.SubscriptionPreference?.RowKey);
        }
        finally
        {
            SingBoxFeatures.OverrideAwg = previousAwg;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectVmessRenameRejectsAmbiguousOrForeignMatches(bool ambiguous)
    {
        var selected = ServerUriParser.Parse(DirectUri("vmess", "selected.invalid", "old"));
        var settings = SelectedSettings(selected, pinned: false);
        var owning = Assert.Single(settings.App.Subscriptions);
        var foreign = new SubscriptionEntry { Url = Other };
        settings.App.Subscriptions.Add(foreign);
        var proposed = ambiguous
            ? DirectUri("vmess", selected.Server, "new-a", "a") + "\n" + DirectUri("vmess", selected.Server, "new-b", "b")
            : $"vless://{Uuid}@{selected.Server}:443#different-route";
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, proposed)
            .Setup(Other, DirectUri("vmess", selected.Server, "foreign"));

        await SubscriptionResolver.ResolveAsync(settings, refreshFromNetwork: true,
            ct: TestContext.Current.CancellationToken);

        Assert.Same(selected, Assert.Single(owning.Servers));
        Assert.Empty(foreign.Servers);
        Assert.Equal("old", settings.App.ActiveSubscriptionServer);
    }

    [AvaloniaTheory]
    [InlineData("renamed", "new")]
    [InlineData("removed", "first")]
    [InlineData("shared-socket", "first")]
    [InlineData("same-label-incompatible", "first")]
    [InlineData("ambiguous", "old")]
    public async Task CategoryRefreshKeepsItsActiveRouteOrFallsBackWithinCategory(string scenario, string label)
    {
        var first = DirectUri("vmess", scenario == "shared-socket" ? "selected.invalid" : "first.invalid",
            "first", changedOptions: scenario == "shared-socket");
        var active = DirectUri("vmess", "selected.invalid", "old");
        var selected = ServerUriParser.Parse(active);
        var settings = SelectedSettings(selected, pinned: false);
        var feed = Assert.Single(settings.App.Subscriptions);
        var outsideCategory = $"vless://{Uuid}@outside.invalid:443?type=grpc&serviceName=service#outside-category";
        feed.Servers.Insert(0, ServerUriParser.Parse(first));
        feed.Servers.Insert(0, ServerUriParser.Parse(outsideCategory));
        settings.App.SubscriptionPreference = SubscriptionServerPreference.InCategory(ProtocolGroup.Daily);
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = Editor(store);
        vm.IsConnected = true;
        vm.SubscriptionRefreshReconnect = _ => Task.CompletedTask;
        Assert.Equal("old", vm.SelectedSubscriptionServer?.Name);
        var refreshed = outsideCategory + "\n" + first;
        refreshed += scenario switch
        {
            "renamed" => "\n" + DirectUri("vmess", selected.Server, "new"),
            "same-label-incompatible" => "\n" + DirectUri("vmess", selected.Server, "old", changedOptions: true),
            "ambiguous" => "\n" + DirectUri("vmess", selected.Server, "new-a", "a") +
                "\n" + DirectUri("vmess", selected.Server, "new-b", "b"),
            _ => string.Empty,
        };
        var http = new FakeHttpClient().Setup(Feed, refreshed);
        SubscriptionFetcher.Http = http;

        await vm.RefreshSubscriptionSilentAsync();

        Assert.Single(http.SentRequests);
        Assert.Equal(label, vm.SelectedSubscriptionServer?.Name);
        var saved = Recovery(store);
        Assert.Equal(ProtocolGroup.Daily, saved.App.SubscriptionPreference?.GetCategory());
        Assert.Null(saved.App.SubscriptionPreference?.RowKey);
        Assert.Equal(label, saved.App.ActiveSubscriptionServer);
        Assert.Equal(feed.Id, saved.App.ActiveSubscriptionId);
        var successor = Assert.Single(VlessServersResolver.GetActiveServers(saved));
        Assert.Equal(label, successor.Name);
        if (scenario == "shared-socket") Assert.True(successor.Tls.Enabled);
    }

    [Theory]
    [InlineData("vmess", false, "rotated")]
    [InlineData("vmess", true, "rotated")]
    [InlineData("awg", false, "rotated")]
    [InlineData("awg", true, "rotated")]
    [InlineData("vmess", true, "ambiguous")]
    [InlineData("awg", true, "ambiguous")]
    [InlineData("vmess", false, "changed-label")]
    [InlineData("awg", false, "changed-label")]
    [InlineData("vmess", true, "changed-options")]
    [InlineData("awg", true, "changed-options")]
    public async Task DirectRotationRequiresAUniqueSameLabelAndRouteInItsOwnFeed(string protocol, bool pinned,
        string scenario)
    {
        var previousAwg = SingBoxFeatures.OverrideAwg;
        SingBoxFeatures.OverrideAwg = true;
        try
        {
            var selected = ServerUriParser.Parse(DirectUri(protocol, "selected.invalid", "old"));
            var settings = SelectedSettings(selected, pinned);
            var feed = Assert.Single(settings.App.Subscriptions);
            var foreign = new SubscriptionEntry { Url = Other };
            settings.App.Subscriptions.Add(foreign);
            var credential = protocol == "awg" ? "ROTATED" : RotatedUuid;
            var owning = DirectUri(protocol, selected.Server, scenario == "changed-label" ? "new" : selected.Name,
                credential: credential, changedOptions: scenario == "changed-options");
            if (scenario == "ambiguous")
                owning += "\n" + DirectUri(protocol, selected.Server, selected.Name,
                    credential: protocol == "awg" ? "SECOND" : "00000000-0000-4000-8000-000000000003");
            SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, owning)
                .Setup(Other, DirectUri(protocol, selected.Server, selected.Name, credential: credential));

            await SubscriptionResolver.ResolveAsync(settings, refreshFromNetwork: true,
                ct: TestContext.Current.CancellationToken);

            var successor = Assert.Single(feed.Servers);
            var accepted = scenario == "rotated";
            if (accepted)
            {
                Assert.NotSame(selected, successor);
                Assert.Equal(credential, successor.Awg?.PrivateKey ?? successor.Uuid);
                Assert.Single(foreign.Servers);
            }
            else
            {
                Assert.Same(selected, successor);
                Assert.Empty(foreign.Servers);
            }
            Assert.Equal(feed.Id, settings.App.ActiveSubscriptionId);
            Assert.Equal(SubscriptionEntry.RowKey(successor), settings.App.ActiveSubscriptionRow);
            Assert.Equal("old", settings.App.ActiveSubscriptionServer);
            if (pinned) Assert.Equal(settings.App.ActiveSubscriptionRow, settings.App.SubscriptionPreference?.RowKey);
        }
        finally
        {
            SingBoxFeatures.OverrideAwg = previousAwg;
        }
    }

    [Theory]
    [InlineData("changed-service")]
    [InlineData("ambiguous")]
    [InlineData("disabled-packet-encoding")]
    public async Task DirectVlessRenameRetainsTheCacheWhenTheSuccessorIsUncertain(string scenario)
    {
        var uri = $"vless://{Uuid}@exit.invalid:443?security=tls&type=grpc&serviceName=original";
        var selected = ServerUriParser.Parse(uri + "#old");
        var feed = new SubscriptionEntry { Url = Feed, Servers = [selected] };
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        settings.App.ActiveSubscriptionId = feed.Id;
        settings.App.ActiveSubscriptionServer = selected.Name;
        settings.App.ActiveSubscriptionRow = SubscriptionEntry.RowKey(selected);
        var inbound = scenario switch
        {
            "ambiguous" => uri + "&outbound=a#new-a\n" + uri + "&outbound=b#new-b",
            "disabled-packet-encoding" => uri + "&packetEncoding=#new",
            _ => uri.Replace("serviceName=original", "serviceName=other") + "#new",
        };
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, inbound);

        await SubscriptionResolver.ResolveAsync(settings, refreshFromNetwork: true, ct: TestContext.Current.CancellationToken);

        Assert.Same(selected, Assert.Single(feed.Servers));
        Assert.Equal("old", settings.Vless.ActiveServer);
    }

    [Theory]
    [InlineData("defaults", false, true)]
    [InlineData("defaults", true, true)]
    [InlineData("zero-fallback-delay", true, true)]
    [InlineData("exit-packet-encoding", false, false)]
    [InlineData("hop-packet-encoding", false, false)]
    [InlineData("hop-record-fragment", false, false)]
    [InlineData("hop-fallback-delay", false, false)]
    [InlineData("hop-endpoint", true, false)]
    [InlineData("exit-alpn", false, false)]
    public async Task DetouredVlessRefreshComparesRenderedOptionsForBothHops(string scenario, bool pinned, bool accepted)
    {
        var delay = scenario == "zero-fallback-delay" ? "0s" : "500ms";
        var defaults = $"&packetEncoding=xudp&record_fragment=true&fragment_fallback_delay={delay}";
        var oldExit = ServerUriParser.Parse(RealityUri("exit.invalid", "detour=old") + "#old-exit");
        var oldHop = ServerUriParser.Parse(RealityUri("hop.invalid", "outbound=old") + "#old-hop");
        var settings = SettingsLoader.Copy(SelectedSettings(oldExit, pinned, oldHop));
        var feed = Assert.Single(settings.App.Subscriptions);
        var original = feed.Servers;
        var originalKey = SubscriptionEntry.RowKey(oldExit);
        var storedExit = Assert.IsType<VlessServerEntry>(feed.FindExactRow(oldExit.Name, originalKey));
        Assert.Null(storedExit.PacketEncoding);
        Assert.Null(storedExit.Tls.RecordFragment);

        var exitOptions = scenario switch
        {
            "exit-packet-encoding" => defaults.Replace("=xudp", "="),
            "exit-alpn" => defaults + "&alpn=h2",
            _ => defaults,
        };
        var hopOptions = scenario switch
        {
            "hop-packet-encoding" => defaults.Replace("=xudp", "="),
            "hop-record-fragment" => defaults.Replace("=true", "=false"),
            "hop-fallback-delay" => defaults.Replace("500ms", "1s"),
            _ => defaults,
        };
        var newHop = RealityUri("hop.invalid", "outbound=new");
        if (scenario == "hop-endpoint") newHop = newHop.Replace(":443?", ":8443?");
        var entries = new List<string>
        {
            RealityUri("exit.invalid", "detour=new") + exitOptions + "#new-exit",
            newHop + hopOptions + "#new-hop",
        };
        if (accepted)
        {
            entries.Add(RealityUri("exit.invalid", "detour=other") + defaults + "#other-exit");
            entries.Add(RealityUri("hop.invalid", "outbound=other") + "&packetEncoding=#other-hop");
        }
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, string.Join("\n", entries));

        await SubscriptionResolver.ResolveAsync(settings, refreshFromNetwork: true, ct: TestContext.Current.CancellationToken);

        if (!accepted)
        {
            Assert.Same(original, feed.Servers);
            Assert.Equal(originalKey, settings.App.ActiveSubscriptionRow);
            if (pinned) Assert.Equal(originalKey, settings.App.SubscriptionPreference?.RowKey);
            return;
        }

        Assert.Equal("new-exit", settings.App.ActiveSubscriptionServer);
        var reloaded = SettingsLoader.Copy(settings);
        VlessServersResolver.Resolve(reloaded);
        var route = reloaded.Vless.GetActiveServers();
        Assert.Equal(new[] { "new-exit", "new-hop" }, route.Select(row => row.Name));
        Assert.All(route, row =>
        {
            Assert.Equal("xudp", row.PacketEncoding);
            Assert.True(row.Tls.RecordFragment);
            Assert.Equal(delay, row.Tls.FragmentFallbackDelay);
        });
        Assert.Equal(SubscriptionEntry.RowKey(route[0]), reloaded.App.ActiveSubscriptionRow);
        Assert.NotEqual(originalKey, reloaded.App.ActiveSubscriptionRow);
        if (pinned) Assert.Equal(reloaded.App.ActiveSubscriptionRow, reloaded.App.SubscriptionPreference?.RowKey);
    }

    [Theory]
    [InlineData("hop", false, true)]
    [InlineData("hop", true, true)]
    [InlineData("exit", true, true)]
    [InlineData("both", true, true)]
    [InlineData("active-fragment", true, true)]
    [InlineData("hop-label", false, false)]
    [InlineData("exit-label", true, false)]
    [InlineData("hop-fragment", false, false)]
    [InlineData("exit-record-fragment", true, false)]
    [InlineData("hop-transport", false, false)]
    [InlineData("ambiguous", false, false)]
    public async Task DetouredVlessCredentialRotationRequiresAUniqueRouteWithStableLabels(
        string scenario, bool pinned, bool accepted)
    {
        var exit = $"vless://{Uuid}@exit.invalid:443?security=tls";
        var hop = $"vless://{Uuid}@hop.invalid:443?security=tls&type=grpc&serviceName=upstream";
        var selected = ServerUriParser.Parse(exit + "&detour=old#exit");
        var oldHopOptions = scenario == "active-fragment" ? "&fragment=true" : string.Empty;
        var upstream = ServerUriParser.Parse(hop + oldHopOptions + "&outbound=old#hop");
        var settings = SelectedSettings(selected, pinned, upstream);
        var feed = Assert.Single(settings.App.Subscriptions);
        var original = feed.Servers;
        var originalKey = settings.App.ActiveSubscriptionRow;

        const string defaults = "&fragment=false&record_fragment=false&fragment_fallback_delay=0s";
        var nextExit = scenario is "exit" or "both" or "exit-label" or "exit-record-fragment"
            ? exit.Replace(Uuid, RotatedUuid) : exit;
        var nextHop = scenario == "exit" ? hop : hop.Replace(Uuid, RotatedUuid);
        var exitOptions = scenario == "exit-record-fragment"
            ? defaults.Replace("record_fragment=false", "record_fragment=true") : defaults;
        var hopOptions = scenario is "active-fragment" or "hop-fragment"
            ? defaults.Replace("&fragment=false", "&fragment=true") : defaults;
        if (scenario == "hop-transport") nextHop = nextHop.Replace("serviceName=upstream", "serviceName=changed");
        var exitLabel = scenario == "exit-label" ? "renamed-exit" : "exit";
        var hopLabel = scenario == "hop-label" ? "renamed-hop" : "hop";
        var body = $"{nextExit}{exitOptions}&detour=fresh#{exitLabel}\n{nextHop}{hopOptions}&outbound=fresh#{hopLabel}";
        if (scenario == "ambiguous")
            body += $"\n{nextExit}{exitOptions}&detour=other#exit\n{nextHop}{hopOptions}&outbound=other#hop";
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, body);

        await SubscriptionResolver.ResolveAsync(settings, refreshFromNetwork: true, ct: TestContext.Current.CancellationToken);

        if (!accepted)
        {
            Assert.Same(original, feed.Servers);
            Assert.Equal(originalKey, settings.App.ActiveSubscriptionRow);
            if (pinned) Assert.Equal(originalKey, settings.App.SubscriptionPreference?.RowKey);
            return;
        }

        var reloaded = SettingsLoader.Copy(settings);
        VlessServersResolver.Resolve(reloaded);
        var route = reloaded.Vless.GetActiveServers();
        Assert.Equal(new[] { "exit", "hop" }, route.Select(row => row.Name));
        Assert.Equal(scenario is "exit" or "both" ? RotatedUuid : Uuid, route[0].Uuid);
        Assert.Equal(scenario == "exit" ? Uuid : RotatedUuid, route[1].Uuid);
        Assert.False(route[0].Tls.Fragment);
        Assert.Equal<bool?>(scenario == "active-fragment", route[1].Tls.Fragment);
        Assert.All(route, row =>
        {
            Assert.False(row.Tls.RecordFragment);
            Assert.Equal("0s", row.Tls.FragmentFallbackDelay);
        });
        Assert.NotEqual(originalKey, reloaded.App.ActiveSubscriptionRow);
        Assert.Equal(SubscriptionEntry.RowKey(route[0]), reloaded.App.ActiveSubscriptionRow);
        if (pinned) Assert.Equal(reloaded.App.ActiveSubscriptionRow, reloaded.App.SubscriptionPreference?.RowKey);
    }

    [Theory]
    [InlineData("same-route", false, true)]
    [InlineData("same-route", true, true)]
    [InlineData("different-label", true, false)]
    [InlineData("different-transport", true, false)]
    [InlineData("different-path", true, false)]
    [InlineData("different-alpn", true, false)]
    [InlineData("ambiguous", true, false)]
    public async Task DirectVlessCredentialRotationRequiresTheSameLabelAndRenderedRoute(string scenario, bool pinned, bool accepted)
    {
        var headers = Uri.EscapeDataString("""{"X-First":"one","X-Second":"two"}""");
        var uri = $"vless://{Uuid}@exit.invalid:443?security=tls&type=httpupgrade&path=%2Froute&host=transport.invalid&alpn=h2,http%2F1.1&headers={headers}";
        var selected = ServerUriParser.Parse(uri + "#same-label");
        selected.Transport.Headers = new()
        {
            ["X-Second"] = "two",
            ["Host"] = selected.Transport.Host,
            ["X-First"] = "one",
        };
        selected.Transport.Host = string.Empty;
        selected.Tls.Alpn = "h2, http/1.1";
        var settings = SelectedSettings(selected, pinned);
        var feed = Assert.Single(settings.App.Subscriptions);
        var originalKey = settings.App.ActiveSubscriptionRow;
        var rotated = uri.Replace(Uuid, RotatedUuid) + "&packetEncoding=xudp";
        var body = scenario switch
        {
            "different-label" => rotated + "#other-label",
            "different-transport" => rotated.Replace("type=httpupgrade", "type=ws") + "#same-label",
            "different-path" => rotated.Replace("%2Froute", "%2Fother") + "#same-label",
            "different-alpn" => rotated.Replace("h2,http%2F1.1", "h2") + "#same-label",
            "ambiguous" => rotated + "&outbound=a#same-label\n" + rotated + "&outbound=b#same-label",
            _ => rotated + "#same-label",
        };
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, body);

        await SubscriptionResolver.ResolveAsync(settings, refreshFromNetwork: true, ct: TestContext.Current.CancellationToken);

        var current = Assert.Single(feed.Servers);
        Assert.Equal(accepted ? RotatedUuid : Uuid, current.Uuid);
        if (accepted) Assert.NotEqual(originalKey, settings.App.ActiveSubscriptionRow);
        else Assert.Same(selected, current);
        Assert.Equal(SubscriptionEntry.RowKey(current), settings.App.ActiveSubscriptionRow);
        if (pinned) Assert.Equal(settings.App.ActiveSubscriptionRow, settings.App.SubscriptionPreference?.RowKey);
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

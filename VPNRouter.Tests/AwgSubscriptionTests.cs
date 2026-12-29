using System.Text.Json;
using Avalonia.Headless.XUnit;
using VPNRouter.App.ViewModels;
using VPNRouter.App.ViewModels.Internals;
using VPNRouter.Core;
using VPNRouter.Core.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Tests;

[Collection(SubscriptionFetcherCollection.Name)]
public sealed class AwgSubscriptionTests : IDisposable
{
    private const string Url = "https://feed.invalid/awg";
    private const string Label = "#Москва%20+%20Север";
    private const string Link = "awg3://peer@192.0.2.1:51822?private_key=fixture&address=10.1.0.1/32";
    private const string First = Link + "&hpk=one" + Label;
    private const string Second = Link + "&hpk=two" + Label;
    private const string Older = "awg://peer@192.0.2.1:51821?private_key=fixture&address=10.1.0.1/32" + Label;
    private const string Other = "vless://00000000-0000-4000-8000-000000000001@192.0.2.2:443?security=none" + Label;
    private readonly IHttpClient _http = SubscriptionFetcher.Http;
    private readonly bool? _awg = SingBoxFeatures.OverrideAwg;
    private readonly string _language = Strings.Lang;

    public AwgSubscriptionTests()
    {
        SubscriptionFetcher.Http = new FakeHttpClient();
        SingBoxFeatures.OverrideAwg = true;
    }

    public void Dispose()
    {
        SubscriptionFetcher.Http = _http;
        SingBoxFeatures.OverrideAwg = _awg;
        Strings.Lang = _language;
    }

    private static AppSettings Saved(string body, int index = 0, bool nameOnly = false)
    {
        var settings = new AppSettings();
        var feed = new SubscriptionEntry { Url = Url, Servers = SubscriptionFetcher.ParseBody(body) };
        settings.App.UiMode = "simple";
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        var row = feed.Servers[index];
        settings.App.ActiveSubscriptionServer = row.Name;
        if (!nameOnly)
        {
            settings.App.ActiveSubscriptionId = feed.Id;
            settings.App.ActiveSubscriptionRow = SubscriptionEntry.RowKey(row);
        }
        return settings;
    }

    private static AppSettings Reopen(AppSettings settings, Action<string>? checkYaml = null)
    {
        var directory = Directory.CreateTempSubdirectory("vpnrouter-awg-");
        try
        {
            var path = Path.Combine(directory.FullName, "config.yaml");
            SettingsLoader.Save(settings, path);
            checkYaml?.Invoke(File.ReadAllText(path));
            return SettingsLoader.Load(path);
        }
        finally { directory.Delete(recursive: true); }
    }

    private static string Generate(AppSettings settings) => ConfigGenerator.Serialize(ConfigGenerator.Generate(
        new Profile { Name = "fixture", DnsMode = "vpn_only" }, [], settings));

    [Theory]
    [InlineData("&random_trailers=false&disable_cookies=false", false, false)]
    [InlineData("&rt=0&dc=YES", false, true)]
    [InlineData("&randomtrailers=True&disablecookies=nO", true, false)]
    [InlineData("&rt=false", false, null)]
    [InlineData("&dc=0", null, false)]
    [InlineData("&rt=&dc=unknown", null, null)]
    [InlineData("", null, null)]
    public async Task FlagsReachEndpointAfterBothCacheFormats(string options, bool? trailers, bool? cookies)
    {
        var settings = Saved(Link + options + Label);
        var feed = settings.App.Subscriptions.Single();
        var json = JsonSerializer.Serialize(feed.Servers, AppJsonContext.Default.ListVlessServerEntry);
        feed.Servers = JsonSerializer.Deserialize(json, AppJsonContext.Default.ListVlessServerEntry)!;
        var reopened = Reopen(settings, yaml =>
        {
            Assert.DoesNotContain("random_trailers_option:", yaml);
            Assert.DoesNotContain("disable_cookies_option:", yaml);
            Assert.Equal(trailers is false, yaml.Contains("random_trailers_explicit_false: true"));
            Assert.Equal(cookies is false, yaml.Contains("disable_cookies_explicit_false: true"));
        });
        Assert.Equal(1, await SubscriptionResolver.ResolveAsync(reopened, false, ct: TestContext.Current.CancellationToken));
        Assert.Equal("Москва + Север", Assert.Single(VlessServersResolver.GetActiveServers(reopened)).Name);
        using var config = JsonDocument.Parse(Generate(reopened));
        var endpoint = config.RootElement.GetProperty("endpoints")[0];
        Check("random_trailers", trailers);
        Check("disable_cookies", cookies);

        void Check(string key, bool? value)
        {
            Assert.Equal(value.HasValue, endpoint.TryGetProperty(key, out var item));
            if (value.HasValue) Assert.Equal(value.Value, item.GetBoolean());
        }
    }

    [Fact]
    public void SinglePeerFilePreservesExplicitNegatives()
    {
        var row = ServerUriParser.Parse("""
            [Interface]
            PrivateKey = fixture
            Address = 10.1.0.1/32
            RandomTrailers = no
            DisableCookies = 0
            [Peer]
            PublicKey = peer
            Endpoint = 192.0.2.1:51822
            AllowedIPs = 0.0.0.0/0
            """);
        var endpoint = ConfigGenerator.BuildAmneziaWgEndpoint(row, "proxy");
        Assert.False(endpoint.RandomTrailers);
        Assert.False(endpoint.DisableCookies);
    }

    [Theory]
    [InlineData("&hpk=one")]
    [InlineData("&jc=2")]
    [InlineData("&rt=0")]
    [InlineData("&dc=false")]
    [InlineData("&content_padding_addition=10-15")]
    public void SameSocketPreservesDifferentOptionsAndCollapsesExactCopies(string difference)
    {
        var a = Link + Label;
        var b = Link + difference + Label;
        var rows = SubscriptionFetcher.ParseBody($"{b}\n{a}\n{b}\n{a}");
        var keys = rows.Select(SubscriptionEntry.RowKey).ToArray();
        Assert.Equal(new[] { b, a }.Select(ServerUriParser.Parse).Select(SubscriptionEntry.RowKey), keys);
        Assert.NotEqual(keys[0], keys[1]);
    }

    [Fact]
    public async Task ServiceResolvesOldManualKeyBeforeReplacingCacheAndNeverUsesNamesake()
    {
        var settings = Saved($"{Older}\n{Second}", 1);
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Url, $"{First}\n{Second}\n{Older}");
        Assert.Equal(3, await SubscriptionResolver.ResolveAsync(settings, true, ct: TestContext.Current.CancellationToken));
        using var config = JsonDocument.Parse(Generate(settings));
        Assert.Equal("two", config.RootElement.GetProperty("endpoints")[0].GetProperty("header_protection_key").GetString());

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Url, $"{First}\n{Older}\n{Other}");
        Assert.Equal(0, await SubscriptionResolver.ResolveAsync(settings, true, ct: TestContext.Current.CancellationToken));
        var reopened = Reopen(settings);
        Assert.Equal(3, reopened.App.Subscriptions.Single().Servers.Count);
        Assert.Empty(VlessServersResolver.GetActiveServers(reopened));
        Assert.Equal(Strings.SmpSelectionUnavailable, Assert.Throws<InvalidOperationException>(() => Generate(reopened)).Message);

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Url, $"{Older}\n{Second}");
        Assert.Equal(2, await SubscriptionResolver.ResolveAsync(reopened, true, ct: TestContext.Current.CancellationToken));
        Assert.Equal("two", Assert.Single(VlessServersResolver.GetActiveServers(reopened)).Awg?.HeaderProtectionKey);
    }

    [Theory]
    [InlineData(Older)]
    [InlineData(Other)]
    public async Task AmbiguousLegacyNameStaysUnavailableEvenWhenOnlyOneCandidateRemains(string namesake)
    {
        var settings = Reopen(Saved($"{First}\n{namesake}", nameOnly: true));
        Assert.Empty(VlessServersResolver.Resolve(settings));
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Url, namesake);
        Assert.Equal(0, await SubscriptionResolver.ResolveAsync(settings, true, ct: TestContext.Current.CancellationToken));
        Assert.Empty(VlessServersResolver.GetActiveServers(Reopen(settings)));
    }

    [Fact]
    public async Task LegacyAutoCanStillSwitchAfterRemoval()
    {
        var settings = Saved($"{First}\n{Older}");
        settings.Vless.AutoSelectBestServer = true;
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Url, Older);
        Assert.Equal(1, await SubscriptionResolver.ResolveAsync(settings, true, ct: TestContext.Current.CancellationToken));
        Assert.Null(settings.App.SubscriptionPreference);
        Assert.Equal(51821, Assert.Single(VlessServersResolver.GetActiveServers(settings)).Port);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DesktopRemovalKeepsPinWithoutReconnectAndOffersFreshChoice(bool usePicker)
    {
        var settings = Saved($"{Older}\n{First}", usePicker ? 0 : 1);
        settings.Vless.AutoSelectBestServer = usePicker;
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        if (usePicker)
        {
            var row = vm.SubscriptionServers.Single(s => s.Port == 51822);
            Assert.True(vm.SelectServerFromPicker(() => true, () => row));
        }
        Assert.Equal(51822, vm.SelectedSubscriptionServer?.Port);
        var savedKey = SubscriptionEntry.RowKey(vm.SelectedSubscriptionServer!.SourceEntry);
        var saves = store.SaveCount;
        vm.IsConnected = true;
        var reconnects = 0;
        vm.SubscriptionRefreshReconnect = _ => { reconnects++; return Task.CompletedTask; };
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Url, $"{Other}\n{Older}");
        await vm.RefreshSubscriptionCommand.ExecuteAsync(vm.Subscriptions.Single());

        Assert.True(vm.IsConnected);
        Assert.Equal(0, reconnects);
        Assert.Null(vm.SelectedSubscriptionServer);
        Assert.Equal(Strings.SmpSelectionUnavailable, vm.SmpHomeSubline);
        Assert.True(store.SaveCount > saves);
        var missing = Reopen(store.Load(AppPaths.ConfigYamlPath));
        Assert.Equal(savedKey, missing.App.SubscriptionPreference?.RowKey);
        Assert.Equal(new[] { 443, 51821 }, missing.App.Subscriptions.Single().Servers.Select(row => row.Port));
        Assert.Empty(VlessServersResolver.Resolve(missing));
        Assert.Empty(VlessServersResolver.GetActiveServers(missing));
        saves = store.SaveCount;
        vm.IsConnected = false;
        vm.ConfirmSimpleServer(vm.SubscriptionServers.Single(s => s.Port == 51821));
        Assert.True(store.SaveCount > saves);
        Assert.Equal(51821, Assert.Single(VlessServersResolver.GetActiveServers(Reopen(store.Load(AppPaths.ConfigYamlPath)))).Port);
        Assert.NotEqual(Strings.SmpSelectionUnavailable, vm.SmpHomeSubline);
    }

    [Fact]
    public async Task SameProfileUnderTwoLabelsPreservesTheChosenLabelOnReorder()
    {
        const string renamed = Link + "&hpk=one#Alias";
        var settings = Saved($"{First}\n{renamed}\n{First}");
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Url, $"{renamed}\n{First}");
        Assert.Equal(2, await SubscriptionResolver.ResolveAsync(settings, true, ct: TestContext.Current.CancellationToken));
        Assert.Equal("Москва + Север", Assert.Single(VlessServersResolver.GetActiveServers(settings)).Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("stale")]
    public void ExactLegacyKeyHasPriorityOverTheSeparateDisplayName(string displayName)
    {
        var settings = Saved($"{Older}\n{First}", 1);
        settings.App.ActiveSubscriptionServer = displayName;
        var reopened = Reopen(settings);
        VlessServersResolver.Resolve(reopened);
        Assert.Equal(51822, Assert.Single(VlessServersResolver.GetActiveServers(reopened)).Port);
    }

    // Independent identifiers for the same v2.54.0 AWG2 row with LF and CRLF indented JSON.
    private const string UnixRow = "CCAC68118874392CD0042AEEFA51F196CA3A4FD734B9BC34F6DFF2F84617607C";
    private const string WindowsRow = "95FDE4F45FD4146DAF45B8A800E17ED1416E118E082B2D7AB490270A6ACA5407";

    private static AppSettings LegacyAwg(string savedKey) => SettingsLoader.Parse($"""
            schema_version: 8
            app:
              config_mode: subscribe
              active_subscription_id: fixture
              active_subscription_server: Iceland2 AWG ~tester-1
              active_subscription_row: {savedKey}
              subscriptions:
              - id: fixture
                url: https://feed.invalid/awg
                servers:
                - name: Iceland2 AWG ~tester-1
                  protocol: amneziawg
                  server: 203.0.113.60
                  port: 51821
                  awg:
                    private_key: CQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQk=
                    address: [10.72.169.115/32]
                    peer_public_key: BAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQ=
                    random_trailers: false
                    disable_cookies: false
            """);

    [Theory]
    [InlineData(UnixRow)]
    [InlineData(WindowsRow)]
    public void LegacyFalseWithoutPresenceMarkersRetainsTheReleasedRowKeyAndOmittedOptions(string savedKey)
    {
        var settings = LegacyAwg(savedKey);
        Assert.Single(VlessServersResolver.Resolve(settings));
        var row = Assert.Single(VlessServersResolver.GetActiveServers(settings));
        var nativeKey = OperatingSystem.IsWindows() ? WindowsRow : UnixRow;
        Assert.Equal(nativeKey, SubscriptionEntry.RowKey(row));
        Assert.Equal(nativeKey, settings.App.ActiveSubscriptionRow);
        Assert.Equal(nativeKey, settings.App.SubscriptionPreference?.RowKey);
        var endpoint = ConfigGenerator.BuildAmneziaWgEndpoint(row, "proxy");
        Assert.Null(endpoint.RandomTrailers);
        Assert.Null(endpoint.DisableCookies);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ImportedSelectionDistinguishesAwgFromARetiredNamesakeBeforeMigration(bool selectAwg)
    {
        var key = OperatingSystem.IsWindows() ? UnixRow : WindowsRow;
        var settings = LegacyAwg(key);
        var feed = Assert.Single(settings.App.Subscriptions);
        var retired = new VlessServerEntry
        {
            Name = Assert.Single(feed.Servers).Name, Server = "retired.invalid", Protocol = "dns-tunnel"
        };
        feed.Servers.Insert(0, retired);
        settings.App.SubscriptionPreference = null;
        settings.App.ActiveSubscriptionRow = selectAwg ? key : SubscriptionEntry.RowKey(retired);

        var reopened = Reopen(settings);
        Assert.Single(VlessServersResolver.Resolve(reopened));
        var active = VlessServersResolver.GetActiveServers(reopened);
        if (selectAwg)
            Assert.NotNull(Assert.Single(active).Awg);
        else
            Assert.Empty(active);
    }

    [Theory]
    [InlineData(UnixRow, true, false)]
    [InlineData(UnixRow, false, false)]
    [InlineData(WindowsRow, true, false)]
    [InlineData(WindowsRow, false, false)]
    [InlineData(UnixRow, true, true)]
    [InlineData(UnixRow, false, true)]
    [InlineData(WindowsRow, true, true)]
    [InlineData(WindowsRow, false, true)]
    public void LegacyAwgCannotBeReplacedByAnExactCopyInAnotherFeed(string key, bool retiredNamesake, bool keepFeed)
    {
        var settings = LegacyAwg(key);
        settings.App.SubscriptionPreference = null;
        settings.App.ActiveSubscriptionRow = key;
        var original = Assert.Single(settings.App.Subscriptions);
        var other = Assert.Single(LegacyAwg(key).App.Subscriptions);
        other.Id = "elsewhere";
        other.Url = "https://feed.invalid/other";
        var copy = Assert.Single(other.Servers);
        var replacement = Assert.Single(LegacyAwg(key).App.Subscriptions).Servers.Single();
        replacement.Awg!.Keepalive = 10;
        other.Servers.Insert(0, replacement);
        if (retiredNamesake)
            other.Servers.Insert(0, new() { Name = copy.Name, Server = "retired.invalid", Protocol = "dns-tunnel" });
        settings.App.Subscriptions = [other];
        if (keepFeed)
        {
            var remaining = ServerUriParser.Parse(Other);
            if (retiredNamesake) remaining.Name = copy.Name;
            settings.App.Subscriptions.Add(new() { Id = original.Id, Url = original.Url, Servers = [remaining] });
        }

        var reopened = Reopen(settings);
        VlessServersResolver.Resolve(reopened);
        Assert.Empty(VlessServersResolver.GetActiveServers(reopened));
        Assert.Equal(original.Id, reopened.App.SubscriptionPreference?.FeedId);

        if (keepFeed) reopened.App.Subscriptions.RemoveAt(1);
        reopened.App.Subscriptions.Add(original);
        VlessServersResolver.Resolve(reopened);
        Assert.Same(original.Servers.Single(), Assert.Single(VlessServersResolver.GetActiveServers(reopened)));
    }

    [Fact]
    public async Task ImportedManualPinRequiresTheExactRowInTheOriginalFeedEvenAfterRestart()
    {
        var key = OperatingSystem.IsWindows() ? UnixRow : WindowsRow;
        var settings = LegacyAwg(key);
        var feed = Assert.Single(settings.App.Subscriptions);
        settings.App.SubscriptionPreference = new() { FeedId = feed.Id, RowKey = key };
        var row = Assert.Single(feed.Servers);
        var awg = row.Awg!;
        var uri = $"awg://{awg.PeerPublicKey}@{row.Server}:{row.Port}?private_key={awg.PrivateKey}" +
            $"&address={awg.Address.Single()}#{Uri.EscapeDataString(row.Name)}";
        var replacement = uri.Replace("?private_key=", "?keepalive=10&private_key=");
        feed.Servers = SubscriptionFetcher.ParseBody(replacement);
        const string otherFeed = "https://feed.invalid/other";
        settings.App.Subscriptions.Add(new() { Id = "elsewhere", Url = otherFeed, Servers = [row] });

        var reopened = Reopen(settings);
        Assert.Empty(VlessServersResolver.Resolve(reopened));
        Assert.Empty(VlessServersResolver.GetActiveServers(reopened));

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Url, $"{replacement}\n{uri}").Setup(otherFeed, uri);
        await SubscriptionResolver.ResolveAsync(reopened, true, ct: TestContext.Current.CancellationToken);
        var restored = Assert.Single(VlessServersResolver.GetActiveServers(reopened));
        Assert.Same(reopened.App.Subscriptions[0].Servers[1], restored);
        Assert.Equal(0, restored.Awg!.Keepalive);
    }

    [Fact]
    public async Task UniqueLegacyNameIsResolvedBeforeTheOnlyPeerIsReplaced()
    {
        var settings = Saved(First, nameOnly: true);
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Url, Other);
        Assert.Equal(0, await SubscriptionResolver.ResolveAsync(settings, true, ct: TestContext.Current.CancellationToken));
        Assert.Equal("vless", settings.App.Subscriptions.Single().Servers.Single().Protocol);
        Assert.Empty(VlessServersResolver.GetActiveServers(settings));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConfirmedChoiceDisappearsOnConnectThenRecoversWithoutASecondConnect(bool changeLanguage)
    {
        var store = new InMemorySettingsStore();
        var initial = Saved($"{Older}\n{Second}");
        initial.App.Language = "ru";
        store.Save(initial, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        vm.ConfirmSimpleServer(vm.SubscriptionServers.Single(s => s.Port == 51822));
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Url, $"{First}\n{Second}\n{Older}");
        await vm.RefreshSubscriptionCommand.ExecuteAsync(vm.Subscriptions.Single());
        Assert.Equal("two", vm.SelectedSubscriptionServer?.SourceEntry.Awg?.HeaderProtectionKey);

        var starts = 0;
        vm.SimpleTunnelStart = (_, _, _) =>
        {
            starts++;
            return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
        };
        vm.CategoryProbe = (_, _, _) => Task.FromResult(DeepVerifyResult.Failed("offline"));
        vm.SimpleProbe = (_, _) => Task.FromResult(new List<ServerLiveness>());
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Url, $"{First}\n{Older}");
        await vm.SmpToggleConnectCommand.ExecuteAsync(null);
        Assert.Equal(0, starts);
        Assert.Null(vm.SelectedSubscriptionServer);
        Assert.Equal(Strings.SmpSelectionUnavailable, vm.SmpErrorText);
        if (changeLanguage)
        {
            var previous = vm.SmpErrorText;
            vm.SetLanguageEnglishCommand.Execute(null);
            Assert.NotEqual(previous, vm.SmpErrorText);
            Assert.Equal(Strings.SmpSelectionUnavailable, vm.SmpHomeSubline);
        }

        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Url, $"{Older}\n{Second}");
        await vm.RefreshSubscriptionCommand.ExecuteAsync(vm.Subscriptions.Single());
        Assert.Equal("two", vm.SelectedSubscriptionServer?.SourceEntry.Awg?.HeaderProtectionKey);
        Assert.Empty(vm.SmpErrorText);
        Assert.NotEqual(Strings.SmpSelectionUnavailable, vm.SmpHomeSubline);
        Assert.NotEqual(Strings.SmpSelectionUnavailable, vm.StatusText);
        Assert.Equal(0, starts);
    }

    [AvaloniaFact]
    public async Task FirstRowOfNewLinkIsOnlyASuggestionEvenAfterRestart()
    {
        var store = new InMemorySettingsStore();
        var initial = new AppSettings();
        initial.App.UiMode = "simple";
        store.Save(initial, AppPaths.ConfigYamlPath);
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Url, $"{First}\n{Older}");
        using (var editor = new MainWindowViewModel(store))
        {
            Assert.Null(await editor.SaveSimpleLinkAsync(Url, () => true));
            Assert.Null(editor.SimpleServerPreference);
        }
        store.Save(Reopen(store.Load(AppPaths.ConfigYamlPath)), AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        Assert.Null(vm.SimpleServerPreference);
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Url, Older);
        await vm.RefreshSubscriptionCommand.ExecuteAsync(vm.Subscriptions.Single());
        Assert.Equal(51821, vm.SelectedSubscriptionServer?.Port);
        Assert.Null(vm.SimpleServerPreference);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChoiceMadeWhileRefreshIsPendingWinsEvenWhenTheNewRowDisappears(bool retained)
    {
        var store = new InMemorySettingsStore();
        store.Save(Saved($"{Older}\n{First}"), AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        var chosen = vm.SubscriptionServers.Single(row => row.Port == 51822);
        var key = SubscriptionEntry.RowKey(chosen.SourceEntry);
        var client = new PendingFeed();
        SubscriptionFetcher.Http = client;
        var ct = TestContext.Current.CancellationToken;
        var refresh = vm.RefreshAllSubscriptionsCommand.ExecuteAsync(null);
        try
        {
            await client.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            vm.ConfirmSimpleServer(chosen);
            Assert.Equal(key, vm.SimpleServerPreference?.RowKey);
        }
        finally
        {
            client.Response.TrySetResult(retained ? $"{First}\n{Older}" : Older);
            await refresh.WaitAsync(TimeSpan.FromSeconds(5), ct);
        }

        var after = Reopen(store.Load(AppPaths.ConfigYamlPath));
        Assert.Equal(key, after.App.SubscriptionPreference?.RowKey);
        Assert.Equal(retained ? 51822 : (int?)null, vm.SelectedSubscriptionServer?.Port);
        Assert.Equal(retained ? 1 : 0, VlessServersResolver.GetActiveServers(after).Count);
    }

    private sealed class PendingFeed : IHttpClient
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<string> Response { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<HttpResponse> SendAsync(HttpRequest request, CancellationToken ct = default)
        {
            Entered.TrySetResult();
            return await new FakeHttpClient().Setup(Url, await Response.Task.WaitAsync(ct)).SendAsync(request, ct);
        }

        public Task<IHttpStreamingResponse> SendStreamingAsync(HttpRequest request, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    [AvaloniaFact]
    public async Task SwitchingFeedWithSuggestedAwgDoesNotCancelTheFirstStart()
    {
        const string next = "https://feed.invalid/next";
        var settings = Saved(Other);
        settings.App.Subscriptions.Add(new() { Url = next, Servers = SubscriptionFetcher.ParseBody(First) });
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Url, Other).Setup(next, First);
        using var vm = new MainWindowViewModel(store) { SmpInput = next };
        vm.CategoryProbe = (_, _, _) => Task.FromResult(DeepVerifyResult.Failed("offline"));
        vm.SimpleProbe = (rows, _) => Task.FromResult(rows.Select(row => new ServerLiveness(row, true, 1)).ToList());
        var starts = new List<AppSettings>();
        vm.SimpleTunnelStart = (submission, _, _) =>
        {
            starts.Add(submission);
            return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
        };
        await vm.SmpToggleConnectCommand.ExecuteAsync(null);
        var started = Assert.Single(starts);
        Assert.Equal(settings.App.Subscriptions[1].Id, started.App.ActiveSubscriptionId);
        Assert.Null(vm.SimpleServerPreference);
    }
}

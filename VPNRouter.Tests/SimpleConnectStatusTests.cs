using System.Collections.Concurrent;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using VPNRouter.App.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Headless.XUnit;
using VPNRouter.App.Services;
using VPNRouter.App.ViewModels;
using VPNRouter.App.ViewModels.Internals;
using VPNRouter.App.Views.Pages;
using Strings = VPNRouter.Core.Localization.Strings;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public sealed class SimpleConnectStatusTests
{
    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Connect_RetiredSelectionInMixedFeed_DoesNotProbeStartOrRepin(bool advanced, bool exact)
    {
        var replacement = Entry("Shared name", "supported.invalid");
        var retired = Entry("Shared name", "retired.invalid");
        retired.Protocol = "dns-tunnel";
        var feed = new SubscriptionEntry { Url = "https://feed.invalid/mixed", Servers = [replacement, retired] };
        var key = exact ? SubscriptionEntry.RowKey(retired) : null;
        var settings = new AppSettings
        {
            App = new()
            {
                ConfigMode = "subscribe", UiMode = advanced ? "advanced" : "simple", Subscriptions = [feed],
                ActiveSubscriptionId = feed.Id, ActiveSubscriptionRow = key, ActiveSubscriptionServer = retired.Name,
            },
        };
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        if (advanced && vm.IsSimpleMode) vm.ToggleUiModeCommand.Execute(null);
        var probes = 0;
        var starts = 0;
        vm.SimpleProbe = (_, _) => { probes++; return Task.FromResult(new List<ServerLiveness>()); };
        vm.SimpleTunnelStart = (_, _, _) =>
        {
            starts++;
            return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
        };

        var supported = Assert.Single(vm.SubscriptionServers);
        Assert.Equal(replacement.Server, supported.Server);
        Assert.Null(vm.SelectedSubscriptionServer);
        var connect = advanced ? vm.ToggleConnectionCommand : vm.SmpToggleConnectCommand;
        await connect.ExecuteAsync(null);

        Assert.Equal(0, probes);
        Assert.Equal(0, starts);
        Assert.False(vm.IsConnecting);
        Assert.Contains("dns-tunnel", vm.SmpErrorText, StringComparison.OrdinalIgnoreCase);
        var saved = store.Load(AppPaths.ConfigYamlPath);
        Assert.Equal(key, saved.App.ActiveSubscriptionRow);
        Assert.Equal(feed.Id, saved.App.ActiveSubscriptionId);
        Assert.Equal(retired.Name, saved.App.ActiveSubscriptionServer);
        Assert.Equal(2, Assert.Single(saved.App.Subscriptions).Servers.Count);
    }

    [AvaloniaFact]
    public void ManualImportKeepsDistinctVlessWsDialOptionsButDropsExactDuplicates()
    {
        using var vm = CreateVm(new InMemorySettingsStore());
        const string plain = "vless://00000000-0000-4000-8000-000000000001@edge.example:443?type=ws&path=%2Fws#same";
        const string early = "vless://00000000-0000-4000-8000-000000000001@edge.example:443?type=ws&path=%2Fws&ed=2048#same";
        vm.VlessUri = $"{plain}\n{early}\n{early}";

        vm.AddServerCommand.Execute(null);

        Assert.Equal(new uint[] { 0, 2048 }, vm.Servers.Select(server => server.SourceEntry.Transport.MaxEarlyData).ToArray());
    }

    [AvaloniaFact]
    public void ManualWsChoiceSurvivesReloadAndSelectsOnlyTheChosenOutbound()
    {
        var store = new InMemorySettingsStore();
        using (var vm = CreateVm(store))
        {
            vm.IsVlessMode = true;
            vm.VlessUri = "vless://00000000-0000-4000-8000-000000000001@edge.example:443?type=ws&path=%2Fws#same\n" +
                "vless://00000000-0000-4000-8000-000000000001@edge.example:443?type=ws&path=%2Fws&ed=2048#same";
            vm.AddServerCommand.Execute(null);
            vm.SelectedServer = vm.Servers[1];
        }
        var saved = SettingsLoader.Copy(store.Load(AppPaths.ConfigYamlPath));
        var exit = Assert.Single(VlessServersResolver.GetActiveServers(saved));
        Assert.Equal(2048u, ConfigGenerator.BuildVlessOutboundCore(exit, "proxy").Transport!.MaxEarlyData);

        store.Save(saved, AppPaths.ConfigYamlPath);
        using var restored = CreateVm(store);
        Assert.Same(restored.Servers[1], restored.SelectedServer);
    }

    [AvaloniaTheory]
    [InlineData(380, 660, false)]
    [InlineData(520, 680, true)]
    public void HomeAssistantRendersClosedAndBothTabs(int width, int height, bool dark)
    {
        var language = Strings.Lang;
        try
        {
            var settings = new AppSettings();
            settings.App.Language = "ru";
            settings.App.UiMode = "simple";
            settings.App.ConfigMode = "subscribe";
            const string subscriptionUrl = "https://ninitux.com/sub/synthetic-layout";
            settings.App.Subscriptions =
            [
                new() { Enabled = true, Url = subscriptionUrl, Servers = [Entry("Stockholm", "test.invalid")] }
            ];
            var store = new InMemorySettingsStore();
            store.Save(settings, AppPaths.ConfigYamlPath);
            using var vm = CreateVm(store);
            vm.SetLanguageRussianCommand.Execute(null);
            vm.IsConnected = true;
            vm.SetSourceConnectionObservation("phase-b-timeout", subscriptionUrl);
            using var view = new OpenPage(vm, width, dark ? ThemeVariant.Dark : ThemeVariant.Light, height);
            var panel = view.Page.FindControl<AssistantSetupPanel>("SetupAssistant")!;
            var launcher = view.Page.FindControl<Button>("OpenAssistant")!;
            var window = Assert.IsType<Window>(TopLevel.GetTopLevel(view.Page));
            window.Bind(Window.BackgroundProperty, window.GetResourceObservable("SurfaceAppBrush"));
            window.UpdateLayout();
            var goal = panel.FindControl<TextBox>("AssistantGoal")!;
            var send = panel.FindControl<Button>("RunAssistant")!;
            var commands = panel.FindControl<ListBoxItem>("AssistantSettingsTab")!;
            var diagnostics = panel.FindControl<ListBoxItem>("AssistantDiagnosticsTab")!;
            var hint = panel.FindControl<TextBlock>("DiagnosticsHint")!;
            var connection = panel.FindControl<Button>("DiagnoseConnection")!;
            var close = panel.FindControl<Button>("CloseAssistant")!;
            var homeScroll = view.Page.FindControl<ScrollViewer>("SimpleContentScroll")!;
            var routing = view.Page.FindControl<RadioButton>("SplitInput")!;
            var autostart = Assert.Single(view.Page.GetVisualDescendants().OfType<Button>(),
                button => AutomationProperties.GetAutomationId(button) == "AssistantAction.OpenAutostartSettings");
            var connectionActions = view.Page.FindControl<Panel>("SimpleConnectionActions")!;
            var disconnect = Assert.Single(connectionActions.Children.OfType<Button>(), Shown);

            Assert.True(launcher.IsEffectivelyVisible);
            Assert.Equal("Помощь с VPN", AutomationProperties.GetName(launcher));
            Assert.InRange(launcher.Bounds.Height, 40, 46);
            Assert.False(view.Page.FindControl<Grid>("AssistantOverlay")!.IsVisible);
            Assert.False(Shown(goal));
            Assert.False(Shown(connection));
            Assert.False(goal.Focus());
            Assert.Equal(default(Vector), homeScroll.Offset);
            AssertInStartupViewport(disconnect, window, window.ClientSize.Height);
            AssertInStartupViewport(routing, homeScroll, homeScroll.Viewport.Height);
            AssertInStartupViewport(launcher, homeScroll, homeScroll.Viewport.Height);
            AssertInStartupViewport(autostart, homeScroll, homeScroll.Viewport.Height);
            Assert.True(BoundsIn(routing, homeScroll).Bottom <= BoundsIn(launcher, homeScroll).Top);
            Assert.True(BoundsIn(launcher, homeScroll).Bottom <= BoundsIn(autostart, homeScroll).Top);
            view.Capture($"simple-home-assistant-closed-ru-{width}");

            Click(window, launcher);
            window.UpdateLayout();
            Assert.True(close.IsFocused);
            Assert.True(diagnostics.IsSelected);
            Assert.True(Shown(hint));
            Assert.Equal(Strings.AssistantDiagnosticsHint, hint.Text);
            Assert.True(Shown(connection));
            Assert.False(Shown(goal));
            view.Capture($"simple-home-assistant-diagnostics-ru-{width}");

            Click(window, commands);
            Assert.Equal("Команды", commands.Content);
            Assert.True(Shown(goal));
            Assert.False(send.IsEnabled);
            goal.Text = "Хочу, чтобы игры шли мимо VPN";
            Assert.True(send.IsEnabled);
            Assert.Equal("Отправить", send.Content);
            Assert.Equal(Strings.AssistantLocalNotice, AutomationProperties.GetHelpText(goal));
            view.Capture($"simple-home-assistant-settings-ru-{width}");

            Click(window, diagnostics);
            window.UpdateLayout();
            Assert.True(diagnostics.IsSelected);
            Assert.True(Shown(connection));
            Assert.Equal("Assistant.DiagnoseConnection", AutomationProperties.GetAutomationId(connection));
            Assert.False(Shown(goal));

            PressKey(window, PhysicalKey.ArrowLeft);
            Assert.True(Shown(goal));
            Assert.False(diagnostics.IsSelected);
            Assert.Equal("Хочу, чтобы игры шли мимо VPN", goal.Text);
            PressKey(window, PhysicalKey.Escape);
            Assert.False(panel.IsEffectivelyVisible);
            Assert.True(launcher.IsFocused);

            PressKey(window, PhysicalKey.Enter);
            window.UpdateLayout();
            Assert.True(close.IsFocused);
            Assert.True(diagnostics.IsSelected);
            Click(window, commands);
            Assert.True(Shown(goal));
            Assert.Equal("Хочу, чтобы игры шли мимо VPN", goal.Text);
            Click(window, close);
            Assert.False(panel.IsEffectivelyVisible);
            Assert.True(launcher.IsFocused);
            vm.Subscriptions[0].Enabled = false;
            Assert.False(launcher.IsEffectivelyVisible);
            vm.Subscriptions[0].Enabled = true;
            Assert.True(launcher.IsEffectivelyVisible);
            Assert.False(panel.IsEffectivelyVisible);
        }
        finally { Strings.Lang = language; }

        static void AssertInStartupViewport(Control control, Visual viewport, double height)
        {
            Assert.True(Shown(control));
            var bounds = BoundsIn(control, viewport);
            Assert.InRange(bounds.Top, 0, height - bounds.Height);
        }
    }

    [AvaloniaTheory]
    [InlineData(520, 540)]
    [InlineData(380, 400)]
    [InlineData(380, 300)]
    public void HomeAssistantKeepsPrimaryLayoutAndTrapsFocus(int width, int height)
    {
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.UiMode = "simple";
        settings.App.Subscriptions =
        [
            new() { Enabled = true, Url = "https://ninitux.com/sub/synthetic-layout", Servers = [Entry("test", "test.invalid")] }
        ];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        using var view = new OpenPage(vm, width, height: height);
        var window = Assert.IsType<Window>(TopLevel.GetTopLevel(view.Page));
        var assistant = view.Page.FindControl<AssistantSetupPanel>("SetupAssistant")!;
        var launcher = view.Page.FindControl<Button>("OpenAssistant")!;
        var scroll = view.Page.FindControl<ScrollViewer>("SimpleContentScroll")!;
        var actions = view.Page.FindControl<Panel>("SimpleConnectionActions")!;
        var hero = view.Page.FindControl<Grid>("HeroRing")!;
        var scrim = view.Page.FindControl<Border>("AssistantScrim")!;
        Assert.Contains("go", GetVisibleAction().Classes);

        vm.IsConnected = true;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        if (height == 300)
            Assert.True(BoundsIn(launcher, scroll).Bottom > scroll.Viewport.Height);
        launcher.BringIntoView();
        window.UpdateLayout();
        var disconnect = GetVisibleAction();
        Assert.Contains("stop", disconnect.Classes);
        Assert.True(disconnect.IsEffectivelyEnabled);
        Assert.Same(vm.SmpToggleConnectCommand, disconnect.Command);
        Assert.True(disconnect.Bounds.Height >= 40);
        Assert.True(disconnect.Bounds.Width > disconnect.Bounds.Height);
        var initial = disconnect.TranslatePoint(default, view.Page)!.Value;
        Assert.InRange(initial.Y, 1, view.Page.Bounds.Height - disconnect.Bounds.Height - 1);
        var extent = scroll.Extent;
        var offset = scroll.Offset;

        Click(window, launcher);
        window.UpdateLayout();
        Assert.True(assistant.IsEffectivelyVisible);
        Assert.Equal(initial, disconnect.TranslatePoint(default, view.Page)!.Value);
        Assert.Equal(extent, scroll.Extent);
        Assert.Equal(offset, scroll.Offset);
        Assert.False(disconnect.IsEffectivelyEnabled);
        Assert.False(launcher.IsEffectivelyEnabled);
        Assert.Equal(view.Page.Bounds.Height,
            assistant.TranslatePoint(new Point(0, assistant.Bounds.Height), view.Page)!.Value.Y, precision: 1);

        var close = assistant.FindControl<Button>("CloseAssistant")!;
        Assert.True(close.IsFocused);
        PressKey(window, PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.False(close.IsFocused);
        AssertFocusInSheet();
        for (int i = 0; i < 6; i++)
        {
            PressKey(window, PhysicalKey.Tab);
            AssertFocusInSheet();
        }

        if (height == 300)
        {
            Click(window, assistant.FindControl<ListBoxItem>("AssistantDiagnosticsTab")!);
            window.UpdateLayout();
            var body = assistant.FindControl<ScrollViewer>("AssistantBodyScroll")!;
            Assert.True(body.Extent.Height > body.Viewport.Height);
            var center = body.TranslatePoint(new Point(body.Bounds.Width / 2, body.Bounds.Height / 2), window)!.Value;
            window.MouseWheel(center, new Vector(0, -4));
            window.UpdateLayout();
            Assert.True(body.Offset.Y > 0);
            var repair = assistant.FindControl<Button>("RepairVpn")!;
            var bottom = repair.TranslatePoint(new Point(0, repair.Bounds.Height), body)!.Value.Y;
            Assert.InRange(bottom, repair.Bounds.Height, body.Viewport.Height);
            Assert.Equal(offset, scroll.Offset);
        }

        var heroArea = BoundsIn(hero, window);
        var inside = height == 300
            ? heroArea.Center
            : BoundsIn(assistant.FindControl<TextBlock>("AssistantHeading")!, window).Center;
        var insideHit = Assert.IsAssignableFrom<Visual>(window.InputHitTest(inside));
        Assert.True(ReferenceEquals(assistant, insideHit) || insideHit.GetVisualAncestors().Contains(assistant));
        Click(window, inside);
        Assert.True(assistant.IsEffectivelyVisible);

        var scrimArea = BoundsIn(scrim, window);
        var sheetTop = BoundsIn(assistant, window).Top;
        var exposedArea = new Rect(scrimArea.X, scrimArea.Y, scrimArea.Width, sheetTop - scrimArea.Y);
        var overlap = heroArea.Intersect(exposedArea);
        Assert.True(overlap.Width > 0 && overlap.Height > 0,
            $"Expected exposed scrim over the hero. Hero {heroArea}, sheet top {sheetTop}, scrim {scrimArea}.");
        var outside = overlap.Center;
        Assert.Same(scrim, window.InputHitTest(outside));
        var previousCommand = vm.SmpToggleConnectCommand.ExecutionTask;
        Click(window, outside);
        Assert.False(assistant.IsEffectivelyVisible);
        var uncoveredHit = Assert.IsAssignableFrom<Visual>(window.InputHitTest(outside));
        Assert.True(ReferenceEquals(hero, uncoveredHit) || uncoveredHit.GetVisualAncestors().Contains(hero));
        Assert.Same(previousCommand, vm.SmpToggleConnectCommand.ExecutionTask);
        Assert.True(vm.IsConnected);
        Assert.True(disconnect.IsEffectivelyEnabled);
        Assert.True(launcher.IsFocused);
        Assert.Equal(initial, disconnect.TranslatePoint(default, view.Page)!.Value);

        Button GetVisibleAction() => Assert.Single(actions.Children.OfType<Button>().Where(b => b.IsEffectivelyVisible));
        void AssertFocusInSheet()
        {
            var focused = Assert.IsAssignableFrom<Visual>(window.FocusManager?.GetFocusedElement());
            Assert.Contains(assistant, focused.GetVisualAncestors());
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SimpleHomeHidesManualUtilitiesAndAutoRefreshesBeforeConnect(bool refreshSucceeds)
    {
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.UiMode = "simple";
        settings.App.Subscriptions =
        [
            new() { Enabled = true, Url = "https://feed.invalid/simple", Servers = [Entry("cached", "cached.invalid")] }
        ];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        using var view = new OpenPage(vm, width: 380);

        Assert.Null(view.Page.FindControl<Button>("SimpleRefreshSubscriptions"));
        Assert.Null(view.Page.FindControl<ToggleButton>("SimpleCheckServers"));
        Assert.Null(view.Page.FindControl<Button>("SimplePing"));
        Assert.Null(view.Page.FindControl<Button>("SimpleDeepCheck"));
        Assert.Null(FindOnPage<ToggleButton>(view.Page, "SimpleLinkButton"));

        var http = refreshSucceeds
            ? new FakeHttpClient().Setup(settings.App.Subscriptions[0].Url,
                "vless://00000000-0000-4000-8000-000000000001@fresh.invalid:443?security=none#fresh")
            : new FakeHttpClient().Setup(settings.App.Subscriptions[0].Url, string.Empty, statusCode: 502);
        var originalHttp = SubscriptionFetcher.Http;
        try
        {
            SubscriptionFetcher.Http = http;
            vm.SimpleProbe = (rows, _) => Task.FromResult(rows.Select(row => new ServerLiveness(row, Alive: true, LatencyMs: 12)).ToList());
            AppSettings? started = null;
            vm.SimpleTunnelStart = (submission, _, _) =>
            {
                started = submission;
                return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
            };

            await vm.SmpToggleConnectCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();

            Assert.Single(http.SentRequests);
            Assert.True(vm.IsConnected);
            Assert.Empty(vm.SmpErrorText);
            var expectedName = refreshSucceeds ? "fresh" : "cached";
            Assert.Equal(expectedName, Assert.Single(vm.SubscriptionServers).Name);
            Assert.Equal(expectedName, Assert.IsType<AppSettings>(started).App.ActiveSubscriptionServer);
        }
        finally { SubscriptionFetcher.Http = originalHttp; }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void OrdinaryDesktopSavePreservesRevokedScalarMirrorProvenanceAfterReload(bool mirrorInList)
    {
        var directory = Directory.CreateTempSubdirectory("vpnrouter-scalar-mirror-");
        try
        {
            var path = Path.Combine(directory.FullName, "config.yaml");
            var cached = VlessUriParser.Parse(
                "vless://00000000-0000-4000-8000-000000000001@mirror.invalid:443?security=tls&type=ws&path=%2Fregistered#feed");
            var disabled = new SubscriptionEntry { Url = "https://feed.invalid/mirror", Enabled = false, Servers = [cached] };
            var settings = new AppSettings().EnsureSane();
            settings.App.ConfigMode = "subscribe";
            settings.App.Subscriptions = [disabled, new() { Url = "https://feed.invalid/empty" }];
            settings.Vless.Server = cached.Server;
            settings.Vless.Port = cached.Port;
            settings.Vless.Uuid = cached.Uuid;
            settings.Vless.Security = "tls";
            SettingsLoader.Save(settings, path);
            var journal = new SubscriptionRejectionJournal(path);
            var store = new InMemorySettingsStore();
            store.Save(SettingsLoader.Load(path), AppPaths.ConfigYamlPath);
            using var vm = CreateVm(store);

            Assert.Single(vm.Servers);
            Assert.True(journal.CaptureAdmission(SettingsLoader.Load(path))());
            journal.Record(new(disabled, disabled.Servers, disabled, true, "fixture"));
            Assert.True(vm.TryPrepareQuit());
            SettingsLoader.Save(store.Load(AppPaths.ConfigYamlPath), path);

            var reopened = SettingsLoader.Load(path);
            Assert.Equal("subscribe", reopened.App.ConfigMode);
            var promoted = Assert.Single(reopened.Vless.Servers);
            Assert.NotEqual(SubscriptionEntry.OutboundKey(cached), SubscriptionEntry.OutboundKey(promoted));
            Assert.False(journal.CaptureAdmission(reopened)());

            var manual = VlessUriParser.Parse(
                "vless://00000000-0000-4000-8000-000000000001@mirror.invalid:443?security=tls&type=ws&path=%2Fmanual#manual");
            reopened.Vless.Servers = mirrorInList ? [cached] : [];
            reopened.Vless.ActiveServer = mirrorInList ? cached.Name : string.Empty;
            reopened.Vless.Tls = manual.Tls;
            reopened.Vless.Transport = manual.Transport;
            SettingsLoader.Save(reopened, path);
            store.Save(SettingsLoader.Load(path), AppPaths.ConfigYamlPath);
            using var manualVm = CreateVm(store);
            Assert.Single(manualVm.Servers);
            Assert.True(manualVm.TryPrepareQuit());
            SettingsLoader.Save(store.Load(AppPaths.ConfigYamlPath), path);
            var independent = SettingsLoader.Load(path);
            Assert.Equal("/manual", independent.Vless.Transport.Path);
            Assert.Equal(mirrorInList ? "/registered" : "/manual", Assert.Single(independent.Vless.Servers).Transport.Path);
            Assert.Equal(!mirrorInList, journal.CaptureAdmission(independent)());
        }
        finally { directory.Delete(recursive: true); }
    }

    [AvaloniaFact]
    public async Task SimpleConnectDoesNotStartThroughLegacyCacheWhenTheFeedRejectsAPin()
    {
        const string url = "https://feed.invalid/simple-rejected-option";
        const string response = """
            {"outbounds":[{"type":"vless","tag":"cached","server":"edge.invalid","server_port":443,
              "uuid":"00000000-0000-4000-8000-000000000001","transport":{"type":"ws"},
              "tls":{"enabled":true,"insecure":true,"certificate_public_key_sha256":["fixture"]}}]}
            """;
        var cached = VlessUriParser.Parse("vless://00000000-0000-4000-8000-000000000001@edge.invalid:443?type=ws&security=tls&allowInsecure=1#cached");
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.UiMode = "simple";
        settings.App.Subscriptions = [new() { Url = url, Servers = [cached] }];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        using var view = new OpenPage(vm, width: 380);
        var originalHttp = SubscriptionFetcher.Http;
        var http = new FakeHttpClient().Setup(url, response);
        var started = false;
        try
        {
            SubscriptionFetcher.Http = http;
            vm.SimpleProbe = (rows, _) => Task.FromResult(rows.Select(row => new ServerLiveness(row, Alive: true, LatencyMs: 12)).ToList());
            vm.SimpleTunnelStart = (_, _, _) =>
            {
                started = true;
                return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
            };

            await vm.SmpToggleConnectCommand.ExecuteAsync(null);

            Assert.Single(http.SentRequests);
            Assert.False(started);
            Assert.Contains("certificate_public_key_sha256", vm.SmpErrorText);
            Assert.Empty(vm.SubscriptionServers);
            Assert.Empty(Assert.Single(store.Load(AppPaths.ConfigYamlPath).App.Subscriptions).Servers);
        }
        finally { SubscriptionFetcher.Http = originalHttp; }
    }

    [AvaloniaTheory]
    [InlineData("all-rejected")]
    [InlineData("legacy-pin")]
    [InlineData("exact-pin")]
    [InlineData("automatic")]
    [InlineData("transient")]
    public async Task SimpleConnectAdmitsOnlyUsableRoutesAfterAuthoritativeSecurityRefresh(string result)
    {
        const string url = "https://feed.invalid/simple-vless-security";
        const string oldUri = "vless://00000000-0000-4000-8000-000000000001@old.invalid:443?security=none#same";
        const string supportedUri = "vless://00000000-0000-4000-8000-000000000002@fresh.invalid:443?security=none#same";
        var old = ServerUriParser.Parse(oldUri);
        var feed = new SubscriptionEntry { Url = url, Servers = [old] };
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.UiMode = "simple";
        settings.App.Subscriptions = [feed];
        settings.Vless.Servers = [old];
        if (result is "legacy-pin" or "exact-pin")
            settings.App.ActiveSubscriptionServer = old.Name;
        if (result == "legacy-pin") settings.App.ActiveSubscriptionId = feed.Id;
        if (result == "automatic")
            settings.App.SubscriptionPreference = new() { Automatic = true, FeedId = feed.Id, RowKey = SubscriptionEntry.RowKey(old) };
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        using var view = new OpenPage(vm, width: 380);
        if (result == "exact-pin") vm.ConfirmSimpleServer(Assert.Single(vm.SubscriptionServers));
        var previousHttp = SubscriptionFetcher.Http;
        var body = oldUri.Replace("#", "&pqv=synthetic-verification#", StringComparison.Ordinal);
        if (result != "all-rejected") body += "\n" + supportedUri;
        var http = new FakeHttpClient().Setup(url, body, statusCode: result == "transient" ? 503 : 200);
        var starts = new List<AppSettings>();
        var checkedServers = new List<string>();
        try
        {
            SubscriptionFetcher.Http = http;
            vm.CategoryProbe = (row, _, _) =>
            {
                checkedServers.Add(row.Server);
                return Task.FromResult(new DeepVerifyResult(true, 10, null, null));
            };
            vm.SimpleProbe = (rows, _) => Task.FromResult(rows.Select(row => new ServerLiveness(row, Alive: true, LatencyMs: 12)).ToList());
            vm.SimpleTunnelStart = (snapshot, _, _) =>
            {
                starts.Add(snapshot);
                return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
            };
            await vm.SmpToggleConnectCommand.ExecuteAsync(null).WaitAsync(TestContext.Current.CancellationToken);

            Assert.Single(http.SentRequests);
            var saved = store.Load(AppPaths.ConfigYamlPath).App;
            var cached = Assert.Single(saved.Subscriptions);
            Assert.Equal(result != "transient", cached.CacheRejected);
            if (result == "transient") Assert.Equal(old.Server, Generate(Assert.Single(starts)).Server.Address);
            else if (result == "automatic")
            {
                Assert.Equal("fresh.invalid", Generate(Assert.Single(starts)).Server.Address);
                Assert.DoesNotContain(old.Server, checkedServers);
            }
            else
            {
                Assert.Empty(starts);
                Assert.Equal(Strings.UnsupportedServerOption("VLESS pqv"), vm.SmpErrorText);
                Assert.DoesNotContain("synthetic-verification", vm.SmpErrorText);
            }

            if (result != "transient") Assert.DoesNotContain(cached.Servers, row => row.Server == old.Server);
            if (result is "legacy-pin" or "exact-pin")
            {
                Assert.Equal(SubscriptionEntry.RowKey(old), saved.SubscriptionPreference?.RowKey);
                Assert.Equal("fresh.invalid", Assert.Single(cached.Servers).Server);
            }
        }
        finally { SubscriptionFetcher.Http = previousHttp; }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RejectionOfOneRegistrationRevokesDuplicateBeforeConnectProbes(bool refreshFirst)
    {
        const string url = "https://feed.invalid/shared?key=synthetic";
        const string rejected = "vless://00000000-0000-4000-8000-000000000001@revoked.invalid:443?security=none&pqv=synthetic#old";
        const string accepted = "vless://00000000-0000-4000-8000-000000000002@fresh.invalid:443?security=none#fresh";
        var old = Entry("old", "revoked.invalid");
        var duplicate = Entry("duplicate", "old-duplicate.invalid");
        var first = new SubscriptionEntry { Url = url, Servers = [old], LastRefreshedAt = DateTimeOffset.UtcNow.AddDays(-2) };
        var second = new SubscriptionEntry { Url = url, Servers = [duplicate], LastRefreshedAt = DateTimeOffset.UtcNow.AddDays(-1) };
        var firstGeneration = first.LastRefreshedAt;
        var secondGeneration = second.LastRefreshedAt;
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.UiMode = "simple";
        settings.App.Subscriptions = [first, second];
        settings.App.SubscriptionPreference = new() { Automatic = true, FeedId = second.Id, RowKey = SubscriptionEntry.RowKey(duplicate) };
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        var directory = Directory.CreateTempSubdirectory("vpnrouter-duplicate-rejection-");
        var journal = new SubscriptionRejectionJournal(Path.Combine(directory.FullName, "config.yaml"));
        vm.OverrideRejectionJournal = journal;
        var before = journal.CaptureAdmission(settings);
        var originalHttp = SubscriptionFetcher.Http;
        var mixed = SubscriptionResponse(rejected + "\n" + accepted);
        var unavailable = SubscriptionResponse("", statusCode: 503);
        var ct = TestContext.Current.CancellationToken;
        var starts = new List<AppSettings>();
        var probes = new ConcurrentQueue<string>();
        try
        {
            if (refreshFirst)
            {
                SubscriptionFetcher.Http = new FakeHttpClient().Setup(url, mixed);
                await vm.RefreshSubscriptionCommand.ExecuteAsync(vm.Subscriptions[0]).WaitAsync(ct);
                Assert.Equal("fresh.invalid", Assert.Single(vm.SubscriptionServers).Server);
                SubscriptionFetcher.Http = new FakeHttpClient().Setup(url, unavailable);
            }
            else
            {
                SubscriptionFetcher.Http = new FakeHttpClient().SetupSequence(url, mixed, unavailable);
            }

            vm.CategoryProbe = (row, _, _) =>
            {
                probes.Enqueue(row.Server);
                return Task.FromResult(new DeepVerifyResult(true, 10, null, null));
            };
            vm.SimpleProbe = (rows, _) =>
            {
                foreach (var row in rows) probes.Enqueue(row.Server);
                return Task.FromResult(rows.Select(row => new ServerLiveness(row, Alive: true, LatencyMs: 10)).ToList());
            };
            vm.SimpleTunnelStart = (snapshot, _, _) =>
            {
                starts.Add(snapshot);
                return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
            };

            await vm.SmpToggleConnectCommand.ExecuteAsync(null).WaitAsync(ct);

            Assert.True(journal.IsCacheRevoked(url, firstGeneration));
            Assert.True(journal.IsCacheRevoked(url, secondGeneration));
            Assert.False(before());
            Assert.NotEmpty(probes);
            Assert.All(probes, host => Assert.Equal("fresh.invalid", host));
            var submitted = Assert.Single(starts);
            Assert.Equal("fresh.invalid", Generate(submitted).Server.Address);
            Assert.True(journal.CaptureAdmission(submitted)());
            var saved = store.Load(AppPaths.ConfigYamlPath).App.Subscriptions;
            Assert.Empty(saved.Single(feed => feed.Id == second.Id).Servers);
            Assert.Equal("fresh.invalid", Assert.Single(saved.Single(feed => feed.Id == first.Id).Servers).Server);
        }
        finally
        {
            SubscriptionFetcher.Http = originalHttp;
            directory.Delete(recursive: true);
        }
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task RejectedFeedMirrorsStayRemovedWhenGeneratedConnectSavesTheEditor(bool scalar, bool late)
    {
        const string url = "https://feed.invalid/shared?key=synthetic";
        const string supported = "vless://00000000-0000-4000-8000-000000000005@fresh.invalid:443?security=none#fresh";
        const string rejected = "vless://00000000-0000-4000-8000-000000000001@shared.invalid:443?security=none&pqv=synthetic#shared";
        var old = Entry("shared", "shared.invalid");
        var manual = Entry(old.Name, old.Server);
        manual.Uuid = "00000000-0000-4000-8000-000000000002";
        var other = Entry("other owner", "other.invalid");
        var feed = new SubscriptionEntry { Url = url, Servers = [old, other], LastRefreshedAt = DateTimeOffset.UtcNow.AddDays(-1) };
        var oldGeneration = feed.LastRefreshedAt;
        var independent = new SubscriptionEntry { Url = "https://other.invalid/sub", Servers = [other] };
        var mirror = Entry("editor copy", old.Server);
        var settings = new AppSettings();
        settings.App.ConfigMode = "generated";
        settings.App.UiMode = "advanced";
        settings.App.Subscriptions = [feed, independent];
        settings.Vless.Servers = scalar ? [manual, other] : [mirror, manual, other];
        settings.Vless.ActiveServer = scalar ? manual.Name : mirror.Name;
        if (scalar)
        {
            settings.Vless.Server = old.Server;
            settings.Vless.Uuid = old.Uuid;
            settings.Vless.Security = old.Security;
        }
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        var directory = Directory.CreateTempSubdirectory("vpnrouter-generated-rejection-");
        var journal = new SubscriptionRejectionJournal(Path.Combine(directory.FullName, "config.yaml"));
        vm.OverrideRejectionJournal = journal;
        var originalHttp = SubscriptionFetcher.Http;
        var response = SubscriptionResponse(rejected + "\n" + supported);
        var pending = new DeferredSubscriptionResponse();
        var ct = TestContext.Current.CancellationToken;
        var starts = new List<AppSettings>();
        try
        {
            SubscriptionFetcher.Http = late ? pending : new FakeHttpClient().Setup(url, response);
            var refreshing = vm.RefreshSubscriptionCommand.ExecuteAsync(vm.Subscriptions[0]);
            if (late)
            {
                await pending.Started.Task.WaitAsync(ct);
                // An apply supersedes this fetch. A newer accepted cache already replaced its origin.
                vm.IsApplying = true;
                vm.Subscriptions[0].UnderlyingEntry.Servers = [ServerUriParser.Parse(supported)];
                vm.Subscriptions[0].LastRefreshedAt = DateTimeOffset.UtcNow;
                pending.Response.TrySetResult(response);
            }
            await refreshing.WaitAsync(ct);
            vm.IsApplying = false;
            Assert.True(journal.IsCacheRevoked(url, oldGeneration));
            Assert.False(journal.IsCacheRevoked(url, vm.Subscriptions[0].LastRefreshedAt));
            Assert.Equal("fresh.invalid", Assert.Single(vm.Subscriptions[0].UnderlyingEntry.Servers).Server);
            Assert.DoesNotContain(vm.Servers, row => row.Uuid == old.Uuid && row.Server == old.Server);
            Assert.Contains(vm.Servers, row => row.Uuid == manual.Uuid);

            vm.SimpleTunnelStart = (snapshot, _, _) =>
            {
                starts.Add(snapshot);
                return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
            };
            await vm.ToggleConnectionCommand.ExecuteAsync(null).WaitAsync(ct);

            var submitted = Assert.Single(starts);
            var saved = store.Load(AppPaths.ConfigYamlPath);
            Assert.Equal("generated", saved.App.ConfigMode);
            Assert.Empty(saved.Vless.Server);
            Assert.DoesNotContain(saved.Vless.Servers, row => row.Uuid == old.Uuid && row.Server == old.Server);
            Assert.Contains(saved.Vless.Servers, row => row.Server == other.Server);
            Assert.Equal(manual.Uuid, Assert.Single(VlessServersResolver.GetActiveServers(submitted)).Uuid);
            Assert.Equal(manual.Server, Generate(submitted).Server.Address);
        }
        finally
        {
            pending.Response.TrySetCanceled();
            SubscriptionFetcher.Http = originalHttp;
            directory.Delete(recursive: true);
        }
    }

    private static HttpResponse SubscriptionResponse(string body, int statusCode = 200) =>
        new(statusCode, new Dictionary<string, string>(), System.Text.Encoding.UTF8.GetBytes(body), TimeSpan.Zero);

    private sealed class DeferredSubscriptionResponse : IHttpClient
    {
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<HttpResponse> Response { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<HttpResponse> SendAsync(HttpRequest request, CancellationToken ct = default)
        {
            Started.TrySetResult();
            return Response.Task.WaitAsync(ct);
        }

        public Task<IHttpStreamingResponse> SendStreamingAsync(HttpRequest request, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    [AvaloniaTheory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void DesktopOverflowMenuShowsAlignedActionIcons(bool dark, bool advanced)
    {
        var previousLanguage = Strings.Lang;
        var settings = new AppSettings();
        settings.App.Language = dark ? "en" : "ru";
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        if (advanced) vm.ToggleUiModeCommand.Execute(null);
        Assert.Equal(!advanced, vm.IsSimpleMode);
        var window = new VPNRouter.App.Views.MainWindow
        {
            DataContext = vm,
            Width = 380,
            Height = 760,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
        };
        window.Show();
        try
        {
            var menu = window.FindControl<Button>("OverflowMenuButton")!;
            var flyout = Assert.IsType<Flyout>(menu.Flyout);
            flyout.ShowAt(menu);
            Dispatcher.UIThread.RunJobs();
            var panel = Assert.IsType<Border>(flyout.Content);
            var actions = panel.GetVisualDescendants().OfType<Button>()
                .Where(button => button.Classes.Contains("menu-item")).ToArray();
            var icons = actions.Select(button => Assert.Single(button.GetVisualDescendants().OfType<Pictogram>())).ToArray();

            Assert.Equal(new[]
            {
                "file-text", "upload", "activity", "globe", "shield-check", "compass", "layout-grid", "activity",
                "life-buoy", "delete", "refresh", "list", "info",
            }, icons.Select(icon => icon.Id));
            Assert.Equal(vm.ReportsStatus, actions[2].Content);
            Assert.Same(vm.ShowConnectionReportsCommand, actions[2].Command);
            Assert.Equal(vm.ProbesStatus, actions[3].Content);
            Assert.Same(vm.ShowBackgroundProbesCommand, actions[3].Command);
            var firstLeft = icons[0].TranslatePoint(default, panel)!.Value.X;
            for (var i = 0; i < icons.Length; i++)
            {
                Assert.True(Pictogram.Has(icons[i].Id));
                Assert.Equal(firstLeft, icons[i].TranslatePoint(default, panel)!.Value.X, precision: 2);
                Assert.Equal(actions[i].Foreground, icons[i].Foreground);
            }
            Assert.Equal(dark ? "Open logs" : "Открыть логи", actions[0].Content);
            var root = Assert.IsAssignableFrom<TopLevel>(TopLevel.GetTopLevel(panel));
            Capture(root, $"desktop-overflow-{(dark ? "dark" : "light")}-380");
            var scroll = Assert.IsType<ScrollViewer>(panel.Child);
            scroll.ScrollToEnd();
            Dispatcher.UIThread.RunJobs();
            var aboutBottom = actions[^1].TranslatePoint(new Point(0, actions[^1].Bounds.Height), scroll)!.Value.Y;
            Assert.InRange(aboutBottom, 0, scroll.Viewport.Height);
            if (advanced) Capture(root, "desktop-overflow-light-end-380");
            flyout.Hide();
            Dispatcher.UIThread.RunJobs();
            Assert.False(flyout.IsOpen);
        }
        finally
        {
            window.Close();
            Strings.Lang = previousLanguage;
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SimpleMainWindowQuickAddPlusButtonAddsSubscription(bool dark)
    {
        var previousLanguage = VPNRouter.App.Localization.Strings.Lang;
        var originalHttp = SubscriptionFetcher.Http;
        try
        {
            var settings = new AppSettings();
            settings.App.Language = "ru";
            settings.App.ConfigMode = "subscribe";
            settings.App.UiMode = "simple";
            settings.App.Subscriptions =
            [
                new() { Enabled = true, Url = "https://feed.invalid/first", Servers = [Entry("Sweden · Stockholm", "se.invalid")] }
            ];
            var store = new InMemorySettingsStore();
            store.Save(settings, AppPaths.ConfigYamlPath);
            using var vm = CreateVm(store);
            var window = new VPNRouter.App.Views.MainWindow
            {
                DataContext = vm,
                Width = 380,
                Height = 760,
                RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                var plus = window.FindControl<Button>("QuickAddButton")!;
                var menu = window.FindControl<Button>("OverflowMenuButton")!;
                Assert.True(plus.IsEffectivelyVisible);
                Assert.True(menu.IsEffectivelyVisible);
                var plusPos = plus.TranslatePoint(default, window)!.Value;
                var menuPos = menu.TranslatePoint(default, window)!.Value;
                Assert.True(plusPos.X < menuPos.X);
                Capture(window, $"simple-home-plus-{(dark ? "dark" : "light")}-380");

                const string addedUrl = "https://feed.invalid/added";
                SubscriptionFetcher.Http = new FakeHttpClient().Setup(addedUrl,
                    "vless://00000000-0000-4000-8000-000000000001@nl.invalid:443?security=none#Netherlands");

                plus.Flyout!.ShowAt(plus);
                Dispatcher.UIThread.RunJobs();
                var input = window.FindControl<TextBox>("QuickAddInput")!;
                var save = window.FindControl<Button>("QuickAddSaveButton")!;
                Assert.True(input.IsEffectivelyVisible);
                input.Text = addedUrl;
                Dispatcher.UIThread.RunJobs();
                if (dark) Capture(window, "simple-home-plus-open-dark-380");

                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (vm.Subscriptions.Count < 2 && DateTime.UtcNow < deadline)
                {
                    await Task.Delay(20);
                    Dispatcher.UIThread.RunJobs();
                }

                Assert.Equal(2, vm.Subscriptions.Count);
                Assert.Equal("Netherlands", vm.SelectedSubscriptionServer?.Name);

                vm.ToggleUiModeCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                Assert.False(plus.IsEffectivelyVisible);
            }
            finally { window.Close(); }
        }
        finally
        {
            SubscriptionFetcher.Http = originalHttp;
            VPNRouter.App.Localization.Strings.Lang = previousLanguage;
        }
    }

    [AvaloniaFact]
    public void FirstRunShowsTheLinkAndOneConnectAction()
    {
        var settings = new AppSettings();
        settings.App.Language = "ru";
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        using var view = new OpenPage(vm, 320, ThemeVariant.Light);
        Dispatcher.UIThread.RunJobs();
        var link = view.Page.FindControl<TextBox>("SimpleInitialLink")!;
        var connect = Assert.Single(view.Page.GetVisualDescendants().OfType<Button>(),
            control => control.IsEffectivelyVisible && ReferenceEquals(control.Command, vm.SmpToggleConnectCommand));
        Assert.True(link.IsEffectivelyVisible);
        Assert.False(connect.IsEffectivelyEnabled);
        Assert.Null(FindOnPage<ToggleButton>(view.Page, "SimpleLinkButton"));
        Assert.False(Shown(FindOnPage<ToggleButton>(view.Page, "SimpleServerSearchButton")!));
        if (OperatingSystem.IsWindows()) view.Capture("simple-home-first-link-320");

        var before = store.SaveCount;
        link.Text = "https://feed.invalid/first-run";
        Dispatcher.UIThread.RunJobs();
        Assert.True(connect.IsEffectivelyEnabled);
        Assert.False(vm.SmpHasConfig);
        Assert.Equal(before, store.SaveCount);
    }

    [AvaloniaTheory]
    [InlineData(320)]
    [InlineData(450)]
    public void SearchTransfersOnlyAnUncommittedDraftAndEscapeRestoresTheSavedLink(int width)
    {
        var language = VPNRouter.App.Localization.Strings.Lang;
        try
        {
            const string savedLink = "https://feed.invalid/current";
            var settings = new AppSettings();
            settings.App.Language = "ru";
            settings.App.ConfigMode = "subscribe";
            settings.App.Subscriptions =
            [
                new() { Url = savedLink, Servers = [Entry("Sweden", "one.invalid"), Entry(new string('Д', 160), "two.invalid")] }
            ];
            var store = new InMemorySettingsStore();
            store.Save(settings, AppPaths.ConfigYamlPath);
            using var vm = CreateVm(store);
            vm.ToggleUiModeCommand.Execute(null);
            var page = new SubscribePage { DataContext = vm };
            var window = new Window
            {
                Content = page,
                Width = width,
                Height = 800,
                RequestedThemeVariant = width == 320 ? ThemeVariant.Light : ThemeVariant.Dark,
            };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                var linkButton = FindOnPage<ToggleButton>(page, "SimpleLinkButton")!;
                var searchButton = FindOnPage<ToggleButton>(page, "SimpleServerSearchButton")!;
                var search = FindOnPage<TextBox>(page, "SimpleServerSearch")!;
                var link = FindOnPage<TextBox>(page, "SimpleConfigLink")!;
                var transfer = FindOnPage<Button>(page, "SimpleTransferLink")!;
                var groups = FindOnPage<ItemsControl>(page, "SimpleServerGroups")!;
                var selected = vm.SelectedSubscriptionServer;
                var before = store.SaveCount;

                Assert.True(linkButton.IsEffectivelyVisible);
                Assert.True(searchButton.IsEffectivelyVisible);
                Assert.False(Shown(search));

                Toggle(page, "SimpleServerSearchButton", true);
                Assert.True(search.IsFocused);
                search.Text = "Швеция";
                Dispatcher.UIThread.RunJobs();
                var result = Assert.Single(FindOnPage<ServerPickerListBox>(page, "SimpleServerResults")!.Items);
                Assert.Same(vm.SubscriptionServers[0], result);
                PressPickerKey(search, Key.Escape);
                Dispatcher.UIThread.RunJobs();
                Assert.True(searchButton.IsFocused);
                Assert.False(Shown(search));
                Assert.True(string.IsNullOrEmpty(search.Text));

                Toggle(page, "SimpleServerSearchButton", true);
                var draft = "https://feed.invalid/" + new string('a', 320);
                search.Text = draft;
                Dispatcher.UIThread.RunJobs();
                PressPickerKey(search, Key.Enter);
                Assert.True(transfer.IsEffectivelyVisible);
                Assert.False(Shown(link));
                Assert.False(vm.IsConnecting);
                Assert.Equal(before, store.SaveCount);
                Capture(window, $"simple-picker-search-{width}");

                transfer.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                Assert.True(link.IsFocused);
                Assert.Equal(draft, link.Text);
                Assert.False(Shown(search));
                Assert.True(string.IsNullOrEmpty(search.Text));
                Assert.True(link.Bounds.Width < width);
                Assert.True(groups.IsEffectivelyVisible);

                link.CaretIndex = 12;
                Assert.True(link.IsEffectivelyVisible);
                Assert.Equal(12, link.CaretIndex);
                Assert.Equal(draft, link.Text);
                Assert.Equal(savedLink, vm.SmpInput);
                Assert.Same(selected, vm.SelectedSubscriptionServer);
                Assert.Equal(before, store.SaveCount);
                Capture(window, $"simple-picker-editor-{width}");

                link.Text = string.Empty;
                Dispatcher.UIThread.RunJobs();
                PressPickerKey(link, Key.Enter);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(Strings.SmpLinkInputInvalid, BoundText(page, "SimpleLinkError"));
                PressPickerKey(link, Key.Escape);
                Dispatcher.UIThread.RunJobs();
                Assert.False(Shown(link));
                Assert.True(linkButton.IsFocused);
                Assert.Equal(savedLink, link.Text);
                Assert.Equal(before, store.SaveCount);

                Toggle(page, "SimpleLinkButton", true);
                var save = FindOnPage<Button>(page, "SimpleSaveLink")!;
                Assert.True(save.Focus());
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                Assert.True(linkButton.IsFocused);
                Assert.False(Shown(link));
                Assert.Equal(before, store.SaveCount);
                Assert.Equal(Strings.SmpLinkAlreadySaved, BoundText(page, "SimpleLinkNotice"));
            }
            finally { window.Close(); }
        }
        finally { VPNRouter.App.Localization.Strings.Lang = language; }
    }

    [AvaloniaFact]
    public async Task PhaseBTimeoutAppearsOnTheSimplePage()
    {
        var settings = new AppSettings();
        settings.App.ConfigMode = "generated";
        settings.App.UiMode = "simple";
        settings.Vless.Servers = [Entry("fixture", "test.invalid")];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        using var view = new OpenPage(vm);
        var started = false;
        vm.SimpleTunnelStart = (_, _, _) =>
        {
            started = true;
            return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.PhaseBTimeout));
        };

        var assistant = view.Page.FindControl<AssistantSetupPanel>("SetupAssistant")!;
        var window = Assert.IsType<Window>(TopLevel.GetTopLevel(view.Page));
        var automation = new AssistantWindowAutomation(window, assistant);
        var action = Assert.Single(automation.Observe(), control => control.Name == "ConnectVpn");
        Assert.Equal("ConnectVpn", automation.Execute(action, null, null));
        await vm.SmpToggleConnectCommand.ExecutionTask!;
        Dispatcher.UIThread.RunJobs();

        Assert.True(started);
        Assert.Equal(Strings.StartTimeoutPhaseB, BoundText(view.Page, "ConnectionDetails"));
        Assert.False(vm.SmpHeroIsBusy);
        Assert.False(vm.IsConnecting);
        Assert.False(vm.IsConnected);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdvancedLegacyAutoRequiresAWorkingSubscriptionExit(bool backupWorks)
    {
        var first = Entry("Previous", "previous.invalid");
        var backup = Entry("Backup", "backup.invalid");
        var feed = new SubscriptionEntry
        {
            Url = "https://feed.invalid/legacy", Servers = [first, backup],
            LastRefreshedAt = DateTimeOffset.UtcNow,
        };
        var settings = new AppSettings();
        settings.App.UiMode = "advanced";
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        settings.App.ActiveSubscriptionId = feed.Id;
        settings.App.ActiveSubscriptionServer = first.Name;
        settings.App.ActiveSubscriptionRow = SubscriptionEntry.RowKey(first);
        settings.Vless.AutoSelectBestServer = true;
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        var checkedRows = new ConcurrentQueue<string>();
        var starts = new List<AppSettings>();
        vm.CategoryProbe = (row, _, _) =>
        {
            checkedRows.Enqueue(row.Name);
            return Task.FromResult(backupWorks && row.Server == backup.Server
                ? new DeepVerifyResult(true, 23, null, null)
                : DeepVerifyResult.Failed("offline"));
        };
        vm.SimpleTunnelStart = (candidate, _, _) =>
        {
            starts.Add(candidate);
            return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
        };

        await vm.ToggleConnectionCommand.ExecuteAsync(null).WaitAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new[] { first.Name, backup.Name }, checkedRows.ToArray());
        Assert.Equal(backupWorks, vm.IsConnected);
        Assert.Equal(backupWorks, vm.AutoPickSelected);
        if (!backupWorks)
        {
            Assert.Empty(starts);
            Assert.NotEmpty(vm.SmpErrorText);
            return;
        }
        var submitted = Assert.Single(starts);
        Assert.True(submitted.App.SubscriptionPreference?.IsAutomatic());
        Assert.Equal(backup.Server, Assert.Single(VlessServersResolver.GetActiveServers(submitted)).Server);
    }

    [AvaloniaTheory]
    [InlineData("verified")]
    [InlineData("inconclusive")]
    [InlineData("network-changed")]
    [InlineData("revoked")]
    [InlineData("pinned")]
    public async Task HomeConnectChecksAndStartsOnOneClick(string scenario)
    {
        var preferred = Entry("Current server", "current.invalid");
        var alternative = Entry("Verified server", "verified.invalid");
        var feed = new SubscriptionEntry
        {
            Url = "https://feed.invalid/one-click", Servers = [preferred, alternative],
            LastRefreshedAt = DateTimeOffset.UtcNow,
        };
        var settings = new AppSettings();
        settings.App.UiMode = "simple";
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        settings.Vless.AutoSelectBestServer = true;
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        using var view = new OpenPage(vm, width: 360);
        var window = Assert.IsType<Window>(TopLevel.GetTopLevel(view.Page));
        var journalDirectory = Directory.CreateTempSubdirectory("vpnrouter-home-connect-");
        var journalPath = Path.Combine(journalDirectory.FullName, "config.yaml");
        var originalHttp = SubscriptionFetcher.Http;
        var probeEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseProbe = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var starts = new List<AppSettings>();
        var fallbacks = 0;
        try
        {
            SubscriptionFetcher.Http = new FakeHttpClient().Setup(feed.Url, "", statusCode: 503);
            vm.OverrideRejectionJournal = new SubscriptionRejectionJournal(journalPath);
            if (scenario == "pinned") vm.ConfirmSimpleServer(vm.SubscriptionServers[0]);
            vm.CategoryProbe = async (row, _, token) =>
            {
                probeEntered.TrySetResult();
                await releaseProbe.Task.WaitAsync(token);
                var ok = scenario is "revoked" or "network-changed" ||
                    (scenario == "verified" && row.Server == alternative.Server);
                return ok ? new DeepVerifyResult(true, 25, null, null) : DeepVerifyResult.Failed("fixture unreachable");
            };
            vm.SimpleProbe = (rows, _) =>
            {
                fallbacks++;
                return Task.FromResult(rows.Select(row => new ServerLiveness(row, Alive: true, LatencyMs: 10)).ToList());
            };
            vm.SimpleTunnelStart = (snapshot, _, _) =>
            {
                starts.Add(snapshot);
                return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
            };

            Dispatcher.UIThread.RunJobs();
            var connect = Assert.Single(view.Page.GetVisualDescendants().OfType<Button>(), button =>
                Shown(button) && AutomationProperties.GetAutomationId(button) == "AssistantAction.ConnectVpn");
            Assert.True(Shown(FindOnPage<Button>(view.Page, "AutoPickServer")!));
            Click(window, connect);
            var execution = Assert.IsAssignableFrom<Task>(vm.SmpToggleConnectCommand.ExecutionTask);
            var ct = TestContext.Current.CancellationToken;
            try
            {
                if (scenario != "pinned")
                {
                    await probeEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                    Assert.Equal(Strings.SmpAutoPickChecking, BoundText(view.Page, "ConnectionDetails"));
                    Assert.Empty(starts);
                    if (scenario == "verified") view.Capture("simple-home-connect-checking-360");
                    if (scenario == "network-changed") vm.InvalidateAutoPickNetwork();
                    if (scenario == "revoked")
                        new SubscriptionRejectionJournal(journalPath).Record(new(feed, feed.Servers, feed, true,
                            "Hysteria2 pinSHA256", feed.LastRefreshedAt));
                }
            }
            finally
            {
                releaseProbe.TrySetResult();
                await execution.WaitAsync(TimeSpan.FromSeconds(5), ct);
            }

            Assert.False(vm.IsConnecting);
            if (scenario is "revoked" or "inconclusive" or "network-changed")
            {
                Assert.Empty(starts);
                Assert.False(vm.IsConnected);
                Assert.NotEmpty(vm.SmpErrorText);
                Assert.Equal(0, fallbacks);
                return;
            }

            var submitted = Assert.Single(starts);
            Assert.True(vm.IsConnected);
            Assert.Equal(scenario == "verified" ? alternative.Name : preferred.Name, submitted.App.ActiveSubscriptionServer);
            Assert.Equal(0, fallbacks);
            var saved = store.Load(AppPaths.ConfigYamlPath);
            if (scenario == "pinned")
            {
                Assert.False(probeEntered.Task.IsCompleted);
                Assert.Equal(SubscriptionEntry.RowKey(preferred), saved.App.SubscriptionPreference?.RowKey);
            }
            else
            {
                Assert.True(saved.App.SubscriptionPreference?.IsAutomatic());
                Assert.Equal(SubscriptionEntry.RowKey(alternative), saved.App.SubscriptionPreference?.RowKey);
                Assert.False(saved.Vless.AutoSelectBestServer);
            }
            if (scenario == "verified")
            {
                var tunnel = Generate(submitted);
                Assert.Equal(alternative.Server, tunnel.Server.Address);
                Assert.False(tunnel.UsesAutoGroup);
            }
        }
        finally
        {
            SubscriptionFetcher.Http = originalHttp;
            journalDirectory.Delete(recursive: true);
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnconfirmedStopStaysLocalizedUntilTheTunnelStops(bool quit)
    {
        var settings = new AppSettings();
        settings.App.UiMode = "simple";
        settings.Vless.Servers = [Entry("fixture", "test.invalid")];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        using var view = new OpenPage(vm);

        var engine = Engine(vm);
        using var manager = new SingBoxManager(new SingBoxSettings(), http: new FakeHttpClient(), runner: new FakeProcessRunner());
        var managerField = typeof(VpnEngine).GetField("_singBox", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var identity = new FakeProcessHandle { ExitQueryUnavailable = true };
        typeof(SingBoxManager).GetField("_handle", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(manager, identity);
        typeof(SingBoxManager).GetField("_exactStopUnconfirmed", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(manager, true);
        var originalLanguage = Strings.Lang;
        managerField.SetValue(engine, manager);
        try
        {
            vm.IsConnected = true;
            if (quit)
                Assert.False(vm.TryPrepareQuit());
            else
                await vm.SmpToggleConnectCommand.ExecuteAsync(null);
            var firstWarning = BoundText(view.Page, "ConnectionDetails");
            Assert.Equal(Strings.TunnelStopUnconfirmed, firstWarning);
            Assert.True(vm.SimpleCtaIsConnected);
            Assert.True(vm.SmpHeroIsWarn);
            Assert.False(vm.SmpHeroIsOn);
            Assert.True(vm.SimpleStatusIsWarn);
            Assert.False(vm.SimpleStatusIsOn);
            Assert.False(vm.SimpleStatusIsOff);
            Assert.Equal(firstWarning, vm.VpnBadgeTooltip);
            ReportStatus(engine, "Tunnel stop was not confirmed. Retry disconnect.");
            Assert.Equal(firstWarning, vm.StatusText);

            vm.ToggleLanguageCommand.Execute(null);
            Assert.Equal(Strings.TunnelStopUnconfirmed, BoundText(view.Page, "ConnectionDetails"));
            Assert.NotEqual(firstWarning, BoundText(view.Page, "ConnectionDetails"));
            Assert.Equal(Strings.TunnelStopUnconfirmed, vm.VpnBadgeTooltip);
            Assert.Equal(Strings.TunnelStopUnconfirmed, vm.StatusText);

            identity.ExitQueryUnavailable = false;
            identity.SignalExit(0);
            Assert.True(engine.HasActiveTunnel, "The manager still retains ownership after the process exits");
            vm.SyncConnectedWithVpnRuntime(vpnRunning: false);
            Assert.True(vm.SimpleCtaIsConnected);
            Assert.False(vm.SimpleCtaIsDisconnected);
            Assert.Equal(Strings.TunnelStopUnconfirmed, BoundText(view.Page, "ConnectionDetails"));

            managerField.SetValue(engine, null);
            if (quit)
                ReportStatus(engine, "Stopped");
            else
                vm.SyncConnectedWithVpnRuntime(vpnRunning: false);
            Assert.False(vm.IsConnected);
            Assert.False(vm.SmpHeroIsWarn);
            Assert.True(vm.SimpleStatusIsOff);
            Assert.Equal(Strings.NotConnected, vm.StatusText);
            Assert.NotEqual(Strings.TunnelStopUnconfirmed, BoundText(view.Page, "ConnectionDetails"));
        }
        finally
        {
            managerField.SetValue(engine, null);
            identity.ExitQueryUnavailable = false;
            identity.SignalExit(0);
            Strings.Lang = originalLanguage;
        }
    }

    [AvaloniaFact]
    public async Task PendingRoutingAndServerEditsStayOutOfTheConnectedStatus()
    {
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.RoutingMode = "split";
        settings.App.UiMode = "simple";
        settings.App.Subscriptions = [new()
        {
            Enabled = true, Url = "https://feed.invalid/status", Servers =
            [
                Entry("accepted", "accepted.invalid"), Entry("pending", "pending.invalid")
            ]
        }];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        var engine = Engine(vm);
        using var view = new OpenPage(vm);
        var page = view.Page;
        var probing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.SimpleProbe = async (rows, _) =>
        {
            probing.TrySetResult();
            await resume.Task;
            return rows.Select(s => new ServerLiveness(s, true, 1)).ToList();
        };
        vm.SimpleTunnelStart = (submission, _, _) =>
        {
            engine.CommitTunnelInfo(Generate(submission));
            return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
        };

        var start = vm.SmpToggleConnectCommand.ExecuteAsync(null);
        try
        {
            await probing.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            var splitInput = page.FindControl<RadioButton>("SplitInput")!;
            Assert.True(splitInput.IsChecked);
            splitInput.SetCurrentValue(RadioButton.IsCheckedProperty, false);
            vm.SelectedSubscriptionServer = vm.SubscriptionServers.Single(s => s.Name == "pending");
        }
        finally
        {
            resume.TrySetResult();
            await start.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }

        Assert.True(vm.HasPendingAppChanges);
        Assert.Contains(Strings.SmpCfgSplit, BoundText(page, "ActiveMode"));
        Assert.Contains(Strings.SmpCfgFull, BoundText(page, "PendingConfig"));
        Assert.Contains("pending", BoundText(page, "PendingConfig"));
        Assert.True(page.FindControl<TextBlock>("ActiveMode")!.IsEffectivelyVisible);
        Assert.True(page.FindControl<TextBlock>("PendingConfig")!.IsEffectivelyVisible);
        Assert.Contains("accepted.invalid", BoundText(page, "ConnectionDetails"));
        Assert.False(vm.IsSplitTunnel);
        Assert.Equal("pending", vm.SelectedSubscriptionServer?.Name);
        Assert.Contains("subscribe/split", vm.StatusText);
        Assert.Contains("accepted.invalid", vm.StatusText);
        Assert.DoesNotContain("pending", vm.StatusText);
        Assert.Contains("accepted.invalid", vm.SmpActiveServerLine);
        Assert.Contains("accepted.invalid", vm.SimpleActiveOutboundLine);
        Assert.Equal("accepted", vm.SmpConfigServer?.Name);
        Assert.False(vm.SelectedSubscriptionServer!.IsActive);
        Assert.True(vm.SubscriptionServers.Single(s => s.Name == "accepted").IsActive);
    }

    [AvaloniaTheory]
    [InlineData(360, true)]
    [InlineData(520, false)]
    public void SimpleServerSearchPreservesSelectionUntilExactRowActivation(int width, bool autoSelect)
    {
        var previousLanguage = VPNRouter.App.Localization.Strings.Lang;
        try { CheckSimpleServerSearch(width, autoSelect); }
        finally { VPNRouter.App.Localization.Strings.Lang = previousLanguage; }
    }

    private static void CheckSimpleServerSearch(int width, bool autoSelect)
    {
        var initial = Entry("Sweden", "first.invalid");
        var firstMatch = Entry("Amsterdam", "ams-one.invalid");
        firstMatch.Transport.Type = "ws";
        var chosen = Entry("Amsterdam", "ams-two.invalid", 8443);
        var settings = new AppSettings();
        settings.App.Language = width == 360 ? "ru" : "en";
        settings.App.ConfigMode = "subscribe";
        settings.App.ActiveSubscriptionServer = initial.Name;
        settings.Vless.AutoSelectBestServer = autoSelect;
        settings.App.Subscriptions =
        [
            new()
            {
                Enabled = true, Url = "https://feed.invalid/picker",
                Servers = [initial, firstMatch, chosen, .. Enumerable.Range(1, 13)
                    .Select(n => Entry($"Server {n}", $"node-{n}.invalid"))]
            }
        ];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        using var view = new OpenPage(vm, width);
        var search = FindOnPage<TextBox>(view.Page, "SimpleServerSearch")!;
        var list = FindOnPage<ServerPickerListBox>(view.Page, "SimpleServerResults")!;
        var count = FindOnPage<TextBlock>(view.Page, "SimpleServerCount")!;
        Assert.Null(FindOnPage<TextBox>(view.Page, "SimpleConfigLink"));
        var previous = vm.SelectedSubscriptionServer;
        var before = store.SaveCount;
        var input = vm.SmpInput;

        Assert.False(Shown(search));
        if (OperatingSystem.IsWindows()) view.Capture($"simple-home-{width}");
        vm.OpenConfigPickerCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(Shown(search));
        var groups = FindOnPage<ItemsControl>(view.Page, "SimpleServerGroups")!;
        var groupedRows = groups.Items.Cast<SimpleServerGroup>().ToArray();
        Assert.Equal(new[] { ProtocolGroup.Daily, ProtocolGroup.WebFallback }, groupedRows.Select(group => group.Category));
        Assert.Equal(16, groupedRows.Sum(group => group.Servers.Length));
        Assert.Same(previous, groupedRows[0].Servers[0]);
        Assert.False(Shown(list));
        Assert.True(groupedRows[0].IsExpanded);
        Assert.False(groupedRows[1].IsExpanded);
        var dailyList = Assert.Single(groups.GetVisualDescendants().OfType<ServerPickerListBox>(), Shown);
        Assert.IsType<ListBoxItem>(dailyList.ContainerFromIndex(0));
        Assert.Equal("SE", previous!.CountryCode);
        Assert.NotNull(previous.CountryFlag);
        Assert.False(vm.SubscriptionServers[1].HasCountryFlag);
        Assert.Same(previous, vm.SelectedSubscriptionServer);
        Assert.Equal(before, store.SaveCount);
        if (OperatingSystem.IsWindows()) view.Capture($"simple-picker-{width}");

        FindGroupButton(groups, ProtocolGroup.WebFallback, disclosure: true).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.False(groupedRows[0].IsExpanded);
        Assert.True(groupedRows[1].IsExpanded);

        Toggle(view.Page, "SimpleServerSearchButton", true);
        search.Text = "no matches";
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(list.Items);
        Assert.Equal(Strings.SmpNoMatchingServers, count.Text);
        Assert.Same(previous, vm.SelectedSubscriptionServer);
        vm.OpenConfigPickerCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(string.IsNullOrEmpty(search.Text));
        Assert.Same(previous, vm.SelectedSubscriptionServer);

        vm.OpenConfigPickerCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Toggle(view.Page, "SimpleServerSearchButton", true);
        search.Text = "  aMsTeRdAm  ";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, list.Items.Count);
        Assert.True(list.Bounds.Height > 0);
        var firstItem = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
        firstItem.Focus();
        PressPickerKey(firstItem, Key.Down);
        Assert.Same(vm.SubscriptionServers[2], list.SelectedItem);
        Assert.Same(previous, vm.SelectedSubscriptionServer);
        Assert.Equal(input, vm.SmpInput);
        Assert.Equal(autoSelect, vm.AutoSelectBestServer);
        Assert.Equal(before, store.SaveCount);
        var item = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(1));
        PressPickerKey(item, Key.Enter);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(vm.SubscriptionServers[2], vm.SelectedSubscriptionServer);
        Assert.Same(vm.SelectedSubscriptionServer, vm.SmpConfigServer);
        Assert.Equal(ProtocolGroup.Daily, view.Page.FindControl<ProtocolDisc>("ConfigProtocol")!.Group);
        Assert.False(vm.AutoSelectBestServer);
        Assert.False(Shown(search));
        Assert.Equal(before + 1, store.SaveCount);
        var saved = store.Load(AppPaths.ConfigYamlPath);
        Assert.Equal(SubscriptionEntry.RowKey(chosen), saved.App.ActiveSubscriptionRow);
        Assert.Equal(saved.App.ActiveSubscriptionRow, saved.App.SubscriptionPreference?.RowKey);
        Assert.Equal(chosen.Server, Generate(VpnEngine.CopySessionSettings(saved)).Server.Address);

        vm.OpenConfigPickerCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        FindGroupButton(groups, ProtocolGroup.WebFallback, disclosure: false).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        var disclosed = store.Load(AppPaths.ConfigYamlPath);
        Assert.Equal(SubscriptionEntry.RowKey(chosen), disclosed.App.SubscriptionPreference?.RowKey);
        Assert.Equal(before + 1, store.SaveCount);
        Assert.Same(vm.SubscriptionServers[2], vm.SelectedSubscriptionServer);
        Assert.False(Shown(search));

        var groupList = Assert.Single(groups.GetVisualDescendants().OfType<ServerPickerListBox>(),
            picker => picker.IsEffectivelyVisible);
        Assert.Equal(ProtocolGroup.WebFallback, Assert.IsType<SimpleServerGroup>(groupList.DataContext).Category);
        var groupRow = Assert.IsType<ListBoxItem>(groupList.ContainerFromIndex(0));
        groupRow.Focus();
        PressPickerKey(groupRow, Key.Enter);
        Dispatcher.UIThread.RunJobs();

        Assert.False(Shown(search));
        Assert.Equal(SubscriptionEntry.RowKey(firstMatch), vm.SimpleServerPreference?.RowKey);
        var manual = store.Load(AppPaths.ConfigYamlPath);
        Assert.Equal(SubscriptionEntry.RowKey(firstMatch), manual.App.SubscriptionPreference?.RowKey);
        Assert.Null(manual.App.SubscriptionPreference?.GetCategory());
        Assert.Equal(before + 2, store.SaveCount);
        Assert.Equal(firstMatch.Server, Generate(VpnEngine.CopySessionSettings(manual)).Server.Address);
    }

    [AvaloniaTheory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task ConnectRequiresVerifiedTrafficWithinTheCategory(bool startInAdvanced, bool verified)
    {
        var slow = Entry("slow", "slow.invalid");
        var fast = Entry("fast", "fast.invalid");
        var other = Entry("other", "other.invalid");
        other.Transport.Type = "ws";
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.UiMode = "simple";
        settings.Dns.LocalDns = "system";
        settings.App.Subscriptions =
        [
            new() { Url = "https://feed.invalid/auto", Servers = [slow, fast, other] }
        ];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);

        await vm.ConfirmSimpleCategoryAsync(ProtocolGroup.Daily);
        if (startInAdvanced) vm.ToggleUiModeCommand.Execute(null);
        var probed = new ConcurrentBag<(string Name, string? Dns)>();
        var probe = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.CategoryProbe = async (entry, dns, token) =>
        {
            probed.Add((entry.Name, dns));
            await probe.Task.WaitAsync(token);
            return new DeepVerifyResult(verified, entry.Name == fast.Name ? 20 : 100, null, null);
        };
        var starts = 0;
        AcceptedTunnelInfo? started = null;
        vm.SimpleTunnelStart = (snapshot, _, _) =>
        {
            starts++;
            started = Generate(snapshot);
            return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
        };

        var connect = startInAdvanced ? vm.ToggleConnectionCommand : vm.SmpToggleConnectCommand;
        var connecting = connect.ExecuteAsync(null);
        Assert.True(vm.IsConnecting);
        var preference = vm.SimpleServerPreference;
        vm.ToggleUiModeCommand.Execute(null);
        Assert.Equal(preference, vm.SimpleServerPreference);
        Assert.Equal(0, starts);
        probe.SetResult();
        await connecting;

        Assert.Equal(new[] { fast.Name, slow.Name }, probed.Select(item => item.Name).OrderBy(name => name));
        Assert.All(probed, item => Assert.Equal("system", item.Dns));
        Assert.Equal(verified ? 1 : 0, starts);
        if (verified) Assert.Equal(fast.Server, Assert.IsType<AcceptedTunnelInfo>(started).Server.Address);
        else Assert.Equal(Strings.SmpNoVerifiedServerInCategory, vm.SmpErrorText);
        Assert.Equal(ProtocolGroup.Daily, store.Load(AppPaths.ConfigYamlPath).App.SubscriptionPreference?.GetCategory());
    }

    [AvaloniaTheory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task ConnectedCategoryChoiceSavesOnlyACurrentVerifiedWinner(bool verified, bool disconnectDuringProbe)
    {
        var unverified = Entry("first", "first.invalid");
        var working = Entry("second", "second.invalid");
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.UiMode = "simple";
        settings.App.Subscriptions = [new()
        {
            Url = "https://feed.invalid/connected",
            Servers = verified ? [unverified, working] : [unverified]
        }];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        vm.IsConnected = true;
        var releaseProbe = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.CategoryProbe = async (entry, _, token) =>
        {
            await releaseProbe.Task.WaitAsync(token);
            return new DeepVerifyResult(verified && entry.Server == working.Server, 20, null, null);
        };

        var selection = vm.ConfirmSimpleCategoryAsync(ProtocolGroup.Daily);
        Assert.False(selection.IsCompleted);
        Assert.True(vm.SimpleCtaIsConnected);
        if (disconnectDuringProbe) vm.IsConnected = false;
        releaseProbe.SetResult();
        await selection;

        Assert.False(vm.IsConnecting);
        var saved = store.Load(AppPaths.ConfigYamlPath);
        if (verified && !disconnectDuringProbe)
        {
            Assert.Equal(ProtocolGroup.Daily, saved.App.SubscriptionPreference?.GetCategory());
            Assert.Equal(SubscriptionEntry.RowKey(working), saved.App.ActiveSubscriptionRow);
        }
        else
        {
            Assert.Null(saved.App.SubscriptionPreference);
            if (!verified) Assert.Equal(Strings.SmpNoVerifiedServerInCategory, vm.StatusText);
        }
    }

    [AvaloniaFact]
    public async Task ServiceApplyDoesNotSaveAnUnverifiedReplacementFromTheCategory()
    {
        var replacement = Entry("replacement", "replacement.invalid");
        var removed = Entry("removed", "removed.invalid");
        var feed = new SubscriptionEntry { Url = "https://feed.invalid/service", Servers = [replacement] };
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        settings.App.SubscriptionPreference = SubscriptionServerPreference.InCategory(ProtocolGroup.Daily);
        settings.App.ActiveSubscriptionId = feed.Id;
        settings.App.ActiveSubscriptionServer = removed.Name;
        settings.App.ActiveSubscriptionRow = SubscriptionEntry.RowKey(removed);
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        vm.IsConnected = true;
        var probed = new ConcurrentBag<string>();
        vm.CategoryProbe = (entry, _, _) =>
        {
            probed.Add(entry.Server);
            return Task.FromResult(DeepVerifyResult.Failed("no control response"));
        };
        var saves = store.SaveCount;

        await vm.ApplyPendingChangesCommand.ExecuteAsync(null);

        Assert.Equal(replacement.Server, Assert.Single(probed));
        Assert.Equal(saves, store.SaveCount);
        Assert.Equal(Strings.SmpNoVerifiedServerInCategory, vm.StatusText);
        Assert.True(vm.IsConnected);
    }

    [AvaloniaFact]
    public async Task MissingPinWaitsForANewChoiceAndAnExplicitFeedChangeClearsIt()
    {
        var pinned = Entry("pinned", "pinned.invalid");
        var alternative = Entry("alternative", "alternative.invalid");
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions =
        [
            new() { Url = "https://feed.invalid/first", Servers = [pinned] },
            new() { Url = "https://feed.invalid/second", Servers = [alternative] },
        ];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        using var view = new OpenPage(vm, 360);
        vm.ConfirmSimpleServer(vm.SubscriptionServers[0]);
        vm.Subscriptions[0].Enabled = false;

        Assert.DoesNotContain(vm.SubscriptionServers, row => row.Name == pinned.Name);
        Assert.Null(vm.SmpConfigServer);
        Assert.Equal(Strings.SmpSelectionUnavailableTitle, BoundText(view.Page, "ConfigName"));
        Assert.False(view.Page.FindControl<ProtocolDisc>("ConfigProtocol")!.IsEffectivelyVisible);
        Dispatcher.UIThread.RunJobs();
        Assert.True(Shown(FindOnPage<Button>(view.Page, "AutoPickServer")!));
        vm.OpenConfigPickerCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Strings.SmpSelectionUnavailableTitle, BoundText(view.Page, "PickerSelection"));
        Assert.True(Shown(FindOnPage<TextBlock>(view.Page, "PickerSelection")!));
        vm.OpenConfigPickerCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        AcceptedTunnelInfo? started = null;
        vm.SimpleProbe = (rows, _) =>
            Task.FromResult(rows.Select(row => new ServerLiveness(row, Alive: true, LatencyMs: 1)).ToList());
        vm.SimpleTunnelStart = (snapshot, _, _) =>
        {
            started = Generate(snapshot);
            return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
        };

        await vm.SmpToggleConnectCommand.ExecuteAsync(null);

        Assert.Null(started);
        Assert.Equal(SubscriptionEntry.RowKey(pinned), vm.SimpleServerPreference?.RowKey);
        Assert.Equal(Strings.SmpSelectionUnavailable, vm.SmpErrorText);

        vm.SmpInput = settings.App.Subscriptions[1].Url;
        await vm.SmpToggleConnectCommand.ExecuteAsync(null);

        Assert.Null(vm.SimpleServerPreference);
        Assert.Equal(alternative.Server, Assert.IsType<AcceptedTunnelInfo>(started).Server.Address);
    }

    [AvaloniaFact]
    public async Task RefreshRemovingThePinnedRowDoesNotChooseItsSibling()
    {
        var pinned = Entry("pinned", "same.invalid");
        var sibling = Entry("sibling", "same.invalid", 8443);
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [new() { Url = "https://feed.invalid/pin", Servers = [pinned, sibling] }];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        vm.ConfirmSimpleServer(vm.SubscriptionServers[0]);

        vm.Subscriptions[0].UnderlyingEntry.Servers = [sibling];
        typeof(MainWindowViewModel).GetMethod("RebuildSubscriptionPool", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(vm, null);
        Assert.Null(vm.SelectedSubscriptionServer);
        Assert.Equal(settings.App.Subscriptions[0].Url, vm.SmpInput);
        var starts = 0;
        vm.SimpleTunnelStart = (_, _, _) =>
        {
            starts++;
            return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
        };
        await vm.SmpToggleConnectCommand.ExecuteAsync(null);

        Assert.Equal(0, starts);
        Assert.Equal(Strings.SmpSelectionUnavailable, vm.SmpErrorText);
        Assert.Equal(SubscriptionEntry.RowKey(pinned), store.Load(AppPaths.ConfigYamlPath).App.SubscriptionPreference?.RowKey);
    }

    [AvaloniaFact]
    public void UnsupportedGroupHasAnExplanationAndCannotBePinned()
    {
        var previous = SingBoxFeatures.OverrideXhttp;
        SingBoxFeatures.OverrideXhttp = false;
        try
        {
            var server = Entry("xhttp", "xhttp.invalid");
            server.Transport.Type = "xhttp";
            var settings = new AppSettings();
            settings.App.ConfigMode = "subscribe";
            settings.App.Subscriptions = [new() { Url = "https://feed.invalid/picker", Servers = [server] }];
            var store = new InMemorySettingsStore();
            store.Save(settings, AppPaths.ConfigYamlPath);
            using var vm = CreateVm(store);
            using var view = new OpenPage(vm, 360);
            Dispatcher.UIThread.RunJobs();
            Assert.False(Shown(FindOnPage<Button>(view.Page, "AutoPickServer")!));
            vm.OpenConfigPickerCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            var groups = FindOnPage<ItemsControl>(view.Page, "SimpleServerGroups")!;
            var group = Assert.IsType<SimpleServerGroup>(Assert.Single(groups.Items));
            Assert.True(group.IsExpanded);
            Assert.False(group.CanAutoSelect);
            Assert.Equal(Strings.SmpServerUnsupported, group.SelectionHint);
            Assert.False(Shown(FindOnPage<Button>(view.Page, "AutoPickServer")!));
            var before = store.SaveCount;
            var header = FindGroupButton(groups, ProtocolGroup.StealthWeb, disclosure: false);
            var disclosure = FindGroupButton(groups, ProtocolGroup.StealthWeb, disclosure: true);
            Assert.True(header.IsEffectivelyEnabled);
            Assert.True(disclosure.IsEffectivelyEnabled);
            header.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(group.IsExpanded);
            disclosure.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(group.IsExpanded);
            vm.ConfirmSimpleServer(Assert.Single(group.Servers));
            Assert.Null(vm.SimpleServerPreference);
            Assert.Equal(Strings.SmpServerUnsupported, vm.SmpErrorText);
            Assert.Equal(before, store.SaveCount);
        }
        finally { SingBoxFeatures.OverrideXhttp = previous; }
    }

    private static Button FindGroupButton(ItemsControl groups, ProtocolGroup category, bool disclosure) =>
        Assert.Single(groups.GetVisualDescendants().OfType<Button>(), button =>
            button.Classes.Contains("category") && button.Classes.Contains("disclosure") == disclosure &&
            button.DataContext is SimpleServerGroup group && group.Category == category);

    [AvaloniaFact]
    public void SubscriptionPickerShowsTurnRelayExitAndKeepsItsHopInTheFeed()
    {
        var previousTurnRelay = SingBoxFeatures.OverrideTurnRelay;
        SingBoxFeatures.OverrideTurnRelay = true;
        try
        {
            var hop = Entry("TurnRelay hop", "203.0.113.20", 53492);
            hop.Protocol = "turnrelay";
            hop.OutboundId = "turnrelay-test";
            var exit = Entry("Frankfurt Exit", "exit.invalid");
            exit.DetourVia = hop.OutboundId;
            var settings = new AppSettings();
            settings.App.ConfigMode = "subscribe";
            settings.App.Subscriptions = [new() { Url = "https://feed.invalid/relay", Servers = [hop, exit] }];
            var store = new InMemorySettingsStore();
            store.Save(settings, AppPaths.ConfigYamlPath);
            using var vm = CreateVm(store);
            using var view = new OpenPage(vm, width: 360);
            Assert.Equal(1, vm.SmpSelectableServerCount);
            Assert.Equal(1, Assert.Single(vm.Subscriptions).SelectableServerCount);
            vm.OpenConfigPickerCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            var groups = FindOnPage<ItemsControl>(view.Page, "SimpleServerGroups")!;
            var group = Assert.IsType<SimpleServerGroup>(Assert.Single(groups.Items));
            var exitRow = Assert.Single(group.Servers);
            Assert.Equal(exit.Name, exitRow.Name);
            Assert.True(exitRow.HasTurnRelayHop);
            Assert.Equal(Strings.SmpTurnRelayBadge, exitRow.TurnRelayBadgeText);
            Assert.True(group.HasSelectableServers);
            Assert.True(group.CanActivateCategory);
            Assert.False(group.CanAutoSelect);
            Assert.True(FindGroupButton(groups, group.Category, disclosure: false).IsEffectivelyEnabled);
            Assert.True(group.IsExpanded);
            Assert.Single(groups.GetVisualDescendants().OfType<ServerPickerListBox>(), Shown);
            view.Capture("simple-picker-turnrelay-exit-360");
            Toggle(view.Page, "SimpleServerSearchButton", true);
            FindOnPage<TextBox>(view.Page, "SimpleServerSearch")!.Text = "TurnRelay";
            Dispatcher.UIThread.RunJobs();
            var results = FindOnPage<ServerPickerListBox>(view.Page, "SimpleServerResults")!;
            Assert.Equal(exit.Name, Assert.IsType<ServerViewModel>(Assert.Single(results.Items)).Name);
            var feed = Assert.Single(vm.Subscriptions).UnderlyingEntry;
            Assert.Equal(exit.DetourVia, Assert.Single(feed.Servers, row => row.IsTurnRelay).OutboundId);
        }
        finally { SingBoxFeatures.OverrideTurnRelay = previousTurnRelay; }
    }

    [AvaloniaFact]
    public void TurnRelayOnlyHopsAndMissingUpstreamShowClearStates()
    {
        var previousLanguage = VPNRouter.App.Localization.Strings.Lang;
        try
        {
            var hopOnly = Entry("TurnRelay hop", "203.0.113.20", 53492);
            hopOnly.Protocol = "turnrelay";
            hopOnly.OutboundId = "turnrelay-only";
            var onlySettings = new AppSettings();
            onlySettings.App.Language = "ru";
            onlySettings.App.ConfigMode = "subscribe";
            onlySettings.App.Subscriptions = [new() { Url = "https://feed.invalid/hop-only", Servers = [hopOnly] }];
            var onlyStore = new InMemorySettingsStore();
            onlyStore.Save(onlySettings, AppPaths.ConfigYamlPath);
            using (var vm = CreateVm(onlyStore))
            using (var view = new OpenPage(vm, width: 360, ThemeVariant.Light))
            {
                Assert.True(vm.SmpHasOnlyTurnRelayHops);
                Assert.Equal(Strings.SmpTurnRelayOnlyHopsTitle, BoundText(view.Page, "ConfigName"));
                vm.OpenConfigPickerCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(Strings.SmpTurnRelayOnlyHops, BoundText(view.Page, "SimplePickerEmptyState"));
                view.Capture("simple-picker-turnrelay-only-hop-360");
            }

            var orphanExit = Entry("Frankfurt Relay", "orphan.invalid");
            orphanExit.DetourVia = "turnrelay-missing";
            var missingSettings = new AppSettings();
            missingSettings.App.Language = "ru";
            missingSettings.App.ConfigMode = "subscribe";
            missingSettings.App.Subscriptions = [new() { Url = "https://feed.invalid/missing-hop", Servers = [orphanExit] }];
            var missingStore = new InMemorySettingsStore();
            missingStore.Save(missingSettings, AppPaths.ConfigYamlPath);
            using (var vm = CreateVm(missingStore))
            using (var view = new OpenPage(vm, width: 360, ThemeVariant.Light))
            {
                var row = Assert.Single(vm.SubscriptionServers);
                Assert.True(row.IsChainUpstreamMissing);
                Assert.False(row.CanSelectInSimpleMode);
                Assert.Equal(Strings.SmpTurnRelayMissingHop, row.UnavailableReasonText);
                vm.ConfirmSimpleServer(row);
                Assert.Equal(Strings.SmpTurnRelayMissingHop, vm.SmpErrorText);
                vm.OpenConfigPickerCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                view.Capture("simple-picker-turnrelay-missing-hop-360");
            }
        }
        finally { VPNRouter.App.Localization.Strings.Lang = previousLanguage; }
    }

    [AvaloniaFact]
    public async Task SimpleRefreshShowsFeedbackPartialFailureAndBlockedReason()
    {
        var previousLanguage = VPNRouter.App.Localization.Strings.Lang;
        try
        {
            var settings = new AppSettings();
            settings.App.Language = "ru";
            settings.App.ConfigMode = "subscribe";
            settings.App.Subscriptions =
            [
                new() { Name = "Primary", Enabled = true, Url = "https://feed.invalid/ok", Servers = [Entry("Sweden", "ok.invalid")] },
                new() { Name = "Backup", Enabled = true, Url = "https://feed.invalid/fail", Servers = [Entry("Finland", "fail.invalid")] },
            ];
            var store = new InMemorySettingsStore();
            store.Save(settings, AppPaths.ConfigYamlPath);
            using var vm = CreateVm(store);
            vm.ToggleUiModeCommand.Execute(null);
            var page = new SubscribePage { DataContext = vm };
            var window = new Window { Content = page, Width = 380, Height = 720, RequestedThemeVariant = ThemeVariant.Light };
            window.Show();
            try
            {
                vm.IsConnecting = true;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(Strings.SmpRefreshBlockedConnecting, BoundText(page, "SubscribeRefreshBlockedReason"));
                vm.IsConnecting = false;
                Dispatcher.UIThread.RunJobs();
                Assert.False(page.FindControl<TextBlock>("SubscribeRefreshBlockedReason")!.IsEffectivelyVisible);

                var http = new FakeHttpClient()
                    .Setup(settings.App.Subscriptions[0].Url, "vless://00000000-0000-4000-8000-000000000001@ok2.invalid:443?security=none#Sweden")
                    .Setup(settings.App.Subscriptions[1].Url, string.Empty, statusCode: 502);
                var originalHttp = SubscriptionFetcher.Http;
                try
                {
                    SubscriptionFetcher.Http = http;
                    await vm.RefreshAllSubscriptionsCommand.ExecuteAsync(null);
                    Dispatcher.UIThread.RunJobs();
                    Assert.True(vm.SmpRefreshResultIsError);
                    Assert.Contains("1", vm.SmpRefreshResultText);
                }
                finally { SubscriptionFetcher.Http = originalHttp; }
            }
            finally { window.Close(); }
        }
        finally { VPNRouter.App.Localization.Strings.Lang = previousLanguage; }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void SimpleExpandedHomeSyncsThemeVariantAndShowsSelection(bool dark)
    {
        var previousLanguage = VPNRouter.App.Localization.Strings.Lang;
        try
        {
            var settings = new AppSettings();
            settings.App.Language = "ru";
            settings.App.ConfigMode = "subscribe";
            settings.App.Subscriptions =
            [
                new() { Enabled = true, Url = "https://feed.invalid/theme", Servers = [Entry("Sweden · Stockholm", "se.invalid"), Entry("Finland · Helsinki", "fi.invalid")] }
            ];
            var store = new InMemorySettingsStore();
            store.Save(settings, AppPaths.ConfigYamlPath);
            using var vm = CreateVm(store);
            using var view = new OpenPage(vm, width: 360, theme: dark ? ThemeVariant.Dark : ThemeVariant.Light);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(dark, vm.IsDarkTheme);

            vm.SubscriptionServers[0].TestStatus = ServerProbeStatus.Ok;
            vm.SubscriptionServers[0].PingMs = 42;
            vm.SubscriptionServers[1].TestStatus = ServerProbeStatus.Ok;
            vm.SubscriptionServers[1].PingMs = 58;
            vm.OpenConfigPickerCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var groups = FindOnPage<ItemsControl>(view.Page, "SimpleServerGroups")!;
            var list = Assert.Single(groups.GetVisualDescendants().OfType<ServerPickerListBox>(), Shown);
            Assert.Equal(2, list.Items.Count);
            view.Capture($"simple-home-expanded-{(dark ? "dark" : "light")}-360");

            if (dark)
            {
                vm.OpenConfigPickerCommand.Execute(null);
                Engine(vm).CommitTunnelInfo(Generate(VpnEngine.CopySessionSettings(settings)));
                vm.IsConnected = true;
                Dispatcher.UIThread.RunJobs();
                Assert.True(view.Page.FindControl<TextBlock>("ConnectionDetails")!.IsEffectivelyVisible);
                view.Capture("simple-home-connected-dark-360");
            }
        }
        finally { VPNRouter.App.Localization.Strings.Lang = previousLanguage; }
    }

    [AvaloniaFact]
    public void SimplePickerLabelsFollowLiveLanguageChanges()
    {
        var previousLanguage = VPNRouter.App.Localization.Strings.Lang;
        try
        {
            var settings = new AppSettings();
            settings.App.Language = "en";
            settings.App.ConfigMode = "subscribe";
            settings.App.Subscriptions =
                [new() { Url = "https://feed.invalid/language", Servers = [Entry("test", "test.invalid")] }];
            var store = new InMemorySettingsStore();
            store.Save(settings, AppPaths.ConfigYamlPath);
            using var vm = CreateVm(store);
            using var view = new OpenPage(vm);
            var search = FindOnPage<TextBox>(view.Page, "SimpleServerSearch")!;
            var appRules = view.Page.FindControl<Button>("SimpleAppRules")!;
            Assert.Equal("Name, country or city", search.PlaceholderText);

            vm.OpenConfigPickerCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var groups = FindOnPage<ItemsControl>(view.Page, "SimpleServerGroups")!;
            var group = Assert.IsType<SimpleServerGroup>(Assert.Single(groups.Items));
            Assert.True(group.IsExpanded);
            FindGroupButton(groups, group.Category, disclosure: true).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            vm.SetLanguageRussianCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var translated = Assert.IsType<SimpleServerGroup>(Assert.Single(groups.Items));
            Assert.NotSame(group, translated);
            Assert.False(translated.IsExpanded);
            Assert.Equal("Название, страна или город", search.PlaceholderText);
            Assert.Equal("Поиск по списку", AutomationProperties.GetName(search));
            Assert.Equal("Настроить приложения", appRules.Content);

            vm.OpenConfigPickerCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            vm.OpenConfigPickerCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(translated.IsExpanded);
        }
        finally { VPNRouter.App.Localization.Strings.Lang = previousLanguage; }
    }

    [AvaloniaFact]
    public void ManualServerPickerDisablesTheCrossHostAutoGroup()
    {
        var first = Entry("first", "first.invalid");
        var chosen = Entry("second", "second.invalid");
        var settings = new AppSettings();
        settings.App.ConfigMode = "generated";
        settings.Vless.AutoSelectBestServer = true;
        settings.Vless.ActiveServer = first.Name;
        settings.Vless.Servers = [first, chosen];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        Assert.True(Generate(VpnEngine.CopySessionSettings(settings)).UsesAutoGroup);

        var page = new ServersPage { DataContext = vm };
        var window = new Window { Content = page, Width = 520, Height = 800 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var picker = page.FindControl<ServerPickerListBox>("ServerList")!;
            var firstItem = Assert.IsType<ListBoxItem>(picker.ContainerFromIndex(0));
            firstItem.Focus();
            var before = store.SaveCount;
            PressPickerKey(firstItem, Key.Down);
            Assert.Same(vm.Servers[1], picker.SelectedItem);
            Assert.True(vm.AutoSelectBestServer);
            Assert.Equal(before, store.SaveCount);

            var item = Assert.IsType<ListBoxItem>(picker.ContainerFromIndex(1));
            PressPickerKey(item, Key.Enter);
            Assert.False(vm.AutoSelectBestServer);
            Assert.Equal(before + 1, store.SaveCount);
            var saved = store.Load(AppPaths.ConfigYamlPath);
            Assert.False(saved.Vless.AutoSelectBestServer);
            var connection = Generate(VpnEngine.CopySessionSettings(saved));
            Assert.False(connection.UsesAutoGroup);
            Assert.Equal(chosen.Name, connection.Server.Name);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(360, false)]
    [InlineData(380, false)]
    [InlineData(450, true)]
    [InlineData(500, true)]
    public async Task SubscriptionPickersSharePolicyAndKeepTheRunningSession(int width, bool connected)
    {
        var language = VPNRouter.App.Localization.Strings.Lang;
        try
        {
            var daily = Entry("Швеция · Стокгольм · резервный сервер для рабочего подключения и видеозвонков",
                "daily.invalid");
            var dailySecond = Entry("Финляндия · Хельсинки", "second.invalid");
            var web = Entry("Нидерланды · Амстердам", "web.invalid");
            web.Transport.Type = "ws";
            var settings = new AppSettings();
            settings.App.Language = "ru";
            settings.App.ConfigMode = "subscribe";
            settings.App.Subscriptions =
                [new() { Url = "https://feed.invalid/categories", Servers = [daily, dailySecond, web] }];
            settings.Vless.AutoSelectBestServer = true;
            var store = new InMemorySettingsStore();
            store.Save(settings, AppPaths.ConfigYamlPath);
            using var vm = CreateVm(store);
            var simple = new SimplePage { DataContext = vm };
            var advanced = new SubscribePage { DataContext = vm };
            var window = new Window
            {
                Content = simple, Width = width, Height = 850,
                RequestedThemeVariant = connected ? ThemeVariant.Dark : ThemeVariant.Light,
            };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                var header = simple.FindControl<ToggleButton>("SimpleChangeServer")!;
                var simpleGroups = FindOnPage<ItemsControl>(simple, "SimpleServerGroups")!;
                var advancedGroups = FindOnPage<ItemsControl>(advanced, "SimpleServerGroups")!;
                var homeAuto = FindOnPage<Button>(simple, "AutoPickServer")!;
                Assert.Empty(header.GetVisualDescendants().OfType<Button>());
                Assert.Equal(Strings.SmpExpandCategory, AutomationProperties.GetName(header));
                Assert.Null(FindOnPage<ToggleButton>(simple, "SimpleLinkButton"));
                Assert.False(Shown(simpleGroups));
                Assert.True(Shown(homeAuto));
                Capture(window, $"simple-home-connect-idle-{width}");
                var before = store.SaveCount;
                var initial = vm.SelectedSubscriptionServer;
                Click(window, simple.FindControl<TextBlock>("ConfigName")!);
                Assert.Equal(Strings.SmpCollapseCategory, AutomationProperties.GetName(header));
                Assert.True(Shown(homeAuto));
                Assert.True(simpleGroups.IsEffectivelyVisible);
                Assert.All(simpleGroups.Items.Cast<SimpleServerGroup>(), group => Assert.True(group.IsExpanded));
                Assert.Equal(before, store.SaveCount);
                Assert.Same(initial, vm.SelectedSubscriptionServer);
                Assert.Null(vm.SimpleServerPreference);

                FindGroupButton(simpleGroups, ProtocolGroup.Daily, disclosure: false)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                Assert.False(Assert.Single(simpleGroups.Items.Cast<SimpleServerGroup>(),
                    group => group.Category == ProtocolGroup.Daily).IsExpanded);
                Assert.Equal(before, store.SaveCount);
                var simpleSearch = FindOnPage<ToggleButton>(simple, "SimpleServerSearchButton")!;
                simpleSearch.Focus();
                PressPickerKey(simpleSearch, Key.Escape);
                Dispatcher.UIThread.RunJobs();
                Assert.True(header.IsFocused);
                Assert.False(Shown(simpleGroups));
                Assert.True(Shown(homeAuto));

                vm.ToggleUiModeCommand.Execute(null);
                Assert.False(vm.IsSimpleMode);
                window.Content = advanced;
                Dispatcher.UIThread.RunJobs();
                var advancedAuto = FindOnPage<Button>(advanced, "AutoPickServer")!;
                var autoPickDetail = FindOnPage<TextBlock>(advanced, "AutoPickDetail")!;
                var advancedSearch = FindOnPage<ToggleButton>(advanced, "SimpleServerSearchButton")!;
                Assert.True(Shown(advancedAuto));
                Assert.True(BoundsIn(advancedSearch, window).Bottom <= BoundsIn(advancedAuto, window).Top);
                Assert.True(BoundsIn(advancedAuto, window).Bottom <= BoundsIn(advancedGroups, window).Top);
                Assert.Equal(Strings.SmpAutoPickHint, autoPickDetail.Text);

                var beforeVerification = store.SaveCount;
                var releaseProbe = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                vm.CategoryProbe = async (_, _, token) =>
                {
                    await releaseProbe.Task.WaitAsync(token);
                    return DeepVerifyResult.Failed("no control response");
                };
                try
                {
                    Click(window, advancedAuto);
                    Assert.False(advancedAuto.IsEffectivelyEnabled);
                    Assert.Equal(Strings.SmpAutoPickChecking, autoPickDetail.Text);
                    AssertAutoPickTextFits(advancedAuto, autoPickDetail);
                    Capture(window, $"simple-picker-advanced-auto-checking-{width}");
                }
                finally { releaseProbe.TrySetResult(); }
                await WaitForAutoPickToFinish(advancedAuto);
                Assert.Equal(Strings.SmpAutoPickFailed, autoPickDetail.Text);
                Assert.Null(vm.SimpleServerPreference);
                Assert.Equal(beforeVerification, store.SaveCount);

                vm.CategoryProbe = (entry, _, _) => Task.FromResult(new DeepVerifyResult(
                    entry.Server != web.Server, entry.Server == daily.Server ? 28 : 90, null, null));
                Click(window, advancedAuto);
                await WaitForAutoPickToFinish(advancedAuto);
                Dispatcher.UIThread.RunJobs();
                Assert.Same(initial, vm.AutoPickResult?.Row);
                Assert.Equal(28, vm.AutoPickResult?.LatencyMs);
                var automatic = vm.SimpleServerPreference;
                Assert.Equal(SubscriptionEntry.RowKey(daily), automatic?.RowKey);
                Assert.Null(automatic?.GetCategory());
                Assert.False(vm.AutoSelectBestServer);
                Assert.False(vm.IsConnecting);
                Assert.Equal(beforeVerification + 1, store.SaveCount);
                Assert.Equal(Strings.SmpAutoPick, BoundText(advanced, "PickerSelection"));
                Assert.Equal(Strings.SmpAutoPickWinner(daily.Name), autoPickDetail.Text);
                Assert.Equal(Strings.SmpAutoPickLatency(28), FindOnPage<TextBlock>(advanced, "AutoPickLatency")!.Text);
                AssertAutoPickTextFits(advancedAuto, autoPickDetail);
                Capture(window, $"simple-picker-unified-advanced-auto-{width}");

                if (connected)
                {
                    Engine(vm).CommitTunnelInfo(Generate(VpnEngine.CopySessionSettings(store.Load(AppPaths.ConfigYamlPath))));
                    vm.IsConnected = true;
                }
                Assert.All(advancedGroups.Items.Cast<SimpleServerGroup>(), group => Assert.True(group.IsExpanded));
                Assert.DoesNotContain(advancedGroups.Items.Cast<SimpleServerGroup>(), group => group.IsCurrent);
                Assert.Equal("ws", Assert.Single(advancedGroups.Items.Cast<SimpleServerGroup>(),
                    group => group.Category == ProtocolGroup.WebFallback).Protocols);
                Assert.False(vm.HasPendingAppChanges);

                var unchanged = store.SaveCount;
                Toggle(advanced, "SimpleServerSearchButton", true);
                var search = FindOnPage<TextBox>(advanced, "SimpleServerSearch")!;
                search.Text = "Хельсинки";
                Dispatcher.UIThread.RunJobs();
                var results = FindOnPage<ServerPickerListBox>(advanced, "SimpleServerResults")!;
                Assert.Same(vm.SubscriptionServers[1], Assert.Single(results.Items));
                Assert.False(Shown(advancedAuto));
                vm.SubscriptionServers[0].TestStatus = ServerProbeStatus.Ok;
                vm.SubscriptionServers[0].PingMs = 28;
                var savedSubs = store.Load(AppPaths.ConfigYamlPath).App.Subscriptions;
                Assert.Equal(automatic, vm.SimpleServerPreference);
                Assert.True(automatic!.IsAutomatic());
                Assert.Equal(3, automatic.Candidates(savedSubs).Count());
                Assert.Equal(daily.Server, automatic.Preferred(store.Load(AppPaths.ConfigYamlPath).App)?.Server.Server);
                Assert.Same(initial, vm.SelectedSubscriptionServer);
                Assert.Equal(unchanged, store.SaveCount);
                PressPickerKey(search, Key.Escape);
                Dispatcher.UIThread.RunJobs();
                Assert.True(string.IsNullOrEmpty(search.Text));
                Assert.True(advancedSearch.IsFocused);
                Assert.True(Shown(advancedAuto));

                var dailyGroup = Assert.Single(advancedGroups.Items.Cast<SimpleServerGroup>(),
                    group => group.Category == ProtocolGroup.Daily);
                var list = Assert.Single(advancedGroups.GetVisualDescendants().OfType<ServerPickerListBox>(),
                    control => control.IsEffectivelyVisible && ReferenceEquals(control.DataContext, dailyGroup));
                var selectedRow = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(1));
                selectedRow.Focus();
                PressPickerKey(selectedRow, Key.Enter);
                Dispatcher.UIThread.RunJobs();
                Assert.Same(vm.SubscriptionServers[1], vm.SelectedSubscriptionServer);
                Assert.Null(vm.AutoPickResult);
                Assert.Equal(SubscriptionEntry.RowKey(dailySecond), vm.SimpleServerPreference?.RowKey);
                Assert.Equal(unchanged + 1, store.SaveCount);
                Assert.Equal(connected, vm.HasPendingAppChanges);
                Assert.False(vm.IsConnecting);
                Assert.Single(list.GetVisualDescendants().OfType<Image>(),
                    flag => flag.IsEffectivelyVisible && ReferenceEquals(flag.DataContext, vm.SelectedSubscriptionServer));
                if (connected)
                {
                    Assert.Contains("Применить", vm.StatusText);
                    Assert.Equal(daily.Name, vm.SmpConfigServer?.Name);
                }
                Capture(window, $"simple-picker-unified-advanced-manual-{width}");

                var pinned = vm.SimpleServerPreference;
                vm.ToggleUiModeCommand.Execute(null);
                window.Content = simple;
                Dispatcher.UIThread.RunJobs();
                Assert.True(vm.IsSimpleMode);
                Assert.Equal(pinned, vm.SimpleServerPreference);
                Assert.Equal(connected, vm.HasPendingAppChanges);
                Assert.False(vm.IsConnecting);
                Assert.Equal(unchanged + 2, store.SaveCount);
                if (!Shown(simpleGroups))
                    Click(window, simple.FindControl<TextBlock>("ConfigName")!);
                var simpleChoice = FindOnPage<TextBlock>(simple, "PickerSelection")!;
                Assert.Equal(connected, Shown(simpleChoice));
                if (connected) Assert.Contains(dailySecond.Name, simpleChoice.Text);
                else Assert.Equal(dailySecond.Name, BoundText(simple, "ConfigName"));
                Assert.Equal(connected ? $"{Strings.SmpCurrentServer} · {Strings.SmpKindSubscription}" : Strings.SmpPinnedServer,
                    BoundText(simple, "ConfigKind"));
                Capture(window, $"simple-picker-unified-simple-manual-{width}");

                vm.CategoryProbe = (entry, _, _) => Task.FromResult(new DeepVerifyResult(true,
                    entry.Server == dailySecond.Server ? 20 : 100, null, null));
                await vm.ConfirmSimpleCategoryAsync(ProtocolGroup.Daily);
                Assert.Equal(ProtocolGroup.Daily, vm.SimpleServerPreference?.GetCategory());
                Assert.False(vm.IsConnecting);
            }
            finally { window.Close(); }
        }
        finally { VPNRouter.App.Localization.Strings.Lang = language; }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void SimpleHomeHidesAutoPickWithoutAnEligibleSubscriptionSource(bool custom)
    {
        var settings = new AppSettings();
        settings.App.ConfigMode = custom ? "custom" : "subscribe";
        settings.App.Subscriptions = [new()
        {
            Url = "https://feed.invalid/ineligible",
            Servers = custom ? [Entry("Other subscription", "unselected.invalid")] : [],
        }];
        if (custom)
            settings.App.CustomConfigs = [new() { Name = "Custom source", Path = "custom-fixture.yaml" }];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        using var view = new OpenPage(vm, 380);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(custom, vm.SmpHasSubscriptionServers);
        Assert.Equal(!custom, vm.CanPickSimpleSubscriptionServer);
        Assert.False(Shown(FindOnPage<Button>(view.Page, "AutoPickServer")!));
        Assert.False(view.Page.FindControl<ToggleButton>("SimpleChangeServer")!.IsEffectivelyEnabled);
    }

    [AvaloniaTheory]
    [InlineData("filter")]
    [InlineData("leave")]
    public async Task InterruptedAutoPickCannotCommitAndHomeCanStillPinAnExactSearchResult(string interruption)
    {
        var initial = Entry("Initial", "initial.invalid");
        var first = Entry("Manual fallback", "first.invalid");
        var exact = Entry("Manual fallback", "second.invalid", 8443);
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.ActiveSubscriptionServer = initial.Name;
        settings.App.Subscriptions =
            [new() { Url = "https://feed.invalid/fallback", Servers = [initial, first, exact] }];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.CategoryProbe = async (_, _, token) =>
        {
            using var registration = token.Register(() => canceled.TrySetResult());
            started.TrySetResult();
            await release.Task;
            return new DeepVerifyResult(true, 25, null, null);
        };
        vm.ToggleUiModeCommand.Execute(null);
        var advanced = new SubscribePage { DataContext = vm };
        var window = new Window { Content = advanced, Width = 380, Height = 850 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var autoPick = FindOnPage<Button>(advanced, "AutoPickServer")!;
            var before = store.SaveCount;
            Click(window, autoPick);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            if (interruption == "leave")
                advanced.IsVisible = false;
            else
            {
                Toggle(advanced, "SimpleServerSearchButton", true);
                FindOnPage<TextBox>(advanced, "SimpleServerSearch")!.Text = "fallback";
            }
            Assert.False(Shown(autoPick));
            Assert.True(canceled.Task.IsCompletedSuccessfully);
            release.TrySetResult();
            await WaitForAutoPickToFinish(autoPick);
            Assert.Null(vm.AutoPickResult);
            Assert.Null(vm.SimpleServerPreference);
            Assert.Equal(initial.Name, vm.SelectedSubscriptionServer?.Name);
            Assert.Equal(before, store.SaveCount);

            vm.ToggleUiModeCommand.Execute(null);
            var page = new SimplePage { DataContext = vm };
            window.Content = page;
            Dispatcher.UIThread.RunJobs();
            before = store.SaveCount;
            var header = page.FindControl<ToggleButton>("SimpleChangeServer")!;
            Click(window, header);
            Toggle(page, "SimpleServerSearchButton", true);
            FindOnPage<TextBox>(page, "SimpleServerSearch")!.Text = "fallback";
            Dispatcher.UIThread.RunJobs();
            var results = FindOnPage<ServerPickerListBox>(page, "SimpleServerResults")!;
            Assert.Equal(2, results.Items.Count);
            var choice = Assert.IsType<ListBoxItem>(results.ContainerFromIndex(1));
            choice.Focus();
            PressPickerKey(choice, Key.Enter);
            Dispatcher.UIThread.RunJobs();
            Assert.True(header.IsFocused);
            Assert.False(Shown(results));
            Assert.True(Shown(FindOnPage<Button>(page, "AutoPickServer")!));
            Assert.Equal(SubscriptionEntry.RowKey(exact), vm.SimpleServerPreference?.RowKey);
            Assert.Equal(SubscriptionEntry.RowKey(exact), store.Load(AppPaths.ConfigYamlPath).App.SubscriptionPreference?.RowKey);
            Assert.Equal(before + 1, store.SaveCount);
        }
        finally
        {
            release.TrySetResult();
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public async Task AutoPickPreservesSelectionWhenItCannotCommit(bool cancel, bool stale, bool failSave)
    {
        var original = Entry("Original", "first.invalid");
        var alternative = Entry("Alternative", "second.invalid");
        var feed = new SubscriptionEntry { Url = "https://feed.invalid/auto-pick", Servers = [original, alternative] };
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        settings.App.SubscriptionPreference = new() { FeedId = feed.Id, RowKey = SubscriptionEntry.RowKey(original) };
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        store.FailSaves = failSave;
        var before = store.SaveCount;
        var selected = vm.SelectedSubscriptionServer;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        vm.CategoryProbe = async (entry, _, _) =>
        {
            started.TrySetResult();
            await release.Task;
            return new DeepVerifyResult((cancel || stale || failSave) && entry.Server == alternative.Server, 25, null, null);
        };

        var verification = vm.ConfirmVerifiedServerAsync(request.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        if (cancel) request.Cancel();
        if (stale) vm.SmpInput += "/edited";
        release.TrySetResult();
        if (cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => { await verification; });
        else Assert.Null(await verification);

        Assert.Equal(before, store.SaveCount);
        Assert.Same(selected, vm.SelectedSubscriptionServer);
        Assert.Equal(SubscriptionEntry.RowKey(original), vm.SimpleServerPreference?.RowKey);
        Assert.Equal(SubscriptionEntry.RowKey(original), store.Load(AppPaths.ConfigYamlPath).App.SubscriptionPreference?.RowKey);
        Assert.Null(vm.AutoPickResult);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AutoPickDoesNotConfirmAnExternallyRevokedGeneration(bool duringProbe)
    {
        var row = Entry("Fixture", "exit.invalid");
        var feed = new SubscriptionEntry
        {
            Url = "https://feed.invalid/auto-pick", Servers = [row], LastRefreshedAt = DateTimeOffset.UtcNow
        };
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        var temporary = Directory.CreateTempSubdirectory("vpnrouter-auto-pick-revocation-");
        try
        {
            var path = Path.Combine(temporary.FullName, "config.yaml");
            vm.OverrideRejectionJournal = new SubscriptionRejectionJournal(path);
            void Revoke() => new SubscriptionRejectionJournal(path).Record(new(feed, feed.Servers, feed, true,
                "Hysteria2 pinSHA256", feed.LastRefreshedAt));
            if (!duringProbe) Revoke();
            var probes = 0;
            vm.CategoryProbe = (_, _, _) =>
            {
                Interlocked.Increment(ref probes);
                Revoke();
                return Task.FromResult(new DeepVerifyResult(true, 25, null, null));
            };
            var before = store.SaveCount;
            var selected = vm.SelectedSubscriptionServer;

            Assert.Null(await vm.ConfirmVerifiedServerAsync(TestContext.Current.CancellationToken));
            Assert.Equal(duringProbe ? 1 : 0, probes);
            Assert.Equal(before, store.SaveCount);
            Assert.Same(selected, vm.SelectedSubscriptionServer);
            Assert.Null(vm.AutoPickResult);
        }
        finally { temporary.Delete(recursive: true); }
    }

    [AvaloniaTheory]
    [InlineData("probe")]
    [InlineData("publish")]
    [InlineData("accepted")]
    public async Task AutoPickDoesNotReuseVerificationAcrossNetworkChanges(string changeAt)
    {
        var original = Entry("Original", "original.invalid");
        var alternative = Entry("Alternative", "alternative.invalid");
        var feed = new SubscriptionEntry { Url = "https://feed.invalid/network", Servers = [original, alternative] };
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        settings.App.SubscriptionPreference = new() { FeedId = feed.Id, RowKey = SubscriptionEntry.RowKey(original) };
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        vm.CategoryProbe = (row, _, _) =>
        {
            var verified = row.Name == alternative.Name;
            if (verified && changeAt == "probe") vm.InvalidateAutoPickNetwork();
            return Task.FromResult(new DeepVerifyResult(verified, 25, null, null));
        };
        var before = store.SaveCount;
        if (changeAt == "publish")
            store.BeforeConditionalPublish = vm.InvalidateAutoPickNetwork;

        var result = await vm.ConfirmVerifiedServerAsync(TestContext.Current.CancellationToken);
        var saved = changeAt == "accepted";
        if (!saved) Assert.Null(result);
        else
        {
            Assert.NotNull(result);
            Assert.NotNull(vm.AutoPickResult);
            vm.InvalidateAutoPickNetwork();
        }
        Assert.Null(vm.AutoPickResult);
        Assert.Equal(saved, vm.AutoPickSelected);
        var expected = SubscriptionEntry.RowKey(saved ? alternative : original);
        Assert.Equal(expected, store.Load(AppPaths.ConfigYamlPath).App.SubscriptionPreference?.RowKey);
        Assert.Equal(expected, vm.SimpleServerPreference?.RowKey);
        Assert.Equal(before + (saved ? 1 : 0), store.SaveCount);
    }

    [AvaloniaFact]
    public async Task OpenPickerClearsTheVerifiedBadgeAfterExternalRevocation()
    {
        var row = Entry("Current", "current.invalid");
        var feed = new SubscriptionEntry { Url = "https://feed.invalid/open", Servers = [row] };
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        settings.App.SubscriptionPreference = new() { FeedId = feed.Id, RowKey = SubscriptionEntry.RowKey(row) };
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        var temporary = Directory.CreateTempSubdirectory("vpnrouter-auto-pick-badge-");
        var picker = new SubscriptionServerPicker { DataContext = vm };
        var window = new Window { Content = picker, Width = 420, Height = 600 };
        try
        {
            var path = Path.Combine(temporary.FullName, "config.yaml");
            vm.OverrideRejectionJournal = new SubscriptionRejectionJournal(path);
            vm.CategoryProbe = (_, _, _) => Task.FromResult(new DeepVerifyResult(true, 25, null, null));
            Assert.NotNull(await vm.ConfirmVerifiedServerAsync(TestContext.Current.CancellationToken));
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var badge = picker.FindControl<Border>("AutoPickBadge")!;
            var detail = picker.FindControl<TextBlock>("AutoPickDetail")!;
            Assert.True(badge.IsVisible);
            Assert.Contains(row.Name, detail.Text);

            new SubscriptionRejectionJournal(path).Record(new(feed, feed.Servers, feed, true, "Hysteria2 pinSHA256"));
            picker.RecheckDisplayedAutoPick();

            Assert.False(badge.IsVisible);
            Assert.Equal(Strings.SmpAutoPickOnConnect, detail.Text);
            Assert.True(vm.AutoPickSelected);
            Assert.Equal(SubscriptionEntry.RowKey(row), vm.SimpleServerPreference?.RowKey);
        }
        finally
        {
            window.Close();
            temporary.Delete(recursive: true);
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DesktopAutoPickChecksAnotherServerInTheSameConnectAfterTunTimeout(bool alternativeVerified)
    {
        var first = Entry("First", "first.invalid");
        var sameEndpoint = Entry("Same address", "FIRST.invalid");
        var alternative = Entry("Alternative", "alternative.invalid");
        var feed = new SubscriptionEntry
        {
            Url = "https://feed.invalid/automatic-retry", Servers = [first, sameEndpoint, alternative],
            LastRefreshedAt = DateTimeOffset.UtcNow,
        };
        var settings = new AppSettings();
        settings.App.UiMode = "simple";
        settings.App.ConfigMode = "subscribe";
        settings.App.Language = alternativeVerified ? "en" : "ru";
        settings.App.Subscriptions = [feed];
        var previousLanguage = VPNRouter.App.Localization.Strings.Lang;
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        using var view = new OpenPage(vm, 360);
        var oldHttp = SubscriptionFetcher.Http;
        var starts = new List<AppSettings>();
        var retryProbes = new ConcurrentQueue<string>();
        var ct = TestContext.Current.CancellationToken;
        try
        {
            SubscriptionFetcher.Http = new FakeHttpClient().Setup(feed.Url, "", statusCode: 503);
            vm.CategoryProbe = (row, _, _) => Task.FromResult(row.Server == first.Server
                ? new DeepVerifyResult(true, 20, null, null)
                : DeepVerifyResult.Failed("fixture unreachable"));
            Assert.NotNull(await vm.ConfirmVerifiedServerAsync(ct));
            Assert.True(vm.AutoPickSelected);

            vm.CategoryProbe = (_, _, _) => throw new InvalidOperationException("Connect should reuse the verified candidate");
            vm.SimpleTunnelStart = (snapshot, _, _) =>
            {
                starts.Add(snapshot);
                if (starts.Count > 1)
                    return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));

                vm.CategoryProbe = (row, _, _) =>
                {
                    retryProbes.Enqueue(row.Server);
                    return Task.FromResult(alternativeVerified && row.Server == alternative.Server
                        ? new DeepVerifyResult(true, 30, null, null)
                        : DeepVerifyResult.Failed("fixture unreachable"));
                };
                return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.PhaseBTimeout));
            };
            await vm.SmpToggleConnectCommand.ExecuteAsync(null).WaitAsync(ct);

            Assert.NotEmpty(starts);
            Assert.Equal(first.Name, starts[0].App.ActiveSubscriptionServer);
            Assert.Equal(alternative.Server, Assert.Single(retryProbes));
            Assert.Equal(alternativeVerified, vm.IsConnected);
            Assert.True(vm.AutoPickSelected);
            Dispatcher.UIThread.RunJobs();
            var button = FindOnPage<Button>(view.Page, "AutoPickServer")!;
            var detail = FindOnPage<TextBlock>(view.Page, "AutoPickDetail")!;
            var badge = FindOnPage<Border>(view.Page, "AutoPickBadge")!;
            Assert.True(Shown(button));
            Assert.True(double.IsNaN(detail.LineHeight));
            AssertAutoPickTextFits(button, detail);
            Assert.Equal("radio-on", FindOnPage<Pictogram>(view.Page, "AutoPickRadio")!.Id);
            Assert.True(store.Load(AppPaths.ConfigYamlPath).App.SubscriptionPreference?.Automatic == true);

            if (alternativeVerified)
            {
                Assert.Equal(Strings.SmpStatusConnectedNoDetails, vm.StatusText);
                Assert.NotNull(vm.AutoPickResult);
                Assert.Equal(alternative.Name, vm.AutoPickResult!.Value.Row.Name);
                Assert.Equal(30, vm.AutoPickResult!.Value.LatencyMs);
                Assert.Equal(Strings.SmpAutoPickWinner(alternative.Name), detail.Text);
                Assert.True(badge.IsVisible);
                Assert.Equal(Strings.SmpAutoPickLatency(30), FindOnPage<TextBlock>(view.Page, "AutoPickLatency")!.Text);
            }
            else
            {
                Assert.Null(vm.AutoPickResult);
                Assert.Equal(Strings.SmpAutoPickOnConnect, detail.Text);
                Assert.False(badge.IsVisible);
                view.Capture("simple-home-autopick-no-alternative-ru-360");
                Assert.Single(starts);
                Assert.Equal(Strings.SmpAutoPick, vm.SmpConfigKind);
                Assert.Equal(Strings.SmpAutoPickPoolExhausted, vm.SmpErrorText);
                Assert.Equal(Strings.SmpAutoPickPoolExhausted, vm.StatusText);

                vm.CategoryProbe = (row, _, _) => Task.FromResult(row.Server == alternative.Server
                    ? new DeepVerifyResult(true, 30, null, null)
                    : DeepVerifyResult.Failed("fixture unreachable"));
                await vm.SmpToggleConnectCommand.ExecuteAsync(null).WaitAsync(ct);
            }

            Assert.Equal(2, starts.Count);
            Assert.True(vm.IsConnected);
            Assert.Equal(alternative.Name, starts[1].App.ActiveSubscriptionServer);
            Assert.Equal(alternative.Server, Generate(starts[1]).Server.Address);
            Assert.Equal(30, vm.AutoPickResult?.LatencyMs);
            var saved = Assert.IsType<SubscriptionServerPreference>(
                store.Load(AppPaths.ConfigYamlPath).App.SubscriptionPreference);
            Assert.True(saved.Automatic);
            Assert.Equal(SubscriptionEntry.RowKey(alternative), saved.RowKey);

            // Even within the badge TTL a new connection has to prove the saved route again.
            vm.IsConnected = false;
            Assert.Null(vm.AutoPickResult);
            var reconnectChecks = new ConcurrentQueue<string>();
            vm.CategoryProbe = (entry, _, _) =>
            {
                reconnectChecks.Enqueue(entry.Server);
                return Task.FromResult(new DeepVerifyResult(true, 41, null, null));
            };
            await vm.SmpToggleConnectCommand.ExecuteAsync(null).WaitAsync(ct);
            Assert.Equal(alternative.Server, Assert.Single(reconnectChecks));
            Assert.Equal(41, vm.AutoPickResult?.LatencyMs);
            Assert.Equal(3, starts.Count);
            Assert.True(vm.IsConnected);
            Assert.Equal(alternative.Name, starts[2].App.ActiveSubscriptionServer);

            using var reloaded = CreateVm(store);
            Assert.True(reloaded.AutoPickSelected);
            Assert.Null(reloaded.AutoPickResult);
            reloaded.ConfirmSimpleServer(reloaded.SubscriptionServers.Single(row => row.Name == first.Name));
            Assert.False(reloaded.AutoPickSelected);
        }
        finally
        {
            SubscriptionFetcher.Http = oldHttp;
            VPNRouter.App.Localization.Strings.Lang = previousLanguage;
        }
    }

    [AvaloniaTheory]
    [InlineData("last-connects", 4)]
    [InlineData("exhausted", 4)]
    [InlineData("local-startup-error", 2)]
    [InlineData("network-interrupted", 1)]
    [InlineData("intent-interrupted", 1)]
    [InlineData("pre-start-rejected", 2)]
    public async Task HomeAutoConnectTriesDistinctEndpointsUntilConnectedOrExhausted(string result, int expectedStarts)
    {
        var servers = Enumerable.Range(1, 4)
            .Select(index => Entry($"Server {index}", $"server{index}.invalid")).ToArray();
        var duplicate = Entry("Mirrored first server", "SERVER1.invalid");
        var feed = new SubscriptionEntry
        {
            Url = "https://feed.invalid/full-retry", Servers = [servers[0], duplicate, .. servers.Skip(1)],
            LastRefreshedAt = DateTimeOffset.UtcNow,
        };
        var settings = new AppSettings();
        settings.App.UiMode = "simple";
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        settings.App.SubscriptionPreference = new()
        {
            Automatic = true, FeedId = feed.Id, RowKey = SubscriptionEntry.RowKey(servers[0]),
        };
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        var oldHttp = SubscriptionFetcher.Http;
        var starts = new List<string>();
        var probes = new ConcurrentQueue<string>();
        try
        {
            SubscriptionFetcher.Http = new FakeHttpClient().Setup(feed.Url, "", statusCode: 503);
            vm.CategoryProbe = async (row, _, _) =>
            {
                probes.Enqueue(row.Server);
                if (row.Server != servers[0].Server)
                {
                    if (result == "network-interrupted") vm.InvalidateAutoPickNetwork();
                    if (result == "intent-interrupted")
                        await Dispatcher.UIThread.InvokeAsync(() => vm.ConnectionIntentIndex = 3);
                }
                return new DeepVerifyResult(true, 25, null, null);
            };
            vm.SimpleTunnelStart = (snapshot, _, _) =>
            {
                starts.Add(Generate(snapshot).Server.Address);
                if (result == "pre-start-rejected" && starts.Count == 1)
                    throw new SelectedOutboundRejectedException();
                var outcome = (result, starts.Count) switch
                {
                    ("last-connects", 4) or ("pre-start-rejected", 2) => TwoPhaseStartOutcome.Connected,
                    ("local-startup-error", 2) => TwoPhaseStartOutcome.PhaseATimeout,
                    _ => TwoPhaseStartOutcome.PhaseBTimeout,
                };
                return Task.FromResult((Task.CompletedTask, outcome));
            };

            await vm.SmpToggleConnectCommand.ExecuteAsync(null).WaitAsync(TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(expectedStarts, starts.Count);
            Assert.Equal(servers[0].Server, starts[0]);
            Assert.Equal(expectedStarts, starts.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.DoesNotContain(duplicate.Server, probes);
            Assert.Equal(result is "last-connects" or "pre-start-rejected", vm.IsConnected);
            Assert.False(vm.IsConnecting);
            Assert.True(vm.AutoPickSelected);
            if (result == "exhausted") Assert.Equal(Strings.SmpAutoPickPoolExhausted, vm.SmpErrorText);
            if (result is "network-interrupted" or "intent-interrupted")
            {
                Assert.Equal(Strings.SmpAutoPickInterrupted, vm.SmpErrorText);
                Assert.Equal(Strings.SmpAutoPickInterrupted, vm.StatusText);
            }
        }
        finally
        {
            SubscriptionFetcher.Http = oldHttp;
        }
    }

    [AvaloniaFact]
    public async Task HomeConnectProbesPastHangingLeadingCandidates()
    {
        var preferred = Entry("Preferred slow", "preferred.invalid");
        var dead1 = Entry("Dead 1", "dead1.invalid");
        var dead2 = Entry("Dead 2", "dead2.invalid");
        var working = Entry("Working 3", "working3.invalid");
        var feed = new SubscriptionEntry
        {
            Url = "https://feed.invalid/budget", Servers = [preferred, dead1, dead2, working],
            LastRefreshedAt = DateTimeOffset.UtcNow,
        };
        var settings = new AppSettings();
        settings.App.UiMode = "simple";
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        settings.App.SubscriptionPreference = new()
        {
            Automatic = true, FeedId = feed.Id, RowKey = SubscriptionEntry.RowKey(preferred),
        };
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        vm.HomeVerifyPreferredLimit = TimeSpan.FromMilliseconds(80);
        vm.HomeVerifyCandidateLimit = TimeSpan.FromMilliseconds(80);
        var oldHttp = SubscriptionFetcher.Http;
        var probed = new ConcurrentQueue<string>();
        var starts = new List<AppSettings>();
        var ct = TestContext.Current.CancellationToken;
        try
        {
            SubscriptionFetcher.Http = new FakeHttpClient().Setup(feed.Url, "", statusCode: 503);
            vm.CategoryProbe = async (row, _, token) =>
            {
                probed.Enqueue(row.Server);
                if (row.Server == working.Server)
                    return new DeepVerifyResult(true, 22, null, null);
                await Task.Delay(Timeout.Infinite, token);
                return DeepVerifyResult.Failed("unreachable");
            };
            vm.SimpleTunnelStart = (snapshot, _, _) =>
            {
                starts.Add(snapshot);
                return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
            };

            await vm.SmpToggleConnectCommand.ExecuteAsync(null).WaitAsync(ct);

            var started = Assert.Single(starts);
            Assert.True(vm.IsConnected);
            Assert.Equal(working.Name, started.App.ActiveSubscriptionServer);
            Assert.Contains(working.Server, probed);
            Assert.Equal(22, vm.AutoPickResult?.LatencyMs);
        }
        finally
        {
            SubscriptionFetcher.Http = oldHttp;
        }
    }

    [AvaloniaFact]
    public async Task AdvancedAutoPickFailureUpdatesStatusAndHomeClearsFailedHintAfterConnect()
    {
        var first = Entry("First", "first.invalid");
        var second = Entry("Second", "second.invalid");
        var feed = new SubscriptionEntry
        {
            Url = "https://feed.invalid/status-sync", Servers = [first, second],
            LastRefreshedAt = DateTimeOffset.UtcNow,
        };
        var settings = new AppSettings();
        settings.App.UiMode = "simple";
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        settings.App.SubscriptionPreference = new()
        {
            Automatic = true, FeedId = feed.Id, RowKey = SubscriptionEntry.RowKey(first),
        };
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        using var view = new OpenPage(vm, 360);
        var window = Assert.IsType<Window>(TopLevel.GetTopLevel(view.Page));
        var oldHttp = SubscriptionFetcher.Http;
        var ct = TestContext.Current.CancellationToken;
        try
        {
            SubscriptionFetcher.Http = new FakeHttpClient().Setup(feed.Url, "", statusCode: 503);
            vm.CategoryProbe = (_, _, _) => Task.FromResult(DeepVerifyResult.Failed("fixture unreachable"));
            vm.SimpleTunnelStart = (_, _, _) => Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));

            // 1. Advanced Connect failure updates StatusText instead of sticking on "Finding a working server...".
            vm.ToggleUiModeCommand.Execute(null);
            Assert.False(vm.IsSimpleMode);
            await vm.ToggleConnectionCommand.ExecuteAsync(null).WaitAsync(ct);
            Assert.False(vm.IsConnected);
            Assert.Equal(Strings.SmpAutoPickFailed, vm.StatusText);
            Assert.Equal(Strings.SmpAutoPickFailed, vm.SmpErrorText);

            // 2. Home Auto-select button failure clears once Connect succeeds with a working server.
            vm.ToggleUiModeCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var autoPick = FindOnPage<Button>(view.Page, "AutoPickServer")!;
            var detail = FindOnPage<TextBlock>(view.Page, "AutoPickDetail")!;
            Click(window, autoPick);
            await WaitForAutoPickToFinish(autoPick);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(Strings.SmpAutoPickFailed, detail.Text);

            vm.CategoryProbe = (row, _, _) => Task.FromResult(row.Server == second.Server
                ? new DeepVerifyResult(true, 19, null, null)
                : DeepVerifyResult.Failed("fixture unreachable"));
            await vm.SmpToggleConnectCommand.ExecuteAsync(null).WaitAsync(ct);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.IsConnected);
            Assert.Equal(Strings.SmpAutoPickWinner(second.Name), detail.Text);

            // 3. Removing the previously auto-picked row on reload still resolves an eligible server on Home.
            var rotated = store.Load(AppPaths.ConfigYamlPath);
            rotated.App.Subscriptions[0].Servers.RemoveAll(row => row.Server == second.Server);
            store.Save(rotated, AppPaths.ConfigYamlPath);
            using var reloaded = CreateVm(store);
            Assert.True(reloaded.AutoPickSelected);
            Assert.Equal(first.Name, reloaded.SelectedSubscriptionServer?.Name);
            Assert.NotEqual(Strings.SmpSelectionUnavailableTitle, reloaded.SmpConfigName);
        }
        finally
        {
            SubscriptionFetcher.Http = oldHttp;
        }
    }

    [AvaloniaFact]
    public async Task HomeAutoPersistsOfflineAndAcceptsOnlyCurrentAutomaticReplacement()
    {
        var first = Entry("Same", "first.invalid");
        var second = Entry("Same", "second.invalid");
        var feed = new SubscriptionEntry { Url = "https://feed.invalid/auto", Servers = [first, second] };
        var settings = new AppSettings();
        settings.App.UiMode = "simple";
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        vm.ConfirmSimpleServer(vm.SubscriptionServers[0]);
        vm.SimpleTunnelStart = (_, _, _) => throw new InvalidOperationException("No verified candidates");
        await vm.ConnectAutomaticallyAsync();
        Assert.False(vm.IsConnected);
        Assert.Equal(Strings.SmpAutoPickFailed, vm.SmpErrorText);
        Assert.True(vm.AutoPickSelected);
        var selected = store.Load(AppPaths.ConfigYamlPath);
        var previous = Assert.IsType<SubscriptionServerPreference>(selected.App.SubscriptionPreference);
        Assert.True(previous.IsAutomatic());

        selected = VpnEngine.CopySessionSettings(selected);
        selected.App.SubscriptionPreference = previous with { RowKey = SubscriptionEntry.RowKey(second) };
        VlessServersResolver.Resolve(selected);
        var next = Generate(selected);
        Engine(vm).CommitTunnelInfo(next);
        vm.IsConnected = true;
        vm.PublishAutomaticExit(next, previous);
        Assert.Equal(second.Server, vm.SelectedSubscriptionServer?.SourceEntry.Server);
        Assert.Equal(SubscriptionEntry.RowKey(second), store.Load(AppPaths.ConfigYamlPath).App.SubscriptionPreference?.RowKey);

        vm.ConfirmSimpleServer(vm.SubscriptionServers[0]);
        vm.PublishAutomaticExit(next, previous);
        Assert.False(vm.AutoPickSelected);
        Assert.Equal(first.Server, vm.SelectedSubscriptionServer?.SourceEntry.Server);
        Assert.True(store.Load(AppPaths.ConfigYamlPath).App.SubscriptionPreference?.IsManualPin());
    }

    [AvaloniaFact]
    public async Task HomeAutoPickConnectsOnceEvenWhenManualListCloses()
    {
        var initial = Entry("Initial", "initial.invalid");
        var alternative = Entry("Alternative", "alternative.invalid");
        var settings = new AppSettings();
        settings.App.UiMode = "simple";
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [new() { Url = "https://feed.invalid/collapse", Servers = [initial, alternative] }];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.CategoryProbe = async (_, _, token) =>
        {
            using var reg = token.Register(() => canceled.TrySetResult());
            started.TrySetResult();
            await release.Task;
            return new DeepVerifyResult(true, 20, null, null);
        };
        var launches = new List<string>();
        vm.SimpleTunnelStart = (snapshot, _, _) =>
        {
            launches.Add(Generate(snapshot).Server.Address);
            return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
        };
        using var view = new OpenPage(vm, 380);
        var window = Assert.IsType<Window>(TopLevel.GetTopLevel(view.Page));
        try
        {
            Dispatcher.UIThread.RunJobs();
            var header = view.Page.FindControl<ToggleButton>("SimpleChangeServer")!;
            var autoPick = FindOnPage<Button>(view.Page, "AutoPickServer")!;
            var before = store.SaveCount;
            Click(window, header);
            Assert.True(Shown(FindOnPage<ItemsControl>(view.Page, "SimpleServerGroups")!));
            Click(window, autoPick);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Click(window, header);
            Assert.False(Shown(FindOnPage<ItemsControl>(view.Page, "SimpleServerGroups")!));
            Assert.True(Shown(autoPick));
            Assert.False(canceled.Task.IsCompleted);
            Assert.True(vm.AutoPickSelected);
            Assert.True(store.SaveCount > before);
            Assert.True(store.Load(AppPaths.ConfigYamlPath).App.SubscriptionPreference?.IsAutomatic());
            Assert.True(vm.CanCancelSimpleConnect);
            Assert.False(autoPick.IsEnabled);
            release.TrySetResult();
            await WaitForAutoPickToFinish(autoPick);
            Assert.True(vm.IsConnected);
            Assert.Equal(initial.Server, Assert.Single(launches));

            vm.IsConnected = false;
            vm.CategoryProbe = (row, _, _) => row.Server == initial.Server
                ? throw new IOException("failed endpoint")
                : Task.FromResult(new DeepVerifyResult(true, 15, null, null));
            Dispatcher.UIThread.RunJobs();
            Click(window, autoPick);
            await WaitForAutoPickToFinish(autoPick);
            Assert.True(vm.IsConnected);
            Assert.Equal(new[] { initial.Server, alternative.Server }, launches);
            using var reloaded = CreateVm(store);
            Assert.True(reloaded.AutoPickSelected);
            Assert.Equal(alternative.Name, reloaded.SelectedSubscriptionServer?.Name);
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExpandedSubscriptionRowsUseTheHostsWheelScroll(bool advanced)
    {
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        var rows = Enumerable.Range(1, 24).Select(i => Entry($"Test {i}", $"node-{i}.invalid")).ToList();
        var dnstt = Entry("Test backup", "backup.invalid");
        dnstt.Protocol = "dnstt";
        rows.Add(dnstt);
        settings.App.Subscriptions = [new() { Url = "https://feed.invalid/scroll", Servers = rows }];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        UserControl page = advanced ? new SubscribePage() : new SimplePage();
        page.DataContext = vm;
        var window = new Window { Content = page, Width = 360, Height = 680 };
        window.Show();
        try
        {
            if (advanced) vm.ToggleUiModeCommand.Execute(null);
            else vm.OpenConfigPickerCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            var viewport = page.FindControl<ScrollViewer>(advanced ? "ServerPickerViewport" : "SimpleContentScroll")!;
            var groups = FindOnPage<ItemsControl>(page, "SimpleServerGroups")!;
            var emergency = Assert.Single(groups.Items.Cast<SimpleServerGroup>(), group => group.Category == ProtocolGroup.Emergency);
            Assert.Equal("dnstt", emergency.Protocols);

            var list = Assert.Single(groups.GetVisualDescendants().OfType<ServerPickerListBox>(), Shown);
            Assert.Equal(24, list.Items.Count);
            Assert.True(viewport.Extent.Height > viewport.Viewport.Height);
            var initial = vm.SelectedSubscriptionServer;
            var saved = store.SaveCount;
            var first = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
            var point = first.TranslatePoint(new Point(first.Bounds.Width / 2, first.Bounds.Height / 2), window)!.Value;
            var previousOffset = viewport.Offset.Y;
            window.MouseWheel(point, new Vector(0, -1));
            Assert.True(viewport.Offset.Y > previousOffset);

            var lastIndex = list.Items.Count - 1;
            list.ScrollIntoView(lastIndex);
            Dispatcher.UIThread.RunJobs();
            var last = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(lastIndex));
            var lastPosition = last.TranslatePoint(new Point(0, last.Bounds.Height / 2), viewport)!.Value;
            Assert.InRange(lastPosition.Y, 0, viewport.Viewport.Height);
            Assert.Same(initial, vm.SelectedSubscriptionServer);
            Assert.Equal(saved, store.SaveCount);
            Capture(window, $"simple-picker-scroll-{(advanced ? "advanced" : "simple")}-360");
        }
        finally { window.Close(); }
    }

    private static void Click(Window window, Control control)
    {
        var center = new Point(control.Bounds.Width / 2, control.Bounds.Height / 2);
        Click(window, control.TranslatePoint(center, window)!.Value);
    }

    private static Rect BoundsIn(Control control, Visual relativeTo)
        => new(control.TranslatePoint(default, relativeTo)!.Value, control.Bounds.Size);

    private static void AssertAutoPickTextFits(Button button, TextBlock detail)
    {
        var viewport = button.GetVisualAncestors().OfType<ScrollContentPresenter>().First();
        var row = BoundsIn(button, viewport);
        Assert.InRange(row.Left, -1, viewport.Bounds.Width);
        Assert.InRange(row.Right, 1, viewport.Bounds.Width + 1);

        var bounds = BoundsIn(detail, button);
        Assert.InRange(bounds.Right, 1, button.Bounds.Width + 1);
        Assert.InRange(bounds.Bottom, 1, button.Bounds.Height + 1);
        Assert.InRange(detail.TextLayout.Width, 1, detail.Bounds.Width + 1);
        Assert.InRange(detail.TextLayout.Height, 1, detail.Bounds.Height + 1);
    }

    private static async Task WaitForAutoPickToFinish(Button button)
    {
        if (button.IsEnabled) return;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == Button.IsEnabledProperty && button.IsEnabled) finished.TrySetResult();
        }
        button.PropertyChanged += OnPropertyChanged;
        try { await finished.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken); }
        finally { button.PropertyChanged -= OnPropertyChanged; }
    }

    private static void Click(Window window, Point point)
    {
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void PressKey(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Capture(TopLevel window, string name)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var bitmap = window.CaptureRenderedFrame();
        Assert.NotNull(bitmap);
        bitmap.Save(Path.Combine(ScreenshotHelper.ScreenshotsDir, $"{name}.png"), PngBitmapEncoderOptions.Default);
    }

    private static bool Shown(Control control) => control.IsAttachedToVisualTree() && control.IsEffectivelyVisible;

    private static T? FindOnPage<T>(UserControl page, string name) where T : Control =>
        page.FindControl<T>(name) ??
        page.FindControl<SubscriptionServerPicker>(page is SimplePage ? "SimplePicker" : "AdvancedPicker")?.FindControl<T>(name) ??
        page.FindControl<SubscriptionLinkEditor>(page is SimplePage ? "SimpleLink" : "AdvancedLink")?.FindControl<T>(name);

    private static void PressPickerKey(InputElement item, Key key) => item.RaiseEvent(new KeyEventArgs
    {
        Source = item,
        RoutedEvent = InputElement.KeyDownEvent,
        Key = key
    });

    private static void Toggle(UserControl page, string name, bool open)
    {
        var button = FindOnPage<ToggleButton>(page, name)!;
        button.IsChecked = open;
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaTheory]
    [InlineData("generated", true)]
    [InlineData("subscribe", false)]
    public void AutoGroupChangesTheOpenCardAndRejectsOldTags(string mode, bool autoSelect)
    {
        var first = Entry("same", "one.invalid");
        var second = Entry("same", autoSelect ? "two.invalid" : "one.invalid", 8443);
        var settings = new AppSettings();
        settings.App.ConfigMode = mode;
        settings.Vless.AutoSelectBestServer = autoSelect;
        settings.Vless.ActiveServer = first.Name;
        if (mode == "subscribe") settings.App.Subscriptions = [new() { Servers = [first, second] }];
        else settings.Vless.Servers = [first, second];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        using var view = new OpenPage(vm);
        var page = view.Page;
        var submission = VpnEngine.CopySessionSettings(settings);
        var accepted = Generate(submission);
        submission.Vless.Servers.Clear();
        submission.App.Subscriptions.Clear();
        submission.App.RoutingMode = "full";
        Assert.Equal("split", accepted.RoutingMode);
        var engine = Engine(vm);
        engine.CommitTunnelInfo(accepted);
        vm.IsConnected = true;
        vm.AutoSelectBestServer = !autoSelect;
        vm.HasPendingAppChanges = true;
        Assert.True(accepted.UsesAutoGroup);
        Assert.Equal(mode == "subscribe" ? 2 : 0, accepted.SubscriptionServerCount);
        Assert.Null(accepted.FindMember("another-session"));

        vm.ObserveAutoMember(accepted, "vless-same");
        Assert.Equal(first.Port, vm.SmpConfigServer?.Port);
        Assert.True(vm.SmpConfigServer!.IsActive);
        vm.ObserveAutoMember(accepted, "vless-same-2");
        Assert.Equal(second.Port, vm.SmpConfigServer?.Port);
        Assert.True(vm.SmpConfigServer!.IsActive);
        Assert.Equal("same", BoundText(page, "ConfigName"));
        Assert.Contains(second.Server, BoundText(page, "ConnectionDetails"));

        vm.ObserveAutoMember(accepted, null);
        Assert.Null(vm.SmpConfigServer);
        Assert.DoesNotContain(second.Server, BoundText(page, "ConnectionDetails"));

        vm.ObserveAutoMember(accepted, "vless-same-2");
        Assert.True(vm.SmpConfigServer!.IsActive);
        // An Apply that narrows the same pool to one row keeps IsConnected true.
        var replacement = VpnEngine.CopySessionSettings(settings);
        if (mode == "subscribe") replacement.App.Subscriptions[0].Servers.RemoveAt(1);
        else replacement.Vless.Servers.RemoveAt(1);
        engine.CommitTunnelInfo(Generate(replacement));
        ReportStatus(engine, "Applied (restart, PID 42)");
        vm.ObserveAutoMember(accepted, "vless-same-2");
        var rows = mode == "subscribe" ? vm.SubscriptionServers : vm.Servers;
        Assert.Equal(first.Port, Assert.Single(rows, row => row.IsActive).Port);
        Assert.Contains(first.Server, BoundText(page, "ConnectionDetails"));

        vm.IsConnecting = true;
        ReportStatus(engine, "Stopped");
        vm.IsConnected = false;
        vm.IsConnecting = false;
        Assert.DoesNotContain(rows, row => row.IsActive);
    }

    [AvaloniaFact]
    public void SingleProxyKeepsItsProtocolWhenTwoRowsShareAnEndpoint()
    {
        var first = Entry("vless", "shared.invalid");
        var selected = Entry("hy2", "shared.invalid");
        selected.Protocol = "hysteria2";
        selected.Password = "fixture";
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.ActiveSubscriptionServer = selected.Name;
        settings.App.Subscriptions = [new() { Servers = [first, selected] }];
        settings.Vless.AutoSelectBestServer = true;
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        using var view = new OpenPage(vm);
        var page = view.Page;
        var tunnel = Generate(settings);
        Assert.False(tunnel.UsesAutoGroup);
        Assert.Equal("hy2", tunnel.Server.Name);
        Engine(vm).CommitTunnelInfo(tunnel);
        vm.IsConnected = true;
        Assert.Equal("hy2", BoundText(page, "ConfigName"));
        var disc = page.FindControl<ProtocolDisc>("ConfigProtocol")!;
        Assert.True(disc.IsEffectivelyVisible);
        Assert.Equal(ProtocolGroup.GamesVoice, disc.Group);
        Assert.Equal("hy2", Assert.Single(vm.SubscriptionServers, row => row.IsActive).Name);

        // A subsequently detected service owns a different process, even if a local snapshot exists.
        vm.SyncConnectedWithVpnRuntime(vpnRunning: true);
        Assert.Equal(Strings.SmpStatusConnectedNoDetails, vm.StatusText);
        Assert.Equal(Strings.SmpStatusConnectedNoDetails, BoundText(page, "ConnectionDetails"));
        Assert.Equal(Strings.SmpModeUnknown, BoundText(page, "ActiveMode"));
        Assert.Equal(Strings.SmpStatusConnectedNoDetails, BoundText(page, "ConfigName"));
        Assert.False(disc.IsEffectivelyVisible);
        Assert.Null(vm.SmpConfigServer);
        Assert.Empty(vm.SimpleActiveOutboundLine);
        Assert.DoesNotContain(vm.SubscriptionServers, row => row.IsActive);
    }

    [AvaloniaTheory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task RetainedTunnelOffersOnlyAvailableRecoveryActions(bool simple, bool hasAlternative)
    {
        var selected = Entry("primary", "primary.invalid");
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.ActiveSubscriptionServer = selected.Name;
        settings.App.Subscriptions = [new() { Url = "https://feed.invalid/recovery", Servers = hasAlternative
            ? [selected, Entry("backup", "backup.invalid")] : [selected] }];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        vm.IsSimpleMode = simple;
        if (!simple) vm.SelectedTabIndex = 2;
        var tunnel = Generate(settings);
        Engine(vm).CommitTunnelInfo(tunnel);
        vm.IsConnected = true;
        bool stillFails = true;
        var check = new RetainedExitCheck(tunnel, () => true, CancellationToken.None,
            _ => Task.FromResult(new ProbeResult(stillFails, "fixture private detail", 0)));
        vm.ReceiveExitCheck(check);
        Assert.True(vm.ShowExitRecovery);
        Assert.Equal(Strings.SmpCtaDisconnect, vm.SimpleCtaText);
        Assert.DoesNotContain("fixture", vm.ExitRecoveryText);
        Assert.True(vm.SmpHeroIsWarn);
        Assert.False(vm.SmpHeroIsOn);
        Assert.Equal(hasAlternative, vm.ShowExitPicker);
        var selectedRow = vm.SelectedSubscriptionServer;
        if (hasAlternative)
        {
            vm.ChooseExitServerCommand.Execute(null);
            Assert.Same(selectedRow, vm.SelectedSubscriptionServer);
            if (simple) Assert.True(vm.SmpFormExpanded);
            else Assert.Equal(1, vm.SelectedTabIndex);
        }
        await vm.RetryExitCheckCommand.ExecuteAsync(null);
        Assert.True(vm.ShowExitRecovery);
        stillFails = false;
        await vm.RetryExitCheckCommand.ExecuteAsync(null);
        Assert.False(vm.ShowExitRecovery);
        Assert.True(vm.IsConnected);
        Assert.True(vm.SmpHeroIsOn);
        Assert.Same(tunnel, Engine(vm).AcceptedTunnel);
    }

    [AvaloniaTheory]
    [InlineData("subscribe", true, true)]
    [InlineData("subscribe", false, false)]
    [InlineData("generated", true, false)]
    [InlineData("custom", true, false)]
    public void PickerWithUnattributedSourceRequiresSubscriptionIntentAndTwoChoices(string requestedMode,
        bool secondChoice, bool expectPicker)
    {
        var first = Entry("primary", "primary.invalid");
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [new() { Url = "https://feed.invalid/picker", Servers = secondChoice
            ? [first, Entry("other", "other.invalid")] : [first] }];
        var accepted = new AppSettings();
        accepted.App.ConfigMode = requestedMode;
        accepted.App.Subscriptions = settings.App.Subscriptions;
        var detached = secondChoice ? Entry(first.Name, first.Server) : Entry("retired", "retired.invalid");
        var tunnel = new AcceptedTunnelInfo(accepted, "{}", detached.Server, null,
            new Dictionary<string, VlessServerEntry> { ["proxy"] = detached });
        Assert.Null(tunnel.Server.FeedId);
        Assert.Equal(requestedMode == "custom" ? "custom" : "generated", tunnel.ConfigMode);
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        Engine(vm).CommitTunnelInfo(tunnel);
        vm.IsConnected = true;
        vm.ReceiveExitCheck(new RetainedExitCheck(tunnel, () => true, CancellationToken.None, _ => throw new InvalidOperationException()));
        Assert.True(vm.ShowExitRecovery);
        Assert.Equal(expectPicker, vm.ShowExitPicker);
    }

    [AvaloniaFact]
    public async Task DisposingTheWindowCancelsAnInFlightRetryIndependentlyOfTheTunnel()
    {
        using var vm = CreateVm(new InMemorySettingsStore());
        var tunnel = new AcceptedTunnelInfo(new AppSettings(), "{}", "", null, new Dictionary<string, VlessServerEntry>());
        Engine(vm).CommitTunnelInfo(tunnel);
        vm.IsConnected = true;
        var pending = new TaskCompletionSource<ProbeResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken request = default;
        vm.ReceiveExitCheck(new RetainedExitCheck(tunnel, () => true, CancellationToken.None, token =>
        {
            request = token;
            return pending.Task.WaitAsync(token);
        }));
        var retry = vm.RetryExitCheckCommand.ExecuteAsync(null);
        Assert.True(request.CanBeCanceled);
        vm.Dispose();
        Assert.True(request.IsCancellationRequested);
        await retry.WaitAsync(TestContext.Current.CancellationToken);
        Assert.False(vm.ShowExitRecovery);
    }

    [AvaloniaFact]
    public async Task StaleRetryCannotClearNewWarningOrProbeAServiceTunnel()
    {
        var settings = new AppSettings();
        var oldTunnel = new AcceptedTunnelInfo(settings, "{}", "", null, new Dictionary<string, VlessServerEntry>());
        var newTunnel = new AcceptedTunnelInfo(settings, "{}", "", null, new Dictionary<string, VlessServerEntry>());
        using var vm = CreateVm(new InMemorySettingsStore());
        var engine = Engine(vm);
        var response = new TaskCompletionSource<ProbeResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.CommitTunnelInfo(oldTunnel);
        vm.IsConnected = true;
        var oldCheck = new RetainedExitCheck(oldTunnel, () => ReferenceEquals(engine.AcceptedTunnel, oldTunnel),
            CancellationToken.None, _ => response.Task);
        vm.ReceiveExitCheck(oldCheck);
        var retry = vm.RetryExitCheckCommand.ExecuteAsync(null);
        int newRequests = 0;
        engine.CommitTunnelInfo(newTunnel);
        var newCheck = new RetainedExitCheck(newTunnel, () => true, CancellationToken.None, _ =>
        {
            newRequests++;
            return Task.FromResult(new ProbeResult(false, null, 1));
        });
        vm.ReceiveExitCheck(newCheck);
        vm.ReceiveExitCheck(oldCheck);
        response.SetResult(new ProbeResult(false, null, 1));
        await retry.WaitAsync(TestContext.Current.CancellationToken);
        Assert.True(vm.ShowExitRecovery);
        vm.SyncConnectedWithVpnRuntime(vpnRunning: true);
        vm.ReceiveExitCheck(newCheck);
        Assert.False(vm.ShowExitRecovery);
        await vm.RetryExitCheckCommand.ExecuteAsync(null);
        Assert.Equal(0, newRequests);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void SharedWindowShowsAndClearsExitNoticeInBothModes(bool simple)
    {
        using var vm = CreateVm(new InMemorySettingsStore());
        vm.IsSimpleMode = simple;
        var window = new VPNRouter.App.Views.MainWindow { DataContext = vm, Width = 380, Height = 640 };
        try
        {
            window.Show();
            var notice = window.FindControl<Border>("ExitRecoveryNotice")!;
            var tunnel = new AcceptedTunnelInfo(new AppSettings(), "{}", "", null, new Dictionary<string, VlessServerEntry>());
            Engine(vm).CommitTunnelInfo(tunnel);
            vm.IsConnected = true;
            using var lifetime = new CancellationTokenSource();
            var check = new RetainedExitCheck(tunnel, () => true, lifetime.Token, _ => throw new InvalidOperationException());
            vm.ReceiveExitCheck(check);
            Dispatcher.UIThread.RunJobs();
            Assert.True(notice.IsEffectivelyVisible);
            Assert.Contains(notice.GetVisualDescendants().OfType<Button>(), button => button.IsEffectivelyVisible &&
                ReferenceEquals(button.Command, vm.RetryExitCheckCommand));
            Assert.DoesNotContain(notice.GetVisualDescendants().OfType<Button>(), button => button.IsEffectivelyVisible &&
                ReferenceEquals(button.Command, vm.ChooseExitServerCommand));
            vm.IsConnected = false;
            lifetime.Cancel();
            vm.ReceiveExitCheck(check);
            Dispatcher.UIThread.RunJobs();
            Assert.False(notice.IsEffectivelyVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task HomeAutoConnectTriesAnotherProtocolAtTheSameHostAndPort()
    {
        var tcp = Entry("TCP 443", "shared.invalid");
        var mirrored = Entry("Mirrored TCP 443", "SHARED.invalid");
        var udp = new VlessServerEntry
        {
            Name = "UDP 443",
            Server = "shared.invalid",
            Port = 443,
            Protocol = "hysteria2",
            Password = "fixture-password",
        };
        var unreachable = Entry("Unreachable", "unreachable.invalid");
        var feed = new SubscriptionEntry
        {
            Url = "https://feed.invalid/same-host", Servers = [tcp, mirrored, udp, unreachable],
            LastRefreshedAt = DateTimeOffset.UtcNow,
        };
        var settings = new AppSettings();
        settings.App.UiMode = "simple";
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        settings.App.SubscriptionPreference = new()
        {
            Automatic = true, FeedId = feed.Id, RowKey = SubscriptionEntry.RowKey(tcp),
        };
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        var oldHttp = SubscriptionFetcher.Http;
        var starts = new List<AppSettings>();
        var probes = new ConcurrentQueue<string>();
        try
        {
            SubscriptionFetcher.Http = new FakeHttpClient().Setup(feed.Url, "", statusCode: 503);
            vm.CategoryProbe = (row, _, _) =>
            {
                probes.Enqueue(row.Server);
                return Task.FromResult(row.Server == unreachable.Server
                    ? DeepVerifyResult.Failed("fixture unreachable")
                    : new DeepVerifyResult(true, 21, null, null));
            };
            vm.SimpleTunnelStart = (snapshot, _, _) =>
            {
                starts.Add(snapshot);
                return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.PhaseBTimeout));
            };

            await vm.SmpToggleConnectCommand.ExecuteAsync(null).WaitAsync(TestContext.Current.CancellationToken);

            Assert.Equal(2, starts.Count);
            Assert.Equal(tcp.Name, starts[0].App.ActiveSubscriptionServer);
            // A UDP Hysteria2 outbound at the same host and port is a different route: it is tried.
            Assert.Equal(udp.Name, starts[1].App.ActiveSubscriptionServer);
            Assert.Equal("hysteria2", starts[1].Vless.Servers.Single(row => row.Name == udp.Name).Protocol);
            // The mirrored row is the same outbound, so it is not probed again.
            Assert.DoesNotContain(mirrored.Server, probes);
            Assert.Equal(Strings.SmpAutoPickPoolExhausted, vm.SmpErrorText);
        }
        finally
        {
            SubscriptionFetcher.Http = oldHttp;
        }
    }

    [AvaloniaTheory]
    [InlineData(0, 1, "TCP", "UDP")]
    [InlineData(1, 3, "UDP", "TCP")]
    public async Task AutoPickRanksForPickerIntentAndRechecksWhenConnectIntentChanges(
        int pickerIntent, int connectIntent, string pickedName, string connectedName)
    {
        var tcp = Entry("TCP", "tcp.invalid");
        var udp = Entry("UDP", "udp.invalid");
        udp.Protocol = "hysteria2";
        udp.Password = "test-only";
        var feed = new SubscriptionEntry { Url = "https://feed.invalid/intent", Servers = [tcp, udp] };
        var settings = new AppSettings();
        settings.App.UiMode = "simple";
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        vm.AutoPickInterfaces = () => [];
        var oldHttp = SubscriptionFetcher.Http;
        var probes = new ConcurrentQueue<string>();
        var ct = TestContext.Current.CancellationToken;
        try
        {
            SubscriptionFetcher.Http = new FakeHttpClient().Setup(feed.Url, "", statusCode: 503);
            vm.CategoryProbe = (row, _, _) =>
            {
                probes.Enqueue(row.Name);
                return Task.FromResult(new DeepVerifyResult(true, row.Server == tcp.Server ? 20 : 90, null, null));
            };
            vm.ConnectionIntentIndex = pickerIntent;
            var picked = await vm.ConfirmVerifiedServerAsync(ct);
            Assert.Equal(pickedName, picked?.Row.Name);
            Assert.NotNull(vm.AutoPickResult);

            probes.Clear();
            vm.ConnectionIntentIndex = connectIntent;
            Assert.Null(vm.AutoPickResult);
            Assert.True(vm.AutoPickSelected);
            AppSettings? submitted = null;
            vm.SimpleTunnelStart = (snapshot, _, _) =>
            {
                submitted = snapshot;
                return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
            };

            await vm.SmpToggleConnectCommand.ExecuteAsync(null).WaitAsync(ct);

            Assert.True(vm.IsConnected);
            Assert.Equal(connectedName, Assert.IsType<AppSettings>(submitted).App.ActiveSubscriptionServer);
            Assert.Equal(connectedName, vm.AutoPickResult?.Row.Name);
            Assert.Equal(new[] { "TCP", "UDP" }, probes.Order(StringComparer.Ordinal));
        }
        finally
        {
            SubscriptionFetcher.Http = oldHttp;
        }
    }

    [AvaloniaTheory]
    [InlineData("owned-tun", false)]
    [InlineData("uplink-address", true)]
    [InlineData("uplink-gateway", true)]
    public async Task RankedConnectRetryReusesCompletedProbesOnlyOnTheSameUplink(string change, bool invalidate)
    {
        var servers = Enumerable.Range(1, 5)
            .Select(index => Entry($"Server {index}", $"ranked{index}.invalid")).ToArray();
        var feed = new SubscriptionEntry
        {
            Url = "https://feed.invalid/probe-reuse", Servers = servers.ToList(),
            LastRefreshedAt = DateTimeOffset.UtcNow,
        };
        var settings = new AppSettings();
        settings.Tun.InterfaceName = "VPNRouter-Test-TUN";
        settings.App.UiMode = "simple";
        settings.App.ConfigMode = "subscribe";
        settings.App.ConnectionIntent = "compatibility";
        settings.App.Subscriptions = [feed];
        settings.App.SubscriptionPreference = new()
        {
            Automatic = true, FeedId = feed.Id, RowKey = SubscriptionEntry.RowKey(servers[0]),
        };
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        var tunName = OperatingSystem.IsMacOS() ? "utun99" : settings.Tun.InterfaceName;
        var physicalAddress = "192.0.2.10/24";
        var physicalGateway = "192.0.2.1";
        var ownedTunPresent = false;
        var tunStateRead = false;
        IEnumerable<(string Name, Func<string> ReadState)> ReadInterfaces()
        {
            yield return ("uplink", () => $"{physicalAddress}|{physicalGateway}");
            if (ownedTunPresent)
            {
                yield return (tunName, () =>
                {
                    tunStateRead = true;
                    return "198.18.0.1/30";
                });
            }
        }
        vm.AutoPickInterfaces = ReadInterfaces;
        var oldHttp = SubscriptionFetcher.Http;
        var starts = new List<AppSettings>();
        var probes = new ConcurrentQueue<string>();
        var latency = servers
            .Select((server, index) => (server.Server, Ms: 60 - index * 5))
            .ToDictionary(pair => pair.Server, pair => pair.Ms, StringComparer.OrdinalIgnoreCase);
        try
        {
            SubscriptionFetcher.Http = new FakeHttpClient().Setup(feed.Url, "", statusCode: 503);
            vm.CategoryProbe = (row, _, _) =>
            {
                probes.Enqueue(row.Name);
                return Task.FromResult(new DeepVerifyResult(true, latency[row.Server], null, null));
            };
            vm.SimpleTunnelStart = (snapshot, _, _) =>
            {
                starts.Add(snapshot);
                if (starts.Count == 1)
                {
                    ownedTunPresent = true;
                    if (change == "uplink-address") physicalAddress = "192.0.2.11/24";
                    if (change == "uplink-gateway") physicalGateway = "192.0.2.254";
                    vm.ObserveAutoPickNetworkChange();
                }
                else if (starts.Count == 2)
                {
                    ownedTunPresent = false;
                    vm.ObserveAutoPickNetworkChange();
                }
                return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.PhaseBTimeout));
            };

            await vm.SmpToggleConnectCommand.ExecuteAsync(null).WaitAsync(TestContext.Current.CancellationToken);

            Assert.Equal(servers.Length, starts.Count);
            Assert.Equal(invalidate ? 2 * servers.Length - 1 : servers.Length, probes.Count);
            Assert.Equal(servers.Select(server => server.Name),
                probes.Distinct().OrderBy(name => name, StringComparer.Ordinal));
            Assert.False(tunStateRead);
            Assert.Equal(Strings.SmpAutoPickPoolExhausted, vm.SmpErrorText);
        }
        finally
        {
            SubscriptionFetcher.Http = oldHttp;
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NetworkChangeAfterVerifiedProbeBeforeLaunchAdmissionReportsInterruption(
        bool cachedMeasurement)
    {
        var first = Entry("First", "first.invalid");
        var alternative = Entry("Alternative", "alternative.invalid");
        var feed = new SubscriptionEntry
        {
            Url = "https://feed.invalid/stale-launch", Servers = [first, alternative],
            LastRefreshedAt = DateTimeOffset.UtcNow,
        };
        var settings = new AppSettings();
        settings.App.UiMode = "simple";
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        settings.App.SubscriptionPreference = new()
        {
            Automatic = true, FeedId = feed.Id, RowKey = SubscriptionEntry.RowKey(first),
        };
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        var oldHttp = SubscriptionFetcher.Http;
        var starts = 0;
        try
        {
            SubscriptionFetcher.Http = new FakeHttpClient().Setup(feed.Url, "", statusCode: 503);
            vm.CategoryProbe = (row, _, _) => Task.FromResult(row.Server == first.Server
                ? new DeepVerifyResult(true, 20, null, null)
                : DeepVerifyResult.Failed("fixture unreachable"));
            if (cachedMeasurement)
            {
                Assert.NotNull(await vm.ConfirmVerifiedServerAsync(TestContext.Current.CancellationToken));
                Assert.True(vm.AutoPickSelected);
            }
            vm.SimpleTunnelStart = (_, _, _) =>
            {
                starts++;
                // The network changes while the guarded startup is still awaiting cold start.
                vm.InvalidateAutoPickNetwork();
                // This is what the engine's final launch admission asks before it spawns.
                Assert.NotNull(vm.PendingVerifiedLaunch);
                Assert.False(vm.PendingVerifiedLaunch!.IsCurrent());
                throw new TunnelLaunchRejectedException();
            };

            await vm.SmpToggleConnectCommand.ExecuteAsync(null).WaitAsync(TestContext.Current.CancellationToken);

            Assert.Equal(1, starts);
            Assert.False(vm.IsConnected);
            Assert.False(vm.IsConnecting);
            Assert.Equal(Strings.SmpAutoPickInterrupted, vm.SmpErrorText);
            Assert.Equal(Strings.SmpAutoPickInterrupted, vm.StatusText);
            Assert.Null(vm.PendingVerifiedLaunch);
        }
        finally
        {
            SubscriptionFetcher.Http = oldHttp;
        }
    }

    [AvaloniaFact]
    public async Task GeneralConnectRetryReusesAlreadyVerifiedProbeWithoutExtraProbes()
    {
        var preferred = Entry("Preferred Dead", "dead.invalid");
        var firstWinner = Entry("First Winner", "winner1.invalid");
        var secondWinner = Entry("Second Winner", "winner2.invalid");
        var untouched = Entry("Untouched Tail", "tail.invalid");
        var feed = new SubscriptionEntry
        {
            Url = "https://feed.invalid/general-reuse",
            Servers = [preferred, firstWinner, secondWinner, untouched],
            LastRefreshedAt = DateTimeOffset.UtcNow,
        };
        var settings = new AppSettings();
        settings.App.UiMode = "simple";
        settings.App.ConfigMode = "subscribe";
        settings.App.ConnectionIntent = "general";
        settings.App.Subscriptions = [feed];
        settings.App.SubscriptionPreference = new()
        {
            Automatic = true, FeedId = feed.Id, RowKey = SubscriptionEntry.RowKey(preferred),
        };
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        var oldHttp = SubscriptionFetcher.Http;
        var starts = new List<string>();
        var probed = new ConcurrentQueue<string>();
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePair = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ct = TestContext.Current.CancellationToken;
        try
        {
            SubscriptionFetcher.Http = new FakeHttpClient().Setup(feed.Url, "", statusCode: 503);
            vm.CategoryProbe = async (row, _, _) =>
            {
                probed.Enqueue(row.Name);
                if (row.Server == preferred.Server)
                    return DeepVerifyResult.Failed("preferred dead");
                if (row.Server == firstWinner.Server)
                {
                    firstEntered.TrySetResult();
                    if (secondEntered.Task.IsCompleted) releasePair.TrySetResult();
                    await releasePair.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                    return new DeepVerifyResult(true, 15, null, null);
                }
                if (row.Server == secondWinner.Server)
                {
                    secondEntered.TrySetResult();
                    if (firstEntered.Task.IsCompleted) releasePair.TrySetResult();
                    await releasePair.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                    return new DeepVerifyResult(true, 25, null, null);
                }
                return new DeepVerifyResult(true, 40, null, null);
            };
            vm.SimpleTunnelStart = (snapshot, _, _) =>
            {
                var name = snapshot.App.ActiveSubscriptionServer ?? string.Empty;
                starts.Add(name);
                return Task.FromResult((Task.CompletedTask,
                    name == firstWinner.Name ? TwoPhaseStartOutcome.PhaseBTimeout : TwoPhaseStartOutcome.Connected));
            };

            await vm.SmpToggleConnectCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10), ct);

            Assert.True(vm.IsConnected);
            Assert.Equal([firstWinner.Name, secondWinner.Name], starts);
            // Retry #2 must immediately reuse secondWinner's completed verdict without probing untouched tail servers.
            Assert.DoesNotContain(untouched.Name, probed);
        }
        finally
        {
            SubscriptionFetcher.Http = oldHttp;
        }
    }

    [AvaloniaFact]
    public async Task SimpleConnectCancelStopsLongPoolScanAndReturnsIdleCleanly()
    {
        var first = Entry("Slow 1", "slow1.invalid");
        var second = Entry("Slow 2", "slow2.invalid");
        var feed = new SubscriptionEntry
        {
            Url = "https://feed.invalid/cancel-scan",
            Servers = [first, second],
            LastRefreshedAt = DateTimeOffset.UtcNow,
        };
        var settings = new AppSettings();
        settings.App.UiMode = "simple";
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        settings.App.SubscriptionPreference = new()
        {
            Automatic = true, FeedId = feed.Id, RowKey = SubscriptionEntry.RowKey(first),
        };
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = CreateVm(store);
        using var view = new OpenPage(vm, width: 360);
        var window = Assert.IsType<Window>(TopLevel.GetTopLevel(view.Page));
        var oldHttp = SubscriptionFetcher.Http;
        var probeEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var starts = 0;
        var ct = TestContext.Current.CancellationToken;
        try
        {
            SubscriptionFetcher.Http = new FakeHttpClient().Setup(feed.Url, "", statusCode: 503);
            vm.CategoryProbe = async (_, _, token) =>
            {
                probeEntered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return DeepVerifyResult.Failed("unreachable");
            };
            vm.SimpleTunnelStart = (_, _, _) =>
            {
                starts++;
                return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
            };

            var connectTask = vm.SmpToggleConnectCommand.ExecuteAsync(null);
            await probeEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            Dispatcher.UIThread.RunJobs();

            Assert.True(vm.SimpleCtaIsConnecting);
            Assert.True(vm.CanCancelSimpleConnect);
            Assert.Equal(Strings.SmpCtaCancel, vm.SmpWaitCtaText);
            var cancelButton = Assert.Single(view.Page.GetVisualDescendants().OfType<Button>(),
                button => Shown(button) && ReferenceEquals(button.Command, vm.CancelSimpleConnectCommand));
            Assert.True(cancelButton.IsEnabled);

            Click(window, cancelButton);
            await connectTask.WaitAsync(TimeSpan.FromSeconds(5), ct);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(0, starts);
            Assert.False(vm.IsConnected);
            Assert.False(vm.IsConnecting);
            Assert.False(vm.SimpleCtaIsConnecting);
            Assert.False(vm.CanCancelSimpleConnect);
            Assert.Equal(string.Empty, vm.SmpErrorText);
            Assert.Equal(Strings.NotConnected, vm.StatusText);
        }
        finally
        {
            SubscriptionFetcher.Http = oldHttp;
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SimpleConnectCommitsEitherCancelOrConnectedAfterTypedReadiness(bool cancelBeforeCommit)
    {
        var server = Entry("Fixture", "ready.invalid");
        var settings = new AppSettings();
        settings.App.UiMode = "simple";
        settings.Vless.Servers = [server];
        settings.Vless.ActiveServer = server.Name;
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var engineSession = new CancellationTokenSource();
        using var vm = CreateVm(store);
        var engine = Engine(vm);
        var sessionField = typeof(VpnEngine).GetField("_sessionCts", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var ready = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishStart = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var announcedConnected = false;
        var canCancelDuringCommit = false;
        vm.PropertyChanging += (_, args) =>
        {
            if (args.PropertyName != nameof(vm.IsConnected)) return;
            canCancelDuringCommit = vm.CanCancelSimpleConnect;
            vm.CancelSimpleConnectCommand.Execute(null);
        };
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(vm.IsConnected) || !vm.IsConnected) return;
            announcedConnected = true;
        };
        vm.SimpleTunnelStart = (_, token, _) =>
        {
            // Keep this session independent of the UI token so only engine teardown cancels it.
            sessionField.SetValue(engine, engineSession);
            ready.SetResult(token);
            return Task.FromResult((finishStart.Task, TwoPhaseStartOutcome.Connected));
        };

        var timeout = TimeSpan.FromSeconds(10);
        var ct = TestContext.Current.CancellationToken;
        var connect = vm.SmpToggleConnectCommand.ExecuteAsync(null);
        try
        {
            var startToken = await ready.Task.WaitAsync(timeout, ct);
            Assert.False(engineSession.IsCancellationRequested);
            Assert.False(vm.IsConnected);
            Assert.True(vm.CanCancelSimpleConnect);
            if (cancelBeforeCommit)
            {
                vm.CancelSimpleConnectCommand.Execute(null);
                Assert.True(startToken.IsCancellationRequested);
            }
            finishStart.SetResult();
            await connect.WaitAsync(timeout, ct);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(!cancelBeforeCommit, announcedConnected);
            Assert.Equal(!cancelBeforeCommit, vm.IsConnected);
            Assert.Equal(cancelBeforeCommit, startToken.IsCancellationRequested);
            Assert.Equal(cancelBeforeCommit, engineSession.IsCancellationRequested);
            Assert.False(canCancelDuringCommit);
            Assert.False(vm.CanCancelSimpleConnect);
            Assert.False(vm.SimpleCtaIsConnecting);
            if (cancelBeforeCommit)
            {
                Assert.False(engine.HasActiveTunnel);
                Assert.False(vm.SmpStopUnconfirmed);
                Assert.Equal(Strings.NotConnected, vm.StatusText);
                Assert.Empty(vm.SmpErrorText);
            }
        }
        finally
        {
            finishStart.TrySetResult();
        }
    }

    private static MainWindowViewModel CreateVm(InMemorySettingsStore store) => new(store)
    {
        CategoryProbe = (_, _, _) => Task.FromResult(DeepVerifyResult.Failed("no verified fixture")),
    };

    private static VpnEngine Engine(MainWindowViewModel vm) =>
        Assert.IsType<VpnEngine>(typeof(MainWindowViewModel)
            .GetField("_engine", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm));

    private static VlessServerEntry Entry(string name, string host, int port = 443) =>
        new() { Name = name, Server = host, Port = port, Security = "none", Uuid = "00000000-0000-4000-8000-000000000001" };

    private static AcceptedTunnelInfo Generate(AppSettings settings)
    {
        settings.App.BypassRussianTraffic = false;
        var sources = new Dictionary<string, VlessServerEntry>();
        var json = ConfigPipeline.Generate(new Profile { Name = "offline" }, [], settings, proxySources: sources);
        return new AcceptedTunnelInfo(settings, json, "", null, sources);
    }

    private sealed class OpenPage : IDisposable
    {
        public SimplePage Page { get; }
        private readonly Window _window;

        public OpenPage(MainWindowViewModel vm, int width = 520, ThemeVariant? theme = null, int height = 800)
        {
            Page = new SimplePage { DataContext = vm };
            _window = new Window { Content = Page, Width = width, Height = height };
            if (theme != null) _window.RequestedThemeVariant = theme;
            _window.Show();
        }

        public void Dispose() => _window.Close();

        public void Capture(string name) => SimpleConnectStatusTests.Capture(_window, name);
    }

    private static string BoundText(UserControl page, string name)
    {
        Dispatcher.UIThread.RunJobs();
        return FindOnPage<TextBlock>(page, name)!.Text!;
    }

    private static void ReportStatus(VpnEngine engine, string message)
    {
        typeof(VpnEngine).GetMethod("OnStatus", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(engine, [message]);
        Dispatcher.UIThread.RunJobs();
    }
}

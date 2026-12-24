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

    private static void Click(Window window, Control control)
    {
        var center = new Point(control.Bounds.Width / 2, control.Bounds.Height / 2);
        Click(window, control.TranslatePoint(center, window)!.Value);
    }

    private static void Click(Window window, Point point)
    {
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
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

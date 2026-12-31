using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Strings = VPNRouter.App.Localization.Strings;
using Avalonia.Headless.XUnit;
using VPNRouter.App.ViewModels;
using VPNRouter.App.Views;
using VPNRouter.App.Views.Pages;
using VPNRouter.Core.Models;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public partial class PageScreenshotTests
{
    private static MainWindowViewModel GetVm() =>
        new(new InMemorySettingsStore());

    private sealed class RestoreLanguage : IDisposable
    {
        private readonly string _previous = Strings.Lang;
        public void Dispose() => Strings.Lang = _previous;
    }

    private static void CaptureVisible(TopLevel window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        using var bitmap = window.CaptureRenderedFrame();
        Assert.NotNull(bitmap);
        bitmap.Save(Path.Combine(ScreenshotHelper.ScreenshotsDir, $"{name}.png"), PngBitmapEncoderOptions.Default);
    }

    [AvaloniaTheory]
    [InlineData(380)]
    [InlineData(520)]
    public void DesktopSimpleAndSubscription_NarrowAndDefault(int width)
    {
        using var restore = new RestoreLanguage();
        using var vm = GetVm();
        vm.SetLanguageRussianCommand.Execute(null);
        ScreenshotHelper.CapturePage(new SimplePage { DataContext = vm },
            $"simple-clean-{width}", width: width, height: 720, appBackground: true);
        vm.IsSimpleMode = false;
        vm.SelectedTabIndex = 1;
        var window = new MainWindow { DataContext = vm, Width = width, Height = 520 };
        window.Show();
        try
        {
            CaptureVisible(window, $"subscribe-compact-{width}");
            var page = Assert.Single(window.GetVisualDescendants().OfType<SubscribePage>());
            var controls = page.FindControl<ScrollViewer>("SubscriptionControls")!;
            var input = page.FindControl<TextBox>("NewSubscriptionUrl")!;
            Assert.True(input.IsEffectivelyVisible);
            AssertInside(controls, window);
            AssertInside(input, controls);
            AssertInside(page.FindControl<Button>("AddSubscriptionButton")!, controls);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(380, 520, "ru")]
    [InlineData(520, 820, "ru")]
    [InlineData(380, 520, "en")]
    public void AdvancedTabsAndPopulatedSubscriptionStayReachable(int width, int height, string language)
    {
        using var restore = new RestoreLanguage();
        var store = new InMemorySettingsStore();
        var feed = new SubscriptionEntry { Name = "Example" };
        for (int i = 0; i < 15; ++i)
            feed.Servers.Add(new VlessServerEntry
            {
                Name = $"Example {i + 1}", Server = $"server{i + 1}.invalid", Port = 443, Security = "none",
                Uuid = Guid.NewGuid().ToString()
            });
        var settings = new AppSettings();
        settings.App.Language = language;
        settings.App.UiMode = "advanced";
        settings.App.ConfigMode = "subscribe";
        settings.App.ActiveSubscriptionId = feed.Id;
        settings.App.ActiveSubscriptionServer = feed.Servers[0].Name;
        settings.App.ActiveSubscriptionRow = SubscriptionEntry.RowKey(feed.Servers[0]);
        settings.App.Subscriptions = [feed];
        store.Save(settings, VPNRouter.Core.AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store) { IsSimpleMode = false, SelectedTabIndex = 1 };
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        try
        {
            window.Show();
            CaptureVisible(window, $"advanced-tabs-{width}-{language}");
            var status = window.FindControl<WrapPanel>("HeaderStatus")!;
            var chips = status.Children.OfType<Button>().Where(b => b.IsEffectivelyVisible).ToArray();
            Assert.NotEmpty(chips);
            foreach (var chip in chips)
                AssertInside(chip, status);
            var tabs = window.FindControl<ListBox>("MainTabs")!;
            var visible = tabs.Items.OfType<ListBoxItem>().Where(t => t.IsEffectivelyVisible).ToArray();
            Assert.Equal(vm.IsToolsAvailable ? 6 : 5, visible.Length);
            foreach (var tab in visible)
            {
                var label = Assert.Single(tab.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible);
                Assert.False(string.IsNullOrWhiteSpace(label.Text));
                AssertInside(label, tabs);
            }

            var page = Assert.Single(window.GetVisualDescendants().OfType<SubscribePage>());
            var servers = page.FindControl<ScrollViewer>("ServerPickerViewport")!;
            var controls = page.FindControl<ScrollViewer>("SubscriptionControls")!;
            Assert.True(servers.Extent.Height > servers.Viewport.Height);
            AssertInside(servers, window);
            AssertInside(controls, window);

            var server = Assert.Single(servers.GetVisualDescendants().OfType<TextBlock>(),
                t => t.Classes.Contains("server-name") && t.Text == "Example 1");
            var row = Assert.IsType<ServerViewModel>(server.DataContext);
            server.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            AssertInside(server, servers);
            ToolTip.SetShowDelay(server, 0);
            window.MouseMove(server.TranslatePoint(new Point(5, server.Bounds.Height / 2), window)!.Value);
            Dispatcher.UIThread.RunJobs();
            Assert.True(ToolTip.GetIsOpen(server));
            Assert.Equal(row.Name, ToolTip.GetTip(server));
            window.MouseMove(new Point(1, 1));
            Dispatcher.UIThread.RunJobs();
            Assert.False(ToolTip.GetIsOpen(server));
            row.Name = "   ";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(row.Server, ToolTip.GetTip(server));
            var address = row.Server;
            row.Server = "";
            Dispatcher.UIThread.RunJobs();
            Assert.Null(ToolTip.GetTip(server));
            row.Server = address;
            row.Name = "Updated name";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(row.Name, ToolTip.GetTip(server));
            foreach (var control in servers.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible))
                if (ToolTip.GetTip(control) is string tip) Assert.False(string.IsNullOrWhiteSpace(tip));

            var add = page.FindControl<Expander>("AddSubscriptionSection")!;
            Assert.False(add.IsExpanded);
            add.IsExpanded = true;
            Dispatcher.UIThread.RunJobs();
            var input = page.FindControl<TextBox>("NewSubscriptionUrl")!;
            Assert.True(input.IsEffectivelyVisible);
            input.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            controls.ScrollToEnd();
            CaptureVisible(window, $"subscribe-bottom-{width}-{language}");
            AssertInside(input, controls);
            AssertInside(page.FindControl<Button>("AddSubscriptionButton")!, controls);
        }
        finally { window.Close(); }
    }

    private static void AssertInside(Control control, Visual viewport)
    {
        var origin = control.TranslatePoint(default, viewport)!.Value;
        Assert.True(control.Bounds.Width > 0 && control.Bounds.Height > 0);
        Assert.InRange(origin.X, -1, viewport.Bounds.Width - control.Bounds.Width + 1);
        Assert.InRange(origin.Y, -1, viewport.Bounds.Height - control.Bounds.Height + 1);
    }

    [AvaloniaTheory]
    [InlineData("ru")]
    [InlineData("en")]
    public void OverflowMenuReachesAutostartAndDismisses(string language)
    {
        using var restore = new RestoreLanguage();
        using var vm = GetVm();
        var window = new MainWindow { DataContext = vm, Width = 380, Height = 520 };
        try
        {
            if (language == "ru") vm.SetLanguageRussianCommand.Execute(null);
            else vm.SetLanguageEnglishCommand.Execute(null);
            vm.IsSimpleMode = true;
            window.Show();
            var button = window.FindControl<Button>("OverflowMenuButton")!;
            var flyout = Assert.IsType<Flyout>(button.Flyout);
            flyout.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            var host = Assert.IsType<Border>(flyout.Content);
            var top = TopLevel.GetTopLevel(host)!;
            CaptureVisible(top, $"overflow-closed-sections-{language}");
            var groups = host.GetVisualDescendants().OfType<Expander>().ToArray();
            Assert.Equal(2, groups.Length);
            foreach (var group in groups)
            {
                Assert.False(group.IsExpanded);
                group.IsExpanded = true;
            }
            CaptureVisible(top, $"overflow-diagnostics-{language}");
            var scroller = Assert.IsType<ScrollViewer>(host.Child);
            Assert.True(host.Bounds.Height <= window.ClientSize.Height - 55);
            Assert.True(scroller.Extent.Height > scroller.Viewport.Height);
            scroller.ScrollToEnd();
            CaptureVisible(top, $"overflow-bottom-{language}");
            var item = host.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "AutostartMenuItem");
            Assert.True(item.Focus());
            item.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            top.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            if (flyout.IsOpen) top.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(flyout.IsOpen);
            Assert.False(vm.IsSimpleMode);
            Assert.True(vm.IsNetworkTabSelected);
            Assert.True(vm.IsSettingsAutostartSelected);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void NetworkPage_SuperStrict_Russian()
    {
        var previousLanguage = VPNRouter.App.Localization.Strings.Lang;
        try
        {
            using var vm = GetVm();
            vm.SetLanguageRussianCommand.Execute(null);
            vm.SelectedSettingsIndex = 0;
            Assert.Equal("Суперстрогий режим", vm.SuperStrictModeLabel);
            var store = new InMemorySettingsStore();
            var saved = new AppSettings();
            saved.App.SuperStrictMode = true;
            saved.App.Language = "en";
            store.Save(saved, VPNRouter.Core.AppPaths.ConfigYamlPath);
            using var restored = new MainWindowViewModel(store);
            restored.SetLanguageRussianCommand.Execute(null);
            restored.SelectedSettingsIndex = 0;
            Assert.True(restored.SuperStrictMode);
            Assert.Equal("Защита ОС не подтверждена", restored.SuperStrictStatusText);
            restored.SetLanguageEnglishCommand.Execute(null);
            Assert.Equal("OS protection unverified", restored.SuperStrictStatusText);
            restored.SetLanguageRussianCommand.Execute(null);
            Assert.Equal("Защита ОС не подтверждена", restored.SuperStrictStatusText);
            ScreenshotHelper.CapturePage(new NetworkPage { DataContext = restored },
                "network-super-strict-ru-restored", width: 529, height: 800, appBackground: true);
            foreach (var width in new[] { 529, 720 })
            {
                var page = new NetworkPage { DataContext = vm };
                ScreenshotHelper.CapturePage(page, $"network-super-strict-ru-{width}",
                    width: width, height: 800, appBackground: true);
            }
        }
        finally
        {
            VPNRouter.App.Localization.Strings.Lang = previousLanguage;
        }
    }
}

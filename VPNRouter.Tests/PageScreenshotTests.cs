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

    internal static void CaptureVisible(TopLevel window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        using var bitmap = window.CaptureRenderedFrame();
        Assert.NotNull(bitmap);
        bitmap.Save(Path.Combine(ScreenshotHelper.ScreenshotsDir, $"{name}.png"), PngBitmapEncoderOptions.Default);
    }

    // Let the first rendered frame start the Fluent chevron and brush transitions.
    // Interaction assertions use the actual control state, never the timer.
    private static async Task CaptureSettledAsync(TopLevel window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame()?.Dispose();
        await Task.Delay(300, TestContext.Current.CancellationToken);
        CaptureVisible(window, name);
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
            var submit = page.FindControl<Button>("AddSubscriptionButton")!;
            AssertInside(submit, controls);
            Assert.False(submit.IsEffectivelyEnabled);
            input.Focus();
            input.Text = "not-a-link";
            Dispatcher.UIThread.RunJobs();
            Assert.True(submit.IsEffectivelyEnabled);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            var issue = page.FindControl<TextBlock>("SubscriptionFormIssue")!;
            Assert.Equal(Strings.SourceFeedUrlHint, issue.Text);
            AssertInside(issue, controls);
            Assert.True(input.IsFocused);
            Assert.Empty(vm.Subscriptions);
            CaptureVisible(window, $"interaction-subscribe-invalid-{width}-ru");
            input.Text = " ";
            Dispatcher.UIThread.RunJobs();
            Assert.False(submit.IsEffectivelyEnabled);
            Assert.False(issue.IsEffectivelyVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(380, 520, "ru")]
    [InlineData(520, 820, "ru")]
    [InlineData(520, 713, "ru")]
    [InlineData(520, 713, "en")]
    [InlineData(380, 520, "en")]
    public void AdvancedTabsAndPopulatedSubscriptionStayReachable(int width, int height, string language)
    {
        using var restore = new RestoreLanguage();
        var store = new InMemorySettingsStore();
        var feed = new SubscriptionEntry { Name = "Example", Url = "https://example.invalid/list" };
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
            var size = height == 713 ? $"{width}x{height}" : width.ToString();
            CaptureVisible(window, $"advanced-tabs-{size}-{language}");
            var status = window.FindControl<WrapPanel>("HeaderStatus")!;
            var chips = status.Children.OfType<Button>().Where(b => b.IsEffectivelyVisible).ToArray();
            Assert.NotEmpty(chips);
            foreach (var chip in chips)
                AssertInside(chip, status);
            var tabs = window.FindControl<ListBox>("MainTabs")!;
            var visible = tabs.Items.OfType<ListBoxItem>().Where(t => t.IsEffectivelyVisible).ToArray();
            Assert.Equal(vm.IsToolsAvailable ? 6 : 5, visible.Length);
            var groups = visible.GroupBy(t => t.Bounds.Top).ToArray();
            Assert.InRange(groups.Length, 1, 2);
            Assert.InRange(groups.Max(g => g.Count()) - groups.Min(g => g.Count()), 0, 1);
            foreach (var group in groups)
            {
                var items = group.ToArray();
                for (int i = 1; i < items.Length; i++)
                    Assert.True(items[i - 1].Bounds.Right <= items[i].Bounds.Left);
            }
            foreach (var tab in visible)
            {
                var label = Assert.Single(tab.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible);
                Assert.False(string.IsNullOrWhiteSpace(label.Text));
                AssertInside(label, tab);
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

            var intent = page.FindControl<ComboBox>("ConnectionIntent")!;
            intent.BringIntoView();
            intent.Focus();
            Dispatcher.UIThread.RunJobs();
            AssertInside(intent, controls);
            var previous = intent.SelectedIndex;
            CaptureVisible(window, $"interaction-intent-{size}-{language}");
            ClickCenter(intent);
            Assert.True(intent.IsDropDownOpen);
            Assert.Equal(4, intent.ItemCount);
            var popup = TopLevel.GetTopLevel(intent.ContainerFromIndex(0)!)!;
            for (int i = 0; i < intent.ItemCount; i++)
            {
                var option = Assert.IsType<ComboBoxItem>(intent.ContainerFromIndex(i));
                var label = Assert.Single(option.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible);
                AssertInside(label, popup);
                AssertInside(label, option);
                Assert.Equal(Avalonia.Media.TextTrimming.None, label.TextTrimming);
            }
            CaptureVisible(popup, $"interaction-intent-options-{size}-{language}");
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(intent.IsDropDownOpen);
            Assert.Equal(previous, intent.SelectedIndex);
            store.FailSaves = true;
            intent.SelectedIndex = 2;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(previous, intent.SelectedIndex);
            Assert.Equal(previous, vm.ConnectionIntentIndex);
            var source = Assert.Single(vm.Subscriptions);
            Assert.False(page.FindControl<Button>("RefreshSources")!.IsEffectivelyVisible);
            Assert.True(source.CanRefresh);
            var enabled = Assert.Single(page.GetVisualDescendants().OfType<CheckBox>(),
                c => c.IsEffectivelyVisible && ReferenceEquals(c.DataContext, source));
            enabled.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            AssertInside(enabled, controls);
            Assert.True(source.Enabled);
            ClickCenter(enabled);
            Assert.True(source.Enabled);
            Assert.True(enabled.IsChecked);
            Assert.Equal(Strings.SourceListWriteFailed, vm.StatusText);
            Assert.Equal(Strings.SourceListWriteShort, vm.FooterSummary);
            var message = window.FindControl<TextBlock>("FooterMessage")!;
            Assert.Equal(vm.StatusText, ToolTip.GetTip(message));
            Assert.Equal(vm.StatusText, Avalonia.Automation.AutomationProperties.GetName(message));
            store.FailSaves = false;
            var add = page.FindControl<Expander>("AddSubscriptionSection")!;
            Assert.False(add.IsExpanded);
            var header = Assert.Single(add.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>(),
                button => button.IsEffectivelyVisible && button.TemplatedParent == add);
            header.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            var beforeExpansion = servers.Offset;
            var point = header.TranslatePoint(new Point(header.Bounds.Width / 2, header.Bounds.Height / 2), window)!.Value;
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.True(add.IsExpanded);
            var input = page.FindControl<TextBox>("NewSubscriptionUrl")!;
            Assert.True(input.IsEffectivelyVisible);
            CaptureVisible(window, $"subscribe-bottom-{size}-{language}");
            Assert.Equal(beforeExpansion, servers.Offset);
            AssertInside(input, controls);
            AssertInside(page.FindControl<Button>("AddSubscriptionButton")!, controls);
            input.Text = "draft";
            controls.ScrollToHome();
            Dispatcher.UIThread.RunJobs();
            var userOffset = controls.Offset;
            vm.Subscriptions[0].IsRefreshing = true;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(userOffset, controls.Offset);
            Assert.Equal("draft", input.Text);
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
    [InlineData(380, 520, "ru")]
    [InlineData(380, 520, "en")]
    [InlineData(520, 820, "ru")]
    [InlineData(520, 713, "en")]
    public void OverflowMenuReachesAutostartAndDismisses(int width, int height, string language)
    {
        using var restore = new RestoreLanguage();
        using var vm = GetVm();
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        var suffix = width == 380 ? language : $"{width}-{language}";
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
            CaptureVisible(top, $"overflow-closed-sections-{suffix}");
            Button Entry(string name) => host.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);
            void Activate(string name)
            {
                var control = Entry(name);
                Assert.True(control.IsEffectivelyVisible);
                Assert.True(control.Focus());
                top.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                top.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                Assert.True(flyout.IsOpen);
            }

            var scroller = Assert.IsType<ScrollViewer>(host.Child);
            Assert.True(host.Bounds.Height <= window.ClientSize.Height - 55);
            Activate("MenuDiagnosticsSection");
            Assert.True(Entry("MenuDiagnosticsBack").IsFocused);
            Assert.False(Entry("AutostartMenuItem").IsEffectivelyVisible);
            AssertInside(Entry("ConnectionReportsMenuItem"), scroller);
            CaptureVisible(top, $"overflow-diagnostics-{suffix}");
            Activate("MenuDiagnosticsBack");
            Assert.True(Entry("MenuDiagnosticsSection").IsFocused);
            Activate("MenuTroubleshootingSection");
            Assert.True(Entry("MenuTroubleshootingBack").IsFocused);
            Assert.False(Entry("ConnectionReportsMenuItem").IsEffectivelyVisible);
            AssertInside(Entry("MenuResetConfig"), scroller);
            CaptureVisible(top, $"overflow-troubleshooting-{suffix}");

            Activate("MenuResetConfig");
            Assert.True(vm.ResetConfigArmed);
            Activate("MenuTroubleshootingBack");
            Assert.False(vm.ResetConfigArmed);
            Assert.True(Entry("MenuTroubleshootingSection").IsFocused);
            Activate("MenuTroubleshootingSection");
            Activate("MenuResetConfig");
            Assert.True(vm.ResetConfigArmed);
            top.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
            top.KeyReleaseQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(flyout.IsOpen);
            Assert.False(vm.ResetConfigArmed);
            Assert.True(Entry("MenuTroubleshootingSection").IsFocused);
            Activate("MenuTroubleshootingSection");
            Activate("MenuResetConfig");
            top.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(flyout.IsOpen);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.ResetConfigArmed);
            flyout.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            top = TopLevel.GetTopLevel(host)!;
            Assert.True(Entry("MenuDiagnosticsSection").IsEffectivelyVisible);
            Assert.False(Entry("MenuResetConfig").IsEffectivelyVisible);
            scroller.ScrollToEnd();
            CaptureVisible(top, $"overflow-bottom-{suffix}");
            var item = Entry("AutostartMenuItem");
            Assert.True(item.Focus());
            item.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            AssertInside(item, scroller);
            Assert.Contains(item.GetVisualDescendants().OfType<TextBlock>(),
                t => t.Text == vm.L_SmpAutostartCardStatus && t.IsEffectivelyVisible);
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

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VPNRouter.App.ViewModels;
using VPNRouter.App.Views;
using VPNRouter.App.Views.Pages;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services.FreeConfigs;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Tests;

public partial class PageScreenshotTests
{
    private sealed class PublicSearchData : IDisposable
    {
        private readonly string _original = AppPaths.DataDir;
        private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("public-results-");

        public PublicSearchData() => AppPaths.OverrideDataDir(_folder.FullName);

        public void Dispose()
        {
            AppPaths.OverrideDataDir(_original);
            _folder.Delete(recursive: true);
        }
    }

    private static MainWindowViewModel ThreeServers(out InMemorySettingsStore store)
    {
        store = new InMemorySettingsStore();
        var feed = new SubscriptionEntry { Name = "Example" };
        foreach (var name in new[] { "Alpha", "Bravo", "Delta" })
            feed.Servers.Add(new VlessServerEntry
            {
                Name = "Example " + name, Server = name.ToLowerInvariant() + ".invalid",
                Port = 443, Security = "none", Uuid = Guid.NewGuid().ToString()
            });
        var settings = new AppSettings();
        settings.App.Language = "en";
        settings.App.UiMode = "advanced";
        settings.App.ConfigMode = "subscribe";
        settings.App.ActiveSubscriptionId = feed.Id;
        settings.App.ActiveSubscriptionServer = feed.Servers[0].Name;
        settings.App.ActiveSubscriptionRow = SubscriptionEntry.RowKey(feed.Servers[0]);
        settings.App.Subscriptions = [feed];
        store.Save(settings, VPNRouter.Core.AppPaths.ConfigYamlPath);
        return new MainWindowViewModel(store) { IsSimpleMode = false, SelectedTabIndex = 1 };
    }

    [AvaloniaTheory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void ReorderedServerNeedsAnotherClickUnlessThePointerMoved(bool search, bool move)
    {
        using var restore = new RestoreLanguage();
        using var vm = ThreeServers(out _);
        var picker = new SubscriptionServerPicker { DataContext = vm };
        var window = new Window { Width = 480, Height = 750, Content = picker };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            if (search)
            {
                picker.FindControl<ToggleButton>("SimpleServerSearchButton")!.IsChecked = true;
                picker.FindControl<TextBox>("SimpleServerSearch")!.Text = "Example";
                Dispatcher.UIThread.RunJobs();
            }

            Point RowPosition(string name)
            {
                var label = Assert.Single(picker.GetVisualDescendants().OfType<TextBlock>(),
                    t => t.IsEffectivelyVisible && t.Classes.Contains("server-name") && t.Text == "Example " + name);
                return label.TranslatePoint(new Point(8, label.Bounds.Height / 2), window)!.Value;
            }

            var before = vm.SelectedSubscriptionServer;
            var target = RowPosition("Bravo");
            window.MouseMove(new Point(1, 1));
            window.MouseMove(target);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(picker.GetVisualDescendants().OfType<ListBoxItem>(),
                item => item.IsPointerOver && ReferenceEquals(item.DataContext, vm.SubscriptionServers[1]));
            vm.SubscriptionServers.Move(2, 1);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(target, RowPosition("Delta"));
            if (move) target = new Point(target.X + 4, target.Y);
            window.MouseMove(target);
            Dispatcher.UIThread.RunJobs();

            void Click()
            {
                window.MouseDown(target, MouseButton.Left);
                window.MouseUp(target, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
            }
            Click();
            if (!move)
            {
                Assert.Same(before, vm.SelectedSubscriptionServer);
                Click();
            }
            Assert.Equal("Example Delta", vm.SelectedSubscriptionServer?.Name);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void LanguageChangesKeepTheSelectedIntentAndUpdateItsVisibleLabel()
    {
        using var restore = new RestoreLanguage();
        using var vm = ThreeServers(out var store);
        var page = new SubscribePage { DataContext = vm };
        var window = new Window { Width = 380, Height = 650, Content = page };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var choice = page.FindControl<ComboBox>("ConnectionIntent")!;
            choice.SelectedIndex = 2;
            Dispatcher.UIThread.RunJobs();
            var selected = choice.SelectedItem;
            Assert.NotNull(selected);
            foreach (var language in new[] { "ru", "en" })
            {
                vm.ToggleLanguageCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                Assert.Same(selected, choice.SelectedItem);
                Assert.Equal(2, vm.ConnectionIntentIndex);
                Assert.Equal(ConnectionIntent.Privacy, store.LastSave!.Value.Settings.App.ConnectionIntent);
                Assert.Contains(choice.GetVisualDescendants().OfType<TextBlock>(), label =>
                    label.IsEffectivelyVisible && label.Text == (language == "ru" ? "Максимум приватности" : "Maximum privacy"));
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("ru")]
    [InlineData("en")]
    public void ServerDetailsKeepLabelsBesideEditableFields(string language)
    {
        using var restore = new RestoreLanguage();
        using var vm = GetVm();
        if (language == "ru") vm.SetLanguageRussianCommand.Execute(null);
        else vm.SetLanguageEnglishCommand.Execute(null);
        vm.IsSimpleMode = false;
        var server = new ServerViewModel { Name = "Example", Server = "example.invalid" };
        vm.Servers.Add(server);
        vm.SelectedTabIndex = 0;
        vm.SelectedServerModeIndex = 0;
        var window = new MainWindow { DataContext = vm, Width = 520, Height = 820 };
        try
        {
            window.Show();
            vm.OpenServerDetailCommand.Execute(server);
            CaptureVisible(window, $"interaction-server-detail-{language}");
            var label = VisibleLabel(window, vm.L_LblPublicKey);
            var form = Assert.IsType<Grid>(label.Parent);
            var field = Assert.Single(form.Children.OfType<TextBox>(), t => Grid.GetRow(t) == Grid.GetRow(label));
            AssertInside(field, window);
            Assert.True(label.Bounds.Right <= field.Bounds.Left);
            Assert.True(field.Focus());
            var page = Assert.Single(window.GetVisualDescendants().OfType<ServersPage>());
            var list = page.FindControl<ListBox>("ServerList")!;
            var editor = page.FindControl<ScrollViewer>("ServerEditorViewport")!;
            var close = Assert.Single(page.GetVisualDescendants().OfType<Button>(),
                b => b.Command == vm.CloseServerDetailCommand);
            Assert.True(list.IsEffectivelyVisible);

            window.Width = 380;
            window.Height = 520;
            Dispatcher.UIThread.RunJobs();
            Assert.False(list.IsEffectivelyVisible);
            var last = form.Children.OfType<TextBox>().Last();
            Assert.True(last.Focus());
            last.BringIntoView();
            CaptureVisible(window, $"interaction-server-bottom-{language}");
            AssertInside(last, editor);
            AssertInside(editor, page);
            AssertInside(close, page);
            Assert.True(close.Focus());
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(label.IsEffectivelyVisible);
            Assert.True(list.IsEffectivelyVisible);
            AssertInside(list, page);
            vm.OpenServerDetailCommand.Execute(server);
            CaptureVisible(window, $"interaction-server-top-{language}");
            AssertInside(form.Children.OfType<TextBox>().First(), editor);
            window.Width = 520;
            window.Height = 820;
            Dispatcher.UIThread.RunJobs();
            Assert.True(list.IsEffectivelyVisible);
            Assert.True(label.IsEffectivelyVisible);
            AssertInside(editor, page);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(380, 520, "ru")]
    [InlineData(380, 520, "en")]
    [InlineData(520, 820, "ru")]
    [InlineData(520, 820, "en")]
    public void RuleReaderAndUpdateOfferStayReachable(int width, int height, string language)
    {
        using var restore = new RestoreLanguage();
        var source = new FakeUpdateSource
        {
            CheckResult = new("2.55.0", "https://example.invalid/", "test.zip",
                "https://example.invalid/test.zip", 98_000_000, null, false, "")
        };
        using var vm = new MainWindowViewModel(new InMemorySettingsStore(), null, source);
        if (language == "ru") vm.SetLanguageRussianCommand.Execute(null);
        else vm.SetLanguageEnglishCommand.Execute(null);
        vm.IsSimpleMode = false;
        vm.SelectedTabIndex = 2;
        vm.SelectedSettingsIndex = 1;
        vm.SetRulesViewReadCommand.Execute(null);
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        try
        {
            window.Show();
            VisibleLabel(window, vm.L_CustomRulesEmpty);
            CaptureVisible(window, $"interaction-rules-{width}-{language}");
            var page = Assert.Single(window.GetVisualDescendants().OfType<NetworkPage>());
            var viewer = page.FindControl<ScrollViewer>("SettingsViewport")!;
            viewer.ScrollToEnd();
            Dispatcher.UIThread.RunJobs();
            if (height == 520) Assert.True(viewer.Offset.Y > 0);
            vm.SelectedSettingsIndex = 4;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, viewer.Offset.Y);
            AssertInside(VisibleLabel(window, vm.UpdateChannelHeader), viewer);
            var label = VisibleLabel(window, vm.UpdateVm.CheckLinkText);
            var check = label.GetVisualAncestors().OfType<Button>().First();
            Assert.Same(vm.UpdateVm.CheckManuallyCommand, check.Command);
            Assert.True(check.Focus());
            CaptureVisible(window, $"interaction-updates-{width}-{language}");
            AssertInside(check, window);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, source.CheckCallCount);
            Assert.True(vm.UpdateVm.IsVisible);
            var message = VisibleLabel(window, vm.UpdateVm.Message);
            VisibleLabel(window, vm.UpdateVm.UpdateBannerDetails);
            var install = Assert.Single(window.GetVisualDescendants().OfType<Button>(),
                b => b.IsEffectivelyVisible && b.Command == vm.UpdateVm.DownloadAndApplyCommand);
            AssertInside(install, window);
            Assert.True(message.TranslatePoint(new Point(message.Bounds.Width, 0), install)!.Value.X <= 1);
            VisibleLabel(window, vm.UpdateVm.CheckLinkText);
            CaptureVisible(window, $"interaction-offer-{width}-{language}");
            AssertInside(check, window);
            Assert.Equal(0, source.DownloadCallCount);
        }
        finally { window.Close(); }
    }

    private static TextBlock VisibleLabel(Window window, string text)
    {
        Dispatcher.UIThread.RunJobs();
        var label = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible && t.Text == text);
        label.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        AssertInside(label, window);
        Assert.InRange(label.TextLayout.Width, 1, label.Bounds.Width + 1);
        Assert.InRange(label.TextLayout.Height, 1, label.Bounds.Height + 1);
        return label;
    }

    [AvaloniaTheory]
    [InlineData("ru")]
    [InlineData("en")]
    public async Task ExpandedPublicOptionsAndConsentRemainReachable(string language)
    {
        using var restore = new RestoreLanguage();
        using var data = new PublicSearchData();
        using var vm = GetVm();
        if (language == "ru") vm.SetLanguageRussianCommand.Execute(null);
        else vm.SetLanguageEnglishCommand.Execute(null);
        vm.FcSettingsExpanded = true;
        var window = new MainWindow { DataContext = vm, Width = 380, Height = 520 };
        try
        {
            vm.IsSimpleMode = false;
            vm.SelectedTabIndex = 5;
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var page = Assert.Single(window.GetVisualDescendants().OfType<FreeConfigsPage>());
            var options = page.FindControl<ScrollViewer>("PublicSearchOptions")!;
            var filter = page.FindControl<CheckBox>("ExcludeRegion")!;
            var apply = page.FindControl<Button>("ApplyPublicServer")!;

            void CheckBothTargets()
            {
                AssertInside(filter, options);
                var label = Assert.IsType<TextBlock>(filter.Content);
                var before = vm.FreeConfigsVm.ExcludeRu;
                Click(filter, new Point(14, filter.Bounds.Height / 2));
                Assert.NotEqual(before, vm.FreeConfigsVm.ExcludeRu);
                Click(label, new Point(label.Bounds.Width / 2, label.Bounds.Height / 2));
                Assert.Equal(before, vm.FreeConfigsVm.ExcludeRu);
            }

            void Click(Control target, Point position)
            {
                var point = target.TranslatePoint(position, window)!.Value;
                var hit = Assert.IsAssignableFrom<Visual>(window.InputHitTest(point));
                Assert.True(ReferenceEquals(hit, filter) || hit.GetVisualAncestors().Contains(filter));
                window.MouseMove(point);
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
            }

            options.ScrollToEnd();
            CaptureVisible(window, $"interaction-public-empty-{language}");
            var hint = page.FindControl<TextBlock>("PublicEmptyHint")!;
            Assert.True(hint.IsEffectivelyVisible);
            Assert.InRange(hint.TextLayout.Width, 1, hint.Bounds.Width + 1);
            Assert.InRange(hint.TextLayout.Height, 1, hint.Bounds.Height + 1);
            AssertInside(hint, page);
            CheckBothTargets();
            await vm.FreeConfigsVm.RunSearchAsync((found, _, _, _) =>
            {
                found.Add(new FreeConfigEntry
                {
                    Id = "example", Host = "example.invalid", Port = 443, LatencyMs = 42,
                    Status = FreeConfigStatus.Verified, LastTestedAt = DateTime.UtcNow,
                    LastDeepVerifyAt = DateTime.UtcNow,
                });
                return Task.FromResult(found.Count);
            });
            Dispatcher.UIThread.RunJobs();
            options.ScrollToEnd();
            CaptureVisible(window, $"interaction-public-{language}");
            AssertInside(apply, window);
            var results = page.FindControl<ListBox>("ConfigsList")!;
            Assert.Single(results.Items);
            Assert.True(results.IsEffectivelyVisible);
            Assert.InRange(results.Bounds.Height, 22, page.Bounds.Height);
            AssertInside(results, window);
            CheckBothTargets();

            var warning = MainWindowViewModel.CreatePublicProxyWarning(window);
            warning.Width = 320;
            warning.Height = 300;
            var decision = warning.ShowDialog<bool>(window);
            CaptureVisible(warning, $"interaction-warning-{language}");
            var scroll = warning.GetVisualDescendants().OfType<ScrollViewer>().First();
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
            var buttons = warning.GetVisualDescendants().OfType<Button>().Where(b => b.Content is string).ToArray();
            Assert.Equal(2, buttons.Length);
            foreach (var button in buttons) AssertInside(button, warning);
            Assert.True(buttons[0].Focus());
            warning.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(decision.IsCompletedSuccessfully);
            Assert.False(await decision);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ShortDisplayKeepsMainContentScrollableAndReportsCloseVisible()
    {
        using var restore = new RestoreLanguage();
        using var vm = GetVm();
        var area = new PixelRect(-1280, 30, 1280, 720);
        var decoration = new Size(16, 40);
        var size = new Size(520, 820);
        var minimum = new Size(380, 520);
        var fitted = WindowWorkArea.Constrain(area, 1.5, decoration, size, minimum, new PixelPoint(800, 640));
        Assert.Equal(new Size(520, 440), fitted.Size);
        Assert.Equal(new PixelPoint(-804, 30), fitted.Origin);
        var restored = WindowWorkArea.Constrain(new PixelRect(0, 0, 1920, 1080), 1, decoration,
            fitted.Size, minimum, fitted.Origin);
        Assert.Equal(new Size(520, 520), restored.Size);
        Assert.Equal(0, restored.Origin.X);
        var window = new MainWindow { DataContext = vm, Width = 380, Height = 520 };
        try
        {
            window.Show();
            window.MinHeight = fitted.Size.Height;
            window.Height = fitted.Size.Height;
            Dispatcher.UIThread.RunJobs();
            var scroll = window.FindControl<ScrollViewer>("WindowViewport")!;
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
            scroll.ScrollToEnd();
            CaptureVisible(window, "interaction-short-main");
            Assert.True(scroll.Offset.Y > 0);
            var reports = new ConnectionReportsWindow { DataContext = vm, Height = fitted.Size.Height };
            try
            {
                reports.Show(window);
                CaptureVisible(reports, "interaction-short-reports");
                AssertInside(reports.FindControl<Button>("CloseReportsButton")!, reports);
            }
            finally { reports.Close(); }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void WizardReturnsToTopAndExplainsChecksInTheSelectedLanguage()
    {
        using var restore = new RestoreLanguage();
        Strings.Lang = "ru";
        var result = new HealthCheck.Result(HealthCheck.Finding.EmptyFeed, HealthCheck.Level.Warn, "technical feed text");
        var firstRun = new HealthCheck.Result(HealthCheck.Finding.FirstRun, HealthCheck.Level.Info, "technical first run");
        Assert.Equal(Strings.SetupWizardCheckInfo, SetupWizardCheckItem.From(firstRun).Level);
        Assert.Contains("серверов", SetupWizardCheckItem.From(result).Message);
        Assert.Equal("technical feed text", result.Message);
        var vm = new SetupWizardViewModel(1350, true, (_, _) => { }, () => [result, firstRun], () => Task.CompletedTask)
        {
            CurrentStep = 2
        };
        var window = new SetupWizardWindow(vm) { Width = 380, Height = 520 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var scroll = window.FindControl<ScrollViewer>("WizardScroll")!;
            scroll.ScrollToEnd();
            Dispatcher.UIThread.RunJobs();
            Assert.True(scroll.Offset.Y > 0);
            vm.CurrentStep = 3;
            CaptureVisible(window, "interaction-wizard-finish");
            Assert.Equal(0, scroll.Offset.Y);
            AssertInside(scroll, window);
        }
        finally { window.Close(); }
    }
}

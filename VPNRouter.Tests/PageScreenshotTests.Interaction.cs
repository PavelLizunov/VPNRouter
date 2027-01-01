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
using VPNRouter.App.ViewModels.FreeConfigs;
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
    [InlineData(380, 520, "en")]
    [InlineData(380, 520, "ru")]
    [InlineData(520, 820, "ru")]
    public void FirstLinkHasOneDraftAndCanBeSavedWithoutStartingVpn(int width, int height, string language)
    {
        using var restore = new RestoreLanguage();
        using var vm = GetVm();
        if (language == "ru") vm.SetLanguageRussianCommand.Execute(null);
        else vm.SetLanguageEnglishCommand.Execute(null);
        vm.IsSimpleMode = true;
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        try
        {
            window.Show();
            CaptureVisible(window, $"interaction-first-{width}-{language}");
            var home = Assert.Single(window.GetVisualDescendants().OfType<SimplePage>());
            var editor = home.FindControl<TextBox>("SimpleInitialLink")!;
            var save = home.FindControl<Button>("SaveInitialLink")!;
            var connect = home.FindControl<Button>("ConnectInitialLink")!;
            var add = window.FindControl<Button>("QuickAddButton")!;
            Assert.False(add.IsEffectivelyVisible);
            Assert.False(home.FindControl<Grid>("HeroRing")!.IsEffectivelyVisible);
            Assert.False(connect.IsEffectivelyVisible);
            AssertInside(editor, window);
            AssertInside(home.FindControl<Button>("PasteInitialLink")!, editor);
            var direction = home.FindControl<TextBlock>("SplitDirection")!;
            var include = direction.Text;
            vm.RoutingAppsMode = "exclude";
            Dispatcher.UIThread.RunJobs();
            Assert.NotEqual(include, direction.Text);
            AssertInside(direction, window);
            Assert.Contains(language == "ru" ? "напрямую" : "directly", direction.Text);
            vm.RoutingAppsMode = "include";
            editor.Text = "   ";
            Dispatcher.UIThread.RunJobs();
            Assert.False(save.IsEffectivelyVisible);
            editor.Text = "invalid";
            Dispatcher.UIThread.RunJobs();
            AssertInside(save, window);
            AssertInside(connect, window);

            void Save()
            {
                var p = save.TranslatePoint(new Point(save.Bounds.Width / 2, save.Bounds.Height / 2), window)!.Value;
                window.MouseMove(p);
                window.MouseDown(p, MouseButton.Left);
                window.MouseUp(p, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
            }

            Save();
            var feedback = home.FindControl<TextBlock>("InitialLinkFeedback")!;
            Assert.True(feedback.IsEffectivelyVisible);
            Assert.Equal("invalid", editor.Text);
            Assert.False(vm.IsConnecting);
            CaptureVisible(window, $"interaction-first-error-{width}-{language}");
            editor.Text = $"vless://{Guid.NewGuid()}@first.invalid:443?security=none#Example";
            Dispatcher.UIThread.RunJobs();
            Assert.False(feedback.IsEffectivelyVisible);
            Save();
            Assert.Equal("first.invalid", Assert.Single(vm.Servers).Server);
            Assert.False(vm.IsConnected);
            Assert.False(vm.IsConnecting);
            Assert.False(editor.IsEffectivelyVisible);
            Assert.True(add.IsEffectivelyVisible);
            Assert.True(home.FindControl<Grid>("HeroRing")!.IsEffectivelyVisible);
            CaptureVisible(window, $"interaction-first-saved-{width}-{language}");
            ClickCenter(add);
            var quick = window.FindControl<TextBox>("QuickAddInput")!;
            var popup = TopLevel.GetTopLevel(quick)!;
            var submit = window.FindControl<Button>("QuickAddSaveButton")!;
            Assert.True(quick.IsFocused);
            Assert.False(submit.IsEffectivelyEnabled);
            AssertInside(quick, popup);
            AssertInside(submit, popup);
            CaptureVisible(popup, $"interaction-quick-{width}-{language}");
            quick.Text = "not-a-link";
            Dispatcher.UIThread.RunJobs();
            Assert.True(submit.IsEffectivelyEnabled);
            ClickCenter(submit);
            Assert.Equal("not-a-link", quick.Text);
            Assert.Single(vm.Servers);
            Assert.False(vm.IsConnecting);
            var error = window.FindControl<TextBlock>("QuickAddError")!;
            Assert.True(error.IsEffectivelyVisible);
            AssertInside(error, popup);
            CaptureVisible(popup, $"interaction-quick-error-{width}-{language}");
            ClickCenter(window.FindControl<Button>("QuickAddCancelButton")!);
            Assert.False(add.Flyout!.IsOpen);
            Assert.Single(vm.Servers);
        }
        finally { window.Close(); }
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
                    label.IsEffectivelyVisible && label.Text == (language == "ru" ? "Приоритет приватности" : "Prioritize privacy"));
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
        var active = new ServerViewModel { Name = "Active", Server = "active.invalid" };
        vm.Servers.Add(active);
        vm.SelectedServer = active;
        vm.Servers.Add(server);
        vm.SelectedTabIndex = 0;
        vm.SelectedServerModeIndex = 0;
        var window = new MainWindow { DataContext = vm, Width = 520, Height = 820 };
        try
        {
            window.Show();
            CaptureVisible(window, $"interaction-server-row-{language}");
            var edit = Assert.Single(window.GetVisualDescendants().OfType<Button>(), b =>
                b.Command == vm.OpenServerDetailCommand && b.CommandParameter == server && b.IsEffectivelyVisible);
            AssertInside(edit, window);
            var point = edit.TranslatePoint(new Point(edit.Bounds.Width / 2, edit.Bounds.Height / 2), window)!.Value;
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            CaptureVisible(window, $"interaction-server-detail-{language}");
            Assert.Same(server, vm.DetailServer);
            Assert.Same(active, vm.SelectedServer);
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
            Assert.True(field.Focus());
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(vm.DetailServer);
            Assert.True(list.IsEffectivelyVisible);
            Assert.Same(active, vm.SelectedServer);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(380, 520, "ru")]
    [InlineData(520, 820, "en")]
    [InlineData(520, 713, "ru")]
    public async Task RuleDraftSurvivesNavigationAndHistoryRetryIsSeparateFromInstallation(int width, int height, string language)
    {
        using var restore = new RestoreLanguage();
        var source = new FakeUpdateSource { ListStableException = new IOException("Offline") };
        using var vm = new MainWindowViewModel(new InMemorySettingsStore(), null, source);
        if (language == "ru") vm.SetLanguageRussianCommand.Execute(null);
        else vm.SetLanguageEnglishCommand.Execute(null);
        vm.IsSimpleMode = false;
        vm.SelectedTabIndex = 2;
        vm.SelectedSettingsIndex = 1;
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var page = Assert.Single(window.GetVisualDescendants().OfType<NetworkPage>());
            var viewport = page.FindControl<ScrollViewer>("SettingsViewport")!;
            var action = page.FindControl<ComboBox>("RuleAction")!;
            action.BringIntoView();
            CaptureVisible(window, $"interaction-rule-form-{width}-{language}");
            AssertInside(action, viewport);
            vm.SetRulesViewEditCommand.Execute(null);
            var editor = page.FindControl<TextBox>("RuleTextEditor")!;
            var save = page.FindControl<Button>("SaveRules")!;
            editor.Text = "block geosite bad.name";
            Dispatcher.UIThread.RunJobs();
            Assert.False(save.IsEffectivelyEnabled);
            const string draft = "proxy domain draft.example";
            editor.Text = draft;
            vm.SetRulesViewEditCommand.Execute(null);
            Assert.Equal(draft, vm.EditedCustomRulesText);
            vm.SetRulesViewCardsCommand.Execute(null);
            vm.NewRuleType = "domain";
            vm.NewRuleValue = "card.example";
            vm.AddCustomRuleFromFormCommand.Execute(null);
            vm.SetRulesViewEditCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(draft, editor.Text);
            Assert.True(vm.IsRuleDraftStale);
            Assert.False(save.IsEffectivelyEnabled);
            vm.ApplyEditedRulesCommand.Execute(null);
            Assert.Contains("card.example", vm.CustomRulesText);
            save.BringIntoView();
            CaptureVisible(window, $"interaction-rule-conflict-{width}-{language}");
            vm.RevertEditedRulesCommand.Execute(null);
            Assert.Equal(vm.CustomRulesText, editor.Text);
            editor.Text = string.Join("\n", Enumerable.Range(1, 34).Select(i => $"proxy domain row{i}.example"));
            Dispatcher.UIThread.RunJobs();
            var inner = editor.GetVisualDescendants().OfType<ScrollViewer>().First();
            inner.ScrollToEnd();
            Dispatcher.UIThread.RunJobs();
            Assert.True(inner.Offset.Y > 0);
            Assert.Equal(-inner.Offset.Y, Canvas.GetTop(page.FindControl<TextBlock>("RuleLineNumbers")!), 1);
            save.BringIntoView();
            CaptureVisible(window, $"interaction-rule-text-{width}-{language}");
            AssertInside(save, viewport);
            Assert.True(save.Focus());
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.False(vm.RulesEditorIsDirty);
            Assert.Equal(34, vm.CustomRulesList.Count);
            vm.SelectedSettingsIndex = 4;
            await vm.UpdateVm.ToggleVersionHistoryCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            var retry = page.FindControl<Button>("RetryVersionHistory")!;
            Assert.True(retry.IsEffectivelyVisible);
            retry.BringIntoView();
            CaptureVisible(window, $"interaction-history-error-{width}-{language}");
            AssertInside(retry, viewport);
            Assert.True(retry.Focus());
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, source.ListStableCallCount);
            Assert.True(vm.UpdateVm.IsVersionHistoryVisible);
            Assert.Single(vm.UpdateVm.StableVersions);
            Assert.Equal(0, source.DownloadCallCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(380, 520, "ru")]
    [InlineData(380, 520, "en")]
    [InlineData(520, 820, "ru")]
    [InlineData(520, 820, "en")]
    public async Task RuleReaderAndUpdateOfferStayReachable(int width, int height, string language)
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
            vm.SetRulesViewCardsCommand.Execute(null);
            var priority = page.FindControl<CheckBox>("RulePrioritySwitch")!;
            var summary = page.FindControl<TextBlock>("RulePrioritySummary")!;
            Dispatcher.UIThread.RunJobs();
            var initial = vm.CustomRulesAboveToggles;
            priority.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(initial ? Strings.RulesPriorityCustom : Strings.RulesPriorityDefault, summary.Text);
            await CaptureSettledAsync(window, $"interaction-priority-{width}-{language}");
            ClickCenter(priority);
            Assert.Equal(!initial, vm.CustomRulesAboveToggles);
            Assert.Equal(initial ? Strings.RulesPriorityDefault : Strings.RulesPriorityCustom, summary.Text);
            Assert.InRange(summary.TextLayout.Height, 1, summary.Bounds.Height + 1);
            ClickCenter(priority);
            Assert.Equal(initial, vm.CustomRulesAboveToggles);
            vm.SetRulesViewReadCommand.Execute(null);
            page.FindControl<Expander>("RulesHelp")!.IsExpanded = true;
            Dispatcher.UIThread.RunJobs();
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

    [Fact]
    public void EmptySearchDoesNotMistakeARejectedReplyForAnUnreachableServer()
    {
        FreeConfigEntry[] batch = [new() { Status = FreeConfigStatus.Timeout },
            new() { Status = FreeConfigStatus.Unreachable }];
        var unreachable = batch.Count(FreeConfigsPageViewModel.IsConnectionUnavailable);
        Assert.Equal(FreeConfigsPageViewModel.SearchIssue.NoResponse,
            FreeConfigsPageViewModel.ClassifySearch(4, 2, 2, unreachable));
        batch[1].Status = FreeConfigStatus.TlsFailed;
        Assert.Equal(FreeConfigsPageViewModel.SearchIssue.None,
            FreeConfigsPageViewModel.ClassifySearch(4, 2, 2, batch.Count(FreeConfigsPageViewModel.IsConnectionUnavailable)));
        Assert.Equal(FreeConfigsPageViewModel.SearchIssue.Failed, FreeConfigsPageViewModel.ClassifySearch(4, 2, 0, 0));
    }

    [AvaloniaTheory]
    [InlineData(380, 520, "ru")]
    [InlineData(380, 520, "en")]
    [InlineData(520, 820, "ru")]
    [InlineData(520, 713, "en")]
    public async Task ExpandedPublicOptionsAndConsentRemainReachable(int width, int height, string language)
    {
        using var restore = new RestoreLanguage();
        using var data = new PublicSearchData();
        using var vm = GetVm();
        if (language == "ru") vm.SetLanguageRussianCommand.Execute(null);
        else vm.SetLanguageEnglishCommand.Execute(null);
        vm.FcSettingsExpanded = true;
        var suffix = width == 380 ? language : $"{width}-{language}";
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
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
            CaptureVisible(window, $"interaction-public-empty-{suffix}");
            var hint = page.FindControl<TextBlock>("PublicEmptyHint")!;
            var retry = page.FindControl<Button>("PublicRetry")!;
            Assert.False(retry.IsEffectivelyVisible);
            Assert.True(hint.IsEffectivelyVisible);
            Assert.InRange(hint.TextLayout.Width, 1, hint.Bounds.Width + 1);
            Assert.InRange(hint.TextLayout.Height, 1, hint.Bounds.Height + 1);
            AssertInside(hint, page);
            Assert.False(apply.IsEffectivelyVisible);
            var targetCount = page.FindControl<NumericUpDown>("PublicServerTarget")!;
            var latency = page.FindControl<NumericUpDown>("PublicServerLatency")!;
            Assert.Equal(1, targetCount.Minimum);
            Assert.Equal(50, targetCount.Maximum);
            Assert.Equal(50, latency.Minimum);
            Assert.Equal(2000, latency.Maximum);
            targetCount.Value = targetCount.Maximum;
            latency.Value = latency.Minimum;
            CheckBothTargets();
            await vm.FreeConfigsVm.RunSearchAsync((_, count, limit, _) =>
            {
                Assert.Equal(50, count);
                Assert.Equal(50, limit);
                return Task.FromResult(0);
            });
            CaptureVisible(window, $"interaction-public-no-candidates-{suffix}");
            Assert.Equal(Strings.FcNoCandidates, hint.Text);
            Assert.True(retry.IsEffectivelyVisible);
            Assert.Same(vm.FreeConfigsVm.RefreshCommand, retry.Command);
            AssertInside(retry, page);
            AssertInside(retry, retry.GetVisualAncestors().OfType<ScrollViewer>().First());
            AssertInside(hint, page);
            Assert.False(apply.IsEffectivelyVisible);
            await vm.FreeConfigsVm.RunSearchAsync((_, _, _, _) => Task.FromResult(12));
            Assert.Equal(Strings.FcNoMatches(12), vm.FreeConfigsVm.EmptySearchText);
            vm.FreeConfigsVm.SelectedFreeTabIndex = 1;
            CaptureVisible(window, $"interaction-public-saved-empty-{suffix}");
            Assert.Empty(vm.FreeConfigsVm.FooterStatus);
            Assert.False(apply.IsEffectivelyVisible);
            var search = page.FindControl<Button>("GoToPublicSearch")!;
            AssertInside(search, page);
            Assert.True(search.Focus());
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.FreeConfigsVm.IsSearchTab);
            Assert.False(vm.FreeConfigsVm.IsBusy);
            AssertInside(page.FindControl<Button>("FindPublicServers")!, options);
            await vm.FreeConfigsVm.RunSearchAsync((_, _, _, _) =>
                Task.FromException<int>(new IOException("Private-path@example.invalid")));
            Assert.Equal(Strings.FcSearchProblem, vm.FreeConfigsVm.EmptySearchText);
            Assert.Empty(vm.FreeConfigsVm.FooterStatus);
            var loads = 0;
            vm.FreeConfigsVm.FetchSearchPoolAsync = (_, _) =>
            {
                loads++;
                Assert.False(vm.FreeConfigsVm.CanRepeatSearch);
                return Task.FromException<FreeConfigAggregator.PoolResult>(new IOException("Private-path@example.invalid"));
            };
            Dispatcher.UIThread.RunJobs();
            ClickCenter(retry);
            await vm.FreeConfigsVm.RefreshCommand.ExecutionTask!;
            CaptureVisible(window, $"interaction-public-retry-{suffix}");
            Assert.Equal(1, loads);
            Assert.Equal(Strings.FcLoadFailed, hint.Text);
            Assert.DoesNotContain("Private", hint.Text);
            Assert.True(retry.IsEffectivelyVisible);
            AssertInside(retry, retry.GetVisualAncestors().OfType<ScrollViewer>().First());
            Assert.Equal(50, vm.FreeConfigsVm.LatencyGoalMaxPingMs);
            Assert.Equal(50, vm.FreeConfigsVm.LatencyGoalTarget);
            var loaded = 0;
            vm.FreeConfigsVm.FetchSearchPoolAsync = (_, _) =>
                Task.FromResult(new FreeConfigAggregator.PoolResult([], 2, loaded));
            await vm.FreeConfigsVm.RefreshCommand.ExecuteAsync(null);
            Assert.Equal(Strings.FcLoadFailed, vm.FreeConfigsVm.EmptySearchText);
            loaded++;
            await vm.FreeConfigsVm.RefreshCommand.ExecuteAsync(null);
            Assert.Equal(Strings.FcPartialLoad, vm.FreeConfigsVm.EmptySearchText);
            loaded++;
            await vm.FreeConfigsVm.RefreshCommand.ExecuteAsync(null);
            Assert.Equal(Strings.FcSourcesEmpty, vm.FreeConfigsVm.EmptySearchText);
            vm.FreeConfigsVm.ExcludeRu = true;
            vm.FreeConfigsVm.FetchSearchPoolAsync = (_, _) =>
                Task.FromResult(new FreeConfigAggregator.PoolResult([new() { CountryCode = "ru" }], 1, 1));
            await vm.FreeConfigsVm.RefreshCommand.ExecuteAsync(null);
            Assert.Equal(Strings.FcRegionExcluded, vm.FreeConfigsVm.EmptySearchText);
            Assert.True(vm.FreeConfigsVm.CanRepeatSearch);
            var stop = page.FindControl<Button>("StopPublicOperation")!;
            var stopped = false;
            await vm.FreeConfigsVm.RunSearchAsync((_, _, _, token) =>
            {
                vm.FreeConfigsVm.SelectedFreeTabIndex = 1;
                Dispatcher.UIThread.RunJobs();
                AssertInside(stop, page);
                Assert.True(stop.Focus());
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                stopped = token.IsCancellationRequested;
                return Task.FromResult(0);
            });
            Assert.True(stopped);
            Assert.False(stop.IsEffectivelyVisible);
            vm.FreeConfigsVm.SelectedFreeTabIndex = 0;
            Assert.Equal(Strings.FcStatusCancelled, vm.FreeConfigsVm.EmptySearchText);
            Assert.False(vm.FreeConfigsVm.CanRepeatSearch);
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
            CaptureVisible(window, $"interaction-public-{suffix}");
            AssertInside(apply, window);
            Assert.False(retry.IsEffectivelyVisible);
            var results = page.FindControl<ListBox>("ConfigsList")!;
            Assert.Single(results.Items);
            Assert.True(results.IsEffectivelyVisible);
            Assert.InRange(results.Bounds.Height, 22, page.Bounds.Height);
            AssertInside(results, window);
            CheckBothTargets();
            var previous = Assert.Single(results.Items);
            vm.FreeConfigsVm.FetchSearchPoolAsync = (_, _) =>
                Task.FromException<FreeConfigAggregator.PoolResult>(new TimeoutException("private"));
            await vm.FreeConfigsVm.RefreshCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Same(previous, Assert.Single(results.Items));
            options.ScrollToEnd();
            CaptureVisible(window, $"interaction-public-previous-{suffix}");
            Assert.Equal(Strings.FcShowPrevious, vm.FreeConfigsVm.FooterStatus);
            Assert.False(retry.IsEffectivelyVisible);
            AssertInside(results, window);
            CheckBothTargets();
            vm.FreeConfigsVm.FetchSearchPoolAsync = (_, _) =>
                Task.FromResult(new FreeConfigAggregator.PoolResult([], 2, 0));
            await vm.FreeConfigsVm.RefreshCommand.ExecuteAsync(null);
            Assert.Single(results.Items);
            Assert.Equal(Strings.FcShowPrevious, vm.FreeConfigsVm.FooterStatus);
            vm.FreeConfigsVm.SelectedFreeTabIndex = 1;
            Assert.Empty(vm.FreeConfigsVm.FooterStatus);
            vm.FreeConfigsVm.SelectedFreeTabIndex = 0;

            var warning = MainWindowViewModel.CreatePublicProxyWarning(window);
            if (width == 380)
            {
                warning.Width = 320;
                warning.Height = 300;
            }
            var decision = warning.ShowDialog<bool>(window);
            CaptureVisible(warning, $"interaction-warning-{suffix}");
            var scroll = warning.GetVisualDescendants().OfType<ScrollViewer>().First();
            Assert.True(scroll.Viewport.Height > 0);
            if (width == 520) Assert.True(scroll.Extent.Height <= scroll.Viewport.Height);
            scroll.ScrollToEnd();
            Dispatcher.UIThread.RunJobs();
            var advice = Assert.IsType<StackPanel>(scroll.Content).Children.Last();
            Assert.InRange(advice.TranslatePoint(new Point(0, advice.Bounds.Height), scroll)!.Value.Y,
                1, scroll.Bounds.Height + 1);
            var warningText = string.Join(" ", warning.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
            Assert.Contains(Strings.FcSecWarnBody, warningText);
            Assert.DoesNotContain("Telegram", warningText);
            var buttons = warning.GetVisualDescendants().OfType<Button>().Where(b => b.Content is string).ToArray();
            Assert.Equal(2, buttons.Length);
            foreach (var button in buttons) AssertInside(button, warning);
            Assert.True(buttons[0].IsFocused);
            Assert.Equal(Strings.FcSecWarnCancel, buttons[0].Content);
            Assert.True(buttons[1].Focus());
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
                Assert.False(reports.FindControl<Button>("ChangeReportsButton")!.IsEffectivelyVisible);
                AssertInside(reports.FindControl<TextBlock>("ReportsUnavailableText")!, reports);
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
        var vm = new SetupWizardViewModel(1350, WizardRouting.Include, (_, _) => { }, () => [result, firstRun], () => Task.CompletedTask)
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

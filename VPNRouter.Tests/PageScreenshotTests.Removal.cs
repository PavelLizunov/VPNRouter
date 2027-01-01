using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VPNRouter.App.Controls;
using VPNRouter.App.Localization;
using VPNRouter.App.ViewModels;
using VPNRouter.App.Views.Pages;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public partial class PageScreenshotTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void RefusedListWriteRetainsManualFeedAndBothSelections(bool readOnly)
    {
        var old = SafeMode.Enabled;
        try
        {
            var store = new InMemorySettingsStore();
            var settings = new AppSettings();
            settings.App.ConfigMode = "subscribe";
            settings.App.Subscriptions = [new()
            {
                Url = "https://feed.invalid/app", Name = "Received",
                Servers = [new() { Name = "A", Server = "a.invalid", Port = 443 }]
            }];
            settings.Vless.Servers = [new() { Name = "B", Server = "b.invalid", Port = 443 }];
            store.Save(settings, AppPaths.ConfigYamlPath);
            using var vm = new MainWindowViewModel(store);
            var manual = Assert.Single(vm.Servers);
            var feed = Assert.Single(vm.Subscriptions);
            var selected = Assert.Single(vm.SubscriptionServers);
            vm.SmpInput = "separate draft";
            vm.OpenServerDetailCommand.Execute(manual);
            var editor = vm.ServerDraft;
            int saves = store.SaveCount;
            SafeMode.Enabled = readOnly;
            store.FailSaves = !readOnly;
            vm.RemoveServerByEntryCommand.Execute(manual);
            Assert.Same(manual, Assert.Single(vm.Servers));
            Assert.Same(manual, vm.SelectedServer);
            Assert.Same(editor, vm.ServerDraft);
            feed.Enabled = false;
            Assert.True(feed.Enabled && feed.UnderlyingEntry.Enabled);
            vm.RemoveSubscriptionCommand.Execute(feed);
            Assert.Same(feed, Assert.Single(vm.Subscriptions));
            Assert.Same(selected, vm.SelectedSubscriptionServer);
            Assert.Equal("separate draft", vm.SmpInput);
            Assert.Equal(readOnly ? Strings.SourceListReadOnly : Strings.SourceListWriteFailed, vm.StatusText);
            Assert.Equal(saves, store.SaveCount);
            Assert.True(Assert.Single(store.Load(AppPaths.ConfigYamlPath).App.Subscriptions).Enabled);
        }
        finally { SafeMode.Enabled = old; }
    }

    [AvaloniaFact]
    public void ManualRemovalPreservesDependenciesAndRejectsLateSelectionChanges()
    {
        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(store);
        var via = new ServerViewModel(new VlessServerEntry { Name = "Via", Server = "via.invalid", OutboundId = "hop" });
        var exit = new ServerViewModel(new VlessServerEntry { Name = "Exit", Server = "end.invalid", DetourVia = "hop" });
        vm.Servers.Add(via);
        vm.Servers.Add(exit);
        vm.SelectedServer = exit;
        var saves = store.SaveCount;
        vm.RemoveServerByEntryCommand.Execute(via);
        Assert.Equal(2, vm.Servers.Count);
        Assert.Equal(Strings.SourceListInUse, vm.StatusText);
        store.BeforeConditionalPublish = () => vm.SelectedServer = via;
        vm.RemoveServerByEntryCommand.Execute(exit);
        Assert.Equal(2, vm.Servers.Count);
        Assert.Same(via, vm.SelectedServer);
        Assert.Equal(saves, store.SaveCount);
        store.BeforeConditionalPublish = null;
        vm.RemoveServerByEntryCommand.Execute(exit);
        Assert.Same(via, Assert.Single(vm.Servers));
        Assert.Equal("Via", Assert.Single(store.Load(AppPaths.ConfigYamlPath).Vless.Servers).Name);
    }

    private static void ClickCenter(Control control)
    {
        var root = TopLevel.GetTopLevel(control)!;
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), root)!.Value;
        root.MouseMove(point);
        root.MouseDown(point, MouseButton.Left);
        root.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static (TopLevel Root, Button Cancel, Button Remove) OpenRemoval(Window owner, object? item)
    {
        Dispatcher.UIThread.RunJobs();
        var trigger = Assert.Single(owner.GetVisualDescendants().OfType<RemovalButton>(), b =>
            b.IsEffectivelyVisible && ReferenceEquals(item, b.CommandParameter));
        trigger.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        AssertInside(trigger, owner);
        ClickCenter(trigger);
        var content = Assert.IsType<StackPanel>(Assert.IsType<Flyout>(trigger.Prompt).Content);
        var root = TopLevel.GetTopLevel(content)!;
        var actions = content.GetVisualDescendants().OfType<Button>().ToList();
        var cancel = Assert.Single(actions, b => Equals(b.Content, Strings.Cancel));
        var remove = Assert.Single(actions, b => Equals(b.Content, Strings.Remove));
        AssertInside(cancel, root);
        AssertInside(remove, root);
        Assert.True(cancel.IsFocused);
        return (root, cancel, remove);
    }

    [AvaloniaTheory]
    [InlineData("ru")]
    [InlineData("en")]
    public void RemovalUsesTheOriginalRowAndRejectsChangedJsonSelection(string language)
    {
        using var restore = new RestoreLanguage();
        using var vm = GetVm();
        if (language == "ru") vm.SetLanguageRussianCommand.Execute(null);
        else vm.SetLanguageEnglishCommand.Execute(null);
        var keep = new ServerViewModel { Name = "Office", Server = "keep.invalid" };
        var drop = new ServerViewModel { Name = "Office", Server = "remove.invalid" };
        vm.Servers.Add(keep);
        vm.Servers.Add(drop);
        vm.SelectedServer = keep;
        vm.SelectedServerModeIndex = 0;
        var owner = new Window { Width = 380, Height = 520, Content = new ServersPage { DataContext = vm } };
        try
        {
            owner.Show();
            var prompt = OpenRemoval(owner, drop);
            Assert.Equal(2, vm.Servers.Count);
            CaptureVisible(prompt.Root, $"interaction-delete-server-{language}");
            Assert.Contains(prompt.Root.GetVisualDescendants().OfType<TextBlock>(),
                t => t.Text?.Contains("remove.invalid", StringComparison.Ordinal) == true);
            prompt.Root.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            prompt.Root.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, vm.Servers.Count);
            ClickCenter(OpenRemoval(owner, drop).Remove);
            Assert.Same(keep, Assert.Single(vm.Servers));
            Assert.Same(keep, vm.SelectedServer);

            var first = new CustomConfigViewModel { Name = "Work" };
            var second = new CustomConfigViewModel { Name = "Work" };
            vm.CustomConfigs.Add(first);
            vm.CustomConfigs.Add(second);
            vm.SelectedServerModeIndex = 1;
            vm.SelectedCustomConfig = first;
            CaptureVisible(owner, $"interaction-custom-rows-{language}");
            prompt = OpenRemoval(owner, null);
            CaptureVisible(prompt.Root, $"interaction-custom-remove-{language}");
            vm.SelectedCustomConfig = second;
            ClickCenter(prompt.Remove);
            Assert.Equal(2, vm.CustomConfigs.Count);

            var source = new SubscriptionViewModel(new SubscriptionEntry
            {
                Name = "https://example.invalid/private-path",
                Url = "https://example.invalid/private-path"
            });
            vm.Subscriptions.Add(source);
            owner.Content = new SubscribePage { DataContext = vm };
            prompt = OpenRemoval(owner, source);
            CaptureVisible(prompt.Root, $"interaction-source-remove-{language}");
            var labels = prompt.Root.GetVisualDescendants().OfType<TextBlock>();
            Assert.Contains(labels, t => t.Text == "example.invalid");
            Assert.DoesNotContain(labels, t => t.Text?.Contains("private-path", StringComparison.Ordinal) == true);
            ClickCenter(prompt.Cancel);
            Assert.Same(source, Assert.Single(vm.Subscriptions));
            prompt = OpenRemoval(owner, source);
            source.Url = "https://example.invalid/another-private-path";
            ClickCenter(prompt.Remove);
            Assert.Same(source, Assert.Single(vm.Subscriptions));
        }
        finally { owner.Close(); }
    }

    [AvaloniaFact]
    public void StaleRemovalCannotDeleteAReplacementGroupOrProcess()
    {
        using var vm = GetVm();
        vm.NewCategoryName = "Office";
        vm.AddCategoryCommand.Execute(null);
        var original = vm.SelectedActiveAppGroup!;
        vm.AddCustomAppCommand.Execute("mail");
        var old = Assert.Single(original.Apps);
        vm.RemoveCategoryCommand.Execute(original);
        vm.NewCategoryName = "Office";
        vm.AddCategoryCommand.Execute(null);
        var replacement = vm.SelectedActiveAppGroup!;
        vm.AddCustomAppCommand.Execute("mail");
        vm.RemoveCustomAppCommand.Execute(old);
        vm.RemoveCategoryCommand.Execute(original);
        Assert.Contains(replacement, vm.ActiveAppGroups);
        Assert.Single(replacement.Apps);
    }
}

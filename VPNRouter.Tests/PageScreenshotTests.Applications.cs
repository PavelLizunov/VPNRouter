using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VPNRouter.App.ViewModels;
using VPNRouter.App.Views;
using VPNRouter.App.Views.Pages;

namespace VPNRouter.Tests;

public partial class PageScreenshotTests
{
    [AvaloniaTheory]
    [InlineData(380, 520, "ru")]
    [InlineData(520, 820, "ru")]
    [InlineData(380, 520, "en")]
    public void ProcessSelectionBelongsToTheVisibleGroupAndMode(int width, int height, string language)
    {
        using var restore = new RestoreLanguage();
        using var vm = GetVm();
        if (language == "ru") vm.SetLanguageRussianCommand.Execute(null);
        else vm.SetLanguageEnglishCommand.Execute(null);
        vm.IsSimpleMode = false;
        vm.SelectedTabIndex = 3;
        vm.IsSplitTunnel = true;
        vm.IsRoutingAppsModeInclude = true;
        var group = new AppGroupViewModel("Demo", "Fixture");
        group.Apps.Add(new AppItemViewModel("browser"));
        group.Apps.Add(new AppItemViewModel("browser-helper"));
        vm.AppGroups.Add(group);
        vm.SelectedActiveAppGroup = group;
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        try
        {
            window.Show();
            CaptureVisible(window, $"interaction-apps-{width}-{language}");
            var page = Assert.Single(window.GetVisualDescendants().OfType<ApplicationsPage>());
            var select = page.FindControl<Button>("SelectGroup")!;
            var clear = page.FindControl<Button>("ClearGroup")!;
            Assert.True(select.IsEffectivelyEnabled);
            Assert.False(clear.IsEffectivelyEnabled);
            var row = page.GetVisualDescendants().OfType<CheckBox>().Single(b => b.DataContext == group.Apps[0]);
            var name = row.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "browser");
            AssertInside(name, page);
            var p = name.TranslatePoint(new Point(name.Bounds.Width / 2, name.Bounds.Height / 2), window)!.Value;
            window.MouseMove(p);
            window.MouseDown(p, MouseButton.Left);
            window.MouseUp(p, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.True(group.Apps[0].IsChecked);
            Assert.Equal("1/2", group.SelectionCount);
            Assert.True(select.IsEffectivelyEnabled);
            Assert.True(clear.IsEffectivelyEnabled);
            CaptureVisible(window, $"interaction-apps-partial-{width}-{language}");
            ClickCenter(select);
            Assert.Equal("2/2", group.SelectionCount);
            Assert.False(select.IsEffectivelyEnabled);
            Assert.True(clear.IsEffectivelyEnabled);
            ClickCenter(clear);
            Assert.Equal("0/2", group.SelectionCount);
            Assert.True(select.IsEffectivelyEnabled);
            Assert.False(clear.IsEffectivelyEnabled);
            ClickCenter(name);
            Assert.Equal("1/2", group.SelectionCount);
            var category = page.FindControl<TextBox>("NewCategoryInput")!;
            var create = page.FindControl<Button>("NewCategoryButton")!;
            var issue = page.FindControl<TextBlock>("NewCategoryError")!;
            Assert.False(create.IsEffectivelyEnabled);
            Assert.True(category.Focus());
            void SubmitName(string value)
            {
                category.Text = value;
                Dispatcher.UIThread.RunJobs();
                Assert.True(create.IsEffectivelyEnabled);
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
            }
            SubmitName(" demo ");
            Assert.True(issue.IsEffectivelyVisible);
            AssertInside(issue, page);
            Assert.Equal(" demo ", category.Text);
            Assert.Same(group, vm.SelectedActiveAppGroup);
            AssertInside(create, page);
            CaptureVisible(window, $"interaction-apps-duplicate-{width}-{language}");
            SubmitName("Office");
            Assert.False(issue.IsEffectivelyVisible);
            Assert.False(create.IsEffectivelyEnabled);
            Assert.Equal("", category.Text);
            var target = vm.SelectedActiveAppGroup!;
            Assert.Equal("Office", target.Name);
            var button = page.FindControl<Button>("RunningProcessesButton")!;
            Dispatcher.UIThread.RunJobs();
            button.BringIntoView();
            CaptureVisible(window, $"interaction-apps-empty-{width}-{language}");
            Assert.False(page.FindControl<WrapPanel>("GroupActions")!.IsEffectivelyVisible);
            AssertInside(button, page);
            foreach (var label in new[] { "RunningProcessesLabel", "BrowseExeLabel" })
            {
                var text = page.FindControl<TextBlock>(label)!;
                AssertInside(text, text.FindAncestorOfType<Button>()!);
            }
            var input = page.FindControl<TextBox>("CustomAppInput")!;
            input.Text = "draft";
            var flyout = Assert.IsType<Flyout>(button.Flyout);
            page.QueryRunningProcesses = () => Task.FromResult(new List<string> { "browser", "mail", "mail-agent" });
            flyout.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            var content = Assert.IsType<StackPanel>(flyout.Content);
            var query = content.Children.OfType<TextBox>().Single();
            var list = content.Children.OfType<ListBox>().Single();
            var root = TopLevel.GetTopLevel(content)!;
            query.Text = "unknown";
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(list.Items);
            query.Text = "MAIL";
            CaptureVisible(root, $"interaction-processes-{width}-{language}");
            Assert.Equal(2, list.ItemCount);
            Assert.Empty(target.Apps);
            query.Text = "mail-agent";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("mail-agent", list.SelectedItem);
            Assert.True(query.Focus());
            root.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            root.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            CaptureVisible(window, $"interaction-apps-selected-{width}-{language}");
            Assert.True(Assert.Single(target.Apps).IsChecked);
            Assert.Equal("1/1", target.SelectionCount);
            Assert.Equal(2, group.Apps.Count);
            Assert.Equal("draft", input.Text);
            Assert.True(input.Focus());
            input.Text = "not-valid*";
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("not-valid*", input.Text);
            Assert.True(page.FindControl<TextBlock>("AppPickerError")!.IsEffectivelyVisible);
            Assert.Single(target.Apps);
            input.Text = "draft";
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(string.Empty, input.Text);
            Assert.Equal(2, target.Apps.Count);
            Assert.False(page.FindControl<Button>("AddCustomAppButton")!.IsEffectivelyEnabled);

            // External callers must not navigate away from the open preset. An
            // explicit submission from this page should reveal its destination.
            vm.SelectedActiveAppGroup = group;
            vm.AddCustomAppCommand.Execute("PinnedGame");
            Assert.Same(group, vm.SelectedActiveAppGroup);
            var custom = Assert.Single(vm.ActiveAppGroups, g => g.Name == "Custom Apps");
            foreach (var process in new[] { "PinnedGame", "OtherGame", "OtherGame" })
            {
                vm.SelectedActiveAppGroup = group;
                Dispatcher.UIThread.RunJobs();
                input.Text = process;
                var add = page.FindControl<Button>("AddCustomAppButton")!;
                add.BringIntoView();
                Dispatcher.UIThread.RunJobs();
                ClickCenter(add);
                var expected = OperatingSystem.IsWindows() ? process + ".exe" : process;
                Assert.Same(custom, vm.SelectedActiveAppGroup);
                Assert.True(Assert.Single(custom.Apps, a => a.ProcessName == expected).IsChecked);
                Assert.DoesNotContain(group.Apps, a => a.ProcessName == expected);
                Assert.Equal(string.Empty, input.Text);
            }
            vm.IsSplitTunnel = false;
            Dispatcher.UIThread.RunJobs();
            Assert.False(button.IsEffectivelyEnabled);
            Assert.False(button.Focus());
        }
        finally { window.Close(); }
    }
}

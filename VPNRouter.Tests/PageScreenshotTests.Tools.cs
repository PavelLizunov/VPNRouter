using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VPNRouter.App.Controls;
using VPNRouter.App.Localization;
using VPNRouter.App.ViewModels;
using VPNRouter.App.Views.Pages;

namespace VPNRouter.Tests;

public partial class PageScreenshotTests
{
    [AvaloniaTheory]
    [InlineData(380, 355, "ru")]
    [InlineData(380, 355, "en")]
    [InlineData(520, 655, "ru")]
    [InlineData(520, 655, "en")]
    public async Task ToolTabsAndActionsFitWithoutExecutingPlatformCommands(int width, int height, string language)
    {
        using var restore = new RestoreLanguage();
        using var vm = GetVm();
        if (language == "ru") vm.SetLanguageRussianCommand.Execute(null);
        else vm.SetLanguageEnglishCommand.Execute(null);
        vm.ZapretVersionText = "1.0.0";
        vm.ZapretStrategies = ["Example"];
        vm.ZapretStrategiesDisplay = [new ZapretStrategyDisplayItem { NameText = "Example", Glyph = "◌" }];
        vm.ZapretStrategyIndex = 0;
        vm.ShowHostsState((false, false, true));
        var tools = new ToolsPage { DataContext = vm };
        var tabs = tools.FindControl<ListBox>("ToolTabs")!;
        var window = new Window
        {
            Width = width, Height = height, Content = tools,
            RequestedThemeVariant = width == 380 ? ThemeVariant.Dark : ThemeVariant.Light
        };
        var tag = $"{width}-{language}";
        try
        {
            window.Show();
            // The test host can render the Windows pages on any OS. Override only
            // the visible tab headers, never platform availability in production.
            foreach (var item in tabs.Items.Cast<ListBoxItem>()) item.IsVisible = true;
            Dispatcher.UIThread.RunJobs();
            foreach (var item in tabs.Items.Cast<ListBoxItem>()) AssertInside(item, tabs);
            for (int page = 0; page < 3; page++)
            {
                vm.SelectedToolIndex = page;
                Dispatcher.UIThread.RunJobs();
                var active = Assert.Single(tools.GetVisualDescendants().OfType<DeferredPage>(), p => p.IsVisible);
                var view = Assert.IsAssignableFrom<UserControl>(active.Content);
                var scroll = view.FindControl<ScrollViewer>("ToolViewport")!;
                var primary = view.FindControl<Button>("ToolPrimary")!;
                CaptureVisible(window, $"interaction-tools-{page}-top-{tag}");
                AssertInside(primary, scroll);
                Assert.Equal(height > 420, view.FindControl<Viewbox>("ToolEmblem")!.IsVisible);
                if (page == 1)
                {
                    var toggle = view.FindControl<Button>("Zapret2AdvancedToggleButton")!;
                    toggle.BringIntoView();
                    Dispatcher.UIThread.RunJobs();
                    ClickCenter(toggle);
                    Assert.True(vm.Zapret2Vm.IsAdvancedExpanded);
                }
                var sections = view.FindControl<Panel>("ToolSections")!;
                var selectors = sections.Children.Cast<RadioButton>().ToArray();
                Assert.Equal(page == 0 ? 4 : 3, selectors.Length);
                for (int index = 0; index < selectors.Length; index++)
                {
                    var tab = selectors[index];
                    sections.BringIntoView();
                    Dispatcher.UIThread.RunJobs();
                    AssertInside(tab, scroll);
                    var label = Assert.IsType<TextBlock>(tab.Content);
                    AssertInside(label, tab);
                    Assert.InRange(label.TextLayout.Width, 1, label.Bounds.Width + 1);
                    Assert.InRange(label.TextLayout.Height, 1, label.Bounds.Height + 1);
                    ClickCenter(tab);
                    Assert.True(tab.IsChecked);
                    Assert.Equal(index, page switch
                    {
                        0 => vm.ZapretActiveTabIndex,
                        1 => vm.Zapret2Vm.ZapretActiveTabIndex,
                        _ => vm.TgProxyActiveTabIndex
                    });
                    scroll.ScrollToEnd();
                    if (page == 2 && index == 2)
                        await CaptureSettledAsync(window, $"interaction-tools-{page}-{index}-{tag}");
                    else
                        CaptureVisible(window, $"interaction-tools-{page}-{index}-{tag}");
                    Assert.InRange(scroll.Extent.Width, 1, scroll.Viewport.Width + 1);
                    if ((page == 0 && index == 1) || (page == 1 && index == 0))
                    {
                        var discord = view.FindControl<TextBlock>("DiscordHostsStatus")!;
                        var flowseal = view.FindControl<TextBlock>("FlowsealHostsStatus")!;
                        var issue = view.FindControl<TextBlock>("HostsReadIssue")!;
                        vm.ShowHostsState((false, false, false));
                        Dispatcher.UIThread.RunJobs();
                        Assert.True(issue.IsEffectivelyVisible);
                        Assert.False(discord.IsEffectivelyVisible);
                        Assert.False(flowseal.IsEffectivelyVisible);
                        Assert.Equal(Strings.HostsReadFailed, issue.Text);
                        vm.ShowHostsState((true, false, true));
                        Dispatcher.UIThread.RunJobs();
                        Assert.False(issue.IsEffectivelyVisible);
                        Assert.True(discord.IsEffectivelyVisible && flowseal.IsEffectivelyVisible);
                        Assert.Equal(Strings.HostsPresent, discord.Text);
                        Assert.Equal(Strings.HostsAbsent, flowseal.Text);
                        scroll.ScrollToEnd();
                        await CaptureSettledAsync(window, $"interaction-hosts-{page}-{tag}");
                        AssertInside(flowseal, scroll);
                        Assert.InRange(discord.TextLayout.Height, 1, discord.Bounds.Height + 1);
                        Assert.InRange(flowseal.TextLayout.Height, 1, flowseal.Bounds.Height + 1);
                        vm.ShowHostsState((false, true, true));
                        Dispatcher.UIThread.RunJobs();
                        Assert.Equal(Strings.HostsAbsent, discord.Text);
                        Assert.Equal(Strings.HostsPresent, flowseal.Text);
                        Assert.Null(vm.ToggleFlowsealHostsCommand.ExecutionTask);
                        vm.ShowHostsState((false, false, true));
                    }
                    if (page == 1 && index == 2)
                    {
                        var test = view.FindControl<Button>("TestHttps")!;
                        test.BringIntoView();
                        Dispatcher.UIThread.RunJobs();
                        AssertInside(test, scroll);
                        var text = Assert.IsType<TextBlock>(test.Content);
                        AssertInside(text, test);
                        Assert.InRange(text.TextLayout.Width, 1, text.Bounds.Width + 1);
                        Assert.InRange(text.TextLayout.Height, 1, text.Bounds.Height + 1);
                    }
                    if ((page == 0 && index == 3) || (page == 1 && index == 1))
                    {
                        var remove = view.FindControl<RemoveToolServicesButton>("RemoveToolServices")!;
                        AssertInside(remove, scroll);
                        ClickCenter(remove);
                        var panel = Assert.IsType<StackPanel>(Assert.IsType<Flyout>(remove.Prompt).Content);
                        var popup = TopLevel.GetTopLevel(panel)!;
                        var cancel = Assert.Single(panel.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, Strings.Cancel));
                        Assert.True(cancel.IsFocused);
                        AssertInside(cancel, popup);
                        if (page == 1) CaptureVisible(popup, $"interaction-tools-confirm-{tag}");
                        popup.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                        Dispatcher.UIThread.RunJobs();
                        Assert.Null(vm.RemoveZapretServiceCommand.ExecutionTask);
                        Assert.Null(vm.Zapret2Vm.RemoveZapretServiceCommand.ExecutionTask);
                    }
                    if (page == 2 && (index == 1 || index == 2))
                    {
                        var reopen = view.FindControl<Button>(index == 1 ? "ProxyVersionReopen" : "ProxyHelpReopen")!;
                        var steps = view.FindControl<TextBlock>("ProxyHelpSteps")!;
                        Assert.False(reopen.IsEffectivelyVisible);
                        Assert.Equal(Strings.TgProxySetupOnce, steps.Text);
                        vm.TgProxyVersionText = "1.2.3";
                        vm.TgProxyEnabled = true;
                        vm.TgProxyStatus = Strings.StatusRunning;
                        Dispatcher.UIThread.RunJobs();
                        Assert.False(reopen.IsEffectivelyVisible);
                        Assert.Equal(Strings.TgProxySetupNoKey, steps.Text);
                        vm.TgProxySecret = "EXAMPLE-TEST-DATA";
                        Dispatcher.UIThread.RunJobs();
                        Assert.True(reopen.IsEffectivelyVisible);
                        Assert.Same(vm.OpenTgProxyInTelegramCommand, reopen.Command);
                        Assert.Equal(Strings.TgProxySetupRunning, steps.Text);
                        scroll.ScrollToEnd();
                        await CaptureSettledAsync(window, $"interaction-proxy-{index}-active-{tag}");
                        Assert.Equal(Strings.StatusRunning, view.FindControl<TextBlock>("ProxyState")!.Text);
                        AssertInside(reopen, scroll);
                        var warning = view.FindControl<Border>("TelegramSchemeWarning")!;
                        vm.IsTelegramSchemeWarningVisible = true;
                        Dispatcher.UIThread.RunJobs();
                        Assert.True(warning.IsEffectivelyVisible);
                        vm.TgProxyEnabled = false;
                        vm.TgProxyStatus = Strings.Stopped;
                        Dispatcher.UIThread.RunJobs();
                        Assert.False(reopen.IsEffectivelyVisible);
                        Assert.False(warning.IsEffectivelyVisible);
                        vm.IsTelegramSchemeWarningVisible = false;
                        vm.TgProxySecret = "";
                    }
                    if (page == 2 && index == 1)
                    {
                        var version = view.FindControl<TextBlock>("ToolVersion")!;
                        Assert.Contains("TgProxy", version.Text);
                        Assert.DoesNotContain("·", version.Text);
                        var status = view.FindControl<TextBlock>("ProxyState")!;
                        Assert.Equal(language == "ru" ? "Остановлен" : "Stopped", status.Text);
                        vm.TgProxyVersionText = "2.0.0";
                        Dispatcher.UIThread.RunJobs();
                        Assert.Contains("2.0.0", version.Text);
                    }
                }
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ProxySecretReplacementCannotDiscloseOrOverwriteAChangedValue()
    {
        using var restore = new RestoreLanguage();
        using var vm = GetVm();
        vm.SetLanguageRussianCommand.Execute(null);
        var page = new TelegramPage { DataContext = vm };
        var window = new Window { Width = 380, Height = 355, Content = page };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var replace = page.FindControl<ReplaceProxySecretButton>("ReplaceSecret")!;
            Assert.False(replace.IsVisible);
            Assert.False(page.FindControl<Button>("CopySecret")!.IsVisible);
            Assert.True(page.FindControl<Button>("GenerateSecret")!.IsVisible);
            const string sample = "EXAMPLE-TEST-DATA";
            vm.TgProxySecret = sample;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal('●', page.FindControl<TextBox>("SecretField")!.PasswordChar);
            Assert.True(replace.IsVisible);
            replace.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            ClickCenter(replace);
            var prompt = Assert.IsType<StackPanel>(Assert.IsType<Flyout>(replace.Prompt).Content);
            CaptureVisible(TopLevel.GetTopLevel(prompt)!, "interaction-tools-key-380-ru");
            Assert.DoesNotContain(prompt.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text?.Contains(sample, StringComparison.Ordinal) == true);
            vm.TgProxySecret = "UPDATED-TEST-DATA";
            ClickCenter(Assert.Single(prompt.GetVisualDescendants().OfType<Button>(),
                button => Equals(button.Content, Strings.ProxyReplaceAccept)));
            Assert.Equal("UPDATED-TEST-DATA", vm.TgProxySecret);
        }
        finally { window.Close(); }
    }
}

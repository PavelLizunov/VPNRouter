using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VPNRouter.App.Views;
using VPNRouter.App.Views.Pages;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public sealed class BackgroundProbesLayoutTests
{
    private const int MainWidth = 520;
    private const int MainHeight = 760;
    private const int DialogWidth = 360;
    private const int DialogHeight = 640;

    [AvaloniaTheory]
    [InlineData(true, "ru", false)]
    [InlineData(true, "ru", true)]
    [InlineData(true, "en", false)]
    [InlineData(true, "en", true)]
    [InlineData(false, "ru", false)]
    [InlineData(false, "ru", true)]
    [InlineData(false, "en", false)]
    [InlineData(false, "en", true)]
    public void MainWindow_ProbesBanner_VisibleWithQuickOffInBothModesWhenEnabled(bool simple, string language, bool enabled)
    {
        using var context = new BackgroundProbesContext(probesEnabled: enabled, language: language);
        var vm = context.Vm;
        vm.IsSimpleMode = simple;

        var window = new MainWindow
        {
            DataContext = vm,
            Width = enabled ? MainWidth : 380,
            Height = enabled ? MainHeight : 640,
        };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            var status = ExpectedStatus(language, enabled);
            Assert.Equal(enabled, vm.ProbesEnabled);
            Assert.Equal(enabled, vm.ShowProbesBanner);
            Assert.Equal(status, vm.ProbesStatus);

            var banner = window.FindControl<Border>("BackgroundProbesBanner");
            var button = window.FindControl<Button>("BackgroundProbesButton");
            var quickOff = window.FindControl<Button>("QuickDisableBackgroundProbesButton");
            Assert.NotNull(banner);
            Assert.NotNull(button);
            Assert.NotNull(quickOff);

            if (enabled)
            {
                var activeBanner = ExpectedActiveBanner(language);
                Assert.True(banner!.IsEffectivelyVisible);
                Assert.Contains("active", banner.Classes);
                Assert.True(button!.IsEffectivelyVisible);
                Assert.True(quickOff!.IsEffectivelyVisible);
                Assert.True(quickOff.IsEffectivelyEnabled);
                Assert.Equal(activeBanner, vm.ProbesBannerText);
                Assert.Equal(activeBanner, AutomationProperties.GetName(button));
                Assert.Same(vm.DisableBackgroundProbesCommand, quickOff.Command);

                var dot = window.FindControl<Border>("ProbesActiveDot")!;
                AssertVisibleWithin(dot, window, "ProbesActiveDot");
                AssertVisibleWithin(button, window, "BackgroundProbesButton");
                AssertVisibleWithin(quickOff, window, "QuickDisableBackgroundProbesButton");
                AssertButtonLabel(button, activeBanner, "BackgroundProbesButton");
                AssertButtonLabel(quickOff, vm.ProbesQuickOff, "QuickDisableBackgroundProbesButton");

                // Clicking quick-off turns it off immediately in-place.
                quickOff.Command!.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.False(vm.ProbesEnabled);
                Assert.False(banner.IsEffectivelyVisible);
            }
            else
            {
                Assert.False(banner!.IsEffectivelyVisible);
                Assert.False(button!.IsEffectivelyVisible);
                Assert.False(quickOff!.IsEffectivelyVisible);

                var menu = window.FindControl<Button>("OverflowMenuButton")!;
                var flyout = Assert.IsType<Flyout>(menu.Flyout);
                flyout.ShowAt(menu);
                Dispatcher.UIThread.RunJobs();
                var panel = Assert.IsType<Border>(flyout.Content);
                var menuItem = panel.GetVisualDescendants().OfType<Button>()
                    .Single(b => b.Name == "BackgroundProbesMenuItem");
                Assert.Equal(status, menuItem.Content);
                Assert.Same(vm.ShowBackgroundProbesCommand, menuItem.Command);
                flyout.Hide();
            }

            Assert.Equal(0, context.ProbeCalls);
            Assert.Equal(0, context.PostCalls);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData("ru", false, true)]
    [InlineData("ru", true, true)]
    [InlineData("en", false, true)]
    [InlineData("en", true, true)]
    [InlineData("ru", false, false)]
    [InlineData("en", false, false)]
    public void BackgroundProbesWindow_Narrow_ShowsDisclosuresActionAndPlatformNotice(
        string language, bool enabled, bool platformSupported)
    {
        using var context = new BackgroundProbesContext(
            probesEnabled: enabled, platformSupported: platformSupported, language: language);
        var vm = context.Vm;

        var window = new BackgroundProbesWindow
        {
            DataContext = vm,
            Width = DialogWidth,
            Height = DialogHeight,
        };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            var status = ExpectedStatus(language, enabled);
            var action = ExpectedAction(language, enabled);
            Assert.Equal(ExpectedTitle(language), window.Title);
            Assert.Equal(enabled, vm.ProbesEnabled);
            Assert.Equal(status, vm.ProbesStatus);
            Assert.Equal(action, vm.ProbesAction);

            var statusText = window.FindControl<TextBlock>("ProbesStatusText")!;
            Assert.Equal(status, statusText.Text);
            AssertVisibleWithin(statusText, window, "ProbesStatusText");
            AssertTextFits(statusText, "ProbesStatusText");

            var unsupportedNotice = window.FindControl<Border>("ProbesUnsupportedNotice")!;
            Assert.Equal(!platformSupported, unsupportedNotice.IsEffectivelyVisible);

            var change = window.FindControl<Button>("ChangeProbesButton")!;
            Assert.Equal(platformSupported, change.IsEffectivelyEnabled);
            Assert.Equal(enabled, change.Classes.Contains("revoke"));
            AssertVisibleWithin(change, window, "ChangeProbesButton");
            AssertButtonLabel(change, action, "ChangeProbesButton");

            var close = window.FindControl<Button>("CloseProbesButton")!;
            AssertVisibleWithin(close, window, "CloseProbesButton");
            AssertButtonLabel(close, vm.ProbesClose, "CloseProbesButton");

            var endpoint = window.FindControl<TextBlock>("ProbesEndpointText")!;
            Assert.Equal(BackgroundProbes.Endpoint, endpoint.Text);

            var toggle = window.FindControl<Button>("ToggleProbesExampleButton")!;
            var examplePanel = window.FindControl<StackPanel>("ProbesExamplePanel")!;
            var sample = window.FindControl<TextBox>("ProbesSampleTextBox")!;
            Assert.False(examplePanel.IsEffectivelyVisible);
            Assert.Equal(vm.ProbesSampleJson, sample.Text);

            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(examplePanel.IsEffectivelyVisible);
            Assert.True(sample.IsEffectivelyVisible);

            Assert.Equal(0, context.ProbeCalls);
            Assert.Equal(0, context.PostCalls);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData("ru")]
    [InlineData("en")]
    public void NarrowDiagnosticsSupportSectionLetsUsersOpenBackgroundProbes(string language)
    {
        using var context = new BackgroundProbesContext(probesEnabled: false, language: language);
        var vm = context.Vm;
        vm.IsSimpleMode = false;
        vm.SelectedSettingsIndex = 4;
        var page = new NetworkPage { DataContext = vm };
        var window = new Window { Content = page, Width = 380, Height = 640 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var action = page.FindControl<Button>("NetworkBackgroundProbesButton")!;
            var scroll = action.GetVisualAncestors().OfType<ScrollViewer>().First();
            scroll.ScrollToEnd();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            Assert.Same(vm.ShowBackgroundProbesCommand, action.Command);
            AssertVisibleWithin(action, window, "NetworkBackgroundProbesButton");
            AssertButtonLabel(action, ExpectedStatus(language, false), "NetworkBackgroundProbesButton");
        }
        finally { window.Close(); }
    }

    private static string ExpectedTitle(string language) =>
        language == "ru" ? "Помочь проекту" : "Help the project";

    private static string ExpectedStatus(string language, bool enabled) =>
        language == "ru"
            ? (enabled ? "Помочь проекту · Вкл." : "Помочь проекту · Выкл.")
            : (enabled ? "Help the project · On" : "Help the project · Off");

    private static string ExpectedActiveBanner(string language) =>
        language == "ru"
            ? "Помочь проекту: вкл. · ninitux.com"
            : "Help the project: on · ninitux.com";

    private static string ExpectedAction(string language, bool enabled) =>
        language == "ru"
            ? (enabled ? "Выключить фоновые проверки" : "Включить на этом устройстве")
            : (enabled ? "Turn off background probes" : "Enable on this device");

    private static Rect BoundsIn(Control control, Visual relativeTo) =>
        new(control.TranslatePoint(default, relativeTo)!.Value, control.Bounds.Size);

    private static void AssertVisibleWithin(Control control, Window window, string name)
    {
        Assert.True(control.IsEffectivelyVisible, $"{name} is not visible.");
        Assert.True(control.Bounds.Width > 0 && control.Bounds.Height > 0,
            $"{name} has empty bounds {control.Bounds.Width:0.#}x{control.Bounds.Height:0.#}.");

        var rect = BoundsIn(control, window);
        Assert.True(rect.Left >= -0.5 && rect.Right <= window.ClientSize.Width + 0.5,
            $"{name} spans x {rect.Left:0.#}..{rect.Right:0.#} in a {window.ClientSize.Width:0.#} px window.");
        Assert.True(rect.Top >= -0.5 && rect.Bottom <= window.ClientSize.Height + 0.5,
            $"{name} spans y {rect.Top:0.#}..{rect.Bottom:0.#} in a {window.ClientSize.Height:0.#} px window.");
    }

    private static void AssertButtonLabel(Button button, string expected, string name)
    {
        var label = button.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == expected);
        Assert.True(label.IsEffectivelyVisible, $"{name} label is not visible.");
        Assert.True(label.Bounds.Width > 0 && label.Bounds.Height > 0,
            $"{name} label has empty bounds {label.Bounds.Width:0.#}x{label.Bounds.Height:0.#}.");
        AssertTextFits(label, $"{name} label");
    }

    private static void AssertTextFits(TextBlock text, string name)
    {
        Assert.True(text.TextLayout.Width <= text.Bounds.Width + 1.5,
            $"{name} needs {text.TextLayout.Width:0.#} px width in {text.Bounds.Width:0.#} px.");
        Assert.True(text.TextLayout.Height <= text.Bounds.Height + 1.5,
            $"{name} needs {text.TextLayout.Height:0.#} px height in {text.Bounds.Height:0.#} px.");
    }
}

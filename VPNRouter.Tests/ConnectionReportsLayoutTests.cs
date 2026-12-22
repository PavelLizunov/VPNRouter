using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VPNRouter.App.Views;
using VPNRouter.App.Views.Pages;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

// Deterministic headless cover for the active-only reports banner in Simple/Advanced and the narrow consent dialog in RU/EN off/on.
[Collection(SafeModeStateCollection.Name)]
public sealed class ConnectionReportsLayoutTests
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
    public void MainWindow_ReportsBanner_HighlightsOnlyWhenEnabled(bool simple, string language, bool enabled)
    {
        using var context = new ConnectionReportsContext(enabled, language);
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
            Assert.Equal(simple, vm.IsSimpleMode);
            Assert.Equal(enabled, vm.ReportsEnabled);
            Assert.Equal(enabled, vm.ShowReportsBanner);
            Assert.Equal(status, vm.ReportsStatus);

            var banner = window.FindControl<Border>("ConnectionReportsBanner");
            var button = window.FindControl<Button>("ConnectionReportsButton");
            Assert.NotNull(banner);
            Assert.NotNull(button);

            SaveFrame(window, $"connection-reports-{(simple ? "simple" : "advanced")}-{language}-{(enabled ? "on" : "off")}");

            if (enabled)
            {
                var activeBanner = ExpectedActiveBanner(language);
                Assert.True(banner!.IsEffectivelyVisible);
                Assert.True(banner.Classes.Contains("active"));
                Assert.True(button!.IsEffectivelyVisible);
                Assert.True(button.IsEffectivelyEnabled);
                Assert.True(button.Classes.Contains("reports-strip"));
                Assert.True(button.Classes.Contains("active"));
                Assert.Equal(activeBanner, vm.ReportsBannerText);
                Assert.Equal(activeBanner, AutomationProperties.GetName(button));
                Assert.NotNull(button.Command);
                Assert.True(button.Command!.CanExecute(null));

                var dot = window.FindControl<Border>("ReportsActiveDot");
                Assert.NotNull(dot);
                AssertVisibleWithin(dot!, window, "ReportsActiveDot");
                AssertVisibleWithin(button, window, "ConnectionReportsButton");
                AssertButtonLabel(button, activeBanner, "ConnectionReportsButton");
            }
            else
            {
                Assert.False(banner!.IsEffectivelyVisible);
                Assert.False(button!.IsEffectivelyVisible);

                var menu = window.FindControl<Button>("OverflowMenuButton")!;
                var flyout = Assert.IsType<Flyout>(menu.Flyout);
                flyout.ShowAt(menu);
                Dispatcher.UIThread.RunJobs();
                var panel = Assert.IsType<Border>(flyout.Content);
                var menuItem = panel.GetVisualDescendants().OfType<Button>()
                    .Single(b => b.Name == "ConnectionReportsMenuItem");
                Assert.Equal(status, menuItem.Content);
                Assert.Same(vm.ShowConnectionReportsCommand, menuItem.Command);
                flyout.Hide();
            }

            Assert.Equal(0, context.Handler.Requests);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData("ru", false)]
    [InlineData("ru", true)]
    [InlineData("en", false)]
    [InlineData("en", true)]
    public void ConnectionReportsWindow_Narrow_ShowsLocalizedStatusAndAction(string language, bool enabled)
    {
        using var context = new ConnectionReportsContext(enabled, language);
        var vm = context.Vm;

        var window = new ConnectionReportsWindow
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
            Assert.Equal(enabled, vm.ReportsEnabled);
            Assert.Equal(enabled, vm.ReportsIsRevokeAction);
            Assert.Equal(status, vm.ReportsStatus);
            Assert.Equal(action, vm.ReportsAction);

            var statusText = window.FindControl<TextBlock>("ReportsStatusText");
            Assert.NotNull(statusText);
            Assert.True(statusText!.IsEffectivelyVisible);
            Assert.Equal(status, statusText.Text);
            AssertTextFits(statusText, "ReportsStatusText");
            AssertVisibleWithin(statusText, window, "ReportsStatusText");

            var badge = window.FindControl<Border>("ReportsStateBadge");
            Assert.NotNull(badge);
            Assert.Equal(enabled, badge!.Classes.Contains("active"));
            AssertVisibleWithin(badge, window, "ReportsStateBadge");

            var change = window.FindControl<Button>("ChangeReportsButton");
            Assert.NotNull(change);
            Assert.True(change!.IsEffectivelyVisible);
            Assert.True(change.IsEffectivelyEnabled);
            Assert.Equal(enabled, change.Classes.Contains("revoke"));
            Assert.Equal(action, AutomationProperties.GetName(change));
            Assert.NotNull(change.Command);
            Assert.True(change.Command!.CanExecute(null));
            AssertVisibleWithin(change, window, "ChangeReportsButton");
            AssertButtonLabel(change, action, "ChangeReportsButton");

            var close = window.FindControl<Button>("CloseReportsButton");
            Assert.NotNull(close);
            Assert.True(close!.IsEffectivelyVisible);
            AssertVisibleWithin(close, window, "CloseReportsButton");
            AssertButtonLabel(close, vm.ReportsClose, "CloseReportsButton");

            var endpoint = window.FindControl<TextBlock>("ReportsEndpointText");
            Assert.NotNull(endpoint);
            Assert.Equal(ConnectionReports.Endpoint, endpoint!.Text);
            Assert.Equal(vm.ReportsEndpoint, endpoint.Text);
            AssertVisibleWithin(endpoint, window, "ReportsEndpointText");

            var toggle = window.FindControl<Button>("ToggleExampleButton")!;
            var examplePanel = window.FindControl<StackPanel>("ReportsExamplePanel")!;
            var showLabel = window.FindControl<TextBlock>("ShowExampleLabel")!;
            var hideLabel = window.FindControl<TextBlock>("HideExampleLabel")!;
            AssertVisibleWithin(toggle, window, "ToggleExampleButton");
            Assert.False(examplePanel.IsEffectivelyVisible);
            Assert.True(showLabel.IsEffectivelyVisible);
            Assert.False(hideLabel.IsEffectivelyVisible);

            var sample = window.FindControl<TextBox>("ReportsSampleTextBox");
            Assert.NotNull(sample);
            Assert.Equal(vm.ReportsSampleJson, sample!.Text);
            Assert.False(string.IsNullOrWhiteSpace(sample.Text));

            var error = window.FindControl<TextBlock>("ReportsSaveErrorText");
            Assert.NotNull(error);
            Assert.False(error!.IsEffectivelyVisible);

            SaveFrame(window, $"connection-reports-dialog-narrow-{language}-{(enabled ? "on" : "off")}");

            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(examplePanel.IsEffectivelyVisible);
            Assert.False(showLabel.IsEffectivelyVisible);
            Assert.True(hideLabel.IsEffectivelyVisible);
            Assert.True(sample.IsEffectivelyVisible);
            Assert.Equal(0, context.Handler.Requests);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(true, "ru")]
    [InlineData(false, "en")]
    public void FailedResetIsVisibleOnBothHomeScreens(bool simple, string language)
    {
        using var context = new ConnectionReportsContext(true, language) { CanWrite = false };
        var vm = context.Vm;
        vm.IsSimpleMode = simple;
        var launched = false;
        vm.LaunchRestart = _ => launched = true;
        vm.ExitAfterMenuRestart = _ => { };
        var window = new MainWindow { DataContext = vm, Width = 380, Height = 560 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var banner = window.FindControl<Border>("ConnectionReportsBanner")!;
            var warning = window.FindControl<TextBlock>("ReportsWarning")!;
            Assert.True(banner.IsEffectivelyVisible);
            Assert.False(warning.IsEffectivelyVisible);
            vm.ResetConfigCommand.Execute(null);
            vm.ResetConfigCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.False(launched);
            Assert.False(vm.ReportsEnabled);
            Assert.True(vm.ShowReportsBanner);
            Assert.True(banner.IsEffectivelyVisible);
            Assert.True(banner.Classes.Contains("error"));
            Assert.Equal(VPNRouter.Core.Localization.Strings.ReportsResetError, warning.Text);
            AssertVisibleWithin(warning, window, "ReportsWarning");
            AssertTextFits(warning, "ReportsWarning");
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("ru")]
    [InlineData("en")]
    public void NarrowDiagnosticsLetsUsersOpenReports(string language)
    {
        using var context = new ConnectionReportsContext(false, language);
        var vm = context.Vm;
        vm.IsSimpleMode = false;
        vm.SelectedSettingsIndex = 4;
        var page = new NetworkPage { DataContext = vm };
        var window = new Window { Content = page, Width = 380, Height = 640 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var action = page.FindControl<Button>("NetworkConnectionReportsButton")!;
            var scroll = action.GetVisualAncestors().OfType<ScrollViewer>().First();
            scroll.ScrollToEnd();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Same(vm.ShowConnectionReportsCommand, action.Command);
            AssertVisibleWithin(action, window, "NetworkConnectionReportsButton");
            AssertButtonLabel(action, ExpectedStatus(language, false), "NetworkConnectionReportsButton");
            SaveFrame(window, $"connection-reports-diagnostics-{language}");
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("ru")]
    [InlineData("en")]
    public void FailedRevocationAtMinimumSizeLeavesRetryAndWarningVisible(string language)
    {
        using var context = new ConnectionReportsContext(true, language) { CanWrite = false };
        var vm = context.Vm;
        var owner = new MainWindow { DataContext = vm, Width = 380, Height = 640 };
        owner.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            vm.ShowConnectionReportsCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.IsType<ConnectionReportsWindow>(owner.ReportsDialog);
            dialog.Width = dialog.MinWidth;
            dialog.Height = dialog.MinHeight;
            var action = dialog.FindControl<Button>("ChangeReportsButton")!;
            action.Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();
            dialog.UpdateLayout();
            Assert.False(vm.ReportsEnabled);
            Assert.True(vm.ShowReportsBanner);
            Assert.True(vm.ReportsIsRevokeAction);
            Assert.True(action.Classes.Contains("revoke"));
            Assert.Equal(new[] { false }, context.Writes);
            var error = dialog.FindControl<TextBlock>("ReportsSaveErrorText")!;
            AssertVisibleWithin(error, dialog, "ReportsSaveErrorText");
            AssertTextFits(error, "ReportsSaveErrorText");
            AssertVisibleWithin(action, dialog, "ChangeReportsButton");
            AssertButtonLabel(action, ExpectedAction(language, true), "ChangeReportsButton");
            AssertVisibleWithin(dialog.FindControl<Button>("CloseReportsButton")!, dialog, "CloseReportsButton");
            SaveFrame(dialog, $"connection-reports-failed-revocation-{language}");
            dialog.Close();
            Dispatcher.UIThread.RunJobs();
            owner.UpdateLayout();
            var banner = owner.FindControl<Border>("ConnectionReportsBanner")!;
            var warning = owner.FindControl<TextBlock>("ReportsWarning")!;
            Assert.True(banner.IsEffectivelyVisible);
            Assert.True(banner.Classes.Contains("error"));
            AssertVisibleWithin(warning, owner, "ReportsWarning");
            Assert.Equal(vm.ReportsSaveError, warning.Text);
        }
        finally
        {
            if (owner.ReportsDialog is { IsVisible: true } open) open.Close();
            owner.Close();
        }
    }

    private static string ExpectedTitle(string language) =>
        language == "ru" ? "Отчёты о подключении" : "Connection reports";

    private static string ExpectedStatus(string language, bool enabled) =>
        language == "ru"
            ? (enabled ? "Отчёты о подключении · Вкл." : "Отчёты о подключении · Выкл.")
            : (enabled ? "Connection reports · On" : "Connection reports · Off");

    private static string ExpectedActiveBanner(string language) =>
        language == "ru"
            ? "Отчёты о подключении включены · ninitux.com"
            : "Connection reports on · ninitux.com";

    private static string ExpectedAction(string language, bool enabled) =>
        language == "ru"
            ? (enabled ? "Выключить отчёты" : "Включить на этом устройстве")
            : (enabled ? "Turn off reports" : "Enable on this device");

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

    private static void SaveFrame(Window window, string name)
    {
        using var bitmap = window.CaptureRenderedFrame()
            ?? throw new InvalidOperationException("CaptureRenderedFrame returned null.");
        Assert.True(bitmap.PixelSize.Width > 0 && bitmap.PixelSize.Height > 0,
            $"{name} rendered an empty frame.");
        bitmap.Save(Path.Combine(ScreenshotHelper.ScreenshotsDir, $"{name}.png"), PngBitmapEncoderOptions.Default);
    }
}

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VPNRouter.App.ViewModels;
using VPNRouter.App.Views;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Strings = VPNRouter.App.Localization.Strings;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public sealed class ConnectionReportsViewModelTests
{
    [AvaloniaFact]
    public async Task PreviewAndDismissalDoNotConsentOrSend()
    {
        using var context = new ConnectionReportsContext();
        var vm = context.Vm;
        var opened = 0;
        vm.ChangeReportsConsentCommand.Execute(null);
        vm.ShowConnectionReportsCommand.Execute(null); // No view attached.
        vm.ChangeReportsConsentCommand.Execute(null);
        vm.ConnectionReportsRequested += () => opened++;
        vm.ShowConnectionReportsCommand.Execute(null);
        vm.ShowConnectionReportsCommand.Execute(null);
        Assert.Equal(1, opened);
        Assert.False(vm.ReportsEnabled);
        Assert.True(vm.ReportsAvailable);
        Assert.Equal(ConnectionReports.Endpoint, vm.ReportsEndpoint);
        Assert.Contains("\"result\":\"verified\"", vm.ReportsSampleJson);
        Strings.Lang = "ru";
        Assert.Equal("Отчёты о подключении · Выкл.", vm.ReportsStatus);
        Assert.Contains("IP", vm.ReportsNetwork);
        Strings.Lang = "en";
        Assert.Equal("Connection reports · Off", vm.ReportsStatus);
        Assert.Contains("ninitux.com", vm.ReportsScope);
        vm.CloseConnectionReports();
        vm.ChangeReportsConsentCommand.Execute(null);
        Assert.Empty(context.Writes);
        Assert.Null(context.Reports.Begin());
        await context.Reports.WaitForSendAsync();
        Assert.Equal(0, context.Handler.Requests);
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Escape)]
    [InlineData(PhysicalKey.Enter)]
    public void OpeningAndPressingAKeyCannotEnableReports(PhysicalKey key)
    {
        using var context = new ConnectionReportsContext();
        var vm = context.Vm;
        var window = new MainWindow { DataContext = vm, Width = 380, Height = 640 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.ShowReportsBanner);
            var menu = window.FindControl<Button>("OverflowMenuButton")!;
            var flyout = Assert.IsType<Flyout>(menu.Flyout);
            flyout.ShowAt(menu);
            Dispatcher.UIThread.RunJobs();
            var panel = Assert.IsType<Border>(flyout.Content);
            panel.GetVisualDescendants().OfType<Button>()
                .Single(b => b.Name == "MenuDiagnosticsSection")
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var menuItem = panel.GetVisualDescendants().OfType<Button>()
                .Single(b => b.Name == "ConnectionReportsMenuItem");
            Assert.True(menuItem.IsEffectivelyVisible);
            menuItem.Command!.Execute(null);
            flyout.Hide();
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.IsType<ConnectionReportsWindow>(window.ReportsDialog);
            Assert.Same(vm, dialog.DataContext);
            Assert.True(dialog.IsVisible);
            dialog.KeyPressQwerty(key, RawInputModifiers.None);
            // Escape or Enter on the focused Close button can close the modal on key down.
            if (dialog.IsVisible) dialog.KeyReleaseQwerty(key, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            if (key == PhysicalKey.Escape) Assert.False(dialog.IsVisible);
            if (dialog.IsVisible) dialog.Close();
            vm.ChangeReportsConsentCommand.Execute(null);
            Assert.Empty(context.Writes);
            Assert.False(vm.ReportsEnabled);
            Assert.Equal(0, context.Handler.Requests);
        }
        finally
        {
            if (window.ReportsDialog is { IsVisible: true } open) open.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ConsentChangesRefreshBindingsAndDoNotEnterSettings()
    {
        using var context = new ConnectionReportsContext();
        var vm = context.Vm;
        var saves = context.Store.SaveCount;
        var changes = new List<string?>();
        vm.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        vm.ConnectionReportsRequested += () => { };
        vm.ShowConnectionReportsCommand.Execute(null);
        Assert.False(vm.ShowReportsBanner);
        Assert.False(vm.ReportsIsRevokeAction);
        vm.ChangeReportsConsentCommand.Execute(null);
        Assert.True(vm.ReportsEnabled);
        Assert.True(vm.ShowReportsBanner);
        Assert.True(vm.ReportsIsRevokeAction);
        Assert.Contains("ninitux.com", vm.ReportsBannerText);
        Assert.Contains(nameof(vm.ReportsStatus), changes);
        Assert.Contains(nameof(vm.ReportsBannerText), changes);
        Assert.Contains(nameof(vm.ShowReportsBanner), changes);
        Assert.Contains(nameof(vm.ReportsIsRevokeAction), changes);
        Assert.Contains(nameof(vm.ReportsAction), changes);
        Assert.NotNull(context.Reports.Begin());
        vm.ChangeReportsConsentCommand.Execute(null);
        Assert.False(vm.ReportsEnabled);
        Assert.False(vm.ShowReportsBanner);
        Assert.False(vm.ReportsIsRevokeAction);
        Assert.Null(context.Reports.Begin());
        Assert.Equal(new[] { true, false }, context.Writes);
        Assert.Equal(saves, context.Store.SaveCount);
        Assert.Equal(0, context.Handler.Requests);
    }

    [AvaloniaFact]
    public void PersistenceFailureStaysOffAndReopeningRetriesTheOriginalRevocation()
    {
        using var context = new ConnectionReportsContext();
        var vm = context.Vm;
        vm.ConnectionReportsRequested += () => { };
        vm.ShowConnectionReportsCommand.Execute(null);
        context.CanWrite = false;
        vm.ChangeReportsConsentCommand.Execute(null);
        Assert.True(vm.HasReportsSaveError);
        Assert.False(vm.ReportsEnabled);
        Assert.NotEmpty(vm.ReportsSaveError);
        context.CanWrite = true;
        vm.ChangeReportsConsentCommand.Execute(null);
        Assert.True(vm.ReportsEnabled);
        Assert.False(vm.HasReportsSaveError);
        var disable = vm.ReportsAction;
        context.CanWrite = false;
        vm.ChangeReportsConsentCommand.Execute(null);
        Assert.False(vm.ReportsEnabled);
        Assert.True(vm.ShowReportsBanner);
        Assert.True(vm.ReportsIsRevokeAction);
        Assert.Null(context.Reports.Begin());
        vm.CloseConnectionReports();
        vm.ShowConnectionReportsCommand.Execute(null);
        Assert.True(vm.HasReportsSaveError);
        Assert.Equal(disable, vm.ReportsAction);
        context.CanWrite = true;
        vm.ChangeReportsConsentCommand.Execute(null);
        Assert.False(vm.ReportsEnabled);
        Assert.False(vm.HasReportsSaveError);
        Assert.Equal(new[] { true, true, false, false }, context.Writes);
    }

    [AvaloniaFact]
    public void FullResetRequiresPersistingRevocationBeforeRestart()
    {
        using var context = new ConnectionReportsContext(enabled: true);
        var vm = context.Vm;
        var launches = 0;
        vm.LaunchRestart = _ => launches++;
        vm.ExitAfterMenuRestart = _ => { };
        context.CanWrite = false;
        vm.ResetConfigCommand.Execute(null);
        Assert.True(vm.ReportsEnabled);
        vm.ResetConfigCommand.Execute(null);
        Assert.False(vm.ReportsEnabled);
        Assert.True(vm.HasReportsSaveError);
        Assert.Equal(0, launches);
        context.CanWrite = true;
        vm.ResetConfigCommand.Execute(null);
        vm.ResetConfigCommand.Execute(null);
        Assert.Equal(1, launches);
        Assert.Equal(new[] { false, false }, context.Writes);
    }

    [AvaloniaFact]
    public void ResetWithoutASenderStillClearsTheMarkerBeforeRestarting()
    {
        using var context = new ConnectionReportsContext();
        var marker = new ConnectionReportConsent(VPNRouter.Core.AppPaths.DataDir);
        Assert.True(marker.Write(true));
        var allowDelete = false;
        var launches = 0;
        using var vm = new MainWindowViewModel(new InMemorySettingsStore())
        {
            ClearReportsMarker = () => allowDelete && marker.Write(false),
            LaunchRestart = _ => launches++,
            ExitAfterMenuRestart = _ => { },
        };
        Assert.False(vm.ReportsAvailable);
        vm.ResetConfigCommand.Execute(null);
        vm.ResetConfigCommand.Execute(null);
        Assert.True(vm.HasReportsSaveError);
        Assert.True(marker.Read());
        Assert.Equal(0, launches);
        allowDelete = true;
        vm.ResetConfigCommand.Execute(null);
        vm.ResetConfigCommand.Execute(null);
        Assert.False(vm.HasReportsSaveError);
        Assert.False(marker.Read());
        Assert.Equal(1, launches);
    }

    [AvaloniaFact]
    public void DisposalStopsReportingWithoutChangingTheDeviceChoice()
    {
        using var context = new ConnectionReportsContext(enabled: true);
        Assert.True(context.Vm.ReportsEnabled);
        context.Vm.Dispose();
        Assert.Null(context.Reports.Begin());
        Assert.False(context.Vm.ReportsAvailable);
        Assert.Empty(context.Writes);
    }

    [AvaloniaTheory]
    [InlineData("ru")]
    [InlineData("en")]
    public void FailedRevocationLeavesRetryActionAndWarningVisible(string language)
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
            var action = dialog.FindControl<Button>("ChangeReportsButton")!;
            action.Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();
            dialog.UpdateLayout();

            Assert.False(vm.ReportsEnabled);
            Assert.True(vm.ShowReportsBanner);
            Assert.True(vm.ReportsIsRevokeAction);
            Assert.Contains("revoke", action.Classes);
            Assert.Equal(new[] { false }, context.Writes);
            var error = dialog.FindControl<TextBlock>("ReportsSaveErrorText")!;
            Assert.True(error.IsEffectivelyVisible);
            Assert.True(action.IsEffectivelyVisible);
            Assert.True(action.IsEffectivelyEnabled);

            dialog.Close();
            Dispatcher.UIThread.RunJobs();
            owner.UpdateLayout();
            var banner = owner.FindControl<Border>("ConnectionReportsBanner")!;
            var warning = owner.FindControl<TextBlock>("ReportsWarning")!;
            Assert.True(banner.IsEffectivelyVisible);
            Assert.Contains("error", banner.Classes);
            Assert.True(warning.IsEffectivelyVisible);
            Assert.Equal(vm.ReportsSaveError, warning.Text);
        }
        finally
        {
            if (owner.ReportsDialog is { IsVisible: true } open) open.Close();
            owner.Close();
        }
    }
}

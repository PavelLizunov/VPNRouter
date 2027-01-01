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
public sealed class BackgroundProbesViewModelTests
{
    [Theory]
    [InlineData(false, false, false, false, "full", false, true)]
    [InlineData(false, false, true, true, "split", true, true)]
    [InlineData(false, false, true, true, "full", false, false)]
    [InlineData(false, false, true, true, "split", false, false)]
    [InlineData(false, false, true, true, "full", true, false)]
    [InlineData(false, false, true, false, "split", true, false)]
    [InlineData(false, true, true, true, "split", true, false)]
    [InlineData(true, false, false, true, "split", false, false)]
    public void SavedSplitSelectionDoesNotOverrideLiveTunnelOrTransitions(
        bool transitioning, bool external, bool active, bool settingsAllowDirect,
        string activeMode, bool tunnelAllowsDirect, bool permitted)
    {
        Assert.Equal(permitted, MainWindowViewModel.ProbeRoutePermitted(
            transitioning, external, active, settingsAllowDirect, activeMode, tunnelAllowsDirect));
    }

    [Fact]
    public void RevokingAnOfficialCacheInvalidatesAnInProgressCheckEvenInManualMode()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var journal = new SubscriptionRejectionJournal(Path.Combine(directory.FullName, "config.yaml"));
            var settings = new VPNRouter.Core.Models.AppSettings();
            var feed = new VPNRouter.Core.Models.SubscriptionEntry
            {
                Enabled = true,
                Url = "https://ninitux.com/sub/test-only",
                LastRefreshedAt = DateTimeOffset.UnixEpoch,
                Servers = [BackgroundProbeTargetTests.DirectReality("8.8.8.8")],
            };
            settings.App.ConfigMode = "custom";
            settings.App.Subscriptions.Add(feed);
            var admitted = journal.CaptureProbeAdmission(settings.App.Subscriptions);
            Assert.True(admitted());
            journal.RecordEvictions(feed.Url, [feed.LastRefreshedAt], "test");
            Assert.False(admitted());
            feed.LastRefreshedAt = DateTimeOffset.UnixEpoch.AddDays(1);
            Assert.True(journal.CaptureProbeAdmission(settings.App.Subscriptions)());
            Assert.False(admitted());
        }
        finally { directory.Delete(recursive: true); }
    }

    [AvaloniaFact]
    public void PreviewAndDismissalDoNotConsentOrProbeAndStayIndependentOfConnectionReports()
    {
        using var context = new BackgroundProbesContext(probesEnabled: false, reportsEnabled: true);
        var vm = context.Vm;
        Assert.True(vm.ReportsEnabled);
        Assert.False(vm.ProbesEnabled);
        Assert.False(vm.ShowProbesBanner);

        var opened = 0;
        vm.ChangeBackgroundProbesConsentCommand.Execute(null);
        vm.ShowBackgroundProbesCommand.Execute(null); // No view attached.
        vm.ChangeBackgroundProbesConsentCommand.Execute(null);
        vm.BackgroundProbesRequested += () => opened++;
        vm.ShowBackgroundProbesCommand.Execute(null);
        vm.ShowBackgroundProbesCommand.Execute(null);
        Assert.Equal(1, opened);
        Assert.False(vm.ProbesEnabled);
        Assert.True(vm.ProbesAvailable);
        Assert.True(vm.ProbesCanChangeConsent);
        Assert.Equal(BackgroundProbes.Endpoint, vm.ProbesEndpoint);
        Assert.Contains("\"protocol\":\"vless\"", vm.ProbesSampleJson);
        Assert.Contains("\"route\":\"direct\"", vm.ProbesSampleJson);

        Strings.Lang = "ru";
        Assert.Equal("Помочь проекту · Выкл.", vm.ProbesStatus);
        Assert.Contains("IP", vm.ProbesNetwork);
        Strings.Lang = "en";
        Assert.Equal("Help the project · Off", vm.ProbesStatus);
        Assert.Contains("ninitux.com", vm.ProbesData);

        vm.CloseBackgroundProbes();
        vm.ChangeBackgroundProbesConsentCommand.Execute(null);
        Assert.Empty(context.ProbeWrites);
        Assert.Equal(0, context.ProbeCalls);
        Assert.Equal(0, context.PostCalls);
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Escape)]
    [InlineData(PhysicalKey.Enter)]
    public void OpeningAndPressingAKeyCannotEnableBackgroundProbes(PhysicalKey key)
    {
        using var context = new BackgroundProbesContext();
        var vm = context.Vm;
        var window = new MainWindow { DataContext = vm, Width = 380, Height = 640 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.ShowProbesBanner);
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
                .Single(b => b.Name == "BackgroundProbesMenuItem");
            Assert.True(menuItem.IsEffectivelyVisible);
            menuItem.Command!.Execute(null);
            flyout.Hide();
            Dispatcher.UIThread.RunJobs();

            var dialog = Assert.IsType<BackgroundProbesWindow>(window.ProbesDialog);
            Assert.Same(vm, dialog.DataContext);
            Assert.True(dialog.IsVisible);
            dialog.KeyPressQwerty(key, RawInputModifiers.None);
            if (dialog.IsVisible) dialog.KeyReleaseQwerty(key, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            if (key == PhysicalKey.Escape) Assert.False(dialog.IsVisible);
            if (dialog.IsVisible) dialog.Close();
            vm.ChangeBackgroundProbesConsentCommand.Execute(null);
            Assert.Empty(context.ProbeWrites);
            Assert.False(vm.ProbesEnabled);
            Assert.Equal(0, context.ProbeCalls);
            Assert.Equal(0, context.PostCalls);
        }
        finally
        {
            if (window.ProbesDialog is { IsVisible: true } open) open.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ConsentAndQuickDisableRefreshBindingsWithoutWritingAppSettingsOrTouchingReports()
    {
        using var context = new BackgroundProbesContext(probesEnabled: false, reportsEnabled: false);
        var vm = context.Vm;
        var saves = context.Store.SaveCount;
        var changes = new List<string?>();
        vm.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        vm.BackgroundProbesRequested += () => { };
        vm.ShowBackgroundProbesCommand.Execute(null);

        vm.ChangeBackgroundProbesConsentCommand.Execute(null);
        Assert.True(vm.ProbesEnabled);
        Assert.True(vm.ShowProbesBanner);
        Assert.True(vm.ProbesIsRevokeAction);
        Assert.False(vm.ReportsEnabled);
        Assert.Contains("ninitux.com", vm.ProbesBannerText);
        Assert.Contains(nameof(vm.ProbesStatus), changes);
        Assert.Contains(nameof(vm.ProbesBannerText), changes);
        Assert.Contains(nameof(vm.ShowProbesBanner), changes);
        Assert.Contains(nameof(vm.ProbesIsRevokeAction), changes);
        Assert.Contains(nameof(vm.ProbesAction), changes);
        vm.CloseBackgroundProbes();

        // One-click quick disable works directly from the banner without opening the modal.
        vm.DisableBackgroundProbesCommand.Execute(null);
        Assert.False(vm.ProbesEnabled);
        Assert.False(vm.ShowProbesBanner);
        Assert.False(vm.ProbesIsRevokeAction);
        Assert.Equal(new[] { true, false }, context.ProbeWrites);
        Assert.Empty(context.ReportWrites);
        Assert.Equal(saves, context.Store.SaveCount);
    }

    [AvaloniaFact]
    public void UnsupportedPlatformShowsNoticeAndRefusesOptIn()
    {
        using var context = new BackgroundProbesContext(probesEnabled: false, platformSupported: false);
        var vm = context.Vm;
        vm.BackgroundProbesRequested += () => { };
        vm.ShowBackgroundProbesCommand.Execute(null);

        Assert.False(vm.ProbesPlatformSupported);
        Assert.True(vm.ProbesShowUnsupportedNotice);
        Assert.False(vm.ProbesCanChangeConsent);
        Assert.False(vm.ProbesEnabled);

        vm.ChangeBackgroundProbesConsentCommand.Execute(null);
        Assert.False(vm.ProbesEnabled);
        Assert.Empty(context.ProbeWrites);
    }

    [AvaloniaFact]
    public void PersistenceFailureStaysOffAndAllowsRetryingRevocation()
    {
        using var context = new BackgroundProbesContext();
        var vm = context.Vm;
        vm.BackgroundProbesRequested += () => { };
        vm.ShowBackgroundProbesCommand.Execute(null);

        context.CanWriteProbes = false;
        vm.ChangeBackgroundProbesConsentCommand.Execute(null);
        Assert.True(vm.HasProbesSaveError);
        Assert.False(vm.ProbesEnabled);
        Assert.NotEmpty(vm.ProbesSaveError);

        context.CanWriteProbes = true;
        vm.ChangeBackgroundProbesConsentCommand.Execute(null);
        Assert.True(vm.ProbesEnabled);
        Assert.False(vm.HasProbesSaveError);

        var disableLabel = vm.ProbesAction;
        context.CanWriteProbes = false;
        vm.ChangeBackgroundProbesConsentCommand.Execute(null);
        Assert.False(vm.ProbesEnabled);
        Assert.True(vm.ShowProbesBanner);
        Assert.True(vm.ProbesIsRevokeAction);

        vm.CloseBackgroundProbes();
        vm.ShowBackgroundProbesCommand.Execute(null);
        Assert.True(vm.HasProbesSaveError);
        Assert.Equal(disableLabel, vm.ProbesAction);

        context.CanWriteProbes = true;
        vm.DisableBackgroundProbesCommand.Execute(null);
        Assert.False(vm.ProbesEnabled);
        Assert.False(vm.HasProbesSaveError);
        Assert.False(vm.ShowProbesBanner);
        Assert.Equal(new[] { true, true, false, false }, context.ProbeWrites);
    }

    [AvaloniaFact]
    public void FullResetRequiresClearingBackgroundProbesConsentBeforeRestart()
    {
        using var context = new BackgroundProbesContext(probesEnabled: true);
        var vm = context.Vm;
        var launches = 0;
        vm.LaunchRestart = _ => launches++;
        vm.ExitAfterMenuRestart = _ => { };
        context.CanWriteProbes = false;

        vm.ResetConfigCommand.Execute(null);
        Assert.True(vm.ProbesEnabled);
        vm.ResetConfigCommand.Execute(null);
        Assert.False(vm.ProbesEnabled);
        Assert.True(vm.HasProbesSaveError);
        Assert.Equal(0, launches);

        context.CanWriteProbes = true;
        vm.ResetConfigCommand.Execute(null);
        vm.ResetConfigCommand.Execute(null);
        Assert.Equal(1, launches);
        Assert.Equal(new[] { false, false }, context.ProbeWrites);
    }

    [AvaloniaFact]
    public void DisposalStopsProbesWithoutModifyingPersistedConsent()
    {
        using var context = new BackgroundProbesContext(probesEnabled: true);
        Assert.True(context.Vm.ProbesEnabled);
        context.Vm.Dispose();
        Assert.False(context.Vm.ProbesAvailable);
        Assert.False(context.Probes.Enabled);
        Assert.Empty(context.ProbeWrites);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ActiveBannerQuickDisableTurnsOffProbesInPlace(bool enabled)
    {
        using var context = new BackgroundProbesContext(probesEnabled: enabled, language: "en");
        var vm = context.Vm;
        var window = new MainWindow { DataContext = vm, Width = 520, Height = 760 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            var banner = window.FindControl<Border>("BackgroundProbesBanner");
            var button = window.FindControl<Button>("BackgroundProbesButton");
            var quickOff = window.FindControl<Button>("QuickDisableBackgroundProbesButton");
            Assert.NotNull(banner);
            Assert.NotNull(button);
            Assert.NotNull(quickOff);

            if (enabled)
            {
                Assert.True(banner!.IsEffectivelyVisible);
                Assert.True(quickOff!.IsEffectivelyVisible);
                Assert.True(quickOff.IsEffectivelyEnabled);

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
            }

            Assert.Equal(0, context.ProbeCalls);
            Assert.Equal(0, context.PostCalls);
        }
        finally
        {
            window.Close();
        }
    }
}

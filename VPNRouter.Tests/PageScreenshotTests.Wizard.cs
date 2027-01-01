using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VPNRouter.App.ViewModels;
using VPNRouter.App.Views;
using VPNRouter.Core;
using VPNRouter.Core.Localization;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public partial class PageScreenshotTests
{
    [AvaloniaTheory]
    [InlineData(380, 520, "ru")]
    [InlineData(620, 640, "ru")]
    [InlineData(380, 520, "en")]
    public async Task WizardNamesTheSelectedExceptionModeAndKeepsChecksSeparate(int width, int height, string language)
    {
        using var restore = new RestoreLanguage();
        Strings.Lang = language;
        var actions = new List<(int, WizardRouting)>();
        var vm = new SetupWizardViewModel(1350, WizardRouting.Full, (mtu, mode) => actions.Add((mtu, mode)),
            () => [new(HealthCheck.Finding.NoServers, HealthCheck.Level.Warn, "untranslated details"),
                   new(HealthCheck.Finding.Settings, HealthCheck.Level.Ok, "technical settings")], () => Task.CompletedTask);
        var window = new SetupWizardWindow(vm) { Width = width, Height = height };
        try
        {
            window.Show();
            CaptureVisible(window, $"interaction-wizard-mode-{width}-{language}");
            var include = window.FindControl<RadioButton>("WizardSplit")!;
            var full = window.FindControl<RadioButton>("WizardFull")!;
            var exclude = window.FindControl<RadioButton>("WizardExclude")!;
            Assert.True(full.IsChecked);
            ClickCenter(include);
            Assert.True(vm.SelectedInclude);
            Assert.False(full.IsChecked);
            exclude.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            var next = window.FindControl<Button>("WizardNext")!;
            var title = Assert.Single(exclude.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == vm.ExcludeTitle);
            AssertInside(next, window);
            AssertInside(title, window);
            Assert.Contains(vm.FullTitle, vm.RoutingBody);
            Assert.Equal(Strings.SetupWizardExcludeTitle, title.Text);
            ClickCenter(title);
            Assert.True(vm.SelectedExclude);
            Assert.False(include.IsChecked);
            ClickCenter(next);
            Assert.True(vm.IsStepTwo);
            await vm.RunChecksCommand.ExecuteAsync(null);
            CaptureVisible(window, $"interaction-wizard-checks-{width}-{language}");
            Assert.Contains(Strings.SetupWizardNeedsProfile, vm.CheckSummary);
            Assert.DoesNotContain("0", vm.CheckSummary);
            ClickCenter(next);
            Assert.True(vm.IsStepThree);
            var apply = window.FindControl<Button>("WizardApply")!;
            var reset = window.FindControl<CheckBox>("WizardResetMtu")!;
            Assert.False(reset.IsChecked);
            Assert.Contains(vm.ExcludeTitle, vm.RestoreHint);
            Assert.Contains("1350", vm.RestoreHint);
            CaptureVisible(window, $"interaction-wizard-mode-only-{width}-{language}");
            reset.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            ClickCenter(reset);
            Assert.True(vm.ResetMtuSelected);
            Assert.Contains("1420", vm.RestoreHint);
            Assert.Empty(actions);
            apply.BringIntoView();
            CaptureVisible(window, $"interaction-wizard-repair-{width}-{language}");
            AssertInside(apply, window);
            ClickCenter(apply);
            await vm.RestoreSafeSettingsCommand.ExecutionTask!;
            CaptureVisible(window, $"interaction-wizard-result-{width}-{language}");
            Assert.True(vm.IsStepFour);
            Assert.Equal([(1420, WizardRouting.Exclude)], actions);
            var undo = window.FindControl<Button>("WizardUndo")!;
            Assert.True(undo.IsEffectivelyVisible);
            AssertInside(undo, window);
            ClickCenter(undo);
            await vm.UndoCommand.ExecutionTask!;
            Dispatcher.UIThread.RunJobs();
            Assert.False(undo.IsEffectivelyVisible);
            Assert.Equal([(1420, WizardRouting.Exclude), (1350, WizardRouting.Full)], actions);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(window.IsVisible);
        }
        finally { if (window.IsVisible) window.Close(); }
    }

    [AvaloniaFact]
    public async Task WizardPublishesOneCombinedChangeAndCannotOverwriteNewerChoices()
    {
        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(store) { IsSplitTunnel = false, TunMtu = 1350 };
        var wizard = vm.CreateSetupWizard(() => []);
        var before = store.SaveCount;
        wizard.SelectedExclude = true;
        wizard.ResetMtuSelected = true;
        store.FailSaves = true;
        await wizard.RestoreSafeSettingsCommand.ExecuteAsync(null);
        Assert.True(wizard.OperationFailed);
        Assert.False(wizard.CanUndo);
        Assert.False(vm.IsSplitTunnel);
        Assert.True(vm.IsRoutingAppsModeInclude);
        Assert.Equal(1350, vm.TunMtu);
        Assert.Equal(before, store.SaveCount);
        store.FailSaves = false;
        await wizard.RestoreSafeSettingsCommand.ExecuteAsync(null);
        Assert.False(wizard.OperationFailed);
        Assert.Equal(before + 1, store.SaveCount);
        Assert.True(vm.IsSplitTunnel);
        Assert.Equal(TunSettings.DefaultMtu, vm.TunMtu);
        var saved = store.Load(AppPaths.ConfigYamlPath);
        Assert.Equal(TunSettings.DefaultMtu, saved.Tun.Mtu);
        Assert.Equal("split", saved.App.RoutingMode);
        Assert.Equal("exclude", saved.App.RoutingAppsMode);
        Assert.True(vm.IsRoutingAppsModeExclude);
        Assert.True(wizard.CanUndo);
        vm.TunMtu = 1380;
        var externalSave = store.SaveCount;
        await wizard.UndoCommand.ExecuteAsync(null);
        Assert.True(wizard.OperationFailed);
        Assert.Equal(Strings.SetupWizardStateChanged, wizard.OperationStatus);
        Assert.Equal(1380, vm.TunMtu);
        Assert.Equal(externalSave, store.SaveCount);
    }

    [AvaloniaTheory]
    [InlineData(true, "include", WizardRouting.Exclude)]
    [InlineData(true, "exclude", WizardRouting.Include)]
    [InlineData(false, "exclude", WizardRouting.Include)]
    [InlineData(true, "exclude", WizardRouting.Full)]
    public async Task WizardPreservesBothListsAndRestoresOriginalDirection(
        bool split, string direction, WizardRouting target)
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings().EnsureSane();
        settings.App.RoutingMode = split ? "split" : "full";
        settings.App.RoutingAppsMode = direction;
        settings.App.RoutingAppsIncludeInitialized = true;
        settings.App.RoutingAppsInclude = ["Notes.EXE"];
        settings.App.RoutingAppsExclude = ["Other.EXE"];
        settings.Tun.Mtu = 1350;
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        var wizard = vm.CreateSetupWizard(() => []);
        Assert.Equal(!split ? WizardRouting.Full : direction == "include" ? WizardRouting.Include : WizardRouting.Exclude,
            wizard.SelectedRouting);
        var before = store.SaveCount;
        wizard.SelectedRouting = target;
        await wizard.RestoreSafeSettingsCommand.ExecuteAsync(null);
        Assert.False(wizard.OperationFailed);
        Assert.Equal(before + 1, store.SaveCount);
        var saved = store.Load(AppPaths.ConfigYamlPath);
        Assert.Equal(1350, saved.Tun.Mtu);
        Assert.Equal(target == WizardRouting.Full ? "full" : "split", saved.App.RoutingMode);
        var actualDirection = target == WizardRouting.Full ? direction
            : target == WizardRouting.Include ? "include" : "exclude";
        Assert.Equal(actualDirection, saved.App.RoutingAppsMode);
        Assert.Equal(actualDirection, vm.RoutingAppsMode);
        Assert.Equal(["Notes.EXE"], saved.App.RoutingAppsInclude);
        Assert.Equal(["Other.EXE"], saved.App.RoutingAppsExclude);
        await wizard.UndoCommand.ExecuteAsync(null);
        Assert.False(wizard.OperationFailed);
        Assert.Equal(before + 2, store.SaveCount);
        var restored = store.Load(AppPaths.ConfigYamlPath);
        Assert.Equal(split ? "split" : "full", restored.App.RoutingMode);
        Assert.Equal(direction, restored.App.RoutingAppsMode);
        Assert.Equal(direction, vm.RoutingAppsMode);
        Assert.Equal(1350, restored.Tun.Mtu);
        Assert.False(wizard.CanUndo);
    }

    [AvaloniaFact]
    public async Task DefaultMtuAndSafeModeCannotReportAPhantomSave()
    {
        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(store) { TunMtu = TunSettings.DefaultMtu };
        var wizard = vm.CreateSetupWizard(() => [new(HealthCheck.Finding.FirstRun, HealthCheck.Level.Info, "first")]);
        var before = store.SaveCount;
        Assert.False(wizard.CanResetMtu);
        await wizard.RestoreSafeSettingsCommand.ExecuteAsync(null);
        Assert.Equal(Strings.SetupWizardUnchanged, wizard.OperationStatus);
        Assert.Equal(Strings.SetupWizardNeedsProfile, wizard.CheckSummary);
        Assert.False(wizard.CanUndo);
        Assert.Equal(before, store.SaveCount);

        var previous = SafeMode.Enabled;
        try
        {
            SafeMode.Enabled = true;
            var blocked = vm.CreateSetupWizard(() => []);
            blocked.SelectedRouting = vm.IsSplitTunnel ? WizardRouting.Full : WizardRouting.Include;
            await blocked.RestoreSafeSettingsCommand.ExecuteAsync(null);
            Assert.True(blocked.OperationFailed);
            Assert.False(blocked.CanUndo);
            Assert.Equal(before, store.SaveCount);
        }
        finally { SafeMode.Enabled = previous; }
    }
}

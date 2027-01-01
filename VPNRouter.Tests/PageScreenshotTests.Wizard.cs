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
        var actions = new List<(int, bool)>();
        var vm = new SetupWizardViewModel(1350, false, (mtu, split) => actions.Add((mtu, split)),
            () => [new(HealthCheck.Finding.NoServers, HealthCheck.Level.Warn, "untranslated details"),
                   new(HealthCheck.Finding.Settings, HealthCheck.Level.Ok, "technical settings")], () => Task.CompletedTask)
            { SplitExcludesSelected = true };
        var window = new SetupWizardWindow(vm) { Width = width, Height = height };
        try
        {
            window.Show();
            CaptureVisible(window, $"interaction-wizard-mode-{width}-{language}");
            var split = window.FindControl<RadioButton>("WizardSplit")!;
            var next = window.FindControl<Button>("WizardNext")!;
            var title = Assert.Single(split.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == vm.SplitTitle);
            AssertInside(next, window);
            AssertInside(title, window);
            Assert.Contains(vm.FullTitle, vm.RoutingBody);
            Assert.Equal(Strings.SetupWizardExcludeTitle, title.Text);
            ClickCenter(title);
            Assert.True(vm.SelectedSplitTunnel);
            ClickCenter(next);
            Assert.True(vm.IsStepTwo);
            await vm.RunChecksCommand.ExecuteAsync(null);
            CaptureVisible(window, $"interaction-wizard-checks-{width}-{language}");
            Assert.Contains(Strings.SetupWizardNeedsProfile, vm.CheckSummary);
            Assert.DoesNotContain("0", vm.CheckSummary);
            ClickCenter(next);
            Assert.True(vm.IsStepThree);
            var apply = window.FindControl<Button>("WizardApply")!;
            Assert.Contains(vm.SplitTitle, vm.RestoreText);
            Assert.Contains("1420", vm.RestoreText);
            Assert.True(vm.ShowResetOnly);
            Assert.Empty(actions);
            apply.BringIntoView();
            CaptureVisible(window, $"interaction-wizard-repair-{width}-{language}");
            AssertInside(apply, window);
            ClickCenter(apply);
            await vm.RestoreSafeSettingsCommand.ExecutionTask!;
            CaptureVisible(window, $"interaction-wizard-result-{width}-{language}");
            Assert.True(vm.IsStepFour);
            Assert.Equal([(1420, true)], actions);
            var undo = window.FindControl<Button>("WizardUndo")!;
            Assert.True(undo.IsEffectivelyVisible);
            AssertInside(undo, window);
            ClickCenter(undo);
            await vm.UndoCommand.ExecutionTask!;
            Dispatcher.UIThread.RunJobs();
            Assert.False(undo.IsEffectivelyVisible);
            Assert.Equal([(1420, true), (1350, false)], actions);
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
        wizard.SelectedSplitTunnel = true;
        store.FailSaves = true;
        await wizard.RestoreSafeSettingsCommand.ExecuteAsync(null);
        Assert.True(wizard.OperationFailed);
        Assert.False(wizard.CanUndo);
        Assert.False(vm.IsSplitTunnel);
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
        Assert.True(wizard.CanUndo);
        vm.TunMtu = 1380;
        var externalSave = store.SaveCount;
        await wizard.UndoCommand.ExecuteAsync(null);
        Assert.True(wizard.OperationFailed);
        Assert.Equal(Strings.SetupWizardStateChanged, wizard.OperationStatus);
        Assert.Equal(1380, vm.TunMtu);
        Assert.Equal(externalSave, store.SaveCount);
    }

    [AvaloniaFact]
    public async Task DefaultMtuAndSafeModeCannotReportAPhantomSave()
    {
        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(store) { TunMtu = TunSettings.DefaultMtu };
        var wizard = vm.CreateSetupWizard(() => [new(HealthCheck.Finding.FirstRun, HealthCheck.Level.Info, "first")]);
        var before = store.SaveCount;
        Assert.False(wizard.ShowResetOnly);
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
            blocked.SelectedSplitTunnel = !vm.IsSplitTunnel;
            await blocked.RestoreSafeSettingsCommand.ExecuteAsync(null);
            Assert.True(blocked.OperationFailed);
            Assert.False(blocked.CanUndo);
            Assert.Equal(before, store.SaveCount);
        }
        finally { SafeMode.Enabled = previous; }
    }
}

#nullable enable
using System.Collections.Generic;
using System.Threading.Tasks;
using VPNRouter.App.ViewModels;
using VPNRouter.Core.Localization;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public class SetupWizardViewModelTests
{
    [Theory]
    [InlineData(WizardRouting.Include, WizardRouting.Exclude, false)]
    [InlineData(WizardRouting.Exclude, WizardRouting.Include, false)]
    [InlineData(WizardRouting.Full, WizardRouting.Exclude, true)]
    [InlineData(WizardRouting.Exclude, WizardRouting.Full, false)]
    [InlineData(WizardRouting.Include, WizardRouting.Include, true)]
    public async Task ApplyAndUndo_ChangeOnlyTheChosenValues(WizardRouting initial, WizardRouting choice, bool resetMtu)
    {
        var calls = new List<(int, WizardRouting)>();
        var vm = Create(1300, initial, (mtu, mode) => calls.Add((mtu, mode)));
        Assert.False(vm.ResetMtuSelected);
        vm.SelectedRouting = choice;
        vm.ResetMtuSelected = resetMtu;
        var expectedMtu = resetMtu ? TunSettings.DefaultMtu : 1300;
        Assert.Contains(expectedMtu.ToString(), vm.RestoreHint);

        await vm.RestoreSafeSettingsCommand.ExecuteAsync(null);

        Assert.Equal([(expectedMtu, choice)], calls);
        Assert.True(vm.CanUndo);
        Assert.True(vm.IsStepFour);
        Assert.False(vm.ResetMtuSelected);
        await vm.UndoCommand.ExecuteAsync(null);
        Assert.Equal([(expectedMtu, choice), (1300, initial)], calls);
        Assert.Equal(1300, vm.CurrentMtu);
        Assert.Equal(initial, vm.SelectedRouting);
        Assert.False(vm.CanUndo);
    }

    [Fact]
    public async Task UncheckedResetAndUnchangedMode_KeepCustomMtuAndSkipSave()
    {
        var vm = Create(1300, WizardRouting.Include, (_, _) => Assert.Fail("Unexpected save"));
        vm.ResetMtuSelected = true;
        vm.ResetMtuSelected = false;
        await vm.RestoreSafeSettingsCommand.ExecuteAsync(null);
        Assert.False(vm.OperationFailed);
        Assert.Equal(1300, vm.CurrentMtu);
        Assert.False(vm.CanUndo);
        Assert.Equal(Strings.SetupWizardUnchanged, vm.OperationStatus);
    }

    [Fact]
    public async Task ApplyFailure_IsShownAndKeepsBothChoicesForRetry()
    {
        var vm = Create(1300, WizardRouting.Include, (_, _) => throw new System.IO.IOException());
        vm.SelectedExclude = true;
        vm.ResetMtuSelected = true;
        vm.NextCommand.Execute(null);
        vm.NextCommand.Execute(null);

        await vm.RestoreSafeSettingsCommand.ExecuteAsync(null);

        Assert.Equal(Strings.SetupWizardApplyFailed, vm.OperationStatus);
        Assert.True(vm.IsStepThree);
        Assert.True(vm.ResetMtuSelected);
        Assert.True(vm.SelectedExclude);
        Assert.False(vm.IsBusy);
        Assert.Equal(1300, vm.CurrentMtu);
    }

    [Fact]
    public void ClosingWithoutApply_DoesNotPersistAnything()
    {
        var calls = 0;
        var vm = Create(1400, WizardRouting.Include, (_, _) => calls++);
        vm.SelectedExclude = true;
        vm.ResetMtuSelected = true;
        vm.CloseCommand.Execute(null);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task HealthResults_AreMappedAndSummarized()
    {
        var vm = new SetupWizardViewModel(
            TunSettings.DefaultMtu,
            WizardRouting.Include,
            (_, _) => { },
            () =>
            [
                new(HealthCheck.Level.Ok, "config ok"),
                new(HealthCheck.Level.Warn, "dns warning"),
                new(HealthCheck.Level.Err, "tun error"),
            ],
            () => Task.CompletedTask);

        await vm.RunChecksCommand.ExecuteAsync(null);

        Assert.Equal(3, vm.CheckResults.Count);
        Assert.Equal(Strings.SetupWizardCheckWarning, vm.CheckResults[1].Level);
        Assert.Equal(Strings.SetupWizardChecksSummary(1, 1), vm.CheckSummary);
    }

    private static SetupWizardViewModel Create(
        int initialMtu,
        WizardRouting initial,
        System.Action<int, WizardRouting> apply) => new(
            initialMtu,
            initial,
            apply,
            () => [],
            () => Task.CompletedTask);
}

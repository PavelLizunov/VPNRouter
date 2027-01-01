#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VPNRouter.Core.Localization;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.App.ViewModels;

internal sealed class SetupWizardSelectionChangedException : InvalidOperationException { }

public enum WizardRouting { Include, Exclude, Full }

public sealed partial class SetupWizardViewModel : ObservableObject
{
    private readonly int _initialMtu;
    private readonly WizardRouting _initialRouting;
    private readonly Action<int, WizardRouting> _applySettings;
    private readonly Func<IReadOnlyList<HealthCheck.Result>> _runChecks;
    private readonly Func<Task> _exportDiagnostics;
    private WizardRouting _appliedRouting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStepOne))]
    [NotifyPropertyChangedFor(nameof(IsStepTwo))]
    [NotifyPropertyChangedFor(nameof(IsStepThree))]
    [NotifyPropertyChangedFor(nameof(IsStepFour))]
    [NotifyPropertyChangedFor(nameof(IsNextVisible))]
    [NotifyPropertyChangedFor(nameof(IsBackVisible))]
    [NotifyPropertyChangedFor(nameof(ProgressText))]
    private int _currentStep;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedInclude))]
    [NotifyPropertyChangedFor(nameof(SelectedExclude))]
    [NotifyPropertyChangedFor(nameof(SelectedFullTunnel))]
    [NotifyPropertyChangedFor(nameof(RestoreText))]
    [NotifyPropertyChangedFor(nameof(RestoreHint))]
    private WizardRouting _selectedRouting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RestoreText))]
    [NotifyPropertyChangedFor(nameof(RestoreHint))]
    private bool _resetMtuSelected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MtuText))]
    [NotifyPropertyChangedFor(nameof(MtuHint))]
    [NotifyPropertyChangedFor(nameof(CanResetMtu))]
    [NotifyPropertyChangedFor(nameof(RestoreText))]
    [NotifyPropertyChangedFor(nameof(RestoreHint))]
    private int _currentMtu;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _checkSummary;
    [ObservableProperty] private string _operationStatus = string.Empty;
    [ObservableProperty] private bool _canUndo;
    [ObservableProperty] private bool _operationFailed;

    public SetupWizardViewModel(
        int initialMtu,
        WizardRouting initialRouting,
        Action<int, WizardRouting> applySettings,
        Func<IReadOnlyList<HealthCheck.Result>> runChecks,
        Func<Task> exportDiagnostics)
    {
        _initialMtu = CurrentMtu = initialMtu;
        _initialRouting = _appliedRouting = SelectedRouting = initialRouting;
        _applySettings = applySettings;
        _runChecks = runChecks;
        _exportDiagnostics = exportDiagnostics;
        _checkSummary = Strings.SetupWizardChecksNotRun;
    }

    public event Action? CloseRequested;

    public ObservableCollection<SetupWizardCheckItem> CheckResults { get; } = new();
    public DiagnosticsExportState ExportStatus { get; init; } = new();

    public bool IsStepOne => CurrentStep == 0;
    public bool IsStepTwo => CurrentStep == 1;
    public bool IsStepThree => CurrentStep == 2;
    public bool IsStepFour => CurrentStep == 3;
    public bool IsNextVisible => CurrentStep < 2;
    public bool IsBackVisible => CurrentStep > 0 && CurrentStep < 3;
    public string ProgressText => Strings.SetupWizardProgress(CurrentStep + 1);
    public string MtuText => Strings.SetupWizardCurrentMtu(CurrentMtu);
    public string MtuHint => CurrentMtu == TunSettings.DefaultMtu
        ? Strings.SetupWizardMtuDefault
        : Strings.SetupWizardMtuSuspicious;

    // A group change clears the old radio button too. Only the newly checked option selects a mode.
    public bool SelectedInclude
    {
        get => SelectedRouting == WizardRouting.Include;
        set { if (value) SelectedRouting = WizardRouting.Include; }
    }

    public bool SelectedExclude
    {
        get => SelectedRouting == WizardRouting.Exclude;
        set { if (value) SelectedRouting = WizardRouting.Exclude; }
    }

    public bool SelectedFullTunnel
    {
        get => SelectedRouting == WizardRouting.Full;
        set { if (value) SelectedRouting = WizardRouting.Full; }
    }

    private static string ModeTitle(WizardRouting mode) => mode switch
    {
        WizardRouting.Include => Strings.SetupWizardSplitTitle,
        WizardRouting.Exclude => Strings.SetupWizardExcludeTitle,
        WizardRouting.Full => Strings.SetupWizardFullTitle,
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    public string TitleText => Strings.SetupWizardTitle;
    public string SubtitleText => Strings.SetupWizardSubtitle;
    public string RoutingTitle => Strings.SetupWizardRoutingTitle;
    public string RoutingBody => Strings.SetupWizardOpeningMode(ModeTitle(_initialRouting))
                                 + " " + Strings.SetupWizardRoutingBody;
    public string SplitTitle => Strings.SetupWizardSplitTitle;
    public string SplitHint => Strings.SetupWizardSplitHint;
    public string ExcludeTitle => Strings.SetupWizardExcludeTitle;
    public string ExcludeHint => Strings.SetupWizardExcludeHint;
    public string FullTitle => Strings.SetupWizardFullTitle;
    public string FullHint => Strings.SetupWizardFullHint;
    public string KillSwitchTitle => Strings.SetupWizardKillSwitchTitle;
    public string KillSwitchBody => Strings.SetupWizardKillSwitchBody;
    public string ChecksTitle => Strings.SetupWizardChecksTitle;
    public string ChecksBody => Strings.SetupWizardChecksBody;
    public string RunChecksText => Strings.SetupWizardRunChecks;
    public string RepairTitle => Strings.SetupWizardRepairTitle;
    public string RepairBody => Strings.SetupWizardRepairBody;
    public string ResetMtuText => Strings.SetupWizardResetMtu;
    public bool CanResetMtu => CurrentMtu != TunSettings.DefaultMtu;
    private bool ChangesMode => SelectedRouting != _appliedRouting;
    private bool ChangesMtu => CanResetMtu && ResetMtuSelected;
    private int RequestedMtu => ChangesMtu ? TunSettings.DefaultMtu : CurrentMtu;
    public string RestoreText => ChangesMode ? Strings.SetupWizardRestoreMode(ChangesMtu)
        : ChangesMtu ? Strings.SetupWizardSetMtu : Strings.SetupWizardKeep;
    public string RestoreHint => ChangesMtu || ChangesMode
        ? Strings.SetupWizardRestoreHint(ModeTitle(SelectedRouting), RequestedMtu) : Strings.SetupWizardUnchanged;
    public string SafeModeDifference => Strings.SetupWizardSafeModeDifference;
    public string ResultTitle => Strings.SetupWizardResultTitle;
    public string UndoText => Strings.SetupWizardUndo;
    public string ExportText => Strings.SetupWizardExport;
    public string BackText => Strings.SetupWizardBack;
    public string NextText => Strings.SetupWizardNext;
    public string CloseText => Strings.SetupWizardClose;
    public string FinishText => Strings.SetupWizardFinish;

    [RelayCommand]
    private void Next()
    {
        if (!IsBusy && CurrentStep < 2)
            CurrentStep++;
    }

    [RelayCommand]
    private void Back()
    {
        if (!IsBusy && IsBackVisible)
            CurrentStep--;
    }

    [RelayCommand]
    private async Task RunChecksAsync() => await RefreshChecksAsync();

    [RelayCommand]
    private async Task RestoreSafeSettingsAsync() =>
        await ApplyAndCheckAsync(RequestedMtu, SelectedRouting,
            ChangesMode ? Strings.SetupWizardApplied : Strings.SetupWizardMtuResetApplied);

    [RelayCommand]
    private async Task UndoAsync()
    {
        if (!CanUndo || IsBusy)
            return;

        await ApplyAndCheckAsync(_initialMtu, _initialRouting, Strings.SetupWizardUndone);
    }

    [RelayCommand]
    private async Task ExportDiagnosticsAsync() => await _exportDiagnostics();

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke();

    private async Task ApplyAndCheckAsync(int mtu, WizardRouting routing, string successMessage)
    {
        if (IsBusy)
            return;

        IsBusy = true;
        OperationFailed = false;
        try
        {
            bool changes = mtu != CurrentMtu || routing != _appliedRouting;
            if (changes) _applySettings(mtu, routing);
            _appliedRouting = SelectedRouting = routing;
            CurrentMtu = mtu;
            ResetMtuSelected = false;
            OnPropertyChanged(nameof(RestoreHint));
            OnPropertyChanged(nameof(RestoreText));
            CanUndo = CurrentMtu != _initialMtu || _appliedRouting != _initialRouting;
            OperationStatus = changes ? successMessage : Strings.SetupWizardUnchanged;
            CurrentStep = 3;
            await RefreshChecksCoreAsync();
        }
        catch (SetupWizardSelectionChangedException)
        {
            OperationFailed = true;
            OperationStatus = Strings.SetupWizardStateChanged;
        }
        catch
        {
            OperationFailed = true;
            OperationStatus = Strings.SetupWizardApplyFailed;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshChecksAsync()
    {
        if (IsBusy)
            return;

        IsBusy = true;
        try
        {
            await RefreshChecksCoreAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshChecksCoreAsync()
    {
        CheckSummary = Strings.SetupWizardChecksRunning;
        CheckResults.Clear();
        try
        {
            var results = await Task.Run(_runChecks);
            foreach (var result in results)
                CheckResults.Add(SetupWizardCheckItem.From(result));

            var warnings = results.Count(r => r.Severity == HealthCheck.Level.Warn);
            var errors = results.Count(r => r.Severity == HealthCheck.Level.Err);
            var profileMissing = results.Any(r => r.Kind is HealthCheck.Finding.NoServers
                or HealthCheck.Finding.FirstRun or HealthCheck.Finding.MissingProfile);
            var summary = warnings + errors > 0 ? Strings.SetupWizardChecksSummary(warnings, errors)
                : results.Count == 0 ? Strings.SetupWizardNoResults
                : profileMissing ? string.Empty : Strings.SetupWizardChecksPassed;
            CheckSummary = profileMissing ? (Strings.SetupWizardNeedsProfile + " " + summary).TrimEnd() : summary;
        }
        catch
        {
            CheckResults.Clear();
            CheckSummary = Strings.SetupWizardCheckFailed;
        }
    }
}

public sealed record SetupWizardCheckItem(string Level, string Message)
{
    public bool IsWarning { get; init; }
    public bool IsError { get; init; }

    public static SetupWizardCheckItem From(HealthCheck.Result result) => new(
        result.Severity switch
        {
            HealthCheck.Level.Ok => Strings.SetupWizardCheckOk,
            HealthCheck.Level.Warn => Strings.SetupWizardCheckWarning,
            HealthCheck.Level.Info => Strings.SetupWizardCheckInfo,
            _ => Strings.SetupWizardCheckError,
        },
        Strings.SetupWizardFinding(result.Kind))
    {
        IsWarning = result.Severity == HealthCheck.Level.Warn,
        IsError = result.Severity == HealthCheck.Level.Err,
    };
}

using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VPNRouter.App.Services;
using VPNRouter.App.ViewModels;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.App.Views.Pages;

public partial class AssistantSetupPanel : UserControl
{
    private enum Diagnosis { None, Crash, Source, Connection }

    private MainWindowViewModel? _viewModel;
    private readonly List<SubscriptionViewModel> _subscriptions = [];
    private CancellationTokenSource? _request;
    private Diagnosis _diagnosis;
    private bool _diagnosticDispatched;
    private Control? _lastTrigger;
    private TaskCompletionSource<bool>? _confirmation;

    internal event Action? CloseRequested;
    internal bool IsBusy => _request != null;
    private bool IsDiagnosing => _diagnosis != Diagnosis.None;
    private string ConfirmLabel => _diagnosis switch
    {
        Diagnosis.Connection => Strings.SourceConnectionSend,
        Diagnosis.Crash or Diagnosis.Source => Strings.SourceDiagnosisSend,
        _ => Strings.AssistantConfirm,
    };
    private string DeclineLabel => IsDiagnosing ? Strings.SourceDiagnosisDoNotSend : Strings.AssistantDecline;
    private string WorkingLabel => _diagnosis switch
    {
        Diagnosis.Connection => Strings.SourceConnectionWorking,
        Diagnosis.Source => Strings.SourceDiagnosisWorking,
        _ => Strings.AssistantWorking,
    };

    public AssistantSetupPanel()
    {
        IsVisible = false;
        DataContextChanged += (_, _) =>
        {
            if (this.IsAttachedToVisualTree()) BindViewModel(DataContext as MainWindowViewModel);
        };
        AttachedToVisualTree += (_, _) => BindViewModel(DataContext as MainWindowViewModel);
        DetachedFromVisualTree += (_, _) => BindViewModel(null);
    }

    private void InitializePanel()
    {
        InitializeComponent();
        AssistantTabs.SelectionChanged += (_, _) =>
        {
            RefreshTabContents();
            AssistantBodyScroll.Offset = default;
        };
        AssistantGoal.PropertyChanged += (_, args) =>
        {
            if (args.Property != TextBox.TextProperty) return;
            UpdateComposer();
            if (_request == null) AssistantStatus.Text = string.Empty;
        };
    }

    internal void PrepareForOpen()
    {
        AssistantTabs.SelectedIndex = _viewModel?.HasAssistantSubscription == true ? 1 : 0;
        AssistantBodyScroll.Offset = default;

        // On first open, the hidden UserControl's content attaches during layout.
        CloseAssistant.Loaded -= FocusCloseAfterLoad;
        if (CloseAssistant.IsAttachedToVisualTree()) CloseAssistant.Focus();
        else CloseAssistant.Loaded += FocusCloseAfterLoad;
    }

    private void FocusCloseAfterLoad(object? sender, RoutedEventArgs args)
    {
        CloseAssistant.Loaded -= FocusCloseAfterLoad;
        if (CloseAssistant.IsEffectivelyVisible) CloseAssistant.Focus();
    }

    private void CloseAssistant_Click(object? sender, RoutedEventArgs args) => CloseRequested?.Invoke();

    private void AssistantTabs_KeyDown(object? sender, KeyEventArgs args)
    {
        if (args.KeyModifiers != KeyModifiers.None || args.Key is not (Key.Left or Key.Right)) return;
        var tab = args.Key == Key.Left ? AssistantSettingsTab : AssistantDiagnosticsTab;
        if (!tab.IsEffectivelyEnabled) return;
        AssistantTabs.SelectedItem = tab;
        tab.Focus(NavigationMethod.Directional);
        args.Handled = true;
    }

    private void BindViewModel(MainWindowViewModel? vm)
    {
        if (ReferenceEquals(_viewModel, vm)) return;
        if (_viewModel != null)
        {
            _request?.Cancel();
            _viewModel.PropertyChanged -= ViewModelChanged;
            _viewModel.Subscriptions.CollectionChanged -= SubscriptionsChanged;
        }

        _viewModel = vm;
        if (vm != null)
        {
            vm.PropertyChanged += ViewModelChanged;
            vm.Subscriptions.CollectionChanged += SubscriptionsChanged;
        }
        TrackSubscriptions();
        RefreshLabels();
    }

    private void ViewModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MainWindowViewModel.IsSimpleMode) && _viewModel is { IsSimpleMode: false, IsInvokingAssistantControl: false })
            _request?.Cancel();
        if (Content != null && args.PropertyName == nameof(MainWindowViewModel.HasSourceConnection) && _request == null && _confirmation == null)
            AssistantStatus.Text = string.Empty;
        if (args.PropertyName is nameof(MainWindowViewModel.IsRussian) or nameof(MainWindowViewModel.HasSourceConnection))
            RefreshLabels();
    }

    private void SubscriptionsChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (_confirmation != null || IsDiagnosing) _request?.Cancel();
        else if (Content != null && _request == null) AssistantStatus.Text = string.Empty;
        TrackSubscriptions();
        RefreshLabels();
    }

    private void TrackSubscriptions()
    {
        foreach (var subscription in _subscriptions)
            subscription.PropertyChanged -= SubscriptionChanged;
        _subscriptions.Clear();
        if (_viewModel == null) return;
        _subscriptions.AddRange(_viewModel.Subscriptions);
        foreach (var subscription in _subscriptions)
            subscription.PropertyChanged += SubscriptionChanged;
    }

    private void SubscriptionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(SubscriptionViewModel.Url) or nameof(SubscriptionViewModel.Enabled))
        {
            if (_confirmation != null || IsDiagnosing) _request?.Cancel();
            else if (Content != null && _request == null) AssistantStatus.Text = string.Empty;
            RefreshLabels();
        }
    }

    private void RefreshLabels()
    {
        var canPlan = _viewModel?.HasAssistantSubscription == true;
        var canUndo = _viewModel?.HasAssistantUndo == true;
        // Track subscription changes from the start, but avoid constructing
        // the hidden dialog until the user can actually open it.
        var available = _request != null || canPlan || canUndo;
        if (!available && Content == null) return;
        if (Content == null) InitializePanel();
        IsVisible = available;
        AssistantHeading.Text = Strings.AssistantTitle;
        AutomationProperties.SetName(CloseAssistant, Strings.AssistantClose);
        ToolTip.SetTip(CloseAssistant, Strings.AssistantClose);
        AssistantSettingsTab.Content = Strings.AssistantCommands;
        AssistantDiagnosticsTab.Content = Strings.AssistantDiagnostics;
        DiagnosticsHint.Text = Strings.AssistantDiagnosticsHint;
        AssistantDiagnosticsTab.IsEnabled = canPlan;
        if (!canPlan) AssistantTabs.SelectedIndex = 0;
        AssistantGoal.PlaceholderText = Strings.AssistantGoalExample;
        AutomationProperties.SetName(AssistantGoal, Strings.AssistantGoalHint);
        AssistantCrashNotice.Text = Strings.AssistantCrashNotice;
        RunAssistant.Content = Strings.AssistantPlan;
        ConfirmAssistant.Content = ConfirmLabel;
        DiagnoseCrashLabel.Text = Strings.AssistantDiagnoseCrash;
        AutomationProperties.SetName(DiagnoseCrash, Strings.AssistantDiagnoseCrash);
        AutomationProperties.SetHelpText(DiagnoseCrash, Strings.AssistantCrashNotice);
        SourceDiagnosisNotice.Text = Strings.SourceDiagnosisNotice;
        DiagnoseSourceLabel.Text = Strings.SourceDiagnosisPreview;
        AutomationProperties.SetName(DiagnoseSource, Strings.SourceDiagnosisPreview);
        DiagnoseConnectionLabel.Text = Strings.SourceConnectionPreview;
        AutomationProperties.SetName(DiagnoseConnection, Strings.SourceConnectionPreview);
        DiagnoseConnection.IsVisible = canPlan && _viewModel?.HasSourceConnection == true;
        RepairVpn.Content = Strings.AssistantRepair;
        AssistantRepairNotice.Text = Strings.AssistantRepairNotice;
        AutomationProperties.SetHelpText(RepairVpn, Strings.AssistantRepairNotice);
        CancelAssistant.Content = _confirmation == null ? Strings.AssistantCancel : DeclineLabel;
        UndoAssistant.Content = Strings.AssistantUndo;
        UpdateComposer();
        RefreshTabContents();
    }

    private void RefreshTabContents()
    {
        var canPlan = _viewModel?.HasAssistantSubscription == true;
        var showDiagnostics = AssistantTabs.SelectedIndex == 1;
        AssistantFields.IsVisible = canPlan && !showDiagnostics;
        DiagnosticsDetails.IsVisible = canPlan && showDiagnostics;
        UndoAssistant.IsVisible = _viewModel?.HasAssistantUndo == true && !showDiagnostics;
    }

    private void UpdateComposer()
    {
        var hasText = !string.IsNullOrWhiteSpace(AssistantGoal.Text);
        var notice = hasText && AssistantRouteRecipe.Parse(AssistantGoal.Text!) != null
            ? Strings.AssistantLocalNotice : Strings.AssistantDataNotice;
        AssistantNotice.Text = notice;
        AutomationProperties.SetHelpText(AssistantGoal, notice);
        RunAssistant.IsEnabled = _request == null && hasText;
        AssistantNotice.IsVisible = _request == null && hasText;
    }

    private void AssistantGoal_KeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Enter || args.KeyModifiers != KeyModifiers.None ||
            !AssistantGoal.IsFocused || !RunAssistant.IsEffectivelyEnabled) return;
        args.Handled = true;
        RunAssistant.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private async void RunAssistant_Click(object? sender, RoutedEventArgs args)
    {
        var goal = AssistantGoal.Text;
        if (_request != null || _viewModel is not { } vm || string.IsNullOrWhiteSpace(goal)
            || TopLevel.GetTopLevel(this) is not Window window) return;
        _lastTrigger = RunAssistant;
        window.AddHandler(InputElement.KeyDownEvent, CancelFromWindow, RoutingStrategies.Tunnel);
        window.AddHandler(InputElement.PointerPressedEvent, CancelFromWindow, RoutingStrategies.Tunnel);
        try
        {
            await RunAsync(ct => vm.RunAssistantGoalAsync(goal, window, this, ConfirmChangeAsync, ct), Strings.AssistantPlanning);
            if (!vm.IsSimpleMode) vm.StatusText = AssistantStatus.Text ?? string.Empty;
        }
        finally
        {
            window.RemoveHandler(InputElement.KeyDownEvent, CancelFromWindow);
            window.RemoveHandler(InputElement.PointerPressedEvent, CancelFromWindow);
        }
    }

    private async void UndoAssistant_Click(object? sender, RoutedEventArgs args)
    {
        _lastTrigger = UndoAssistant;
        if (_viewModel is { } vm) await RunAsync(vm.UndoAssistantGoalAsync, Strings.AssistantUndoWorking);
    }

    private async void Diagnose_Click(object? sender, RoutedEventArgs args)
    {
        if (_viewModel is not { } vm || _request != null || sender is not Button trigger
            || TopLevel.GetTopLevel(this) is not Window window) return;
        _lastTrigger = trigger;
        bool crash = ReferenceEquals(trigger, DiagnoseCrash);
        bool connection = ReferenceEquals(trigger, DiagnoseConnection);
        _diagnosis = crash ? Diagnosis.Crash : connection ? Diagnosis.Connection : Diagnosis.Source;
        _diagnosticDispatched = false;
        window.AddHandler(InputElement.KeyDownEvent, CancelFromWindow, RoutingStrategies.Tunnel);
        window.AddHandler(InputElement.PointerPressedEvent, CancelFromWindow, RoutingStrategies.Tunnel);
        try
        {
            if (crash)
                await RunAsync(ct => vm.DiagnoseAssistantCrashAsync(ConfirmChangeAsync, ct, MarkDiagnosticDispatch),
                    Strings.AssistantDiagnosingCrash, Strings.AssistantUnavailable);
            else
                await RunAsync(ct => vm.DiagnoseAssistantSourceAsync(connection, ConfirmChangeAsync, ct, MarkDiagnosticDispatch),
                    WorkingLabel, Strings.AssistantUnavailable);
        }
        finally
        {
            window.RemoveHandler(InputElement.KeyDownEvent, CancelFromWindow);
            window.RemoveHandler(InputElement.PointerPressedEvent, CancelFromWindow);
            _diagnosis = Diagnosis.None;
            _diagnosticDispatched = false;
            RefreshLabels();
        }
    }

    private void MarkDiagnosticDispatch() => _diagnosticDispatched = true;

    private async void RepairVpn_Click(object? sender, RoutedEventArgs args)
    {
        _lastTrigger = RepairVpn;
        if (_viewModel is { } vm)
            await RunAsync(vm.RepairAssistantVpnAsync, Strings.AssistantRepairWorking, Strings.AssistantRepairFailed);
    }

    private async Task<bool> ConfirmChangeAsync(string description, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var choice = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _confirmation = choice;
        AssistantProgress.IsVisible = false;
        AssistantStatus.Text = description;
        CancelAssistant.Content = DeclineLabel;
        ConfirmAssistant.Content = ConfirmLabel;
        ConfirmAssistant.IsVisible = true;
        CancelAssistant.Focus();
        BringFeedbackIntoView();
        try
        {
            return await choice.Task.WaitAsync(ct);
        }
        finally
        {
            _confirmation = null;
            CancelAssistant.Content = Strings.AssistantCancel;
            ConfirmAssistant.IsVisible = false;
        }
    }

    private void ConfirmAssistant_Click(object? sender, RoutedEventArgs args)
    {
        if (_confirmation?.TrySetResult(true) == true)
        {
            ConfirmAssistant.IsVisible = false;
            AssistantProgress.IsVisible = true;
            AssistantStatus.Text = WorkingLabel;
        }
    }

    private void CancelFromWindow(object? sender, RoutedEventArgs args)
    {
        if (args is KeyEventArgs keyArgs)
        {
            if (keyArgs.Key == Key.Escape && IsBusy)
            {
                keyArgs.Handled = true;
                CancelOperation();
            }
            return;
        }

        // Only decline an open confirmation on outside pointer press, never an in-flight request,
        // and never while dragging/clicking a scrollbar on narrow windows.
        if (_confirmation == null) return;
        if (args.Source is Avalonia.Visual origin)
        {
            if (ReferenceEquals(origin, this) || origin.GetVisualAncestors().Contains(this)) return;
            if (origin is ScrollBar || origin.GetVisualAncestors().OfType<ScrollBar>().Any()) return;
        }
        CancelOperation();
    }

    private void CancelAssistant_Click(object? sender, RoutedEventArgs args) => CancelOperation();

    internal void CancelOperation()
    {
        if (_confirmation?.TrySetResult(false) != true) _request?.Cancel();
    }

    private async Task RunAsync(Func<CancellationToken, Task<string>> action, string? progress = null, string? error = null)
    {
        if (_request != null) return;
        using var request = new CancellationTokenSource();
        _request = request;
        UpdateComposer();
        AssistantTabs.IsEnabled = false;
        DiagnoseConnection.IsEnabled = DiagnoseSource.IsEnabled = RepairVpn.IsEnabled = DiagnoseCrash.IsEnabled
            = UndoAssistant.IsEnabled = AssistantGoal.IsEnabled = false;
        CancelAssistant.IsVisible = true;
        AssistantProgress.IsVisible = true;
        AssistantStatus.Text = progress ?? Strings.AssistantWorking;
        CancelAssistant.Focus();
        BringFeedbackIntoView();
        try
        {
            AssistantStatus.Text = await action(request.Token);
        }
        catch (OperationCanceledException)
        {
            AssistantStatus.Text = _diagnosticDispatched
                ? Strings.SourceDiagnosisCancelledAfterSend
                : Strings.AssistantCancelled;
        }
        catch (Exception)
        {
            AssistantStatus.Text = error ?? Strings.AssistantApplyFailed;
        }
        finally
        {
            _request = null;
            AssistantProgress.IsVisible = false;
            CancelAssistant.IsVisible = false;
            AssistantTabs.IsEnabled = true;
            DiagnoseConnection.IsEnabled = DiagnoseSource.IsEnabled = RepairVpn.IsEnabled = DiagnoseCrash.IsEnabled
                = UndoAssistant.IsEnabled = AssistantGoal.IsEnabled = true;
            RefreshLabels();
            if (!CloseAssistant.IsFocused && _lastTrigger is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } trigger)
                trigger.Focus();
            BringFeedbackIntoView();
        }
    }

    private void BringFeedbackIntoView() => Dispatcher.UIThread.Post(() =>
    {
        if (!AssistantFeedbackArea.IsEffectivelyVisible) return;
        var bounds = AssistantFeedbackArea.Bounds;
        AssistantFeedbackArea.BringIntoView(new Rect(0, 0, bounds.Width, Math.Min(bounds.Height, AssistantBodyScroll.Viewport.Height)));
    }, DispatcherPriority.Loaded);
}

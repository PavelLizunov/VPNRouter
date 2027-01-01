using System.ComponentModel;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VPNRouter.App.Services;
using VPNRouter.App.ViewModels;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.App.Views.Pages;

public partial class SimplePage : UserControl
{
    private readonly SubscriptionServerPicker _picker;
    private readonly ToggleButton _changeServer;
    private readonly Button _appRules;
    private readonly Button _applyPending;
    private readonly StackPanel _hero;
    private readonly TextBox _initialLink;
    private readonly TextBlock _linkFeedback;
    private int _linkRevision;
    private readonly ScrollViewer _homeScroll;
    private readonly Border _assistantEntry;
    private readonly Button _assistantLauncher;
    private readonly TextBlock _assistantEntryLabel;
    private readonly Grid _assistantOverlay;
    private readonly AssistantSetupPanel _assistant;
    private MainWindowViewModel? _viewModel;
    private bool _refreshQueued;
    private bool _dismissOnScrimRelease;

    public SimplePage()
    {
        InitializeComponent();
        _picker = this.FindControl<SubscriptionServerPicker>("SimplePicker")!;
        _picker.UseHomeLayout();
        _changeServer = this.FindControl<ToggleButton>("SimpleChangeServer")!;
        _appRules = this.FindControl<Button>("SimpleAppRules")!;
        _applyPending = this.FindControl<Button>("SimpleApplyPending")!;
        _hero = this.FindControl<StackPanel>("SimpleHero")!;
        _initialLink = this.FindControl<TextBox>("SimpleInitialLink")!;
        _linkFeedback = this.FindControl<TextBlock>("InitialLinkFeedback")!;
        _initialLink.TextChanging += (_, _) => InvalidateInitialLink();
        var home = this.FindControl<Grid>("HomeLayout")!;
        SizeChanged += (_, e) => home.Classes.Set("roomy", e.NewSize.Height >= 600);
        _homeScroll = this.FindControl<ScrollViewer>("SimpleContentScroll")!;
        _assistantEntry = this.FindControl<Border>("AssistantEntry")!;
        _assistantLauncher = this.FindControl<Button>("OpenAssistant")!;
        _assistantEntryLabel = this.FindControl<TextBlock>("AssistantEntryLabel")!;
        _assistantOverlay = this.FindControl<Grid>("AssistantOverlay")!;
        _assistant = this.FindControl<AssistantSetupPanel>("SetupAssistant")!;
        _assistantOverlay.SizeChanged += (_, e) =>
            _assistant.MaxHeight = Math.Clamp(e.NewSize.Height * 0.56, 320, 500);
        _assistant.PropertyChanged += (_, args) =>
        {
            if (args.Property == IsVisibleProperty) RefreshAssistantEntry();
        };
        _assistant.CloseRequested += DismissAssistant;
        _picker.CloseRequested += () =>
        {
            if (_viewModel is { } vm) vm.SmpFormExpanded = false;
            _changeServer.Focus();
        };
        _picker.ChoiceConfirmed += () =>
        {
            if (_viewModel?.SmpPickerVisible == false) _changeServer.Focus();
        };
        AttachedToVisualTree += (_, _) =>
        {
            Bind(DataContext as MainWindowViewModel);
            SyncThemeLogo();
        };
        ActualThemeVariantChanged += (_, _) => SyncThemeLogo();
        DetachedFromVisualTree += (_, _) => Bind(null);
        DataContextChanged += (_, _) =>
        {
            if (this.IsAttachedToVisualTree())
            {
                Bind(DataContext as MainWindowViewModel);
                SyncThemeLogo();
            }
        };
        // With reduced motion the connection ring stays still and the status text carries the meaning.
        Classes.Set("calm", !UiMotion.Allowed());
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void SyncThemeLogo()
    {
        if (_viewModel is { } vm)
            vm.IsDarkTheme = ActualThemeVariant == ThemeVariant.Dark;
    }

    private void Bind(MainWindowViewModel? viewModel)
    {
        if (!ReferenceEquals(_viewModel, viewModel))
        {
            InvalidateInitialLink();
            CloseAssistantSheet(restoreFocus: false);
        }
        if (_viewModel != null)
        {
            _viewModel.PropertyChanged -= OnSourceChanged;
            _viewModel.ExitPickerRequested -= RevealExitPicker;
        }
        _viewModel = viewModel;
        if (_viewModel != null)
        {
            _viewModel.PropertyChanged += OnSourceChanged;
            _viewModel.ExitPickerRequested += RevealExitPicker;
        }
        Refresh();
    }

    private void RevealExitPicker()
    {
        Refresh();
        if (!_picker.IsManualListOpen) return;
        _changeServer.Focus();
        _changeServer.BringIntoView();
    }

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(MainWindowViewModel.IsSimpleMode))
        {
            InvalidateInitialLink();
            RefreshAssistantEntry();
        }

        if (args.PropertyName is not (null or "" or nameof(MainWindowViewModel.SmpPickerVisible) or
            nameof(MainWindowViewModel.SmpHasSubscriptionServers) or
            nameof(MainWindowViewModel.HasPendingAppChanges) or
            nameof(MainWindowViewModel.CanApplyAppChanges) or
            nameof(MainWindowViewModel.IsConnected) or
            nameof(MainWindowViewModel.IsRussian)) || _refreshQueued)
            return;

        _refreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _refreshQueued = false;
            Refresh();
        });
    }

    private void Refresh()
    {
        _changeServer.IsEnabled = _viewModel is { SmpHasSubscriptionServers: true, CanPickSimpleSubscriptionServer: true };
        _picker.SetManualListOpen(_changeServer.IsEnabled && _viewModel?.SmpPickerVisible == true);
        _appRules.Content = Strings.SmpApplicationRules;

        _applyPending.Content = Strings.SmpApplyServiceNow;
        AutomationProperties.SetName(_applyPending, Strings.SmpApplyServiceNow);
        _applyPending.IsVisible = _viewModel?.CanApplySimplePendingChanges == true;

        _assistantEntryLabel.Text = Strings.AssistantTitle;
        AutomationProperties.SetName(_assistantLauncher, Strings.AssistantTitle);
        RefreshAssistantEntry();
    }

    private void RefreshAssistantEntry()
    {
        _assistantEntry.IsVisible = _viewModel?.IsSimpleMode == true && _assistant.IsVisible;
        if (!_assistantEntry.IsVisible) CloseAssistantSheet(restoreFocus: false);
    }

    private void OpenAssistant_Click(object? sender, RoutedEventArgs args)
    {
        if (!_assistantEntry.IsVisible || _assistantOverlay.IsVisible) return;
        _assistantOverlay.IsVisible = true;
        _hero.IsEnabled = _homeScroll.IsEnabled = false;
        _assistant.PrepareForOpen();
    }

    private void CloseAssistantSheet(bool restoreFocus)
    {
        if (!_assistantOverlay.IsVisible) return;
        _dismissOnScrimRelease = false;
        _assistantOverlay.IsVisible = false;
        _hero.IsEnabled = _homeScroll.IsEnabled = true;
        if (restoreFocus && _assistantLauncher.IsEffectivelyVisible) _assistantLauncher.Focus();
    }

    private void AssistantOverlay_KeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Escape) return;
        args.Handled = true;
        DismissAssistant();
    }

    private void DismissAssistant()
    {
        if (_assistant.IsBusy) _assistant.CancelOperation();
        else CloseAssistantSheet(restoreFocus: true);
    }

    private void AssistantScrim_PointerPressed(object? sender, PointerPressedEventArgs args)
    {
        // The request's window handler can decline a confirmation on press. Keep the sheet open for that click.
        _dismissOnScrimRelease = !_assistant.IsBusy && args.GetCurrentPoint(_assistantOverlay).Properties.IsLeftButtonPressed;
        args.Handled = true;
    }

    private void AssistantScrim_PointerReleased(object? sender, PointerReleasedEventArgs args)
    {
        args.Handled = true;
        if (_dismissOnScrimRelease && args.InitialPressMouseButton == MouseButton.Left)
            CloseAssistantSheet(restoreFocus: true);
        _dismissOnScrimRelease = false;
    }

    private void AssistantScrim_PointerExited(object? sender, PointerEventArgs args) => _dismissOnScrimRelease = false;

    private void InvalidateInitialLink()
    {
        _linkRevision++;
        _linkFeedback.IsVisible = false;
        _linkFeedback.Text = string.Empty;
    }

    private void PasteInitialLinkClicked(object? sender, RoutedEventArgs args)
    {
        _initialLink.Focus();
        _initialLink.SelectAll();
        try { _initialLink.Paste(); }
        catch
        {
            _linkFeedback.Text = Strings.SmpPasteFailed;
            _linkFeedback.IsVisible = true;
        }
    }

    private async void SaveInitialLinkClicked(object? sender, RoutedEventArgs args)
    {
        if (_viewModel is not { IsSimpleMode: true, SmpFirstRunEditorVisible: true, SmpCanConnect: true } vm)
            return;

        var card = this.FindControl<Border>("FirstLinkCard")!;
        if (!card.IsEffectivelyEnabled) return;
        var progress = this.FindControl<ProgressBar>("FirstLinkProgress")!;
        var input = _initialLink.Text ?? string.Empty;
        var revision = _linkRevision;
        bool Current() => revision == _linkRevision && ReferenceEquals(vm, _viewModel) &&
                          vm.IsSimpleMode && vm.SmpFirstRunEditorVisible && input == _initialLink.Text;
        card.IsEnabled = false;
        progress.IsVisible = true;
        _linkFeedback.IsVisible = false;
        try
        {
            var result = await vm.SaveSimpleLinkDetailedAsync(input, Current);
            if (Current() && result.Error is { } error)
            {
                _linkFeedback.Text = error;
                _linkFeedback.IsVisible = true;
            }
        }
        finally
        {
            progress.IsVisible = false;
            card.IsEnabled = true;
        }
        if (Current() && _linkFeedback.IsVisible) _initialLink.Focus();
        else if (ReferenceEquals(vm, _viewModel) && vm.IsSimpleMode && vm.SmpHasConfig &&
                 TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() == null)
            this.FindControl<Button>("ConnectSavedLink")!.Focus();
    }

    private void OnHeroRingClicked(object? sender, Avalonia.Input.PointerReleasedEventArgs args)
    {
        if (_viewModel is not { } vm || vm.SimpleCtaIsConnecting) return;
        if (!vm.IsConnected && !vm.SmpCanConnect) return;
        if (vm.SmpToggleConnectCommand.CanExecute(null))
            vm.SmpToggleConnectCommand.Execute(null);
    }

    private void OpenAppRules(object? sender, RoutedEventArgs args) => _viewModel?.OpenSimpleApplicationRules();
}

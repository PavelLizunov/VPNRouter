using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VPNRouter.App.ViewModels;

namespace VPNRouter.App.Views.Pages;

public partial class SubscribePage : UserControl
{
    private readonly TextBlock _refreshBlockedReason;
    private MainWindowViewModel? _viewModel;
    private bool _refreshQueued;
    private int _expansion;

    public SubscribePage()
    {
        AvaloniaXamlLoader.Load(this);
        _refreshBlockedReason = this.FindControl<TextBlock>("SubscribeRefreshBlockedReason")!;
        var link = this.FindControl<SubscriptionLinkEditor>("AdvancedLink")!;
        this.FindControl<SubscriptionServerPicker>("AdvancedPicker")!.LinkTransferred += link.SetDraft;
        var add = this.FindControl<Expander>("AddSubscriptionSection")!;
        link.EditingChanged += editing => add.IsVisible = !editing;
        add.PropertyChanged += (_, change) =>
        {
            if (change.Property != Expander.IsExpandedProperty) return;
            var expansion = ++_expansion;
            if (!add.IsExpanded || _viewModel is not { Subscriptions.Count: > 0 } vm) return;

            // Wait for the form to be measured. A refresh, resize or focus change must
            // never keep snapping the lower region back to the end of the form.
            var fromHeader = add.IsKeyboardFocusWithin;
            Dispatcher.UIThread.Post(() =>
            {
                if (expansion != _expansion || !ReferenceEquals(vm, _viewModel) ||
                    !add.IsEffectivelyVisible || !add.IsExpanded || !this.IsAttachedToVisualTree()) return;
                if (fromHeader && add.IsKeyboardFocusWithin)
                    this.FindControl<TextBox>("NewSubscriptionUrl")!.Focus();
                this.FindControl<ScrollViewer>("SubscriptionControls")!.ScrollToEnd();
            }, DispatcherPriority.Loaded);
        };
        AttachedToVisualTree += (_, _) => Bind(DataContext as MainWindowViewModel);
        DetachedFromVisualTree += (_, _) => Bind(null);
        DataContextChanged += (_, _) =>
        {
            if (this.IsAttachedToVisualTree()) Bind(DataContext as MainWindowViewModel);
        };
    }

    private void OnPickerContentSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        // A short list gives unused space back to the form. A long one stays scrollable.
        var content = (StackPanel)sender!;
        var card = this.FindControl<Border>("PickerCard")!;
        var margin = content.Margin;
        var border = card.BorderThickness;
        this.FindControl<Grid>("SubscriptionLayout")!.RowDefinitions[0].MaxHeight =
            Math.Ceiling(e.NewSize.Height + margin.Top + margin.Bottom + border.Top + border.Bottom);
    }

    private void OnNewSubscriptionKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None ||
            _viewModel is not { CanSubmitSubscription: true } vm || !vm.AddSubscriptionCommand.CanExecute(null)) return;
        e.Handled = true;
        vm.AddSubscriptionCommand.Execute(null);
    }

    private void Bind(MainWindowViewModel? vm)
    {
        if (ReferenceEquals(_viewModel, vm)) return;
        _expansion++;
        if (_viewModel != null) _viewModel.PropertyChanged -= OnSourceChanged;
        _viewModel = vm;
        if (_viewModel != null) _viewModel.PropertyChanged += OnSourceChanged;
        RefreshBlockedState();
    }

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MainWindowViewModel.SubscriptionFormIssue) &&
            _viewModel is { SubscriptionFormIssue.Length: > 0 } vm)
        {
            Dispatcher.UIThread.Post(() =>
            {
                var issue = this.FindControl<TextBlock>("SubscriptionFormIssue")!;
                if (!ReferenceEquals(vm, _viewModel) || !issue.IsEffectivelyVisible ||
                    !this.IsAttachedToVisualTree() || vm.SubscriptionFormIssue.Length == 0) return;
                this.FindControl<TextBox>("NewSubscriptionUrl")!.Focus();
                issue.BringIntoView();
            }, DispatcherPriority.Loaded);
        }
        if (args.PropertyName is not (null or "" or nameof(MainWindowViewModel.SmpCanRefreshSubscriptions) or
            nameof(MainWindowViewModel.SmpSubscriptionsRefreshing) or nameof(MainWindowViewModel.IsRussian)) || _refreshQueued)
            return;
        _refreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _refreshQueued = false;
            RefreshBlockedState();
        });
    }

    private void RefreshBlockedState()
    {
        var reason = _viewModel?.SmpRefreshBlockedReason ?? string.Empty;
        _refreshBlockedReason.Text = reason;
        _refreshBlockedReason.IsVisible = reason.Length > 0;
    }
}

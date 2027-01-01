using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VPNRouter.App.Controls;
using VPNRouter.App.ViewModels;
using VPNRouter.App.ViewModels.Internals;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.App.Views.Pages;

public partial class SubscriptionServerPicker : UserControl
{
    private readonly ToggleButton _searchButton;
    private readonly TextBox _serverSearch;
    private readonly StackPanel _searchLinkHint;
    private readonly Grid _manualHeader;
    private readonly Button _autoPickButton;
    private readonly ServerPickerListBox _serverResults;
    private readonly ItemsControl _serverGroups;
    private HashSet<ProtocolGroup>? _expandedByUser;
    private ServerViewModel[] _sourceRows = [];
    private string? _language;
    private readonly TextBlock _serverCount;
    private MainWindowViewModel? _viewModel;
    private bool _refreshQueued;
    private PixelPoint? _pointerPosition;
    private ServerViewModel? _hoveredRow;
    private IPointer? _ignoredPress;
    private bool _homeLayout;
    private CancellationTokenSource? _autoPickRequest;
    private bool _autoPickFailed;
    private bool _autoPickFailedWhileConnected;
    private readonly DispatcherTimer _autoPickResultTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    internal event Action<string>? LinkTransferred;
    internal event Action? CloseRequested;
    internal event Action? ChoiceConfirmed;

    public SubscriptionServerPicker()
    {
        InitializeComponent();
        _autoPickResultTimer.Tick += (_, _) => RecheckDisplayedAutoPick();
        _searchButton = this.FindControl<ToggleButton>("SimpleServerSearchButton")!;
        _serverSearch = this.FindControl<TextBox>("SimpleServerSearch")!;
        _searchLinkHint = this.FindControl<StackPanel>("SimpleSearchLinkHint")!;
        _manualHeader = this.FindControl<Grid>("ManualPickerHeader")!;
        _autoPickButton = this.FindControl<Button>("AutoPickServer")!;
        _serverResults = this.FindControl<ServerPickerListBox>("SimpleServerResults")!;
        _serverGroups = this.FindControl<ItemsControl>("SimpleServerGroups")!;
        _serverCount = this.FindControl<TextBlock>("SimpleServerCount")!;
        _serverResults.ConfirmSelection = ConfirmServer;
        AddHandler(PointerMovedEvent, TrackHoveredRow, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, CheckHoveredRow, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, ReleaseIgnoredPress, RoutingStrategies.Tunnel);
        AddHandler(PointerWheelChangedEvent, (_, _) => ClearHover(), RoutingStrategies.Tunnel);
        PointerExited += (_, e) =>
        {
            // Removing a realized item can briefly leave the pointer over no visual.
            // Only a move outside this persistent control invalidates the remembered row.
            if (e.Pointer.Type == PointerType.Mouse && !new Rect(Bounds.Size).Contains(e.GetPosition(this)))
                ClearHover();
        };
        PointerCaptureLost += (_, _) => _ignoredPress = null;
        _serverSearch.TextChanging += (_, _) => RefreshServerPicker();
        this.FindControl<StackPanel>("SimpleServerPanel")!.KeyDown += OnPickerKeyDown;
        AttachedToVisualTree += (_, _) => Bind(DataContext as MainWindowViewModel);
        DetachedFromVisualTree += (_, _) => Bind(null);
        DataContextChanged += (_, _) =>
        {
            if (this.IsAttachedToVisualTree()) Bind(DataContext as MainWindowViewModel);
        };
    }

    private static ServerViewModel? RowAt(PointerEventArgs e)
    {
        if (e.Source is not Visual source) return null;
        return (source as ListBoxItem ?? source.FindAncestorOfType<ListBoxItem>())?.DataContext as ServerViewModel;
    }

    private void ClearHover()
    {
        _pointerPosition = null;
        _hoveredRow = null;
    }

    // Replacing a group or the flat search results can generate another move at the
    // same physical position. Keep the last deliberate hover across the redraw.
    private void TrackHoveredRow(object? sender, PointerEventArgs e)
    {
        if (e.Pointer.Type != PointerType.Mouse) return;
        var position = this.PointToScreen(e.GetPosition(this));
        if (position == _pointerPosition) return;
        _pointerPosition = position;
        _hoveredRow = RowAt(e);
    }

    private void CheckHoveredRow(object? sender, PointerPressedEventArgs e)
    {
        if (e.Pointer.Type != PointerType.Mouse || e.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed)
            return;
        var position = this.PointToScreen(e.GetPosition(this));
        var previous = _hoveredRow;
        var row = RowAt(e);
        var stationary = _pointerPosition == position;
        _pointerPosition = position;
        _hoveredRow = row;
        if (!stationary || previous == null || row == null || ReferenceEquals(previous, row)) return;
        if (previous.SubscriptionId == row.SubscriptionId &&
            SubscriptionEntry.RowKey(previous.SourceEntry) == SubscriptionEntry.RowKey(row.SourceEntry)) return;

        // Consume one press and release. A second click confirms the new row.
        _ignoredPress = e.Pointer;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private void ReleaseIgnoredPress(object? sender, PointerReleasedEventArgs e)
    {
        if (_ignoredPress != e.Pointer || e.InitialPressMouseButton != MouseButton.Left) return;
        _ignoredPress = null;
        e.Handled = true;
        if (e.Pointer.Captured == this) e.Pointer.Capture(null);
    }

    private void Bind(MainWindowViewModel? viewModel)
    {
        if (ReferenceEquals(_viewModel, viewModel)) return;
        ClearHover();
        _autoPickRequest?.Cancel();
        _autoPickFailed = false;
        _autoPickFailedWhileConnected = false;
        _autoPickResultTimer.Stop();
        if (_viewModel != null) _viewModel.PropertyChanged -= OnSourceChanged;
        _viewModel = viewModel;
        if (_viewModel == null)
        {
            _sourceRows = [];
            _serverGroups.ItemsSource = null;
            _serverResults.ItemsSource = null;
            _language = null;
        }
        if (_viewModel != null) _viewModel.PropertyChanged += OnSourceChanged;
        _expandedByUser = null;
        RefreshLabels();
        ResetSearch();
    }

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not (null or "" or nameof(MainWindowViewModel.SmpConfigServer) or
            nameof(MainWindowViewModel.IsRussian) or nameof(MainWindowViewModel.SmpSubscriptionsRefreshing) or
            nameof(MainWindowViewModel.SimpleCtaIsConnecting)) || _refreshQueued)
            return;

        // Publish collection and selection changes together, after the current notification burst.
        _refreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _refreshQueued = false;
            RefreshLabels();
            RefreshServerPicker();
        });
    }

    private void RefreshLabels()
    {
        _serverSearch.PlaceholderText = Strings.SmpSearchHint;
        var clear = this.FindControl<Button>("ClearServerSearch")!;
        AutomationProperties.SetName(clear, Strings.SmpClearSearch);
        ToolTip.SetTip(clear, Strings.SmpClearSearch);
        AutomationProperties.SetName(_serverSearch, Strings.SmpSearchLabel);
        SetActionLabel(_searchButton, "SimpleServerSearchButtonLabel", Strings.SmpSearchServers);
        this.FindControl<TextBlock>("SimpleServerSearchLabel")!.Text = Strings.SmpSearchLabel;
        this.FindControl<TextBlock>("SimpleSearchLinkMessage")!.Text = Strings.SmpSearchLooksLikeLink;
        this.FindControl<Button>("SimpleTransferLink")!.Content = Strings.SmpMoveLink;
    }

    private void SetActionLabel(Button button, string labelName, string label)
    {
        this.FindControl<TextBlock>(labelName)!.Text = label;
        AutomationProperties.SetName(button, label);
    }

    private void RefreshChoice(MainWindowViewModel vm)
    {
        var choice = this.FindControl<TextBlock>("PickerSelection")!;
        var preference = vm.SimpleServerPreference;
        var selected = vm.SelectedSubscriptionServer;
        var unavailable = preference != null && selected == null;
        choice.Text = vm.AutoPickSelected ? Strings.SmpAutoPick : preference != null
            ? selected == null ? Strings.SmpSelectionUnavailableTitle
                : preference.GetCategory() is { } category
                    ? $"{MainWindowViewModel.SimpleCategoryName(category)} · {Strings.SmpAutoInCategory}"
                    : $"{selected.SimpleDisplayName} · {Strings.SmpPinnedServer}"
            : string.Empty;
        choice.IsVisible = choice.Text.Length > 0 && (!_homeLayout || vm.IsConnected || unavailable);
        var running = this.FindControl<TextBlock>("PickerRunning")!;
        running.IsVisible = Classes.Contains("advanced") && vm.IsConnected;
        running.Text = running.IsVisible ? $"{Strings.SmpCurrentServer} · {vm.SmpConfigName}" : string.Empty;
    }

    private void RefreshServerPicker()
    {
        if (_viewModel is not { } vm) return;

        RefreshChoice(vm);
        var selected = vm.SelectedSubscriptionServer;
        var current = vm.IsConnected ? vm.SmpConfigServer : selected;
        var rows = vm.SubscriptionServers.Where(row => !row.SourceEntry.IsTurnRelay);
        var query = _searchButton.IsChecked == true ? _serverSearch.Text?.Trim() ?? string.Empty : string.Empty;
        var looksLikeLink = LinkTransferred != null && SimpleInputDetector.Classify(query) != SmpInputKind.Invalid;
        _searchLinkHint.IsVisible = looksLikeLink;
        var filtering = IsManualListOpen && query.Length != 0 && !looksLikeLink;
        RefreshAutoPicker(vm, filtering);
        if (vm.AutoPickSelected) selected = null;
        _serverGroups.IsVisible = IsManualListOpen && !filtering;
        _serverResults.IsVisible = _serverCount.IsVisible = filtering;
        var emptyState = this.FindControl<TextBlock>("SimplePickerEmptyState")!;
        if (!IsManualListOpen)
        {
            // The automatic action stays on Home. Build manual groups from current
            // subscription rows only when opened, and release stale rows on close.
            _sourceRows = [];
            _language = null;
            _serverGroups.ItemsSource = null;
            _serverResults.ItemsSource = null;
            emptyState.IsVisible = false;
            return;
        }
        if (!filtering)
        {
            _serverResults.ItemsSource = null;
            RefreshGroups(vm, rows, selected, current);
            emptyState.IsVisible = _sourceRows.Length == 0 && vm.SmpHasOnlyTurnRelayHops;
            emptyState.Text = emptyState.IsVisible ? Strings.SmpTurnRelayOnlyHops : string.Empty;
            return;
        }
        emptyState.IsVisible = false;

        var matches = rows
            .Where(row => row.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                ServerCountryFlags.MatchesCountry(row.CountryCode, query) ||
                (row.HasTurnRelayHop &&
                    ("turnrelay".Contains(query, StringComparison.OrdinalIgnoreCase) ||
                     row.TurnRelayBadgeText.Contains(query, StringComparison.OrdinalIgnoreCase))))
            .OrderByDescending(row => ReferenceEquals(row, current))
            .ToArray();
        if (!_serverResults.Items.Cast<ServerViewModel>().SequenceEqual(matches))
            _serverResults.ItemsSource = matches;
        _serverResults.SelectedItem = selected != null && matches.Contains(selected) ? selected : null;
        _serverCount.Text = matches.Length == 0 ? Strings.SmpNoMatchingServers : Strings.SmpKindServers(matches.Length);
    }

    private void RefreshGroups(MainWindowViewModel vm, IEnumerable<ServerViewModel> rows,
        ServerViewModel? selected, ServerViewModel? current)
    {
        if (_language != Strings.Lang || !_sourceRows.SequenceEqual(rows))
        {
            _language = Strings.Lang;
            _sourceRows = rows.ToArray();
            _serverGroups.ItemsSource = ProtocolGroups.Group(_sourceRows, row => row.SourceEntry)
                .Select(group => new SimpleServerGroup(group.Key,
                    group.OrderByDescending(row => ReferenceEquals(row, current)).ToArray()))
                .ToArray();
        }

        var groups = _serverGroups.Items.OfType<SimpleServerGroup>().ToArray();
        if (_expandedByUser is { Count: > 0 } expanded && !groups.Any(group => expanded.Contains(group.Category)))
            _expandedByUser = null;
        var category = vm.SimpleServerPreference?.GetCategory();
        var currentCategory = category ?? current?.ProtocolGroup;
        var defaultGroup = groups.FirstOrDefault(group => group.Category == currentCategory) ??
            groups.FirstOrDefault(group => group.HasSelectableServers) ?? groups.FirstOrDefault();
        var expandAll = _expandedByUser == null &&
            _sourceRows.Count(row => row.CanSelectInSimpleMode) <= ProtocolGroups.ExpandedListLimit;
        foreach (var group in groups)
        {
            group.IsExpanded = _expandedByUser?.Contains(group.Category) ?? (expandAll || group == defaultGroup);
            group.SelectedServer = selected != null && group.Servers.Contains(selected) ? selected : null;
            group.IsCurrent = group.Category == category && group.CanAutoSelect;
        }
    }

    private void ToggleServerSearch(object? sender, RoutedEventArgs args)
    {
        if (_searchButton.IsChecked == true) _serverSearch.Focus();
        else
        {
            ResetSearch();
        }
    }

    internal void UseHomeLayout()
    {
        _homeLayout = true;
        // Keep the Home row ahead of the manual controls in both layout and tab order.
        var panel = this.FindControl<StackPanel>("SimpleServerPanel")!;
        panel.Children.Remove(_autoPickButton);
        panel.Children.Insert(0, _autoPickButton);
        _manualHeader.IsVisible = false;
    }

    internal bool IsManualListOpen => _manualHeader.IsVisible;

    internal void SetManualListOpen(bool open)
    {
        if (IsManualListOpen == open) return;
        ClearHover();
        _manualHeader.IsVisible = open;
        if (open) RefreshServerPicker();
        else
        {
            _autoPickRequest?.Cancel();
            _autoPickFailed = false;
            _autoPickFailedWhileConnected = false;
            _expandedByUser = null;
            ResetSearch();
        }
    }

    private void ClearServerSearchClicked(object? sender, RoutedEventArgs args)
    {
        _serverSearch.Text = string.Empty;
        _serverSearch.Focus();
    }

    private void ResetSearch()
    {
        _searchButton.IsChecked = false;
        _serverSearch.Text = string.Empty;
        _searchLinkHint.IsVisible = false;
        RefreshServerPicker();
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.Enter) args.Handled = true;
    }

    private void OnPickerKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Escape || _viewModel == null) return;
        if (_searchButton.IsChecked == true)
        {
            ResetSearch();
            _searchButton.Focus();
        }
        else if (IsManualListOpen && CloseRequested != null) CloseRequested();
        else return;
        args.Handled = true;
    }

    private void TransferSearchLink(object? sender, RoutedEventArgs args)
    {
        var input = _serverSearch.Text?.Trim();
        if (input == null || SimpleInputDetector.Classify(input) == SmpInputKind.Invalid) return;
        ResetSearch();
        LinkTransferred?.Invoke(input);
    }

    private void ToggleServerCategory(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: SimpleServerGroup group }) return;
        if (group.IsExpanded)
        {
            _expandedByUser ??= _serverGroups.Items.OfType<SimpleServerGroup>()
                .Where(item => item.IsExpanded).Select(item => item.Category).ToHashSet();
            _expandedByUser.Remove(group.Category);
        }
        else
        {
            _expandedByUser = [group.Category];
        }
        RefreshServerPicker();
    }

    private void RefreshAutoPicker(MainWindowViewModel vm, bool filtering)
    {
        var button = _autoPickButton;
        var eligible = (!_homeLayout || vm.CanPickSimpleSubscriptionServer) && vm.SubscriptionServers.Any(row =>
            VPNRouter.Core.Models.SubscriptionServerPreference.CanAutoSelect(row.SourceEntry));
        var result = vm.AutoPickResult;
        button.IsVisible = eligible && !filtering;
        if (!eligible || vm.IsConnecting || result != null ||
            (_autoPickFailed && vm.IsConnected != _autoPickFailedWhileConnected))
        {
            _autoPickFailed = false;
            _autoPickFailedWhileConnected = false;
        }
        if (_homeLayout) IsVisible = button.IsVisible || IsManualListOpen;
        button.IsEnabled = _autoPickRequest == null && !vm.SimpleCtaIsConnecting && !vm.SmpSubscriptionsRefreshing;
        if (result == null) _autoPickResultTimer.Stop();
        else if (!_autoPickResultTimer.IsEnabled) _autoPickResultTimer.Start();
        button.Classes.Set("current", vm.AutoPickSelected);
        this.FindControl<Pictogram>("AutoPickRadio")!.Id = vm.AutoPickSelected ? "radio-on" : "radio-off";
        this.FindControl<TextBlock>("AutoPickTitle")!.Text = Strings.SmpAutoPick;
        var connecting = _homeLayout && vm.AutoPickSelected && vm.IsSimpleConnectActive;
        var detail = _autoPickRequest != null || connecting ? Strings.SmpAutoPickChecking : _autoPickFailed ? Strings.SmpAutoPickFailed :
            result is { } verified ? Strings.SmpAutoPickWinner(verified.Row.SimpleDisplayName) :
            _homeLayout && !vm.IsConnected && !vm.AutoPickSelected ? Strings.SmpAutoConnectHint :
            vm.AutoPickSelected ? Strings.SmpAutoPickOnConnect : Strings.SmpAutoPickHint;
        this.FindControl<TextBlock>("AutoPickDetail")!.Text = detail;
        this.FindControl<Border>("AutoPickBadge")!.IsVisible = _autoPickRequest == null && !_autoPickFailed && result != null;
        this.FindControl<TextBlock>("AutoPickLatency")!.Text = result is { } measured ? Strings.SmpAutoPickLatency(measured.LatencyMs) : null;
        AutomationProperties.SetName(button, $"{Strings.SmpAutoPick}. {detail}");
    }

    internal void RecheckDisplayedAutoPick()
    {
        if (_viewModel?.AutoPickResult != null) return;
        _autoPickResultTimer.Stop();
        if (_viewModel != null) RefreshServerPicker();
    }

    private async void PickVerifiedServer(object? sender, RoutedEventArgs args)
    {
        if (_viewModel is not { } vm || _autoPickRequest != null ||
            !_autoPickButton.IsEffectivelyVisible || !_autoPickButton.IsEffectivelyEnabled) return;
        if (_homeLayout && !vm.IsConnected)
        {
            _autoPickFailed = false;
            try
            {
                await vm.ConnectAutomaticallyAsync();
                _autoPickFailed = ReferenceEquals(vm, _viewModel) && !vm.IsConnected &&
                    vm.SmpErrorText == Strings.SmpAutoPickFailed;
            }
            catch (OperationCanceledException) { }
            finally { RefreshServerPicker(); }
            return;
        }
        using var request = new CancellationTokenSource();
        _autoPickRequest = request;
        _autoPickFailed = false;
        _autoPickFailedWhileConnected = false;
        // Deferred pages can hide a picker without detaching it.
        var visibilityChain = _autoPickButton.GetVisualAncestors().Prepend(_autoPickButton).ToArray();
        void CancelWhenHidden(object? source, AvaloniaPropertyChangedEventArgs change)
        {
            if (change.Property == IsVisibleProperty && source is Visual { IsVisible: false })
                request.Cancel();
        }

        foreach (var visual in visibilityChain)
            visual.PropertyChanged += CancelWhenHidden;
        try
        {
            RefreshServerPicker();
            var result = await vm.ConfirmVerifiedServerAsync(request.Token);
            _autoPickFailed = !request.IsCancellationRequested && ReferenceEquals(vm, _viewModel) && result == null;
            _autoPickFailedWhileConnected = _autoPickFailed && vm.IsConnected;
        }
        catch (OperationCanceledException) { }
        finally
        {
            foreach (var visual in visibilityChain)
                visual.PropertyChanged -= CancelWhenHidden;
            _autoPickRequest = null;
            RefreshServerPicker();
        }
    }

    private void WireGroupServerList(object? sender, RoutedEventArgs args)
    {
        if (sender is ServerPickerListBox list) list.ConfirmSelection = ConfirmServer;
    }

    private void ConfirmServer(ServerViewModel row)
    {
        _autoPickRequest?.Cancel();
        _autoPickFailed = false;
        _autoPickFailedWhileConnected = false;
        _viewModel?.ConfirmSimpleServer(row);
        RefreshServerPicker();
        ChoiceConfirmed?.Invoke();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}

using System.ComponentModel;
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
using VPNRouter.Core.Services;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.App.Views.Pages;

public partial class SubscriptionServerPicker : UserControl
{
    private readonly ToggleButton _searchButton;
    private readonly TextBox _serverSearch;
    private readonly StackPanel _searchLinkHint;
    private readonly ServerPickerListBox _serverResults;
    private readonly ItemsControl _serverGroups;
    private HashSet<ProtocolGroup>? _expandedByUser;
    private ServerViewModel[] _sourceRows = [];
    private string? _language;
    private readonly TextBlock _serverCount;
    private MainWindowViewModel? _viewModel;
    private bool _refreshQueued;
    private CancellationTokenSource? _autoPickRequest;
    private bool _autoPickFailed;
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
        _serverResults = this.FindControl<ServerPickerListBox>("SimpleServerResults")!;
        _serverGroups = this.FindControl<ItemsControl>("SimpleServerGroups")!;
        _serverCount = this.FindControl<TextBlock>("SimpleServerCount")!;
        _serverResults.ConfirmSelection = ConfirmServer;
        _serverSearch.TextChanged += (_, _) => RefreshServerPicker();
        this.FindControl<StackPanel>("SimpleServerPanel")!.KeyDown += OnPickerKeyDown;
        AttachedToVisualTree += (_, _) => Bind(DataContext as MainWindowViewModel);
        DetachedFromVisualTree += (_, _) => Bind(null);
        DataContextChanged += (_, _) =>
        {
            if (this.IsAttachedToVisualTree()) Bind(DataContext as MainWindowViewModel);
        };
    }

    private void Bind(MainWindowViewModel? viewModel)
    {
        if (ReferenceEquals(_viewModel, viewModel)) return;
        _autoPickRequest?.Cancel();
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
            nameof(MainWindowViewModel.IsRussian)) || _refreshQueued)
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
        choice.Text = vm.AutoPickResult != null ? Strings.SmpAutoPick : vm.SimpleServerPreference is { } preference
            ? vm.SelectedSubscriptionServer == null ? Strings.SmpSelectionUnavailableTitle
                : preference.GetCategory() is { } category
                    ? $"{MainWindowViewModel.SimpleCategoryName(category)} · {Strings.SmpAutoInCategory}"
                    : $"{vm.SelectedSubscriptionServer.SimpleDisplayName} · {Strings.SmpPinnedServer}"
            : string.Empty;
        choice.IsVisible = choice.Text.Length > 0;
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
        var filtering = query.Length != 0 && !looksLikeLink;
        if (filtering) _autoPickRequest?.Cancel();
        RefreshAutoPicker(vm, filtering);
        if (!filtering && vm.AutoPickResult != null) selected = null;
        _serverGroups.IsVisible = !filtering;
        _serverResults.IsVisible = _serverCount.IsVisible = filtering;
        var emptyState = this.FindControl<TextBlock>("SimplePickerEmptyState")!;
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

    internal void Close()
    {
        _autoPickRequest?.Cancel();
        _autoPickFailed = false;
        _expandedByUser = null;
        ResetSearch();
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
        else if (CloseRequested != null) CloseRequested();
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
        var button = this.FindControl<Button>("AutoPickServer")!;
        button.IsVisible = !filtering && vm.SubscriptionServers.Any(row =>
            VPNRouter.Core.Models.SubscriptionServerPreference.CanAutoSelect(row.SourceEntry));
        button.IsEnabled = _autoPickRequest == null;
        var result = vm.AutoPickResult;
        if (result == null) _autoPickResultTimer.Stop();
        else if (!_autoPickResultTimer.IsEnabled) _autoPickResultTimer.Start();
        button.Classes.Set("current", result != null);
        this.FindControl<Pictogram>("AutoPickRadio")!.Id = result != null ? "radio-on" : "radio-off";
        this.FindControl<TextBlock>("AutoPickTitle")!.Text = Strings.SmpAutoPick;
        var detail = _autoPickRequest != null ? Strings.SmpAutoPickChecking : _autoPickFailed ? Strings.SmpAutoPickFailed :
            result is { } verified ? Strings.SmpAutoPickWinner(verified.Row.SimpleDisplayName) : Strings.SmpAutoPickHint;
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
        if (_viewModel is not { } vm || _autoPickRequest != null || !IsEffectivelyVisible) return;
        using var request = new CancellationTokenSource();
        _autoPickRequest = request;
        _autoPickFailed = false;
        RefreshServerPicker();
        try
        {
            var result = await vm.ConfirmVerifiedServerAsync(request.Token);
            _autoPickFailed = !request.IsCancellationRequested && ReferenceEquals(vm, _viewModel) && result == null;
        }
        catch (OperationCanceledException) { }
        finally
        {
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
        _viewModel?.ConfirmSimpleServer(row);
        RefreshServerPicker();
        ChoiceConfirmed?.Invoke();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Serilog;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using VPNRouter.Core.Services.FreeConfigs;
using UiIcons = VPNRouter.Core.Services.UiIcons;
using Strings = VPNRouter.Core.Localization.Strings;
using Button = Avalonia.Controls.Button;
using CheckBox = Avalonia.Controls.CheckBox;
using ProgressBar = Avalonia.Controls.ProgressBar;
using Orientation = Avalonia.Layout.Orientation;

namespace VPNRouter.Android;

public partial class AndroidApp
{
    private AndroidFreeConfigsOrchestrator? _fcOrchestrator;
    private readonly ObservableCollection<FreeConfigEntry> _fcSearchResults = new();
    private readonly ObservableCollection<FreeConfigEntry> _fcSavedResults = new();
    private int _fcSelectedTab;
    private Button? _fcTabSearch, _fcTabSaved;
    private Control? _fcSearchBody, _fcSavedBody, _fcSavedEmpty, _fcToolbar, _fcBottomBar;
    private Button? _fcFindButton, _fcStopButton, _fcUseButton, _fcRecheckButton, _fcReloadButton;
    private int _fcTargetValue = 10;
    private int _fcMaxPingValue = 400;
    private bool _fcSkipRu = true;
    private bool _fcAdvancedExpanded;
    private Expander? _fcOptions;
    private ListBox? _fcSearchList, _fcSavedList;
    private TextBlock? _fcStatusText, _fcConnectHint;
    private ProgressBar? _fcProgress;
    private int _fcStatusTab;
    private FreeConfigEntry? _fcStatusEntry;
    private bool _fcLoading;
    private FreeConfigEntry? _fcSelectedEntry =>
        (_fcSelectedTab == 1 ? _fcSavedList : _fcSearchList)?.SelectedItem as FreeConfigEntry;

    private Button PublicAction(string text, EventHandler<RoutedEventArgs>? click = null,
        bool primary = false, bool destructive = false)
    {
        var button = new Button
        {
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            FontSize = UiScale.Fs(13),
            FontWeight = FontWeight.SemiBold,
            MinHeight = 48,
            Padding = new Thickness(12, 8),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
            Background = GetBrush(primary ? "AccentSolidBrush" : destructive ? "DangerBgBrush" : "AccentBgMutedBrush"),
            Foreground = GetBrush(primary ? "AccentOnSolidBrush" : destructive ? "DangerFgBrush" : "AccentFgBrush"),
        };
        AutomationProperties.SetName(button, text);
        if (click != null) button.Click += click;
        return button;
    }

    private TextBlock PublicLabel(string text) => new()
    {
        Text = text,
        FontSize = UiScale.Fs(12),
        Foreground = GetBrush("TextSecondaryBrush"),
        VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
    };

    private ListBox PublicList(ObservableCollection<FreeConfigEntry> rows, bool saved)
    {
        var list = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            ItemsSource = rows,
            ItemTemplate = new FuncDataTemplate<FreeConfigEntry>(
                (entry, _) => BuildFcRow(entry, saved), supportsRecycling: false),
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        list.SelectionChanged += (_, _) => ApplyFcConnectGate();
        return list;
    }

    private Control BuildPublicTabContent()
    {
        _fcTabSearch = MakeAdvancedSubTabButton(UiIcons.StripSymbols(Strings.FcTabSearch),
            _fcSelectedTab == 0, (_, _) => SelectFreeConfigsTab(0));
        _fcTabSaved = MakeAdvancedSubTabButton(SavedTabHeaderText(),
            _fcSelectedTab == 1, (_, _) => SelectFreeConfigsTab(1));
        var tabs = AndroidActionLayout.SubTabs(_fcTabSearch, _fcTabSaved);

        _fcFindButton = PublicAction(Strings.FcFindButton, OnFreeConfigsFindClicked, primary: true);
        _fcOptions = new Expander
        {
            Header = PublicLabel(Strings.AndroidPublicSettings),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            IsExpanded = _fcAdvancedExpanded,
            MinHeight = 48,
            Padding = new Thickness(6),
            Content = BuildPublicSettings(),
        };
        _fcOptions.Expanded += (_, _) => _fcAdvancedExpanded = true;
        _fcOptions.Collapsed += (_, _) => _fcAdvancedExpanded = false;
        var searchHeader = new Border
        {
            Background = GetBrush("SurfaceBaseBrush"),
            BorderBrush = GetBrush("BorderSubtleBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
            Padding = new Thickness(12, 10),
            Child = new StackPanel
            {
                Spacing = 8,
                Children = { PublicLabel(Strings.FcSearchHint), _fcFindButton, _fcOptions },
            },
        };
        _fcSearchList = PublicList(_fcSearchResults, false);
        _fcSearchBody = PublicBody(searchHeader, _fcSearchList);

        _fcRecheckButton = PublicAction(Strings.AndroidPublicVerifyButton, OnFreeConfigsRecheckClicked);
        var clear = PublicAction(Strings.FcSavedClearAll, (_, _) => ConfirmPublicRemoval(null), destructive: true);
        _fcToolbar = AndroidActionLayout.Wrap(6, default, _fcRecheckButton, clear);
        _fcSavedList = PublicList(_fcSavedResults, true);
        _fcSavedEmpty = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(16, 12),
                Spacing = 12,
                Children =
                {
                    PublicLabel(Strings.AndroidPublicEmpty),
                    PublicAction(Strings.FcGoToSearch, (_, _) => SelectFreeConfigsTab(0)),
                },
            },
        };
        _fcSavedBody = PublicBody(_fcToolbar, new Grid { Children = { _fcSavedList, _fcSavedEmpty } });
        _fcSearchBody.IsVisible = _fcSelectedTab == 0;
        _fcSavedBody.IsVisible = _fcSelectedTab == 1;
        var body = new Grid { Children = { _fcSearchBody, _fcSavedBody } };

        _fcStatusText = PublicLabel("");
        _fcConnectHint = PublicLabel("");
        _fcProgress = new ProgressBar { MinWidth = 0, Height = 6, IsIndeterminate = true };
        _fcStopButton = PublicAction(Strings.FcStopButton, (_, _) => StopFreeConfigsBackgroundWork());
        _fcReloadButton = PublicAction(Strings.AndroidPublicReadRetry, (_, _) => ReseedFreeConfigsTabState());
        _fcUseButton = PublicAction(Strings.FcUseSelected, OnFreeConfigsUseClicked, primary: true);
        _fcBottomBar = new Border
        {
            Padding = new Thickness(12, 8),
            BorderThickness = new Thickness(0, 1, 0, 0),
            BorderBrush = GetBrush("BorderSubtleBrush"),
            Background = GetBrush("SurfaceBaseBrush"),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new ScrollViewer
                    {
                        MaxHeight = 92,
                        Content = new StackPanel { Spacing = 4, Children = { _fcStatusText, _fcConnectHint } },
                    },
                    _fcProgress, _fcReloadButton, _fcStopButton, _fcUseButton,
                },
            },
        };
        var grid = new Grid
        {
            Background = GetBrush("SurfaceAppBrush"),
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            Children = { tabs, body, _fcBottomBar },
        };
        Grid.SetRow(body, 1);
        Grid.SetRow(_fcBottomBar, 2);
        _fcLoading = true;
        ApplyFcConnectGate();
        return grid;
    }

    // Give the results their own bounded viewport, even with large text or expanded filters.
    private static Grid PublicBody(Control header, Control list)
    {
        var scroller = new ScrollViewer { Content = header };
        var panel = new Grid
        {
            Margin = new Thickness(8, 0, 8, 6),
            RowDefinitions = new RowDefinitions("Auto,*"),
            RowSpacing = 6,
            Children = { scroller, list },
        };
        Grid.SetRow(list, 1);
        void SizeHeader()
        {
            if (panel.Bounds.Height > 0)
                scroller.MaxHeight = Math.Max(56, panel.Bounds.Height - (list.IsVisible ? 88 : 0));
        }
        panel.SizeChanged += (_, _) => SizeHeader();
        list.PropertyChanged += (_, args) =>
        {
            if (args.Property == Visual.IsVisibleProperty) SizeHeader();
        };
        return panel;
    }

    private Control BuildPublicSettings()
    {
        var target = PublicStepper(Strings.AndroidPublicTarget, Strings.AndroidPublicTargetStep,
            _fcTargetValue, 1, 50, 1, v => _fcTargetValue = v);
        var latency = PublicStepper(Strings.AndroidPublicLimit, Strings.AndroidPublicLatencyStep,
            _fcMaxPingValue, 50, 2000, 50, v => _fcMaxPingValue = v);
        var exclude = new CheckBox
        {
            Content = PublicLabel(Strings.FcExcludeRu),
            IsChecked = _fcSkipRu,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            MinHeight = 48,
        };
        AndroidActionLayout.AlignToggle(exclude);
        exclude.IsCheckedChanged += (_, _) => _fcSkipRu = exclude.IsChecked == true;
        AutomationProperties.SetName(exclude, Strings.FcExcludeRu);
        return new StackPanel { Spacing = 4, Children = { target, latency, exclude } };
    }

    private Control PublicStepper(string label, string purpose, int initial, int min, int max,
        int step, Action<int> changed)
    {
        var value = initial;
        var display = PublicLabel("");
        display.MinWidth = 56;
        display.TextAlignment = TextAlignment.Center;
        display.FontWeight = FontWeight.SemiBold;
        var minus = PublicAction(Strings.AndroidDecrease);
        var plus = PublicAction(Strings.AndroidIncrease);
        minus.Content = IconContent(UiIcons.Minus, UiScale.Ic(18));
        plus.Content = IconContent(UiIcons.Plus, UiScale.Ic(18));
        minus.Click += (_, _) => Set(value - step);
        plus.Click += (_, _) => Set(value + step);
        minus.MinWidth = plus.MinWidth = 48;
        void Set(int next)
        {
            value = Math.Clamp(next, min, max);
            display.Text = value.ToString();
            minus.IsEnabled = value > min;
            plus.IsEnabled = value < max;
            AutomationProperties.SetName(minus, $"{Strings.AndroidDecrease}. {purpose}. {value}");
            AutomationProperties.SetName(plus, $"{Strings.AndroidIncrease}. {purpose}. {value}");
            changed(value);
        }
        Set(initial);
        var controls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            Children = { minus, display, plus },
        };
        Grid.SetColumn(controls, 1);
        return new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 6,
            Children = { PublicLabel(label), controls },
        };
    }

    private static string PublicEndpoint(FreeConfigEntry entry) =>
        entry.Host.Contains(':') && !entry.Host.StartsWith('[')
            ? $"[{entry.Host}]:{entry.Port}" : $"{entry.Host}:{entry.Port}";

    private Control BuildFcRow(FreeConfigEntry entry, bool saved)
    {
        var verified = AndroidPublicServers.CanConnect(entry);
        var state = verified ? Strings.AndroidPublicVerified :
            FreeConfigFreshness.HasFailedLastCheck(entry) ? Strings.AndroidPublicNotVerified : Strings.AndroidPublicNeedsCheck;
        var latency = verified && entry.LatencyMs > 0 ? $" · {entry.LatencyMs} {Strings.FcMsUnit}" : "";
        var tag = PublicLabel(state + latency);
        tag.Foreground = GetBrush(verified ? "PillFastFgBrush" : "PillSlowFgBrush");
        tag.FontWeight = FontWeight.SemiBold;
        var badge = new Border
        {
            Background = GetBrush(verified ? "SuccessBgBrush" : "WarningBgBrush"),
            CornerRadius = new CornerRadius(GetRadius("RadiusXs")),
            Padding = new Thickness(6, 3),
            Child = tag,
        };
        var endpoint = PublicEndpoint(entry);
        var title = PublicLabel($"{FlagFor(entry.CountryCode)} {entry.CountryCode}  {endpoint}".Trim());
        title.Foreground = GetBrush("TextPrimaryBrush");
        var description = new StackPanel
        {
            Spacing = 4, VerticalAlignment = VerticalAlignment.Center,
            Children = { title, AndroidActionLayout.Wrap(6, default, badge, PublicLabel(entry.Transport ?? "tcp")) },
        };
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 4,
            MinHeight = 48, Children = { description },
        };
        AutomationProperties.SetName(row, $"{title.Text}. {tag.Text}. {entry.Transport}");
        if (saved)
        {
            var remove = new Button
            {
                Content = IconContent(UiIcons.Trash, UiScale.Ic(18)),
                Padding = new Thickness(8), MinWidth = 48, MinHeight = 48,
                Background = Brushes.Transparent, Foreground = GetBrush("DangerFgBrush"),
                BorderThickness = default, VerticalAlignment = VerticalAlignment.Center,
            };
            AutomationProperties.SetName(remove, $"{Strings.Remove} {endpoint}");
            remove.Click += (_, _) => ConfirmPublicRemoval(entry);
            Grid.SetColumn(remove, 1);
            row.Children.Add(remove);
        }
        return row;
    }

    private static string FlagFor(string? cc)
    {
        if (string.IsNullOrEmpty(cc) || cc.Length != 2 || !char.IsAsciiLetter(cc[0]) || !char.IsAsciiLetter(cc[1]))
            return string.Empty;
        var upper = cc.ToUpperInvariant();
        var c0 = 0x1F1E6 + (upper[0] - 'A');
        var c1 = 0x1F1E6 + (upper[1] - 'A');
        return char.ConvertFromUtf32(c0) + char.ConvertFromUtf32(c1);
    }

    private async void ReseedFreeConfigsTabState()
    {
        if (_fcOrchestrator == null)
        {
            _fcOrchestrator = new AndroidFreeConfigsOrchestrator(new LoggerConfiguration().CreateLogger());
            _fcOrchestrator.OnStatus += OnFcStatus;
            _fcOrchestrator.OnProgress += OnFcProgress;
            _fcOrchestrator.OnFound += OnFcFound;
        }
        var originalList = _fcSavedList;
        _fcLoading = true;
        ApplyFcConnectGate();
        await _fcOrchestrator.EnsureCacheLoadedAsync();
        if (!ReferenceEquals(originalList, _fcSavedList)) return;
        _fcLoading = false;
        ReloadFreeConfigsLists();
        if (_fcOrchestrator.ReadFailed)
        {
            OnFcStatus(Strings.AndroidPublicSavedUnavailable);
            return;
        }
        if (_fcStatusText?.Text == Strings.AndroidPublicSavedUnavailable) OnFcStatus("");
        SelectFreeConfigsTab(AndroidStorage.GetPublicActiveSubTabIsSaved() && _fcSavedResults.Count > 0 ? 1 : 0);
    }

    private void StopFreeConfigsBackgroundWork() => _fcOrchestrator?.Cancel();

    private void SelectFreeConfigsTab(int index)
    {
        _fcSelectedTab = index;
        AndroidStorage.SetPublicActiveSubTabIsSaved(index == 1);
        if (_fcSearchBody != null) _fcSearchBody.IsVisible = index == 0;
        if (_fcSavedBody != null) _fcSavedBody.IsVisible = index == 1;
        if (_fcTabSearch != null) StyleAdvShellTab(_fcTabSearch, index == 0);
        if (_fcTabSaved != null) StyleAdvShellTab(_fcTabSaved, index == 1);
        ApplyFcConnectGate();
    }

    private string SavedTabHeaderText() => _fcSavedResults.Count > 0
        ? Strings.FcTabSavedWithCount(_fcSavedResults.Count) : Strings.FcTabSaved;

    private async void OnFreeConfigsFindClicked(object? sender, RoutedEventArgs e)
    {
        if (_fcOrchestrator is not { IsBusy: false, ReadFailed: false } orchestrator || _fcLoading) return;
        _fcSearchResults.Clear();
        StartPublicCheck();
        try { await orchestrator.FindAsync(_fcTargetValue, _fcMaxPingValue, _fcSkipRu); }
        finally { ReloadFreeConfigsLists(); }
    }

    private async void OnFreeConfigsRecheckClicked(object? sender, RoutedEventArgs e)
    {
        if (_fcOrchestrator is not { IsBusy: false } orchestrator || _fcLoading ||
            _fcSelectedTab != 1 || _fcSelectedEntry is not { } entry) return;
        StartPublicCheck(entry);
        try { await orchestrator.RecheckSavedAsync(entry); }
        finally
        {
            // Search and Saved can display the same instance. Refresh both static row templates.
            int index = _fcSearchResults.IndexOf(entry);
            if (index >= 0)
            {
                var selected = _fcSearchList?.SelectedItem;
                _fcSearchResults[index] = entry;
                if (_fcSearchList != null) _fcSearchList.SelectedItem = selected;
            }
            ReloadFreeConfigsLists();
        }
    }

    private void StartPublicCheck(FreeConfigEntry? entry = null)
    {
        _fcStatusTab = _fcSelectedTab;
        _fcStatusEntry = entry;
        if (_fcStatusText != null) _fcStatusText.Text = "";
        if (_fcProgress != null)
        {
            _fcProgress.Value = 0;
            _fcProgress.IsIndeterminate = true;
        }
        ApplyFcConnectGate(true);
    }

    private void ApplyFcConnectGate(bool? operationBusy = null)
    {
        var busy = operationBusy ?? (_fcOrchestrator?.IsBusy == true);
        bool readFailed = _fcOrchestrator?.ReadFailed == true;
        bool hasSaved = _fcSavedResults.Count > 0;
        bool hasResults = _fcSelectedTab == 1 ? hasSaved : _fcSearchResults.Count > 0;
        bool enabled = !busy && !_fcLoading && !readFailed;
        if (_fcReloadButton != null)
        {
            _fcReloadButton.IsVisible = readFailed;
            _fcReloadButton.IsEnabled = !busy && !_fcLoading;
        }
        var selected = _fcSelectedEntry;
        bool canUse = enabled && hasResults && AndroidPublicServers.CanConnect(selected);
        if (_fcFindButton != null)
        {
            _fcFindButton.IsVisible = !busy && !readFailed;
            _fcFindButton.IsEnabled = enabled;
        }
        if (_fcOptions != null) _fcOptions.IsEnabled = enabled;
        if (_fcStopButton != null) _fcStopButton.IsVisible = busy;
        if (_fcProgress != null) _fcProgress.IsVisible = busy;
        if (_fcSearchList != null) _fcSearchList.IsVisible = _fcSearchResults.Count > 0;
        if (_fcSavedList != null)
        {
            _fcSavedList.IsVisible = hasSaved;
            _fcSavedList.IsEnabled = enabled;
        }
        if (_fcSavedEmpty != null) _fcSavedEmpty.IsVisible = !hasSaved && !readFailed && !_fcLoading;
        if (_fcToolbar != null) _fcToolbar.IsVisible = enabled && hasSaved && !readFailed;
        if (_fcRecheckButton != null) _fcRecheckButton.IsEnabled = selected != null;
        if (_fcUseButton != null) _fcUseButton.IsVisible = canUse;
        bool showHint = enabled && hasResults && !canUse;
        if (_fcConnectHint != null)
        {
            _fcConnectHint.IsVisible = showHint;
            if (showHint)
                _fcConnectHint.Text = selected == null ? Strings.AndroidPublicNoSelection :
                    FreeConfigFreshness.HasFailedLastCheck(selected) ? Strings.AndroidPublicNoReply :
                    Strings.AndroidPublicRecheck;
        }
        bool showStatus = (busy || readFailed || _fcStatusTab == _fcSelectedTab &&
            (_fcStatusEntry == null || ReferenceEquals(selected, _fcStatusEntry))) &&
            !string.IsNullOrEmpty(_fcStatusText?.Text) && (!showHint || _fcStatusText?.Text != _fcConnectHint?.Text);
        if (_fcStatusText != null) _fcStatusText.IsVisible = showStatus;
        if (_fcBottomBar != null) _fcBottomBar.IsVisible = canUse || busy || readFailed || showHint || showStatus;
    }

    private bool PublicPageOpen =>
        _advShellOverlay?.IsVisible == true && _advShellSelectedTab == AdvancedTab.Public;

    private void OnFreeConfigsUseClicked(object? sender, RoutedEventArgs e)
    {
        if (!PublicPageOpen || _fcLoading || _fcOrchestrator is not { IsBusy: false } ||
            _fcSelectedEntry is not { } entry || !AndroidPublicServers.CanConnect(entry)) return;
        var tab = _fcSelectedTab;
        var rawUri = entry.RawUri;
        MainActivity.Instance?.ConfirmProfileChange(Strings.FcSecWarnHeader,
            $"{PublicEndpoint(entry)}\n\n{Strings.AndroidPublicWarning}", Strings.FcSecWarnProceed, () =>
        {
            if (!PublicPageOpen || _fcLoading || _fcOrchestrator is not { IsBusy: false } ||
                _fcSelectedTab != tab || !ReferenceEquals(_fcSelectedEntry, entry) ||
                rawUri != entry.RawUri || !AndroidPublicServers.CanConnect(entry))
            {
                ShowMenuFeedback(Strings.AndroidRemoveRowChanged);
                return;
            }

            var command = ReserveConnectCommand();
            if (command == null) return;
            try
            {
                var server = VPNRouter.Core.Services.ServerUriParser.Parse(rawUri);
                if (string.IsNullOrWhiteSpace(server.Name)) server.Name = PublicEndpoint(entry);
                if (!AndroidStorage.SelectSingleServer(server, rawUri, command)) return;
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Warn("VpnRouter.FC", $"Apply public config failed ({ex.GetType().Name})");
                ShowMenuFeedback(Strings.FcApplyFailed);
                return;
            }
            if (!AndroidStorage.IsCurrentUiCommand(command)) return;
            RefreshConfigModeUiFromStorage();
            ShowMenuFeedback(Strings.FcUsedToast);
            CloseAdvancedShell();
            UpdateConfigSummary();
            Dispatcher.UIThread.Post(() =>
            {
                if (AndroidStorage.IsCurrentUiCommand(command)) MainActivity.Instance?.RequestConnect(command);
            }, DispatcherPriority.Background);
        });
    }

    private void ConfirmPublicRemoval(FreeConfigEntry? entry)
    {
        if (!PublicPageOpen || _fcSelectedTab != 1 || _fcLoading ||
            _fcOrchestrator is not { IsBusy: false, ReadFailed: false } orchestrator) return;
        var expected = orchestrator.Saved.ToArray();
        if (expected.Length == 0 || entry != null && !expected.Contains(entry)) return;
        var title = entry == null ? Strings.AndroidPublicClear : Strings.AndroidPublicRemoveOne;
        var detail = entry == null ? string.Format(Strings.AndroidPublicTotal, expected.Length) : PublicEndpoint(entry);
        MainActivity.Instance?.ConfirmProfileChange(title, $"{detail}\n\n{Strings.AndroidPublicRemoval}",
            Strings.Remove, () =>
            {
                if (!PublicPageOpen || _fcSelectedTab != 1 || !ReferenceEquals(orchestrator, _fcOrchestrator) ||
                    !orchestrator.TryRemoveSaved(expected, entry))
                {
                    ShowMenuFeedback(Strings.AndroidPublicRemovalFailed);
                    return;
                }
                if (_fcStatusTab == 1) OnFcStatus("");
                ReloadFreeConfigsLists();
            });
    }

    // The orchestrator resumes on the UI context. Do not enqueue a second callback after completion.
    private void OnFcStatus(string text)
    {
        if (_fcStatusText != null) _fcStatusText.Text = text;
        ApplyFcConnectGate();
    }

    private void OnFcProgress(int done, int total)
    {
        if (_fcProgress == null) return;
        _fcProgress.IsIndeterminate = total <= 1;
        _fcProgress.Maximum = Math.Max(1, total);
        _fcProgress.Value = Math.Clamp(done, 0, Math.Max(0, total));
    }

    private void OnFcFound(FreeConfigEntry entry)
    {
        var old = _fcSearchResults.FirstOrDefault(e => string.Equals(e.Id, entry.Id, StringComparison.OrdinalIgnoreCase));
        if (old == null) _fcSearchResults.Add(entry);
        else _fcSearchResults[_fcSearchResults.IndexOf(old)] = entry;
        if (_fcSearchList != null && _fcSearchList.SelectedItem == null)
            _fcSearchList.SelectedItem = entry;
        ApplyFcConnectGate();
    }

    private void ReloadFreeConfigsLists()
    {
        if (_fcOrchestrator == null) return;
        var selected = _fcSavedList?.SelectedItem as FreeConfigEntry;
        _fcSavedResults.Clear();
        foreach (var row in _fcOrchestrator.Saved.OrderByDescending(AndroidPublicServers.CanConnect)
            .ThenBy(c => c.LatencyMs > 0 ? c.LatencyMs : int.MaxValue))
            _fcSavedResults.Add(row);
        if (_fcSavedList != null)
            _fcSavedList.SelectedItem = selected != null && _fcSavedResults.Contains(selected)
                ? selected : _fcSavedResults.FirstOrDefault();
        if (_fcSearchList != null && _fcSearchList.SelectedItem == null)
            _fcSearchList.SelectedItem = _fcSearchResults.FirstOrDefault();
        if (_fcTabSaved != null) _fcTabSaved.Content = SavedTabHeaderText();
        ApplyFcConnectGate();
    }
}

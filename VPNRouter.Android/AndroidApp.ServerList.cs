using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using IconView = VPNRouter.UI.Controls.IconView;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Android;

public partial class AndroidApp
{
    private TextBlock? _srvTitle;
    private Avalonia.Controls.Button? _srvTestAllBtn;
    private Avalonia.Controls.Button? _srvSortToggle;
    private TextBlock? _srvStatusText;
    private StackPanel? _srvListStack;
    private TextBlock? _srvEmptyHint;
    private Border? _srvHeader;
    private TextBlock? _srvColServer;
    private TextBlock? _srvColPing;

    private string _srvSubTab = "servers";
    private Avalonia.Controls.Button? _srvSubTabServersBtn;
    private Avalonia.Controls.Button? _srvSubTabCustomJsonBtn;
    private DockPanel? _srvServersSubPanel;
    private StackPanel? _srvCustomJsonSubPanel;
    private Border? _srvFooterActionsRow;
    private TextBox? _srvVlessUriInput;
    private Avalonia.Controls.Button? _srvAddBtn;
    private Avalonia.Controls.Button? _srvRemoveBtn;

    private TextBox? _srvCustomJsonInput;
    private TextBlock? _srvCustomJsonStatus;
    private IconView? _srvCustomJsonStatusIcon;
    private Avalonia.Controls.Button? _srvCustomJsonSaveBtn;
    private Avalonia.Controls.Button? _srvCustomJsonClearBtn;
    private Avalonia.Controls.Button? _srvCustomJsonValidateBtn;
    private (string? Json, string? Revision)? _jsonSource;
    private (string? Feed, string? Url, string? Revision)? _linkTarget;
    private TextBlock? _srvCustomJsonExplainer;

    private SubscriptionEntry? _srvCurrentSub;
    // Keep the new-list editor's identity across navigation. Only an explicit Add creates a stored list.
    private readonly SubscriptionEntry _newManualList = new()
    {
        Name = "Manual", Url = string.Empty, Enabled = true, Servers = [],
    };

    private Dictionary<string, AndroidStorage.ServerTestResultDto> _srvResults = new(StringComparer.OrdinalIgnoreCase);

    private readonly HashSet<string> _srvTestingKeys = new(StringComparer.OrdinalIgnoreCase);

    private bool _srvSortByLatency = false;

    private CancellationTokenSource? _srvTestAllCts;

    // Coalesces a burst of probe results into one list rebuild (avoids O(N^2) rebuilds); Interlocked because up to 4 probes complete concurrently.
    private int _srvRebuildScheduled;

    private Control BuildServersTabContent()
    {
        var oldLinks = _srvVlessUriInput;
        var oldJson = _srvCustomJsonInput;
        var subTabRow = BuildServersSubTabBar();

        _srvServersSubPanel = BuildServersListSubPanel();

        _srvCustomJsonSubPanel = BuildCustomJsonSubPanel();

        _srvFooterActionsRow = BuildServersFooterActions();
        AndroidActionLayout.RestoreEditor(oldLinks, _srvVlessUriInput, _linkTarget == LinkEditorTarget());
        if (!AndroidActionLayout.RestoreEditor(oldJson, _srvCustomJsonInput, _jsonSource == AndroidStorage.CustomEditorSource()))
            _jsonSource = null;
        RefreshJsonActions();

        var contentHost = new Grid();
        contentHost.Children.Add(_srvServersSubPanel);
        contentHost.Children.Add(_srvCustomJsonSubPanel);

        var dock = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(subTabRow, Dock.Top);
        DockPanel.SetDock(_srvFooterActionsRow, Dock.Bottom);
        dock.Children.Add(subTabRow);
        dock.Children.Add(_srvFooterActionsRow);
        dock.Children.Add(contentHost);

        ApplyServersSubTabVisuals();

        return new Border
        {
            Background = GetBrush("SurfaceAppBrush"),
            Child = dock,
        };
    }

    private WrapPanel BuildServersSubTabBar()
    {
        _srvSubTabServersBtn = new Avalonia.Controls.Button
        {
            MinHeight = 48,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = Localization.AdvServersSubTabServers,
            FontSize = UiScale.Fs(11),
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(10, 4),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
            BorderThickness = new Thickness(1),
        };
        _srvSubTabServersBtn.Click += (_, _) => SetServersSubTab("servers");

        _srvSubTabCustomJsonBtn = new Avalonia.Controls.Button
        {
            MinHeight = 48,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = Localization.AdvServersSubTabCustomJson,
            FontSize = UiScale.Fs(11),
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(10, 4),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
            BorderThickness = new Thickness(1),
        };
        _srvSubTabCustomJsonBtn.Click += (_, _) => SetServersSubTab("custom");

        return AndroidActionLayout.SubTabs(_srvSubTabServersBtn, _srvSubTabCustomJsonBtn);
    }

    private DockPanel BuildServersListSubPanel()
    {
        _srvTitle = new TextBlock
        {
            Text = string.Empty,
            FontSize = UiScale.Fs(12),
            FontWeight = FontWeight.SemiBold,
            Foreground = GetBrush("TextPrimaryBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(12, 4, 12, 0),
        };

        _srvSortToggle = new Avalonia.Controls.Button
        {
            MinHeight = 48,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = SortToggleContent(false),
            FontSize = UiScale.Fs(10),
            Padding = new Thickness(8, 5),
            Background = GetBrush("SurfaceSunkenBrush"),
            BorderBrush = GetBrush("BorderSubtleBrush"),
            BorderThickness = new Thickness(1),
            Foreground = GetBrush("TextSecondaryBrush"),
            CornerRadius = new CornerRadius(GetRadius("RadiusXs")),
        };
        ToolTip.SetTip(_srvSortToggle, Localization.SrvSortToggleHint);
        _srvSortToggle.Click += (s, e) => OnSrvSortToggleClicked();

        _srvStatusText = new TextBlock
        {
            Text = string.Empty,
            FontSize = UiScale.Fs(10),
            Foreground = GetBrush("TextMutedBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };

        var sortRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 8,
            Margin = new Thickness(12, 6, 12, 4),
        };
        Grid.SetColumn(_srvSortToggle, 0);
        Grid.SetColumn(_srvStatusText, 1);
        sortRow.Children.Add(_srvSortToggle);
        sortRow.Children.Add(_srvStatusText);

        _srvColServer = new TextBlock
        {
            Text = Localization.ColServer,
            FontSize = UiScale.Fs(9),
            FontWeight = FontWeight.SemiBold,
            Foreground = GetBrush("TextMutedBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _srvColPing = new TextBlock
        {
            Text = Localization.ColPing,
            FontSize = UiScale.Fs(9),
            FontWeight = FontWeight.SemiBold,
            Foreground = GetBrush("TextMutedBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        ToolTip.SetTip(_srvColPing, Localization.ColPingTooltip);
        var headerGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("14,*,54,48"),
            ColumnSpacing = 8,
            Margin = new Thickness(9, 2, 9, 4),
        };
        Grid.SetColumn(_srvColServer, 1);
        Grid.SetColumn(_srvColPing, 2);
        headerGrid.Children.Add(_srvColServer);
        headerGrid.Children.Add(_srvColPing);

        var headerHost = _srvHeader = new Border
        {
            Margin = new Thickness(12, 4, 12, 0),
            Child = headerGrid,
        };

        _srvListStack = new StackPanel
        {
            Spacing = 0,
        };
        _srvEmptyHint = new TextBlock
        {
            Text = Localization.SrvEmptyHint,
            FontSize = UiScale.Fs(11),
            Foreground = GetBrush("TextMutedBrush"),
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(16, 24, 16, 0),
            IsVisible = false,
        };

        var listRoot = new StackPanel
        {
            Spacing = 0,
            Children = { _srvListStack, _srvEmptyHint },
        };

        var listScroller = new ScrollViewer
        {
            Content = listRoot,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        var listCard = new Border
        {
            BorderBrush = GetBrush("BorderSubtleBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
            Background = GetBrush("SurfaceBaseBrush"),
            Margin = new Thickness(12, 0, 12, 4),
            Child = listScroller,
        };

        var dock = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_srvTitle, Dock.Top);
        DockPanel.SetDock(sortRow, Dock.Top);
        DockPanel.SetDock(headerHost, Dock.Top);
        dock.Children.Add(_srvTitle);
        dock.Children.Add(sortRow);
        dock.Children.Add(headerHost);
        dock.Children.Add(listCard);
        return dock;
    }

    private StackPanel BuildCustomJsonSubPanel()
    {
        _srvCustomJsonExplainer = new TextBlock
        {
            Text = Localization.AdvServersCustomJsonExplainer,
            FontSize = UiScale.Fs(11),
            Foreground = GetBrush("TextSecondaryBrush"),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = UiScale.Lh(16),
            Margin = new Thickness(0, 0, 0, 8),
        };

        _srvCustomJsonInput = new TextBox
        {
            PlaceholderText = Localization.CcCustomWatermark,
            FontFamily = new FontFamily("monospace"),
            FontSize = UiScale.Fs(10),
            AcceptsReturn = true,
            AcceptsTab = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 200,
            MaxHeight = 360,
            Padding = new Thickness(8, 6),
            Background = GetBrush("SurfaceSunkenBrush"),
            BorderBrush = GetBrush("BorderSubtleBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(GetRadius("RadiusXs")),
        };
        AutomationProperties.SetName(_srvCustomJsonInput, Localization.CcCustomLabel);
        _srvCustomJsonInput.TextChanging += (_, _) =>
        {
            if (_srvCustomJsonStatus != null) _srvCustomJsonStatus.IsVisible = false;
            RefreshJsonActions();
        };

        _srvCustomJsonValidateBtn = new Avalonia.Controls.Button
        {
            MinHeight = 48,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = Localization.CcValidateButton,
            FontSize = UiScale.Fs(11),
            Padding = new Thickness(12, 6),
            Background = GetBrush("SurfaceRaisedBrush"),
            BorderBrush = GetBrush("BorderDefaultBrush"),
            BorderThickness = new Thickness(1),
            Foreground = GetBrush("TextPrimaryBrush"),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
        };
        _srvCustomJsonValidateBtn.Click += OnSrvCustomJsonValidateClicked;

        _srvCustomJsonSaveBtn = new Avalonia.Controls.Button
        {
            MinHeight = 48,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = Localization.CcSaveButton,
            FontSize = UiScale.Fs(11),
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(14, 6),
            Background = GetBrush("AccentSolidBrush"),
            Foreground = GetBrush("AccentOnSolidBrush"),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
        };
        _srvCustomJsonSaveBtn.Click += OnSrvCustomJsonSaveClicked;

        _srvCustomJsonClearBtn = new Avalonia.Controls.Button
        {
            MinHeight = 48,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = Localization.CcClearButton,
            FontSize = UiScale.Fs(11),
            Padding = new Thickness(12, 6),
            Background = GetBrush("SurfaceRaisedBrush"),
            BorderBrush = GetBrush("BorderDefaultBrush"),
            BorderThickness = new Thickness(1),
            Foreground = GetBrush("TextSecondaryBrush"),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
        };
        _srvCustomJsonClearBtn.Click += OnSrvCustomJsonClearClicked;

        var btnRow = new AndroidActionPair(_srvCustomJsonValidateBtn, _srvCustomJsonSaveBtn)
        {
            Margin = new Thickness(0, 8, 0, 0)
        };
        _srvCustomJsonValidateBtn.HorizontalAlignment = _srvCustomJsonSaveBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        _srvCustomJsonValidateBtn.HorizontalContentAlignment = _srvCustomJsonSaveBtn.HorizontalContentAlignment =
            HorizontalAlignment.Center;
        _srvCustomJsonClearBtn.Margin = new Thickness(0, 12, 0, 0);
        _srvCustomJsonClearBtn.HorizontalAlignment = HorizontalAlignment.Left;

        _srvCustomJsonStatus = new TextBlock
        {
            Text = string.Empty,
            FontSize = UiScale.Fs(10),
            Foreground = GetBrush("TextMutedBrush"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0),
            IsVisible = false,
        };
        var customJsonStatusRow = WithStatusIcon(_srvCustomJsonStatus, out var customJsonStatusIcon);
        _srvCustomJsonStatusIcon = customJsonStatusIcon;
        AutomationProperties.SetLiveSetting(_srvCustomJsonStatus, AutomationLiveSetting.Polite);

        var stack = new StackPanel
        {
            Spacing = 0,
            Margin = new Thickness(12, 4, 12, 12),
            Children = { _srvCustomJsonExplainer, _srvCustomJsonInput, btnRow, customJsonStatusRow, _srvCustomJsonClearBtn },
        };
        return stack;
    }

    private Border BuildServersFooterActions()
    {
        _srvTestAllBtn = new Avalonia.Controls.Button
        {
            Content = Localization.AdvServersTestAll,
            FontSize = UiScale.Fs(10),
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(12, 6),
            MinHeight = 48,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = GetBrush("AccentBgMutedBrush"),
            Foreground = GetBrush("AccentFgBrush"),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
        };
        ToolTip.SetTip(_srvTestAllBtn, Strings.AndroidProbesOnly);
        _srvTestAllBtn.Click += async (_, _) => await OnSrvTestAllClicked();

        _srvVlessUriInput = new TextBox
        {
            PlaceholderText = Strings.ManualInputLabel,
            FontSize = UiScale.Fs(12),
            MinHeight = 48,
            Padding = new Thickness(10, 8),
            VerticalContentAlignment = VerticalAlignment.Center,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 3,
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
            Background = GetBrush("SurfaceSunkenBrush"),
            BorderBrush = GetBrush("BorderSubtleBrush"),
            BorderThickness = new Thickness(1),
        };

        _srvRemoveBtn = new Avalonia.Controls.Button
        {
            Content = Localization.AdvServersRemove,
            FontSize = UiScale.Fs(11),
            MinHeight = 48,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(16, 8),
            Background = GetBrush("SurfaceRaisedBrush"),
            BorderBrush = GetBrush("BorderDefaultBrush"),
            BorderThickness = new Thickness(1),
            Foreground = GetBrush("TextSecondaryBrush"),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
            IsEnabled = false,
        };
        ToolTip.SetTip(_srvRemoveBtn, Localization.TipDeleteServer);
        _srvRemoveBtn.Click += (_, _) => OnSrvRemoveClicked();

        _srvAddBtn = new Avalonia.Controls.Button
        {
            Content = IconText(UiIcons.Plus, Localization.AdvServersAddServers, 16),
            FontSize = UiScale.Fs(12),
            FontWeight = FontWeight.SemiBold,
            MinHeight = 48,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(14, 8),
            Background = GetBrush("AccentSolidBrush"),
            Foreground = GetBrush("AccentOnSolidBrush"),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
        };
        _srvAddBtn.Click += (_, _) => OnSrvAddClicked();
        _srvAddBtn.IsEnabled = false;
        AutomationProperties.SetName(_srvVlessUriInput, Strings.ManualInputLabel);
        _srvVlessUriInput.TextChanging += (_, _) =>
            _srvAddBtn.IsEnabled = !string.IsNullOrWhiteSpace(_srvVlessUriInput.Text);

        var actionTopRow = AndroidActionLayout.Wrap(6, default, _srvTestAllBtn);
        // The address gets a full-width row of its own (a narrow field next to two buttons could not hold a link),
        // then Remove and Add side by side.
        var actionButtons = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 8,
        };
        Grid.SetColumn(_srvRemoveBtn, 0);
        Grid.SetColumn(_srvAddBtn, 1);
        actionButtons.Children.Add(_srvRemoveBtn);
        actionButtons.Children.Add(_srvAddBtn);
        var actionBottomRow = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(0, 8, 0, 0),
            Children = { _srvVlessUriInput, actionButtons },
        };

        var stack = new StackPanel
        {
            Spacing = 0,
            Children = { actionTopRow, actionBottomRow },
        };
        return new Border
        {
            BorderBrush = GetBrush("BorderDefaultBrush"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Background = GetBrush("SurfaceBaseBrush"),
            Padding = new Thickness(10, 6, 10, 8),
            Child = stack,
        };
    }

    private void SetServersSubTab(string sub)
    {
        if (sub != "servers" && sub != "custom") return;
        if (_srvSubTab == sub) return;
        if (sub != "servers") StopServersTabBackgroundWork();
        _srvSubTab = sub;
        ApplyServersSubTabVisuals();
        if (sub == "custom") ReseedCustomJsonSubPanel();
        SizeAdvTabPages();
        if (_advShellTabContent.TryGetValue(AdvancedTab.Servers, out var page) && page is ScrollViewer scroll)
            scroll.ScrollToHome();
    }

    private void ApplyServersSubTabVisuals()
    {
        StyleSegment(_srvSubTabServersBtn, _srvSubTab == "servers");
        StyleSegment(_srvSubTabCustomJsonBtn, _srvSubTab == "custom");
        if (_srvServersSubPanel is not null)
            _srvServersSubPanel.IsVisible = _srvSubTab == "servers";
        if (_srvCustomJsonSubPanel is not null)
            _srvCustomJsonSubPanel.IsVisible = _srvSubTab == "custom";
        if (_srvFooterActionsRow is not null)
            _srvFooterActionsRow.IsVisible = _srvSubTab == "servers";
    }

    private void ReseedCustomJsonSubPanel()
    {
        if (_srvCustomJsonInput is null) return;
        var source = AndroidStorage.CustomEditorSource();
        if (_jsonSource == source) return;
        _jsonSource = source;
        _srvCustomJsonInput.Text = source.Json ?? string.Empty;
        RefreshJsonActions();
        if (_srvCustomJsonStatus is not null)
        {
            _srvCustomJsonStatus.Text = string.Empty;
            _srvCustomJsonStatus.IsVisible = false;
        }
    }

    private void RefreshJsonActions()
    {
        if (_srvCustomJsonClearBtn == null) return;
        var draft = _srvCustomJsonInput?.Text ?? string.Empty;
        var saved = _jsonSource?.Json ?? string.Empty;
        _srvCustomJsonValidateBtn!.IsEnabled = _srvCustomJsonSaveBtn!.IsEnabled = !string.IsNullOrWhiteSpace(draft);
        var delete = saved.Length > 0 && draft == saved;
        _srvCustomJsonClearBtn.IsVisible = draft.Length > 0 || saved.Length > 0;
        _srvCustomJsonClearBtn.Content = delete ? Strings.AndroidRemoveJson :
            saved.Length > 0 ? Strings.AndroidDiscardJson : Strings.AndroidClearJson;
        _srvCustomJsonClearBtn.Foreground = GetBrush(delete ? "DangerFgBrush" : "TextSecondaryBrush");
    }

    private void SetJsonStatus(string message, bool success)
    {
        if (_srvCustomJsonStatus == null) return;
        _srvCustomJsonStatus.Text = message;
        _srvCustomJsonStatus.Foreground = GetBrush(success ? "SuccessFgBrush" : "DangerFgBrush");
        SetStatusIcon(_srvCustomJsonStatusIcon, success ? UiIcons.CircleCheck : UiIcons.CircleX);
        RevealCustomJsonStatus();
    }

    private void RevealCustomJsonStatus()
    {
        if (_srvCustomJsonStatus is not { } status) return;
        status.IsVisible = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (status.IsEffectivelyVisible) status.BringIntoView();
        }, DispatcherPriority.Background);
    }

    private string? ReadValidJson()
    {
        if (_srvCustomJsonInput is null) return null;
        var raw = _srvCustomJsonInput.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            SetJsonStatus(Localization.CcSaveStatusEmpty, false);
            return null;
        }
        try
        {
            // Validate the untrimmed text so leading newlines count in the error position.
            if (CustomConfigInjector.ValidationIssue(raw) is not { } issue) return raw.Trim();
            SetJsonStatus(issue, false);
        }
        catch (Exception)
        {
            SetJsonStatus(Strings.JsonCheckSyntax, false);
        }
        return null;
    }

    private void OnSrvCustomJsonValidateClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ReadValidJson() != null) SetJsonStatus(Strings.AndroidJsonValid, true);
    }

    private void OnSrvCustomJsonSaveClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_jsonSource is not { } source || ReadValidJson() is not { } raw) return;
        try
        {
            if (!AndroidStorage.SaveCustomProfile(raw, source))
            {
                SetJsonStatus(Strings.AndroidJsonStale, false);
                return;
            }
        }
        catch (Exception)
        {
            SetJsonStatus(Strings.AndroidProfileSaveFailed, false);
            return;
        }
        _jsonSource = (raw, source.Revision);
        _srvCustomJsonInput!.Text = raw;
        RefreshJsonActions();
        RefreshConfigModeUiFromStorage();
        UpdateConfigSummary();
        SetJsonStatus(Strings.AndroidJsonSaved, true);
    }

    private void OnSrvCustomJsonClearClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_jsonSource is not { } source || _srvCustomJsonInput is not { } input) return;
        var draft = input.Text ?? string.Empty;
        var saved = source.Json ?? string.Empty;
        var delete = saved.Length > 0 && draft == saved;
        var label = delete ? Strings.AndroidRemoveJson :
            saved.Length > 0 ? Strings.AndroidDiscardJson : Strings.AndroidClearJson;
        var warning = delete ? Strings.AndroidDeleteJsonWarning :
            saved.Length > 0 ? Strings.AndroidDiscardJsonWarning : Strings.AndroidClearJsonWarning;
        MainActivity.Instance?.ConfirmProfileChange(label, warning, label, () =>
        {
            if (_jsonSource != source || !ReferenceEquals(_srvCustomJsonInput, input) ||
                draft != (input.Text ?? string.Empty) || source != AndroidStorage.CustomEditorSource())
            {
                SetJsonStatus(Strings.AndroidJsonStale, false);
                return;
            }
            if (delete && !AndroidStorage.ClearCustomProfile(source))
            {
                SetJsonStatus(Strings.AndroidProfileSaveFailed, false);
                return;
            }
            _jsonSource = null;
            ReseedCustomJsonSubPanel();
            if (delete)
            {
                RefreshConfigModeUiFromStorage(preserveInputEdit: true);
                UpdateConfigSummary();
            }
        });
    }

    private void OnSrvRemoveClicked()
    {
        var sub = _srvCurrentSub;
        var selection = AndroidStorage.SelectedSubscriptionRow();
        if (sub is null || selection?.In(sub) is not { } row) return;
        var label = ServerDisplayName(row);
        var position = sub.Servers.IndexOf(row) + 1;
        var endpoint = row.Port > 0 ? $"{row.Server}:{row.Port}" : row.Server;
        var key = AndroidSubscriptionRefresh.RowIdentity(row);
        var warning = IsManualServerList(sub) ? Strings.AndroidRemoveManualRow : Strings.AndroidRemoveRowWarning;
        MainActivity.Instance?.ConfirmProfileChange(Strings.AndroidConfirmRemoveRow,
            $"{SubscriptionDisplayName(sub)}\n{label} · {endpoint}\n\n{warning}",
            Localization.CustomRulesDelete, () =>
            {
                if (_srvCurrentSub?.Id != sub.Id || _srvCurrentSub.Url != sub.Url ||
                    AndroidStorage.SelectedSubscriptionRow()?.In(sub) != row)
                {
                    ShowMenuFeedback(Strings.AndroidRemoveRowChanged);
                    return;
                }
                bool used = false;
                SaveSubscriptionEdits(feeds =>
                {
                    var current = feeds.Find(f => f.Id == sub.Id && f.Url == sub.Url);
                    if (selection.In(current) is not { } same || current!.Servers.IndexOf(same) != position - 1 ||
                        current.Servers.Count(r => AndroidSubscriptionRefresh.RowIdentity(r) == key) != 1) return false;
                    if (!string.IsNullOrEmpty(same.OutboundId) && feeds.SelectMany(feed => feed.Servers ?? [])
                        .Any(other => string.Equals(other.DetourVia, same.OutboundId, StringComparison.OrdinalIgnoreCase)))
                    {
                        used = true;
                        return false;
                    }
                    if (!current.Servers.Remove(same)) return false;
                    current.LastServerCount = current.Servers.Count;
                    return true;
                }, () => used ? Strings.AndroidRouteInUse : Strings.AndroidProfileSaveFailed);
            });
    }

    private void OnSrvAddClicked()
    {
        if (_srvVlessUriInput is null) return;
        var raw = (_srvVlessUriInput.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(raw)) return;
        if (_linkTarget != LinkEditorTarget())
        {
            ShowMenuFeedback(Strings.AndroidRowUnavailable);
            return;
        }
        // Preserve the paste on any invalid line, orphaned detour or write failure.
        var parsedRows = ServerUriParser.ParseMultiple(raw)
            .Where(row => !AndroidSubscriptionRefresh.IsRetiredRow(row) && !string.IsNullOrEmpty(row.Server) && row.Port is > 0 and <= 65535)
            .ToList();
        if (parsedRows.Count == 0)
        {
            if (raw.Split(['\r', '\n']).Any(AndroidSubscriptionRefresh.IsRetiredUri))
                ShowMenuFeedback(Localization.RetiredTransport);
            else ShowMenuFeedback(Strings.AndroidServerInputInvalid);
            return;
        }
        if (!ServerUriParser.IsWireGuardConf(raw) && parsedRows.Count !=
            raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length)
        {
            ShowMenuFeedback(Strings.AndroidInputNotSaved);
            return;
        }

        var open = _srvCurrentSub;
        AndroidQuickAdd.Error? error = null;
        if (!SaveSubscriptionEdits(feeds =>
        {
            var manual = open == null || IsManualServerList(open);
            var current = manual ? feeds.Find(IsManualServerList)
                : feeds.Find(feed => feed.Id == open!.Id && feed.Url == open.Url);
            if (current == null)
            {
                if (!manual) return false;
                current = new SubscriptionEntry { Name = "Manual", Url = string.Empty, Enabled = true };
                feeds.Add(current);
            }
            error = AndroidQuickAdd.Append(feeds, current, parsedRows);
            return !error.HasValue;
        }, () => error switch
        {
            AndroidQuickAdd.Error.Duplicate => Strings.AndroidServerDuplicates,
            { } reason => QuickAddMessage(reason),
            _ => Strings.AndroidProfileSaveFailed,
        })) return;

        _srvCurrentSub ??= _subs.Find(IsManualServerList);
        _srvVlessUriInput.Text = string.Empty;
        ResetLinkEditorIfTargetChanged();
        ShowMenuFeedback(string.Format(Strings.AndroidServerAdded, parsedRows.Count(row => !row.IsTurnRelay)));
        RebuildServerList();
    }

    public void OpenServerListOverlay(SubscriptionEntry sub)
    {
        _srvCurrentSub = sub;
        SetServersSubTab("servers");
        _srvResults = AndroidStorage.GetServerTestResults();
        _srvTestingKeys.Clear();
        _srvSortByLatency = false;
        OpenAdvancedShell(AdvancedTab.Servers);
    }

    private (string? Feed, string? Url, string? Revision) LinkEditorTarget() =>
        (_srvCurrentSub?.Id, _srvCurrentSub?.Url, AndroidStorage.SubscriptionImportRevision);

    private void ReseedServersTabState()
    {
        StopServersTabBackgroundWork();
        if (_srvCurrentSub is null)
        {
            var subs = AndroidStorage.GetSubscriptions();
            _srvCurrentSub = subs.Find(IsManualServerList) ?? _newManualList;
        }
        _srvResults = AndroidStorage.GetServerTestResults();
        _srvTestingKeys.Clear();
        if (_srvSortToggle is not null)
            _srvSortToggle.Content = SortToggleContent(_srvSortByLatency);
        if (_srvStatusText is not null)
            _srvStatusText.Text = string.Empty;
        ResetLinkEditorIfTargetChanged();
        ReseedCustomJsonSubPanel();
        RebuildServerList();
    }

    private void ResetLinkEditorIfTargetChanged()
    {
        var target = LinkEditorTarget();
        if (_srvVlessUriInput != null && target != _linkTarget) _srvVlessUriInput.Text = string.Empty;
        _linkTarget = target;
        if (_srvTitle != null)
            _srvTitle.Text = _srvCurrentSub == null ? string.Empty :
                string.Format(Localization.ServerListTitleFmt, SubscriptionDisplayName(_srvCurrentSub));
    }

    private void StopServersTabBackgroundWork()
    {
        try { _srvTestAllCts?.Cancel(); } catch { }
    }

    private void RebuildServerList()
    {
        if (_srvListStack is null || _srvEmptyHint is null) return;
        var source = _srvCurrentSub;
        _srvListStack.Children.Clear();

        var servers = source?.Servers?.Where(row => !AndroidSubscriptionRefresh.IsRetiredRow(row)).ToList() ?? [];
        var selected = AndroidStorage.SelectedSubscriptionRow()?.In(source);
        if (selected != null && AndroidSubscriptionRefresh.IsRetiredRow(selected)) selected = null;
        if (_srvHeader != null) _srvHeader.IsVisible = servers.Count != 0;
        if (_srvSortToggle != null) _srvSortToggle.IsVisible = servers.Count > 1;
        if (_srvRemoveBtn != null) _srvRemoveBtn.IsVisible = selected != null;
        if (_srvTestAllBtn != null)
        {
            _srvTestAllBtn.IsVisible = servers.Count > 0 || _srvTestAllCts != null;
            _srvTestAllBtn.IsEnabled = _srvTestAllCts != null || _srvTestingKeys.Count == 0;
        }
        if (source == null || servers.Count == 0)
        {
            _srvEmptyHint.Text = SrvEmptyHintFor(_srvCurrentSub);
            _srvEmptyHint.IsVisible = true;
            if (_srvRemoveBtn != null) _srvRemoveBtn.IsEnabled = false;
            return;
        }
        _srvEmptyHint.IsVisible = false;

        var ordered = OrderServers(servers);
        global::Android.Util.Log.Info("VpnRouter.Perf", "server list rebuilt rows=" + ordered.Count);
        foreach (var srv in ordered)
        {
            _srvListStack.Children.Add(BuildServerRow(source, srv, selected));
        }
        if (_srvRemoveBtn != null) _srvRemoveBtn.IsEnabled = selected != null;
    }

    private List<VlessServerEntry> OrderServers(IReadOnlyList<VlessServerEntry> source)
    {
        if (!_srvSortByLatency) return new List<VlessServerEntry>(source);

        return source
            .Select(s => new
            {
                Srv = s,
                Result = _srvResults.TryGetValue(AndroidStorage.BuildServerKey(s), out var r) ? r : null,
            })
            .OrderBy(x => x.Result?.Error == TcpTlsProbe.UdpNoReplyNote
                ? StatusPriority(null) : StatusPriority((ServerProbeStatus?)x.Result?.Status))
            .ThenBy(x => x.Result?.LatencyMs > 0 ? x.Result.LatencyMs : int.MaxValue)
            .Select(x => x.Srv)
            .ToList();
    }

    private static int StatusPriority(ServerProbeStatus? status)
    {
        return status switch
        {
            ServerProbeStatus.Ok => 0,
            ServerProbeStatus.Slow => 1,
            ServerProbeStatus.TlsFailed => 2,
            ServerProbeStatus.Unreachable => 3,
            ServerProbeStatus.Timeout => 3,
            ServerProbeStatus.Implausible => 4,
            ServerProbeStatus.SkippedNotApplicable => 5,
            _ => 6,
        };
    }

    private Control BuildServerRow(SubscriptionEntry source, VlessServerEntry srv, VlessServerEntry? selected)
    {
        var key = AndroidStorage.BuildServerKey(srv);
        var hasResult = _srvResults.TryGetValue(key, out var result);
        return BuildServerRowCore(source, srv, selected, hasResult ? result : null,
            _srvTestingKeys.Contains(key), TestSingleServerAsync);
    }

    private Control BuildServerRowCore(
        SubscriptionEntry source,
        VlessServerEntry srv,
        VlessServerEntry? selected,
        AndroidStorage.ServerTestResultDto? result,
        bool isTesting,
        Func<VlessServerEntry, Task> onTest)
    {
        var isActive = !srv.IsTurnRelay && ReferenceEquals(selected, srv);

        var radioOuter = new Border
        {
            Width = 12,
            Height = 12,
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1.5),
            BorderBrush = isActive
                ? GetBrush("SuccessSolidBrush")
                : GetBrush("BorderStrongBrush"),
            Background = isActive ? GetBrush("SuccessSolidBrush") : Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (isActive)
        {
            radioOuter.Child = new Ellipse
            {
                Width = 4,
                Height = 4,
                Fill = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }

        var protocolDisc = BuildProtocolDisc(ProtocolGroups.Of(srv));

        var displayName = ServerDisplayName(srv);

        var nameText = new TextBlock
        {
            Text = displayName,
            FontSize = UiScale.Fs(11),
            FontWeight = isActive ? FontWeight.Bold : FontWeight.SemiBold,
            Foreground = isActive ? GetBrush("AccentFgBrush") : GetBrush("TextPrimaryBrush"),
            TextTrimming = TextTrimming.PrefixCharacterEllipsis,
        };
        var metaParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(srv.Server))
            metaParts.Add(srv.Port > 0 ? $"{srv.Server}:{srv.Port}" : srv.Server);
        var hostSubtitle = BuildHostSubtitle(srv);
        if (!string.IsNullOrEmpty(hostSubtitle)) metaParts.Add(hostSubtitle);
        var hostText = new TextBlock
        {
            Text = string.Join(" · ", metaParts),
            FontSize = UiScale.Fs(9),
            Foreground = GetBrush("TextMutedBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        hostText.IsVisible = !string.IsNullOrEmpty(hostText.Text);
        var nameStack = new Border
        {
            Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel
            {
                Spacing = 1,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { nameText, hostText },
            },
        };

        var pingBadge = BuildProbeBadge(result, isTesting, compact: false, out var probeName);

        var testBtn = new Avalonia.Controls.Button
        {
            Content = IconContent(UiIcons.RefreshCw, 18),
            Width = 48,
            Height = 48,
            Padding = new Thickness(0),
            MinHeight = 0,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = GetBrush("TextMutedBrush"),
            IsEnabled = !isTesting,
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(testBtn, Localization.SrvTipTestRow);
        AutomationProperties.SetName(testBtn, $"{Localization.SrvTipTestRow} · {displayName}");
        testBtn.Click += async (s, e) => await onTest(srv);

        var rowContent = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("14,Auto,*,Auto"),
            ColumnSpacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { radioOuter, protocolDisc, nameStack, pingBadge },
        };
        Grid.SetColumn(protocolDisc, 1);
        Grid.SetColumn(nameStack, 2);
        Grid.SetColumn(pingBadge, 3);
        var selectBtn = srv.IsTurnRelay ? null : new Avalonia.Controls.Button
        {
            Content = rowContent,
            Padding = new Thickness(0),
            MinHeight = 48,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        Control rowAction;
        if (selectBtn is not null)
        {
            var rowName = $"{displayName} · {hostText.Text} · {SubscriptionDisplayName(source)} · {probeName}";
            AutomationProperties.SetName(selectBtn, isActive ? $"{rowName} · {Strings.SmpPickerRowSelected}" : rowName);
            ToolTip.SetTip(selectBtn, Localization.SrvTipSelectServer);
            selectBtn.Click += (_, _) => ApplyServerSelection(source, srv);
            rowAction = selectBtn;
        }
        else
        {
            radioOuter.IsVisible = false;
            var hint = new TextBlock
            {
                Text = VPNRouter.Core.Localization.Strings.SmpTurnRelayHopRowHint,
                FontSize = UiScale.Fs(10),
                TextWrapping = TextWrapping.Wrap,
            };
            hint.BindToken(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            rowAction = new StackPanel { Spacing = 4, Children = { rowContent, hint } };
        }

        Grid.SetColumn(testBtn, 1);
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,48"),
            ColumnSpacing = 8,
            Children = { rowAction, testBtn },
        };

        return new Border
        {
            BorderThickness = new Thickness(0),
            Background = isActive
                ? GetBrush("AccentBgSubtleBrush")
                : Brushes.Transparent,
            CornerRadius = new CornerRadius(GetRadius("RadiusXs")),
            Padding = new Thickness(8, 5),
            Child = grid,
        };
    }

    private Border BuildProtocolDisc(ProtocolGroup group)
    {
        var size = UiScale.Ic(24);
        var prefix = ProtocolGroups.TokenPrefix(group);
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            Background = GetBrush(prefix + "BgBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new IconView(ProtocolGroups.Icon(group), UiScale.Ic(14))
            {
                Foreground = GetBrush(prefix + "FgBrush"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    private static string BuildHostSubtitle(VlessServerEntry srv)
    {
        var protocol = (srv.Protocol ?? "vless").ToLowerInvariant();
        var parts = new List<string>();

        switch (protocol)
        {
            case "hysteria2":
                parts.Add("hysteria2");
                if (!string.IsNullOrWhiteSpace(srv.ObfsType))
                    parts.Add(srv.ObfsType.ToLowerInvariant());
                break;

            case "tuic":
                parts.Add("tuic");
                if (!string.IsNullOrWhiteSpace(srv.CongestionControl))
                    parts.Add(srv.CongestionControl.ToLowerInvariant());
                break;

            case "trusttunnel":
                parts.Add("TrustTunnel");
                parts.Add(srv.TrustTunnel?.Quic == true ? "HTTP/3" : "HTTP/2");
                break;

            case "mieru":
                parts.Add("Mieru");
                if (srv.Mieru?.Transport is { } mieruTransport)
                    parts.Add(mieruTransport.ToUpperInvariant());
                break;

            case "amneziawg":
            case "awg":
                parts.Add("amneziawg");
                break;

            case "turnrelay":
                parts.Add("turnrelay");
                if (!string.IsNullOrWhiteSpace(srv.TurnRelay?.Mode))
                    parts.Add(srv.TurnRelay!.Mode.ToLowerInvariant());
                if (!string.IsNullOrWhiteSpace(srv.TurnRelay?.TurnServer))
                    parts.Add(srv.TurnRelay!.TurnServer);
                break;

            case "vmess":
                parts.Add("vmess");
                if (!string.IsNullOrWhiteSpace(srv.Transport?.Type))
                    parts.Add(srv.Transport!.Type.ToLowerInvariant());
                if (srv.Tls?.Enabled == true)
                    parts.Add("tls");
                break;

            case "shadowsocks":
            case "ss":
                parts.Add("ss");
                if (!string.IsNullOrWhiteSpace(srv.Method))
                    parts.Add(srv.Method.ToLowerInvariant());
                if (!string.IsNullOrWhiteSpace(srv.Plugin))
                    parts.Add(srv.Plugin.ToLowerInvariant());
                break;

            default:
                var transport = srv.Transport?.Type;
                if (!string.IsNullOrWhiteSpace(transport))
                    parts.Add(transport!.ToLowerInvariant());
                if (!string.IsNullOrWhiteSpace(srv.Security) &&
                    !srv.Security.Equals("none", StringComparison.OrdinalIgnoreCase))
                    parts.Add(srv.Security.ToLowerInvariant());
                break;
        }

        return string.Join(" + ", parts);
    }

    private bool ApplyServerSelection(SubscriptionEntry source, VlessServerEntry srv,
        (int LatencyMs, AndroidVerifiedNetwork Network, string DpiMode, string? Revision)? verification = null,
        Func<bool>? canCommitVerified = null, string? connectCommand = null)
    {
        if (AndroidSubscriptionRefresh.IsRetiredRow(srv))
        {
            if (verification == null) ShowMenuFeedback(Localization.RetiredTransport);
            return false;
        }
        if (srv.IsTurnRelay)
        {
            ShowMenuFeedback(VPNRouter.Core.Localization.Strings.SmpTurnRelayChainRequired);
            return false;
        }

        if (verification == null) CancelAutoPick();
        var activity = MainActivity.Instance;
        bool reconnect = activity != null && (MainActivity.IntendedConnected || AndroidStorage.HasConfirmedTunnel());
        if (reconnect && verification != null) return false;
        var command = reconnect ? ReserveConnectCommand() : connectCommand;
        if (reconnect && command == null) return false;
        try
        {
            if (!AndroidStorage.SelectSubscriptionServer(source, srv, command, canCommitVerified, reconnect))
            {
                if (verification == null && (command == null || AndroidStorage.IsCurrentUiCommand(command)))
                    ShowMenuFeedback(command == null && AndroidStorage.HasConfirmedTunnel()
                        ? Localization.SrvConnectedWhileSelecting : Localization.TunnelError("config-invalid"));
                return false;
            }
        }
        catch (Exception)
        {
            if (verification == null) ShowMenuFeedback(Localization.TunnelError("config-invalid"));
            return false;
        }
        _autoPickResult = verification is { } measured
            ? new(AndroidSubscriptionRefresh.AutoPickSource.Capture("subscribe", source.Url, new(source, srv),
                measured.Revision, measured.DpiMode), measured.LatencyMs, measured.Network)
            : null;
        _homeAutoPickStatus = _subscribeAutoPickStatus = AutoPickStatus.Idle;
        RefreshConfigModeUiFromStorage();

        if (activity != null && reconnect)
        {
            ShowMenuFeedback(string.Format(Localization.SrvSwitchedReconnect, srv.Name));
            activity.RequestConnect(command);
        }
        else if (verification == null)
        {
            ShowMenuFeedback(string.Format(Localization.SrvSelectedActive, srv.Name));
        }

        try { RebuildServerList(); } catch { }
        try { ScheduleAggregatedServerListRebuild(); } catch { }
        UpdateConfigSummary();
        return true;
    }

    private async Task OnSrvTestAllClicked()
    {
        if (_srvTestAllCts is not null)
        {
            try { _srvTestAllCts.Cancel(); } catch { }
            return;
        }

        if (_srvTestingKeys.Count != 0) return;
        var servers = _srvCurrentSub?.Servers?.Where(row => !AndroidSubscriptionRefresh.IsRetiredRow(row)).ToList() ?? [];
        if (servers.Count == 0) return;
        _srvTestAllCts = new CancellationTokenSource();
        var ct = _srvTestAllCts.Token;

        try
        {
            var total = servers.Count;
            foreach (var srv in servers)
            {
                _srvTestingKeys.Add(AndroidStorage.BuildServerKey(srv));
            }
            RebuildServerList();
            UpdateProgressText(0, total);
            if (_srvTestAllBtn is not null)
                _srvTestAllBtn.Content = Core.Localization.Strings.AndroidStopProbe;

            var source = _srvCurrentSub;
            var status = _srvStatusText;
            bool SamePage() => ReferenceEquals(_srvCurrentSub, source) && ReferenceEquals(_srvStatusText, status);
            var replies = await AndroidServerProbeBatch.CountRepliesAsync(servers, TcpTlsProbe.ProbeServerAsync,
                SamePage, (srv, result, done) =>
                {
                    ApplyResult(srv, result);
                    UpdateProgressText(done, total);
                }, ct);
            if (SamePage() && status is not null)
                status.Text = replies.HasValue ? string.Format(Localization.SrvProgressDoneFmt, replies.Value, total)
                    : Strings.AndroidProbeStopped;
        }
        finally
        {
            _srvTestingKeys.Clear();
            AndroidStorage.SetServerTestResults(_srvResults);
            try { _srvTestAllCts?.Dispose(); } catch { }
            _srvTestAllCts = null;
            if (_srvTestAllBtn is not null)
                _srvTestAllBtn.Content = Localization.AdvServersTestAll;
            RebuildServerList();
        }
    }

    private async Task TestSingleServerAsync(VlessServerEntry srv)
    {
        var key = AndroidStorage.BuildServerKey(srv);
        if (_srvTestAllCts != null || _srvTestingKeys.Contains(key)) return;
        _srvTestingKeys.Add(key);
        RebuildServerList();
        try
        {
            var result = await TcpTlsProbe.ProbeServerAsync(srv, CancellationToken.None);
            ApplyResult(srv, result);
            AndroidStorage.SetServerTestResults(_srvResults);
        }
        catch
        {
            ApplyResult(srv, new ServerProbeResult(ServerProbeStatus.Unreachable, 0, "probe error"));
            AndroidStorage.SetServerTestResults(_srvResults);
        }
        finally
        {
            _srvTestingKeys.Remove(key);
            RebuildServerList();
        }
    }

    private void ApplyResult(VlessServerEntry srv, ServerProbeResult result)
    {
        var key = AndroidStorage.BuildServerKey(srv);
        _srvResults[key] = new AndroidStorage.ServerTestResultDto
        {
            Status = (int)result.Status,
            LatencyMs = result.LatencyMs,
            LastTestedAt = DateTimeOffset.UtcNow,
            Error = result.Error,
        };
        ScheduleServerListRebuild();
    }

    private void ScheduleServerListRebuild()
    {
        if (Interlocked.CompareExchange(ref _srvRebuildScheduled, 1, 0) != 0)
            return;
        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref _srvRebuildScheduled, 0);
            RebuildServerList();
        }, DispatcherPriority.Background);
    }

    private void UpdateProgressText(int done, int total)
    {
        if (_srvStatusText is null) return;
        _srvStatusText.Text = string.Format(Localization.SrvProgressFmt, done, total);
    }

    private static Control SortToggleContent(bool byLatency) => byLatency
        ? IconText(UiIcons.ArrowUpNarrowWide, Localization.SrvSortByLatencyAsc, 14)
        : IconText(UiIcons.List, Localization.SrvSortByOriginal, 14);

    private void OnSrvSortToggleClicked()
    {
        _srvSortByLatency = !_srvSortByLatency;
        if (_srvSortToggle is not null)
        {
            _srvSortToggle.Content = SortToggleContent(_srvSortByLatency);
        }
        RebuildServerList();
    }

    /// <summary>The built-in manual list has no address to refresh: its empty hint says to add a server link instead.</summary>
    private static string SrvEmptyHintFor(SubscriptionEntry? sub) =>
        sub is null || string.IsNullOrEmpty(sub.Url) ? Localization.SrvManualEmptyHint : Localization.SrvEmptyHint;

    /// <summary>The name of a subscription as shown to the user: the built-in "Manual" list follows the language.</summary>
    private static string SubscriptionDisplayName(SubscriptionEntry sub)
    {
        if (IsManualServerList(sub)) return Localization.ModeManual;
        var name = AndroidSubscriptionEditor.SafeName(sub);
        return name.Length != 0 ? name : Strings.AndroidUnnamedSubscription;
    }

    private static bool IsManualServerList(SubscriptionEntry? sub) =>
        AndroidSubscriptionRefresh.IsManualServerList(sub);

    private void RefreshServerListLocalizedStrings()
    {
        if (_srvCurrentSub is not null && _srvTitle is not null)
        {
            _srvTitle.Text = string.Format(Localization.ServerListTitleFmt, SubscriptionDisplayName(_srvCurrentSub));
        }
        if (_srvTestAllBtn is not null)
        {
            _srvTestAllBtn.Content = _srvTestAllCts is null ? Localization.AdvServersTestAll : Strings.AndroidStopProbe;
            ToolTip.SetTip(_srvTestAllBtn, Strings.AndroidProbesOnly);
        }
        if (_srvSortToggle is not null)
        {
            _srvSortToggle.Content = SortToggleContent(_srvSortByLatency);
        }
        if (_srvEmptyHint is not null) _srvEmptyHint.Text = SrvEmptyHintFor(_srvCurrentSub);
        if (_srvColServer is not null) _srvColServer.Text = Localization.ColServer;
        if (_srvColPing is not null)
        {
            _srvColPing.Text = Localization.ColPing;
            ToolTip.SetTip(_srvColPing, Localization.ColPingTooltip);
        }

        if (_srvSubTabServersBtn is not null)
            _srvSubTabServersBtn.Content = Localization.AdvServersSubTabServers;
        if (_srvSubTabCustomJsonBtn is not null)
            _srvSubTabCustomJsonBtn.Content = Localization.AdvServersSubTabCustomJson;
        if (_srvVlessUriInput is not null)
        {
            _srvVlessUriInput.PlaceholderText = Strings.ManualInputLabel;
            AutomationProperties.SetName(_srvVlessUriInput, Strings.ManualInputLabel);
        }
        if (_srvRemoveBtn is not null)
        {
            _srvRemoveBtn.Content = Localization.AdvServersRemove;
            ToolTip.SetTip(_srvRemoveBtn, Localization.TipDeleteServer);
        }
        if (_srvAddBtn is not null) _srvAddBtn.Content = IconText(UiIcons.Plus, Localization.AdvServersAddServers, 14);
        if (_srvCustomJsonExplainer is not null)
            _srvCustomJsonExplainer.Text = Localization.AdvServersCustomJsonExplainer;
        if (_srvCustomJsonInput is not null)
            _srvCustomJsonInput.PlaceholderText = Localization.CcCustomWatermark;
        if (_srvCustomJsonValidateBtn is not null)
            _srvCustomJsonValidateBtn.Content = Localization.CcValidateButton;
        if (_srvCustomJsonSaveBtn is not null)
            _srvCustomJsonSaveBtn.Content = Localization.CcSaveButton;
        if (_srvCustomJsonInput != null) AutomationProperties.SetName(_srvCustomJsonInput, Localization.CcCustomLabel);
        RefreshJsonActions();

        if (_srvListStack is not null) RebuildServerList();
    }
}

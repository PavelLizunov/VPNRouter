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

namespace VPNRouter.Android;

public partial class AndroidApp
{
    private TextBlock? _srvTitle;
    private Avalonia.Controls.Button? _srvTestAllBtn;
    private Avalonia.Controls.Button? _srvSortToggle;
    private TextBlock? _srvStatusText;
    private StackPanel? _srvListStack;
    private TextBlock? _srvEmptyHint;
    private TextBlock? _srvColServer;
    private TextBlock? _srvColPing;

    private string _srvSubTab = "servers";
    private Avalonia.Controls.Button? _srvSubTabServersBtn;
    private Avalonia.Controls.Button? _srvSubTabCustomJsonBtn;
    private DockPanel? _srvServersSubPanel;
    private StackPanel? _srvCustomJsonSubPanel;
    private Border? _srvFooterActionsRow;
    private Avalonia.Controls.Button? _srvDeepVerifyBtn;
    private TextBox? _srvVlessUriInput;
    private Avalonia.Controls.Button? _srvAddBtn;
    private Avalonia.Controls.Button? _srvRemoveBtn;

    private TextBox? _srvCustomJsonInput;
    private TextBlock? _srvCustomJsonStatus;
    private IconView? _srvCustomJsonStatusIcon;
    private Avalonia.Controls.Button? _srvCustomJsonSaveBtn;
    private Avalonia.Controls.Button? _srvCustomJsonClearBtn;
    private Avalonia.Controls.Button? _srvCustomJsonValidateBtn;
    private TextBlock? _srvCustomJsonExplainer;

    private SubscriptionEntry? _srvCurrentSub;

    private Dictionary<string, AndroidStorage.ServerTestResultDto> _srvResults = new(StringComparer.OrdinalIgnoreCase);

    private readonly HashSet<string> _srvTestingKeys = new(StringComparer.OrdinalIgnoreCase);

    private bool _srvSortByLatency = false;

    private CancellationTokenSource? _srvTestAllCts;

    // Coalesces a burst of probe results into one list rebuild (avoids O(N^2) rebuilds); Interlocked because up to 4 probes complete concurrently.
    private int _srvRebuildScheduled;

    private Control BuildServersTabContent()
    {
        var subTabRow = BuildServersSubTabBar();

        _srvServersSubPanel = BuildServersListSubPanel();

        _srvCustomJsonSubPanel = BuildCustomJsonSubPanel();

        _srvFooterActionsRow = BuildServersFooterActions();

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

        return AndroidActionLayout.Wrap(4, new Thickness(6, 4), _srvSubTabServersBtn, _srvSubTabCustomJsonBtn);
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
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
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
            ColumnDefinitions = new ColumnDefinitions("14,*,Auto,48"),
            ColumnSpacing = 8,
            Margin = new Thickness(8, 2, 8, 4),
        };
        Grid.SetColumn(_srvColServer, 1);
        Grid.SetColumn(_srvColPing, 2);
        headerGrid.Children.Add(_srvColServer);
        headerGrid.Children.Add(_srvColPing);

        var headerHost = new Border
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
            Watermark = Localization.CcCustomWatermark,
            FontFamily = new FontFamily("monospace"),
            FontSize = UiScale.Fs(10),
            AcceptsReturn = true,
            AcceptsTab = true,
            TextWrapping = TextWrapping.NoWrap,
            MinHeight = 200,
            MaxHeight = 360,
            Padding = new Thickness(8, 6),
            Background = GetBrush("SurfaceSunkenBrush"),
            BorderBrush = GetBrush("BorderSubtleBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(GetRadius("RadiusXs")),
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

        var btnRow = AndroidActionLayout.Wrap(8, new Thickness(0, 8, 0, 0),
            _srvCustomJsonValidateBtn, _srvCustomJsonSaveBtn, _srvCustomJsonClearBtn);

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

        var stack = new StackPanel
        {
            Spacing = 0,
            Margin = new Thickness(12, 4, 12, 12),
            Children = { _srvCustomJsonExplainer, _srvCustomJsonInput, btnRow, customJsonStatusRow },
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
        ToolTip.SetTip(_srvTestAllBtn, Localization.SrvTipTestAll);
        _srvTestAllBtn.Click += async (_, _) => await OnSrvTestAllClicked();

        _srvDeepVerifyBtn = new Avalonia.Controls.Button
        {
            Content = Localization.AdvServersDeepVerify,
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
        ToolTip.SetTip(_srvDeepVerifyBtn, Localization.AdvServersDeepVerifyAndroidNote);
        _srvDeepVerifyBtn.Click += async (_, _) => await OnSrvDeepVerifyClicked();

        _srvVlessUriInput = new TextBox
        {
            Watermark = Localization.WmVlessUri,
            FontSize = UiScale.Fs(12),
            MinHeight = 48,
            Padding = new Thickness(10, 8),
            VerticalContentAlignment = VerticalAlignment.Center,
            AcceptsReturn = false,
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

        var actionTopRow = AndroidActionLayout.Wrap(6, default, _srvTestAllBtn, _srvDeepVerifyBtn);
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
        var stored = AndroidStorage.GetCustomConfigJson() ?? string.Empty;
        _srvCustomJsonInput.Text = stored;
        if (_srvCustomJsonStatus is not null)
        {
            _srvCustomJsonStatus.Text = string.Empty;
            _srvCustomJsonStatus.IsVisible = false;
        }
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

    private void OnSrvCustomJsonValidateClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_srvCustomJsonInput is null || _srvCustomJsonStatus is null) return;
        var raw = (_srvCustomJsonInput.Text ?? string.Empty).Trim();
        RevealCustomJsonStatus();

        if (string.IsNullOrEmpty(raw))
        {
            _srvCustomJsonStatus.Text = Localization.CcSaveStatusEmpty;
            _srvCustomJsonStatus.Foreground = GetBrush("DangerFgBrush");
            SetStatusIcon(_srvCustomJsonStatusIcon, UiIcons.CircleX);
            return;
        }

        try
        {
            var (isValid, errors) = VPNRouter.Core.Services.CustomConfigInjector.Validate(raw);
            if (!isValid)
            {
                _srvCustomJsonStatus.Text = string.Format(
                    Localization.CcValidationFailed,
                    string.Join("; ", errors));
                _srvCustomJsonStatus.Foreground = GetBrush("DangerFgBrush");
                SetStatusIcon(_srvCustomJsonStatusIcon, UiIcons.CircleX);
                return;
            }
            var (protocols, server) = VPNRouter.Core.Services.CustomConfigInjector.ParseConfigInfo(raw);
            _srvCustomJsonStatus.Text = string.Format(Localization.CcValidationOk, protocols, server);
            _srvCustomJsonStatus.Foreground = GetBrush("SuccessFgBrush");
            SetStatusIcon(_srvCustomJsonStatusIcon, UiIcons.CircleCheck);
        }
        catch (Exception ex)
        {
            _srvCustomJsonStatus.Text = string.Format(Localization.CcValidationParseError, ex.Message);
            _srvCustomJsonStatus.Foreground = GetBrush("DangerFgBrush");
            SetStatusIcon(_srvCustomJsonStatusIcon, UiIcons.CircleX);
        }
    }

    private void OnSrvCustomJsonSaveClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_srvCustomJsonInput is null || _srvCustomJsonStatus is null) return;
        var raw = (_srvCustomJsonInput.Text ?? string.Empty).Trim();
        RevealCustomJsonStatus();

        if (string.IsNullOrEmpty(raw))
        {
            _srvCustomJsonStatus.Text = Localization.CcSaveStatusEmpty;
            _srvCustomJsonStatus.Foreground = GetBrush("DangerFgBrush");
            SetStatusIcon(_srvCustomJsonStatusIcon, UiIcons.CircleX);
            return;
        }

        var (isValid, _) = VPNRouter.Core.Services.CustomConfigInjector.Validate(raw);
        if (!isValid)
        {
            _srvCustomJsonStatus.Text = Localization.CcSaveStatusInvalid;
            _srvCustomJsonStatus.Foreground = GetBrush("DangerFgBrush");
            SetStatusIcon(_srvCustomJsonStatusIcon, UiIcons.CircleX);
            return;
        }
        try { AndroidStorage.SaveCustomProfile(raw); }
        catch (Exception)
        {
            _srvCustomJsonStatus.Text = VPNRouter.Core.Localization.Strings.AndroidProfileSaveFailed;
            _srvCustomJsonStatus.Foreground = GetBrush("DangerFgBrush");
            SetStatusIcon(_srvCustomJsonStatusIcon, UiIcons.CircleX);
            return;
        }
        RefreshConfigModeUiFromStorage();
        UpdateConfigSummary();

        _srvCustomJsonStatus.Text = Localization.CcSaveStatusOk;
        _srvCustomJsonStatus.Foreground = GetBrush("SuccessFgBrush");
        SetStatusIcon(_srvCustomJsonStatusIcon, UiIcons.CircleCheck);
    }

    private void OnSrvCustomJsonClearClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (!AndroidStorage.ClearCustomProfile())
        {
            if (_srvCustomJsonStatus is not null)
            {
                RevealCustomJsonStatus();
                _srvCustomJsonStatus.Text = VPNRouter.Core.Localization.Strings.AndroidProfileSaveFailed;
                _srvCustomJsonStatus.Foreground = GetBrush("DangerFgBrush");
                SetStatusIcon(_srvCustomJsonStatusIcon, UiIcons.CircleX);
            }
            return;
        }
        if (_srvCustomJsonInput is not null) _srvCustomJsonInput.Text = string.Empty;
        if (_srvCustomJsonStatus is not null) _srvCustomJsonStatus.IsVisible = false;
        UpdateConfigSummary();
    }

    private async Task OnSrvDeepVerifyClicked() => await OnSrvTestAllClicked();

    private void OnSrvRemoveClicked()
    {
        var sub = _srvCurrentSub;
        if (sub is null || sub.Servers is null || sub.Servers.Count == 0) return;
        var selection = AndroidStorage.SelectedSubscriptionRow();
        if (selection == null) return;
        SaveSubscriptionEdits(feeds =>
        {
            var current = feeds.Find(f => f.Id == sub.Id && f.Url == sub.Url);
            return selection.In(current) is { } row && current!.Servers.Remove(row);
        });
    }

    private void OnSrvAddClicked()
    {
        if (_srvVlessUriInput is null) return;
        var raw = (_srvVlessUriInput.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(raw)) return;
        // Accept one link or a newline-separated hop + target pair.
        var parsedRows = ServerUriParser.ParseMultiple(raw)
            .Where(row => !AndroidSubscriptionRefresh.IsRetiredRow(row) && !string.IsNullOrEmpty(row.Server) && row.Port > 0)
            .ToList();
        if (parsedRows.Count == 0)
        {
            if (raw.Split(['\r', '\n']).Any(AndroidSubscriptionRefresh.IsRetiredUri))
                ShowMenuFeedback(Localization.RetiredTransport);
            return;
        }

        var open = _srvCurrentSub;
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
            current.Servers ??= [];
            current.Servers.AddRange(parsedRows);
            return true;
        })) return;

        _srvCurrentSub ??= _subs.Find(IsManualServerList);
        _srvVlessUriInput.Text = string.Empty;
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

    private void ReseedServersTabState()
    {
        StopServersTabBackgroundWork();
        if (_srvCurrentSub is null)
        {
            var subs = AndroidStorage.GetSubscriptions();
            _srvCurrentSub = subs.Find(IsManualServerList)
                ?? new SubscriptionEntry
                {
                    Name = "Manual",
                    Url = string.Empty,
                    Enabled = true,
                    Servers = new List<VlessServerEntry>(),
                };
        }
        _srvResults = AndroidStorage.GetServerTestResults();
        _srvTestingKeys.Clear();
        if (_srvSortToggle is not null)
            _srvSortToggle.Content = SortToggleContent(_srvSortByLatency);
        if (_srvTitle is not null)
        {
            _srvTitle.Text = _srvCurrentSub is null
                ? string.Empty
                : string.Format(Localization.ServerListTitleFmt, SubscriptionDisplayName(_srvCurrentSub));
        }
        if (_srvStatusText is not null)
            _srvStatusText.Text = string.Empty;
        if (_srvVlessUriInput is not null) _srvVlessUriInput.Text = string.Empty;
        ReseedCustomJsonSubPanel();
        RebuildServerList();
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
        // Nothing to test in an empty list: the test buttons read as disabled instead of doing nothing.
        if (_srvTestAllBtn is not null && _srvTestAllCts is null) _srvTestAllBtn.IsEnabled = servers.Count > 0;
        if (_srvDeepVerifyBtn is not null && _srvTestAllCts is null) _srvDeepVerifyBtn.IsEnabled = servers.Count > 0;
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
            .OrderBy(x => StatusPriority((ServerProbeStatus?)x.Result?.Status))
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

        var displayName = string.IsNullOrWhiteSpace(srv.Name) ? srv.Server : srv.Name;

        var nameText = new TextBlock
        {
            Text = displayName,
            FontSize = UiScale.Fs(11),
            FontWeight = isActive ? FontWeight.Bold : FontWeight.SemiBold,
            Foreground = isActive ? GetBrush("AccentFgBrush") : GetBrush("TextPrimaryBrush"),
            FontFamily = new FontFamily("monospace"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var metaParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(srv.Server)) metaParts.Add(srv.Server!);
        if (srv.Port > 0) metaParts.Add(":" + srv.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var hostSubtitle = BuildHostSubtitle(srv);
        if (!string.IsNullOrEmpty(hostSubtitle)) metaParts.Add(hostSubtitle);
        var hostText = new TextBlock
        {
            Text = string.Join(" · ", metaParts),
            FontSize = UiScale.Fs(9),
            Foreground = GetBrush("TextMutedBrush"),
            FontFamily = new FontFamily("monospace"),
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

        var (pingDisplay, _) = ResolveLatencyDisplay(result, isTesting);
        var pingBgBrush = ResolveLatencyBadgeBackground(result, isTesting);
        var pingHasData = !isTesting && result is not null;
        var pingTextInside = new TextBlock
        {
            Text = pingDisplay,
            FontSize = UiScale.Fs(9),
            FontWeight = FontWeight.Bold,
            FontFamily = new FontFamily("monospace"),
            Foreground = pingHasData ? Brushes.White : GetBrush("TextMutedBrush"),
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var pingBadge = new Border
        {
            Padding = new Thickness(7, 4),
            CornerRadius = new CornerRadius(GetRadius("RadiusXs")),
            Background = pingBgBrush,
            MinWidth = 44,
            VerticalAlignment = VerticalAlignment.Center,
            Child = pingTextInside,
        };
        if (!string.IsNullOrEmpty(result?.Error))
            ToolTip.SetTip(pingBadge, result.Error);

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
            AutomationProperties.SetName(selectBtn, $"{displayName} · {SubscriptionDisplayName(source)}");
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

    private (string text, IBrush brush) ResolveLatencyDisplay(AndroidStorage.ServerTestResultDto? result, bool isTesting)
    {
        if (isTesting)
            return ("…", GetBrush("TextMutedBrush"));
        if (result is null)
            return ("—", GetBrush("TextMutedBrush"));

        var status = (ServerProbeStatus)result.Status;
        var ms = result.LatencyMs;
        return status switch
        {
            ServerProbeStatus.Ok                   => ($"{ms} ms", GetBrush("SuccessSolidBrush")),
            ServerProbeStatus.Slow                 => ($"{ms} ms", GetBrush("WarningSolidBrush")),
            ServerProbeStatus.Implausible          => ("<5 ms", GetBrush("WarningSolidBrush")),
            ServerProbeStatus.TlsFailed            => ("TLS ×", GetBrush("DangerSolidBrush")),
            ServerProbeStatus.Unreachable          => ("×", GetBrush("DangerSolidBrush")),
            ServerProbeStatus.Timeout              => ("×", GetBrush("DangerSolidBrush")),
            ServerProbeStatus.SkippedNotApplicable => ("—", GetBrush("TextMutedBrush")),
            _                                      => ("—", GetBrush("TextMutedBrush")),
        };
    }

    private IBrush ResolveLatencyBadgeBackground(AndroidStorage.ServerTestResultDto? result, bool isTesting)
    {
        if (isTesting || result is null)
            return GetBrush("SurfaceSunkenBrush");
        var status = (ServerProbeStatus)result.Status;
        return status switch
        {
            ServerProbeStatus.Ok                   => GetBrush("SuccessSolidBrush"),
            ServerProbeStatus.Slow                 => GetBrush("WarningSolidBrush"),
            ServerProbeStatus.Implausible          => GetBrush("WarningSolidBrush"),
            ServerProbeStatus.TlsFailed            => GetBrush("DangerSolidBrush"),
            ServerProbeStatus.Unreachable          => GetBrush("DangerSolidBrush"),
            ServerProbeStatus.Timeout              => GetBrush("DangerSolidBrush"),
            ServerProbeStatus.SkippedNotApplicable => GetBrush("SurfaceSunkenBrush"),
            _                                      => GetBrush("SurfaceSunkenBrush"),
        };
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

        var servers = _srvCurrentSub?.Servers?.Where(row => !AndroidSubscriptionRefresh.IsRetiredRow(row)).ToList() ?? [];
        if (servers.Count == 0) return;
        _srvTestAllCts = new CancellationTokenSource();
        var ct = _srvTestAllCts.Token;

        try
        {
            var total = servers.Count;
            var done = 0;

            foreach (var srv in servers)
            {
                _srvTestingKeys.Add(AndroidStorage.BuildServerKey(srv));
            }
            RebuildServerList();
            UpdateProgressText(0, total);
            if (_srvTestAllBtn is not null)
                _srvTestAllBtn.Content = Localization.SrvTesting;

            var source = _srvCurrentSub;
            var status = _srvStatusText;
            bool SamePage() => ReferenceEquals(_srvCurrentSub, source) && ReferenceEquals(_srvStatusText, status);
            await AndroidServerProbeBatch.RunAsync(servers, async srv =>
            {
                ServerProbeResult result;
                try { result = await TcpTlsProbe.ProbeServerAsync(srv, ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
                catch { result = new ServerProbeResult(ServerProbeStatus.Unreachable, 0, "probe error"); }
                if (ct.IsCancellationRequested || !SamePage()) return;
                ApplyResult(srv, result);
                UpdateProgressText(++done, total);
            }, ct);

            if (ct.IsCancellationRequested || !SamePage())
            {
                if (status is not null && ReferenceEquals(status, _srvStatusText)) status.Text = string.Empty;
                return;
            }

            var reachable = servers.Count(srv =>
            {
                if (!_srvResults.TryGetValue(AndroidStorage.BuildServerKey(srv), out var r)) return false;
                var s = (ServerProbeStatus)r.Status;
                return s is ServerProbeStatus.Ok or ServerProbeStatus.Slow;
            });
            if (_srvStatusText is not null)
                _srvStatusText.Text = string.Format(Localization.SrvProgressDoneFmt, reachable, total);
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
        if (_srvTestingKeys.Contains(key)) return;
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
        if (string.IsNullOrWhiteSpace(sub.Name)) return Localization.Ru ? "(без имени)" : "(no name)";
        return IsManualServerList(sub) ? Localization.ModeManual : sub.Name;
    }

    private static bool IsManualServerList(SubscriptionEntry? sub) =>
        AndroidSubscriptionRefresh.IsManualServerList(sub);

    private void RefreshServerListLocalizedStrings()
    {
        if (_srvCurrentSub is not null && _srvTitle is not null)
        {
            _srvTitle.Text = string.Format(Localization.ServerListTitleFmt, SubscriptionDisplayName(_srvCurrentSub));
        }
        if (_srvTestAllBtn is not null && _srvTestAllCts is null)
            _srvTestAllBtn.Content = Localization.AdvServersTestAll;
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
        if (_srvDeepVerifyBtn is not null)
        {
            _srvDeepVerifyBtn.Content = Localization.AdvServersDeepVerify;
            ToolTip.SetTip(_srvDeepVerifyBtn, Localization.AdvServersDeepVerifyAndroidNote);
        }
        if (_srvVlessUriInput is not null)
            _srvVlessUriInput.Watermark = Localization.WmVlessUri;
        if (_srvRemoveBtn is not null)
        {
            _srvRemoveBtn.Content = Localization.AdvServersRemove;
            ToolTip.SetTip(_srvRemoveBtn, Localization.TipDeleteServer);
        }
        if (_srvAddBtn is not null) _srvAddBtn.Content = IconText(UiIcons.Plus, Localization.AdvServersAddServers, 14);
        if (_srvCustomJsonExplainer is not null)
            _srvCustomJsonExplainer.Text = Localization.AdvServersCustomJsonExplainer;
        if (_srvCustomJsonInput is not null)
            _srvCustomJsonInput.Watermark = Localization.CcCustomWatermark;
        if (_srvCustomJsonValidateBtn is not null)
            _srvCustomJsonValidateBtn.Content = Localization.CcValidateButton;
        if (_srvCustomJsonSaveBtn is not null)
            _srvCustomJsonSaveBtn.Content = Localization.CcSaveButton;
        if (_srvCustomJsonClearBtn is not null)
            _srvCustomJsonClearBtn.Content = Localization.CcClearButton;

        if (_srvListStack is not null) RebuildServerList();
    }
}

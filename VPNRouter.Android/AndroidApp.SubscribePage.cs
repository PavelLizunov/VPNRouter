using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
using Orientation = Avalonia.Layout.Orientation;
using IconLabel = VPNRouter.UI.Controls.IconLabel;
using CoreStrings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Android;

public partial class AndroidApp
{
    private StackPanel? _subsListStack;
    private TextBlock? _subsEmptyHint;
    private TextBox? _subsNewName;
    private TextBox? _subsNewUrl;
    private Avalonia.Controls.Button? _subsAddBtn;
    private Avalonia.Controls.Button? _subsQrButton;
    private Avalonia.Controls.Button? _subsRefreshAllBtn;
    private TextBlock? _subsSectionLabel;
    private TextBlock? _subsRefreshAllStatus;
    private int _subsStatusVersion;
    private Control? _subsIntro;
    private ScrollViewer? _subsListScroller;
    private TextBlock? _subsIntroTitle;
    private TextBlock? _subsIntroBody;
    private Control[] _subsListOnlyParts = System.Array.Empty<Control>();

    private AndroidServerPickerList? _subsAggServerList;
    private TextBlock? _subsAggEmptyHint;
    private TextBlock? _subsAggColServer;
    private TextBlock? _subsAggColPing;
    private Avalonia.Controls.Button? _subsAggTestAllBtn;
    private Avalonia.Controls.Button? _subsAggDeepVerifyBtn;
    private TextBlock? _subsAggStatusText;
    private TextBlock? _subsAggSectionHeaderLabel;

    private readonly HashSet<string> _subsAggTestingKeys = new(StringComparer.OrdinalIgnoreCase);

    private Dictionary<string, AndroidStorage.ServerTestResultDto> _subsAggResults =
        new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource? _subsAggTestAllCts;
    private (int Done, int Total) _subsAggTestAllProgress;

    // Coalesces a burst of probe results into one aggregated-list rebuild; Interlocked because up to 4 probes complete concurrently.
    private int _subsAggRebuildScheduled;

    private List<SubscriptionEntry> _subs = new();

    private readonly HashSet<string> _refreshingIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly AndroidTapGuard _deleteTaps = new();
    private SubscriptionEdit? _pendingDelete;
    private sealed class SubscriptionEdit(SubscriptionEntry feed)
    {
        private readonly string _id = feed.Id;
        private readonly string _originalUrl = feed.Url;
        private readonly string? _revision = AndroidStorage.SubscriptionImportRevision;
        public string? Name = feed.Name;
        public string? Url = feed.Url;

        public bool Matches(SubscriptionEntry current) => _id == current.Id && _originalUrl == current.Url;
        public bool Current => _revision == AndroidStorage.SubscriptionImportRevision;
    }

    private SubscriptionEdit? _editing;
    private long _deleteArmedAt;

    private Control BuildSubscribeTabContent()
    {
        var aggServerSection = BuildSubscribeAggregatedServerSection();

        var middleActionRow = BuildSubscribeFooterActions();

        _subsSectionLabel = new TextBlock
        {
            Text = Localization.SubscriptionsSection,
            FontSize = UiScale.Fs(12),
            FontWeight = FontWeight.Bold,
            Foreground = GetBrush("TextPrimaryBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _subsRefreshAllStatus = new TextBlock
        {
            Text = string.Empty,
            FontSize = UiScale.Fs(10),
            Foreground = GetBrush("TextMutedBrush"),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
            Margin = new Thickness(0, 4, 0, 0),
        };
        var sectionHeaderBorder = new Border
        {
            BorderBrush = GetBrush("BorderDefaultBrush"),
            BorderThickness = new Thickness(0, 1, 0, 1),
            Background = GetBrush("SurfaceBaseBrush"),
            Padding = new Thickness(10, 6, 10, 6),
            Child = new StackPanel
            {
                Spacing = 0,
                Children = { _subsSectionLabel, _subsRefreshAllStatus },
            },
        };

        _subsListStack = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(12, 8, 12, 8),
        };
        _subsEmptyHint = new TextBlock
        {
            Text = Localization.LblAddSubscriptionHint,
            FontSize = UiScale.Fs(11),
            Foreground = GetBrush("TextMutedBrush"),
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 16, 0, 0),
            IsVisible = false,
        };
        var listRoot = new StackPanel
        {
            Spacing = 0,
            Children = { _subsListStack, _subsEmptyHint },
        };
        var subsListScroller = _subsListScroller = new ScrollViewer
        {
            Content = listRoot,
            MaxHeight = 180,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = GetBrush("SurfaceAppBrush"),
        };

        // Two stacked rows instead of four cramped columns: name, then the address with its scan button, then Add as a
        // full-width button. Every control is at least 44 dp high.
        _subsNewName = new TextBox
        {
            Watermark = Localization.AdvSubscribeNameLabel,
            FontSize = UiScale.Fs(12),
            MinHeight = 44,
            Padding = new Thickness(10, 8),
            VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
            Background = GetBrush("SurfaceSunkenBrush"),
            BorderBrush = GetBrush("BorderSubtleBrush"),
            BorderThickness = new Thickness(1),
        };
        _subsNewUrl = new TextBox
        {
            Watermark = Localization.AdvSubscribeUrlLabel,
            FontSize = UiScale.Fs(12),
            MinHeight = 44,
            Padding = new Thickness(10, 8),
            VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
            Background = GetBrush("SurfaceSunkenBrush"),
            BorderBrush = GetBrush("BorderSubtleBrush"),
            BorderThickness = new Thickness(1),
        };
        _subsAddBtn = new Avalonia.Controls.Button
        {
            Content = IconText(UiIcons.Plus, Localization.AddSubscription, 16),
            FontSize = UiScale.Fs(12),
            FontWeight = FontWeight.SemiBold,
            MinHeight = 48,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(12, 8),
            Background = GetBrush("AccentSolidBrush"),
            Foreground = GetBrush("AccentOnSolidBrush"),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
        };
        _subsAddBtn.Click += OnSubsAddClicked;

        var subsQrBtn = _subsQrButton = new Avalonia.Controls.Button
        {
            Content = IconContent(UiIcons.ScanQrCode, UiScale.Ic(22)),
            Padding = new Thickness(0),
            Width = 48,
            MinHeight = 44,
            Background = GetBrush("AccentBgSubtleBrush"),
            Foreground = GetBrush("AccentFgBrush"),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(subsQrBtn, Localization.SmpScanQrButton);
        AutomationProperties.SetName(subsQrBtn, Localization.SmpScanQrButton);
        subsQrBtn.Click += OnSubscribeQrScanClicked;

        var urlRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8,
        };
        Grid.SetColumn(_subsNewUrl, 0);
        Grid.SetColumn(subsQrBtn, 1);
        urlRow.Children.Add(_subsNewUrl);
        urlRow.Children.Add(subsQrBtn);

        var addFormRow = new StackPanel
        {
            Spacing = 8,
            Children = { _subsNewName, urlRow, _subsAddBtn },
        };

        var addFormBorder = new Border
        {
            BorderBrush = GetBrush("BorderDefaultBrush"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Background = GetBrush("SurfaceBaseBrush"),
            Padding = new Thickness(10, 6, 10, 10),
            Child = addFormRow,
        };

        // Without any subscription the server box, the test buttons and the list header have nothing to show: a short
        // instruction takes their place above the form.
        _subsIntro = BuildSubscribeIntro();
        _subsListOnlyParts = new Control[] { aggServerSection, middleActionRow, sectionHeaderBorder, subsListScroller };
        var fill = new Grid { Children = { aggServerSection, _subsIntro } };

        var column = new StackPanel
        {
            Children = { fill, middleActionRow, sectionHeaderBorder, subsListScroller, addFormBorder },
        };

        return new Border
        {
            Background = GetBrush("SurfaceAppBrush"),
            Child = column,
        };
    }

    private Control BuildSubscribeIntro()
    {
        var icon = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(AdvancedTabIconData(AdvancedTab.Subscribe)),
            StrokeThickness = 1.8,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Stretch = Stretch.Uniform,
            Width = 28,
            Height = 28,
        };
        icon.BindToken(Avalonia.Controls.Shapes.Shape.StrokeProperty, "AccentFgBrush");
        var iconTile = new Border
        {
            Width = 56,
            Height = 56,
            CornerRadius = new CornerRadius(GetRadius("RadiusLg")),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = icon,
        };
        iconTile.BindToken(Border.BackgroundProperty, "AccentBgSubtleBrush");
        _subsIntroTitle = new TextBlock
        {
            Text = Localization.SubsIntroTitle,
            FontSize = UiScale.Fs(14),
            FontWeight = FontWeight.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };
        _subsIntroTitle.BindToken(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        _subsIntroBody = new TextBlock
        {
            Text = Localization.SubsIntroBody,
            FontSize = UiScale.Fs(11),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 320,
        };
        _subsIntroBody.BindToken(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        return new StackPanel
        {
            Spacing = 10,
            Margin = new Thickness(24, 16),
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
            Children = { iconTile, _subsIntroTitle, _subsIntroBody },
        };
    }

    private void UpdateSubscribeEmptyState()
    {
        var none = _subs.Count == 0;
        if (_subsIntro is not null) _subsIntro.IsVisible = none;
        foreach (var part in _subsListOnlyParts) part.IsVisible = !none;
    }

    /// <summary>The system Back key closes an open subscription editor or delete confirmation before it leaves the screen.</summary>
    private bool CloseSubscriptionEditor()
    {
        if (_advShellOverlay is not { IsVisible: true } || _advShellSelectedTab != AdvancedTab.Subscribe) return false;
        if (_editing is null && _pendingDelete is null) return false;
        _editing = null;
        _pendingDelete = null;
        RebuildSubsList();
        return true;
    }

    private const double AggregatedListMaxHeight = 440;

    private DockPanel BuildSubscribeAggregatedServerSection()
    {
        _subsAggColServer = new TextBlock
        {
            Text = Localization.ColServer,
            FontSize = UiScale.Fs(9),
            FontWeight = FontWeight.SemiBold,
            Foreground = GetBrush("TextMutedBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _subsAggColPing = new TextBlock
        {
            Text = Localization.ColPing,
            FontSize = UiScale.Fs(9),
            FontWeight = FontWeight.SemiBold,
            Foreground = GetBrush("TextMutedBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        ToolTip.SetTip(_subsAggColPing, Localization.ColPingTooltip);
        var headerGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("14,*,Auto,24"),
            ColumnSpacing = 8,
            Margin = new Thickness(8, 2, 8, 4),
        };
        Grid.SetColumn(_subsAggColServer, 1);
        Grid.SetColumn(_subsAggColPing, 2);
        headerGrid.Children.Add(_subsAggColServer);
        headerGrid.Children.Add(_subsAggColPing);

        var headerHost = new Border
        {
            Margin = new Thickness(12, 8, 12, 0),
            Child = headerGrid,
        };

        _subsAggServerList = new AndroidServerPickerList(AggregatedListMaxHeight, row =>
            BuildAggregatedServerRow(row.Choice.Feed, row.Choice.Row, row.IsSelected ? row.Choice.Row : null))
        {
            Margin = new Thickness(4),
        };
        var autoPick = _subscribeAutoPick = BuildAutoPickRow(home: false);
        autoPick.Button.Margin = new Thickness(4, 4, 4, 0);
        _subsAggEmptyHint = new TextBlock
        {
            Text = Localization.AdvSubscribeAggregatedEmpty,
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
            Children = { autoPick.Button, _subsAggServerList, _subsAggEmptyHint },
        };
        var listCard = new Border
        {
            BorderBrush = GetBrush("BorderSubtleBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
            Background = GetBrush("SurfaceBaseBrush"),
            Margin = new Thickness(12, 0, 12, 4),
            MinHeight = 96,
            Child = listRoot,
        };

        var dock = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(headerHost, Dock.Top);
        dock.Children.Add(headerHost);
        dock.Children.Add(listCard);
        return dock;
    }

    private Border BuildSubscribeFooterActions()
    {
        _subsAggTestAllBtn = new Avalonia.Controls.Button
        {
            Content = Localization.AdvServersTestAll,
            FontSize = UiScale.Fs(10),
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(12, 6),
            MinHeight = 44,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = GetBrush("AccentBgMutedBrush"),
            Foreground = GetBrush("AccentFgBrush"),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
        };
        ToolTip.SetTip(_subsAggTestAllBtn, Localization.SrvTipTestAll);
        _subsAggTestAllBtn.Click += async (_, _) => await OnSubsAggTestAllClicked();

        _subsAggDeepVerifyBtn = new Avalonia.Controls.Button
        {
            Content = Localization.AdvServersDeepVerify,
            FontSize = UiScale.Fs(10),
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(12, 6),
            MinHeight = 44,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = GetBrush("AccentBgMutedBrush"),
            Foreground = GetBrush("AccentFgBrush"),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
        };
        ToolTip.SetTip(_subsAggDeepVerifyBtn, Localization.AdvServersDeepVerifyAndroidNote);
        _subsAggDeepVerifyBtn.Click += async (_, _) => await OnSubsAggDeepVerifyClicked();

        _subsAggStatusText = new TextBlock
        {
            Text = string.Empty,
            FontSize = UiScale.Fs(10),
            Foreground = GetBrush("TextMutedBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        _subsRefreshAllBtn = new Avalonia.Controls.Button
        {
            Content = Localization.AdvSubscribeRefreshAll,
            FontSize = UiScale.Fs(10),
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(12, 6),
            MinHeight = 44,
            VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
            Background = GetBrush("AccentBgMutedBrush"),
            BorderThickness = new Thickness(0),
            Foreground = GetBrush("AccentFgBrush"),
        };
        _subsRefreshAllBtn.Click += OnSubsRefreshAllClicked;

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"),
            ColumnSpacing = 6,
        };
        Grid.SetColumn(_subsAggTestAllBtn, 0);
        Grid.SetColumn(_subsAggDeepVerifyBtn, 1);
        Grid.SetColumn(_subsAggStatusText, 2);
        Grid.SetColumn(_subsRefreshAllBtn, 3);
        grid.Children.Add(_subsAggTestAllBtn);
        grid.Children.Add(_subsAggDeepVerifyBtn);
        grid.Children.Add(_subsAggStatusText);
        grid.Children.Add(_subsRefreshAllBtn);

        return new Border
        {
            BorderBrush = GetBrush("BorderDefaultBrush"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Background = GetBrush("SurfaceBaseBrush"),
            Padding = new Thickness(10, 6, 10, 6),
            Child = grid,
        };
    }

    private IEnumerable<AndroidSubscriptionRefresh.FeedRow> AggregatedSubscriptionExits() =>
        AndroidSubscriptionRefresh.EnabledFeedExits(_subs).Where(row => !string.IsNullOrWhiteSpace(row.Row.Server));

    private void RebuildAggregatedServerList()
    {
        if (_subsAggServerList is null || _subsAggEmptyHint is null) return;

        var rows = AggregatedSubscriptionExits().ToArray();
        RefreshAutoPickRow(_subscribeAutoPick, home: false,
            visible: rows.Any(choice => SubscriptionServerPreference.CanAutoSelect(choice.Row)));
        var choice = AndroidStorage.SelectedSubscriptionRow();
        var selected = choice == null ? null : choice.In(_subs.Find(feed =>
            feed is { Enabled: true } && feed.Id == choice.Feed.Id && feed.Url == choice.Feed.Url));
        _subsAggServerList.SetRows(rows, selected, _homeSources?.AutoPickSelected == true);
        _subsAggEmptyHint.IsVisible = rows.Length == 0;
        if (rows.Length == 0)
        {
            var onlyDisabled = _subs.Any(feed => !string.IsNullOrWhiteSpace(feed.Url)) &&
                !_subs.Any(feed => feed.Enabled && !string.IsNullOrWhiteSpace(feed.Url));
            _subsAggEmptyHint.Text = onlyDisabled
                ? CoreStrings.AndroidEnableSavedSubscription
                : AndroidSubscriptionRefresh.HasSingleHopOnlyFeed(_subs)
                    ? CoreStrings.SmpTurnRelayOnlyHops : Localization.AdvSubscribeAggregatedEmpty;
        }
    }

    private Control BuildAggregatedServerRow(SubscriptionEntry source, VlessServerEntry srv, VlessServerEntry? selected)
    {
        var key = AndroidStorage.BuildServerKey(srv);
        var hasResult = _subsAggResults.TryGetValue(key, out var result);
        return BuildServerRowCore(source, srv, selected, hasResult ? result : null,
            _subsAggTestingKeys.Contains(key), TestSingleAggregatedServerAsync);
    }

    private async Task OnSubsAggTestAllClicked()
    {
        if (_subsAggTestAllCts is not null)
        {
            try { _subsAggTestAllCts.Cancel(); } catch { }
            return;
        }
        var aggregated = AggregatedSubscriptionExits().Select(row => row.Row).ToList();
        if (aggregated.Count == 0) return;

        _subsAggTestAllCts = new CancellationTokenSource();
        var ct = _subsAggTestAllCts.Token;
        _subsAggResults = AndroidStorage.GetServerTestResults();

        try
        {
            var total = aggregated.Count;
            var done = 0;
            foreach (var srv in aggregated)
                _subsAggTestingKeys.Add(AndroidStorage.BuildServerKey(srv));
            RebuildAggregatedServerList();
            UpdateAggregatedProgressText(0, total);
            if (_subsAggTestAllBtn is not null)
                _subsAggTestAllBtn.Content = Localization.SrvTesting;

            using var sem = new SemaphoreSlim(4);
            var tasks = aggregated.Select(async srv =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    var result = await TcpTlsProbe.ProbeServerAsync(srv, ct);
                    ApplyAggregatedResult(srv, result);
                }
                catch (OperationCanceledException) { }
                catch
                {
                    ApplyAggregatedResult(srv,
                        new ServerProbeResult(ServerProbeStatus.Unreachable, 0, "probe error"));
                }
                finally
                {
                    sem.Release();
                    var n = Interlocked.Increment(ref done);
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (_subsAggTestAllCts?.Token == ct)
                            UpdateAggregatedProgressText(n, total);
                    });
                }
            });
            await Task.WhenAll(tasks);

            var reachable = aggregated.Count(srv =>
            {
                if (!_subsAggResults.TryGetValue(AndroidStorage.BuildServerKey(srv), out var r)) return false;
                var s = (ServerProbeStatus)r.Status;
                return s is ServerProbeStatus.Ok or ServerProbeStatus.Slow;
            });
            if (_subsAggStatusText is not null)
                _subsAggStatusText.Text = string.Format(Localization.SrvProgressDoneFmt, reachable, total);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            _subsAggTestingKeys.Clear();
            AndroidStorage.SetServerTestResults(_subsAggResults);
            try { _subsAggTestAllCts?.Dispose(); } catch { }
            _subsAggTestAllCts = null;
            if (_subsAggTestAllBtn is not null)
                _subsAggTestAllBtn.Content = Localization.AdvServersTestAll;
            RebuildAggregatedServerList();
        }
    }

    private async Task OnSubsAggDeepVerifyClicked() => await OnSubsAggTestAllClicked();

    private async Task TestSingleAggregatedServerAsync(VlessServerEntry srv)
    {
        var key = AndroidStorage.BuildServerKey(srv);
        if (_subsAggTestingKeys.Contains(key)) return;
        _subsAggTestingKeys.Add(key);
        RebuildAggregatedServerList();
        try
        {
            var result = await TcpTlsProbe.ProbeServerAsync(srv, CancellationToken.None);
            ApplyAggregatedResult(srv, result);
            AndroidStorage.SetServerTestResults(_subsAggResults);
        }
        catch
        {
            ApplyAggregatedResult(srv,
                new ServerProbeResult(ServerProbeStatus.Unreachable, 0, "probe error"));
            AndroidStorage.SetServerTestResults(_subsAggResults);
        }
        finally
        {
            _subsAggTestingKeys.Remove(key);
            RebuildAggregatedServerList();
        }
    }

    private void ApplyAggregatedResult(VlessServerEntry srv, ServerProbeResult result)
    {
        var key = AndroidStorage.BuildServerKey(srv);
        _subsAggResults[key] = new AndroidStorage.ServerTestResultDto
        {
            Status = (int)result.Status,
            LatencyMs = result.LatencyMs,
            LastTestedAt = DateTimeOffset.UtcNow,
            Error = result.Error,
        };
        ScheduleAggregatedServerListRebuild();
    }

    private void ScheduleAggregatedServerListRebuild()
    {
        if (Interlocked.CompareExchange(ref _subsAggRebuildScheduled, 1, 0) != 0)
            return;
        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref _subsAggRebuildScheduled, 0);
            RebuildAggregatedServerList();
        }, DispatcherPriority.Background);
    }

    private void UpdateAggregatedProgressText(int done, int total)
    {
        _subsAggTestAllProgress = (done, total);
        if (_subsAggStatusText is null) return;
        _subsAggStatusText.Text = string.Format(Localization.SrvProgressFmt, done, total);
    }

    private void ReseedSubscribeTabState()
    {
        _subs = AndroidStorage.GetSubscriptions();
        _pendingDelete = null;
        _editing = null;
        if (_subsAggTestingKeys.Count == 0)
            _subsAggResults = AndroidStorage.GetServerTestResults();
        if (_subsAggTestAllCts is not null)
        {
            if (_subsAggTestAllBtn is not null) _subsAggTestAllBtn.Content = Localization.SrvTesting;
            UpdateAggregatedProgressText(_subsAggTestAllProgress.Done, _subsAggTestAllProgress.Total);
        }
        else if (_subsAggStatusText is not null)
        {
            _subsAggStatusText.Text = string.Empty;
        }
        RebuildSubsList();
        RebuildAggregatedServerList();
    }

    private void RebuildSubsList()
    {
        if (_subsListStack is null || _subsEmptyHint is null) return;
        if (_editing is { } draft && (!draft.Current || !_subs.Exists(draft.Matches))) _editing = null;
        if (_pendingDelete is { } pending && (!pending.Current || !_subs.Exists(pending.Matches))) _pendingDelete = null;
        _subsListStack.Children.Clear();
        UpdateSubscribeEmptyState();

        if (_subs.Count == 0)
        {
            _subsEmptyHint.IsVisible = true;
            RebuildAggregatedServerList();
            return;
        }
        _subsEmptyHint.IsVisible = false;

        // The inline editor needs more room than a list row: the list grows while it is open and shows it whole.
        if (_subsListScroller is not null) _subsListScroller.MaxHeight = _editing is null ? 180 : 360;
        Control? editing = null;
        foreach (var sub in _subs)
        {
            var card = BuildSubCard(sub);
            if (_editing?.Matches(sub) == true) editing = card;
            _subsListStack.Children.Add(card);
        }
        if (editing is not null) Dispatcher.UIThread.Post(() => editing.BringIntoView(), DispatcherPriority.Background);
        RebuildAggregatedServerList();
    }

    private Control BuildSubCard(SubscriptionEntry sub)
    {
        var enabledChk = new Avalonia.Controls.CheckBox
        {
            IsChecked = sub.Enabled,
            MinHeight = 0,
            MinWidth = 0,
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        enabledChk.IsCheckedChanged += (s, e) =>
        {
            if (!SaveSubscriptionEdits(feeds =>
            {
                var current = feeds.Find(feed => feed.Id == sub.Id && feed.Url == sub.Url);
                if (current == null) return false;
                current.Enabled = enabledChk.IsChecked == true;
                return true;
            })) RebuildSubsList();
        };

        var nameText = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(sub.Name) ? "(no name)" : sub.Name,
            FontSize = UiScale.Fs(11),
            FontWeight = FontWeight.SemiBold,
            FontFamily = new FontFamily("monospace"),
            Foreground = GetBrush("TextPrimaryBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var metadataText = new TextBlock
        {
            Text = FormatSubMetadata(sub),
            FontSize = UiScale.Fs(9),
            FontFamily = new FontFamily("monospace"),
            Foreground = GetBrush("TextMutedBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
        };
        ToolTip.SetTip(metadataText, Localization.TipSubscriptionMetadata);
        var infoPanel = new StackPanel
        {
            Spacing = 1,
            VerticalAlignment = VerticalAlignment.Center,
        };
        infoPanel.Children.Add(nameText);
        infoPanel.Children.Add(metadataText);
        var userInfo = VPNRouter.Core.Services.SubscriptionUserInfo.Parse(sub.UserInfo);
        if (userInfo is not null)
        {
            var summary = userInfo.FormatSummary(DateTimeOffset.UtcNow);
            if (!string.IsNullOrEmpty(summary))
            {
                infoPanel.Children.Add(new TextBlock
                {
                    Text = summary,
                    FontSize = UiScale.Fs(9),
                    FontWeight = FontWeight.SemiBold,
                    FontFamily = new FontFamily("monospace"),
                    Foreground = GetBrush("AccentFgBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
            }
        }
        var nameStack = new Border
        {
            Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center,
            Child = infoPanel,
        };
        nameStack.PointerReleased += (s, e) => OpenServerListOverlay(sub);

        var spinner = new Avalonia.Controls.ProgressBar
        {
            IsVisible = _refreshingIds.Contains(sub.Id),
            IsIndeterminate = true,
            Height = 3,
            Width = 40,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0),
            Foreground = GetBrush("AccentSolidBrush"),
        };

        var editBtn = StyledRowActionButton(UiIcons.Pencil, Localization.TipEditSubscription);
        editBtn.Click += (s, e) => StartEditUrl(sub);

        var refreshBtn = StyledRowActionButton(UiIcons.RefreshCw, Localization.TipRefreshSubscription);
        refreshBtn.IsEnabled = !_refreshingIds.Contains(sub.Id);
        refreshBtn.Click += async (s, e) => await RefreshOneAsync(sub);

        var deleteBtn = StyledRowActionButton(UiIcons.Trash, Localization.TipRemoveSubscription);
        if (_pendingDelete?.Matches(sub) == true)
        {
            deleteBtn.Content = new IconLabel(UiIcons.Trash, "?", UiScale.Ic(18)) { Spacing = 2 };
            deleteBtn.Foreground = GetBrush("DangerFgBrush");
            ToolTip.SetTip(deleteBtn, Localization.SubsRemoveConfirm);
            AutomationProperties.SetName(deleteBtn, Localization.SubsRemoveConfirm);
        }
        deleteBtn.Click += (s, e) => OnDeleteSubClicked(sub);

        var topGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("24,*,Auto,Auto,Auto,Auto"),
            ColumnSpacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(enabledChk, 0);
        Grid.SetColumn(nameStack, 1);
        Grid.SetColumn(spinner, 2);
        Grid.SetColumn(editBtn, 3);
        Grid.SetColumn(refreshBtn, 4);
        Grid.SetColumn(deleteBtn, 5);
        topGrid.Children.Add(enabledChk);
        topGrid.Children.Add(nameStack);
        topGrid.Children.Add(spinner);
        topGrid.Children.Add(editBtn);
        topGrid.Children.Add(refreshBtn);
        topGrid.Children.Add(deleteBtn);

        Control? editorRow = null;
        if (_editing is { } draft && draft.Matches(sub))
        {
            var nameBox = new TextBox
            {
                Text = draft.Name,
                FontSize = UiScale.Fs(12),
                MinHeight = 44,
                Padding = new Thickness(10, 8),
                VerticalContentAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
                Background = GetBrush("SurfaceSunkenBrush"),
                BorderBrush = GetBrush("BorderSubtleBrush"),
                BorderThickness = new Thickness(1),
            };
            var urlBox = new TextBox
            {
                Text = draft.Url,
                FontSize = UiScale.Fs(11),
                FontFamily = new FontFamily("monospace"),
                MinHeight = 44,
                Padding = new Thickness(10, 8),
                VerticalContentAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
                Background = GetBrush("SurfaceSunkenBrush"),
                BorderBrush = GetBrush("BorderSubtleBrush"),
                BorderThickness = new Thickness(1),
            };
            // Refresh can rebuild the list while the user is typing.
            nameBox.TextChanging += (_, _) => draft.Name = nameBox.Text;
            urlBox.TextChanging += (_, _) => draft.Url = urlBox.Text;
            var saveBtn = new Avalonia.Controls.Button
            {
                Content = Localization.SubsSaveEdit,
                FontSize = UiScale.Fs(12),
                FontWeight = FontWeight.SemiBold,
                Padding = new Thickness(16, 7),
                MinHeight = 44,
                VerticalContentAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(GetRadius("RadiusXs")),
                BorderThickness = new Thickness(0),
            };
            saveBtn.BindToken(Avalonia.Controls.Button.BackgroundProperty, "AccentSolidBrush");
            saveBtn.BindToken(Avalonia.Controls.Button.ForegroundProperty, "AccentOnSolidBrush");
            saveBtn.Click += (s, e) =>
            {
                var newUrl = (urlBox.Text ?? string.Empty).Trim();
                var newName = (nameBox.Text ?? string.Empty).Trim();
                if (!AndroidSubscriptionRefresh.IsSubscriptionUrl(newUrl))
                {
                    ShowMenuFeedback(CoreStrings.AndroidInvalidSubscriptionUrl);
                    return;
                }
                _editing = null;
                if (!SaveSubscriptionEdits(feeds =>
                {
                    var current = feeds.Find(feed => feed.Id == sub.Id && feed.Url == sub.Url);
                    if (current == null) return false;
                    current.Url = newUrl;
                    if (!string.IsNullOrEmpty(newName)) current.Name = newName;
                    return true;
                })) _editing = draft;
            };
            var cancelBtn = StyledSecondaryButton(Localization.SubsCancelEdit);
            cancelBtn.MinHeight = 44;
            cancelBtn.VerticalContentAlignment = VerticalAlignment.Center;
            cancelBtn.Click += (s, e) =>
            {
                _editing = null;
                RebuildSubsList();
            };
            var btnRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 6, 0, 0),
                Children = { cancelBtn, saveBtn },
            };
            editorRow = new StackPanel
            {
                Spacing = 8,
                Margin = new Thickness(32, 6, 0, 0),
                Children = { nameBox, urlBox, btnRow },
            };
        }

        var content = new StackPanel
        {
            Spacing = 0,
            Children = { topGrid },
        };
        if (editorRow is not null) content.Children.Add(editorRow);

        return new Border
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(GetRadius("RadiusXs")),
            Padding = new Thickness(8, 5),
            Child = content,
        };
    }

    private static string FormatSubMetadata(SubscriptionEntry sub)
    {
        var url = sub.Url ?? string.Empty;
        var n = sub.LastServerCount;
        string time;
        if (sub.LastRefreshedAt is null || sub.LastRefreshedAt.Value.Year < 2000)
        {
            time = Localization.SubsNeverRefreshed;
        }
        else
        {
            time = sub.LastRefreshedAt.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        }
        var nFmt = string.Format(Localization.SubsServersFormat, n);
        return $"{url} · {nFmt} · {time}";
    }

    private Avalonia.Controls.Button StyledRowActionButton(string icon, string? tooltip)
    {
        var btn = new Avalonia.Controls.Button
        {
            Content = IconContent(icon, UiScale.Ic(18)),
            FontSize = UiScale.Fs(11),
            Padding = new Thickness(2),
            MinWidth = 44,
            MinHeight = 44,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = GetBrush("TextMutedBrush"),
        };
        if (!string.IsNullOrEmpty(tooltip))
        {
            ToolTip.SetTip(btn, tooltip);
            AutomationProperties.SetName(btn, tooltip);
        }
        return btn;
    }

    private void StartEditUrl(SubscriptionEntry sub)
    {
        _editing = _editing?.Matches(sub) == true ? null : new SubscriptionEdit(sub);
        _pendingDelete = null;
        RebuildSubsList();
    }

    private async void OnDeleteSubClicked(SubscriptionEntry sub)
    {
        const int confirmMs = 4000;
        if (!AcceptTap(_deleteTaps)) return;
        var now = global::Android.OS.SystemClock.ElapsedRealtime();
        if (_pendingDelete is not { Current: true } pending || !pending.Matches(sub) || now - _deleteArmedAt >= confirmMs)
        {
            var prompt = _pendingDelete = new SubscriptionEdit(sub);
            _deleteArmedAt = now;
            RebuildSubsList();
            await Task.Delay(confirmMs);
            if (_pendingDelete != prompt) return;
            _pendingDelete = null;
            RebuildSubsList();
            return;
        }

        _pendingDelete = null;
        if (!SaveSubscriptionEdits(feeds => feeds.RemoveAll(s => s.Id == sub.Id && s.Url == sub.Url) == 1))
            ReloadServerListFromStorage();
    }

    private bool SaveSubscriptionEdits(Func<List<SubscriptionEntry>, bool> edit)
    {
        if (!AndroidStorage.EditSubscriptions(edit))
        {
            ShowMenuFeedback(CoreStrings.AndroidProfileSaveFailed);
            return false;
        }
        ReloadServerListFromStorage();
        // A new active source hides the editor. Do not use a hidden draft on Connect.
        RefreshConfigModeUiFromStorage(preserveInputEdit: !HasSavedSimpleConfig());
        UpdateConfigSummary();
        return true;
    }

    private void OnSubscribeQrScanClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var activity = MainActivity.Instance;
        if (activity is null) return;
        var command = ReserveConnectCommand();
        if (command == null) return;
        MainActivity.PendingQrScanCallback = (success, text) =>
        {
            Dispatcher.UIThread.Post(async () =>
            {
                if (!success)
                {
                    if (text == "cancelled") return;
                    var msg = text switch
                    {
                        "permission_denied" => Localization.SmpQrPermissionDenied,
                        _                    => Localization.SmpQrNotRecognized,
                    };
                    ShowMenuFeedback(msg);
                    return;
                }
                await ApplyScannedTextAsync(text, command);
            });
        };
        activity.RequestQrCodeScan();
    }

    private async void OnSubsAddClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_subsNewUrl is null) return;
        var url = (_subsNewUrl.Text ?? string.Empty).Trim();
        if (!AndroidSubscriptionRefresh.IsSubscriptionUrl(url))
        {
            ShowMenuFeedback(CoreStrings.AndroidInvalidSubscriptionUrl);
            return;
        }

        var name = (_subsNewName?.Text ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name)) name = $"Sub {_subs.Count + 1}";

        var entry = new SubscriptionEntry
        {
            Name = name,
            Url = url,
            Enabled = true,
        };
        if (!SaveSubscriptionEdits(feeds => { feeds.Add(entry); return true; })) return;

        if (_subsNewName is not null) _subsNewName.Text = string.Empty;
        if (_subsNewUrl is not null) _subsNewUrl.Text = string.Empty;
        await RefreshOneAsync(entry);
    }

    private Task<int> RefreshStoredSubscriptionAsync(SubscriptionEntry entry, string? selectingCommand = null) =>
        RefreshStoredSubscriptionAsync(entry, selectingCommand, AndroidStorage.SubscriptionImportRevision);

    private Task<int> RefreshStoredSubscriptionAsync(SubscriptionEntry entry, string? selectingCommand, string? importRevision)
    {
        return AndroidSubscriptionRefresh.RefreshAsync(entry, importRevision, (refreshed, rejected, revision) =>
        {
            // Editing the input while a request is running withdraws selection.
            // A provider rejection must still invalidate unsafe cached routes.
            AndroidStorage.SaveSubscriptionRefresh(refreshed, rejected, selectingCommand, revision,
                selectionWithdrawn: selectingCommand != null && !WantsSubscription(selectingCommand));
            _subs = AndroidStorage.GetSubscriptions();
            _cachedServers = AndroidStorage.GetServers();
            UpdateServerListView();
            if (_srvCurrentSub is { } open && AndroidSubscriptionRefresh.AppliesTo(open, refreshed, rejected))
            {
                _srvCurrentSub = _subs.Find(s => s.Id == open.Id && s.Url == open.Url);
                RebuildServerList();
            }
            // Single and bulk page refreshes redraw once in their completion handlers.
            if (selectingCommand != null) RebuildSubsList();
        });
    }

    private async Task RefreshOneAsync(SubscriptionEntry sub)
    {
        if (sub is null || string.IsNullOrWhiteSpace(sub.Url)) return;
        if (_refreshingIds.Contains(sub.Id)) return;

        _refreshingIds.Add(sub.Id);
        RebuildSubsList();
        try
        {
            if (await RefreshStoredSubscriptionAsync(sub) == 0)
                ShowSubsRefreshAllStatus(CoreStrings.AndroidSubscriptionUnavailable);
        }
        catch (Exception ex) when (ex is UnsupportedSubscriptionChainException or UnsupportedServerOptionException)
        {
            ShowSubsRefreshAllStatus(string.Format(Localization.SubsRefreshFailed, ex.Message));
        }
        catch (Exception)
        {
            ShowSubsRefreshAllStatus(Localization.SmpQrSubscriptionFailed);
        }
        finally
        {
            _refreshingIds.Remove(sub.Id);
            RebuildSubsList();
            UpdateConfigSummary();
        }
    }

    private async void OnSubsRefreshAllClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var importRevision = AndroidStorage.SubscriptionImportRevision;
        var enabled = _subs.Where(s => s.Enabled && !string.IsNullOrWhiteSpace(s.Url) && !_refreshingIds.Contains(s.Id)).ToList();
        if (enabled.Count == 0) return;

        foreach (var s in enabled) _refreshingIds.Add(s.Id);
        RebuildSubsList();
        ShowSubsRefreshAllStatus(Localization.SubsRefreshing);

        var totalServers = 0;
        var updated = 0;
        string? failure = null;
        try
        {
            await Task.WhenAll(enabled.Select(async s =>
            {
                try
                {
                    var count = await RefreshStoredSubscriptionAsync(s, null, importRevision);
                    if (count > 0) updated++;
                    totalServers += count;
                }
                catch (Exception ex) when (ex is UnsupportedSubscriptionChainException or UnsupportedServerOptionException)
                {
                    failure = ex.Message;
                }
                catch (Exception)
                {
                    failure ??= Localization.SmpQrSubscriptionFailed;
                }
            }));
        }
        finally
        {
            foreach (var s in enabled) _refreshingIds.Remove(s.Id);
            RebuildSubsList();
            UpdateConfigSummary();
            ShowSubsRefreshAllStatus(failure ?? (updated == enabled.Count
                ? string.Format(Localization.SubsRefreshAllDone, totalServers)
                : CoreStrings.AndroidSubscriptionRefreshIncomplete(updated, enabled.Count)));
        }
    }

    private async void ShowSubsRefreshAllStatus(string text)
    {
        if (_subsRefreshAllStatus is null) return;
        var version = ++_subsStatusVersion;
        _subsRefreshAllStatus.Text = text;
        _subsRefreshAllStatus.IsVisible = true;
        try
        {
            await Task.Delay(4000);
            if (_subsRefreshAllStatus is not null && version == _subsStatusVersion)
            {
                _subsRefreshAllStatus.IsVisible = false;
            }
        }
        catch { }
    }

    private void RefreshSubsLocalizedStrings()
    {
        _pendingDelete = null;
        if (_subsQrButton is not null)
        {
            ToolTip.SetTip(_subsQrButton, Localization.SmpScanQrButton);
            AutomationProperties.SetName(_subsQrButton, Localization.SmpScanQrButton);
        }
        if (_subsSectionLabel is not null) _subsSectionLabel.Text = Localization.SubscriptionsSection;
        if (_subsRefreshAllBtn is not null) _subsRefreshAllBtn.Content = Localization.AdvSubscribeRefreshAll;
        if (_subsAddBtn is not null) _subsAddBtn.Content = IconText(UiIcons.Plus, Localization.AddSubscription, 14);
        if (_subsNewName is not null) _subsNewName.Watermark = Localization.AdvSubscribeNameLabel;
        if (_subsNewUrl is not null) _subsNewUrl.Watermark = Localization.AdvSubscribeUrlLabel;
        if (_subsEmptyHint is not null) _subsEmptyHint.Text = Localization.LblAddSubscriptionHint;
        if (_subsIntroTitle is not null) _subsIntroTitle.Text = Localization.SubsIntroTitle;
        if (_subsIntroBody is not null) _subsIntroBody.Text = Localization.SubsIntroBody;
        if (_subsAggColServer is not null) _subsAggColServer.Text = Localization.ColServer;
        if (_subsAggColPing is not null)
        {
            _subsAggColPing.Text = Localization.ColPing;
            ToolTip.SetTip(_subsAggColPing, Localization.ColPingTooltip);
        }
        if (_subsAggEmptyHint is not null)
            _subsAggEmptyHint.Text = Localization.AdvSubscribeAggregatedEmpty;
        if (_subsAggTestAllBtn is not null && _subsAggTestAllCts is null)
            _subsAggTestAllBtn.Content = Localization.AdvServersTestAll;
        if (_subsAggDeepVerifyBtn is not null)
        {
            _subsAggDeepVerifyBtn.Content = Localization.AdvServersDeepVerify;
            ToolTip.SetTip(_subsAggDeepVerifyBtn, Localization.AdvServersDeepVerifyAndroidNote);
        }

        if (_subsListStack is not null) RebuildSubsList();
    }
}

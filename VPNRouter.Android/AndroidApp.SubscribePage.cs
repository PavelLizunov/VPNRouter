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
using CoreStrings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Android;

public partial class AndroidApp
{
    private StackPanel? _subsListStack;
    private TextBlock? _subsEmptyHint;
    private TextBox? _subsNewName;
    private TextBox? _subsNewUrl;
    private TextBlock? _subsNewError;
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
    private TextBlock? _subsAggStatusText;
    private Border? _subsHeaders;
    private Border? _subsProbeActions;

    private readonly HashSet<string> _subsAggTestingKeys = new(StringComparer.OrdinalIgnoreCase);

    private Dictionary<string, AndroidStorage.ServerTestResultDto> _subsAggResults =
        new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource? _subsAggTestAllCts;

    // Coalesces a burst of probe results into one aggregated-list rebuild; Interlocked because up to 4 probes complete concurrently.
    private int _subsAggRebuildScheduled;

    private List<SubscriptionEntry> _subs = new();

    private readonly record struct FeedToken(string Id, string Url, string? Revision)
    {
        public bool Present(List<SubscriptionEntry> feeds, string? revision)
        {
            if (Revision != revision) return false;
            foreach (var feed in feeds)
                if (feed.Id == Id && feed.Url == Url) return true;
            return false;
        }
    }

    private readonly HashSet<FeedToken> _refreshing = [];
    private readonly HashSet<FeedToken> _failedRefreshes = [];
    private string? _subscribeRevision;
    private Border? _addFormBorder;
    private AndroidSubscriptionEditor? _editing;
    private FeedToken TokenFor(SubscriptionEntry source) => new(source.Id, source.Url, _subscribeRevision);

    private void ResetSubscriptionDraftsIfImported()
    {
        var revision = AndroidStorage.SubscriptionImportRevision;
        if (_subscribeRevision != revision)
        {
            _subscribeRevision = revision;
            _editing = null;
            if (_subsNewUrl != null) _subsNewUrl.Text = string.Empty;
            if (_subsNewName != null) _subsNewName.Text = string.Empty;
            if (_subsRefreshAllStatus != null) _subsRefreshAllStatus.IsVisible = false;
            ++_subsStatusVersion;
        }
        _failedRefreshes.RemoveWhere(token => !token.Present(_subs, revision));
    }

    private Control BuildSubscribeTabContent()
    {
        var oldName = _subsNewName;
        var oldUrl = _subsNewUrl;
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

        // Use separate rows for the name, address with its scan button and the full-width Add action.
        _subsNewName = new TextBox
        {
            PlaceholderText = CoreStrings.AndroidSubscribeNameHint,
            FontSize = UiScale.Fs(12),
            MinHeight = 48,
            Padding = new Thickness(10, 8),
            VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
            Background = GetBrush("SurfaceSunkenBrush"),
            BorderBrush = GetBrush("BorderSubtleBrush"),
            BorderThickness = new Thickness(1),
        };
        _subsNewUrl = new TextBox
        {
            PlaceholderText = Localization.AdvSubscribeUrlLabel,
            FontSize = UiScale.Fs(12),
            MinHeight = 48,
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
        _subsAddBtn.IsEnabled = false;
        _subsNewError = SubscriptionErrorLabel();
        _subsNewUrl.TextChanging += (_, _) =>
        {
            _subsNewError.IsVisible = false;
            _subsAddBtn.IsEnabled = !string.IsNullOrWhiteSpace(_subsNewUrl.Text);
        };
        var sameSource = _subscribeRevision == AndroidStorage.SubscriptionImportRevision;
        AndroidActionLayout.RestoreEditor(oldName, _subsNewName, sameSource);
        AndroidActionLayout.RestoreEditor(oldUrl, _subsNewUrl, sameSource);
        AutomationProperties.SetName(_subsNewUrl, Localization.AdvSubscribeUrlLabel);
        AutomationProperties.SetName(_subsNewName, CoreStrings.AndroidSubscribeNameHint);

        var subsQrBtn = _subsQrButton = new Avalonia.Controls.Button
        {
            Content = IconContent(UiIcons.ScanQrCode, UiScale.Ic(22)),
            Padding = new Thickness(0),
            Width = 48,
            MinHeight = 48,
            Background = GetBrush("AccentBgSubtleBrush"),
            Foreground = GetBrush("AccentFgBrush"),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(subsQrBtn, CoreStrings.AndroidQrForSubscription);
        AutomationProperties.SetName(subsQrBtn, CoreStrings.AndroidQrForSubscription);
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
            Children = { _subsNewName, urlRow, _subsNewError, _subsAddBtn },
        };

        var addFormBorder = _addFormBorder = new Border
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
        if (_addFormBorder != null) _addFormBorder.IsVisible = _editing == null;
        if (_subsIntro is not null) _subsIntro.IsVisible = none;
        foreach (var part in _subsListOnlyParts) part.IsVisible = !none;
    }

    /// <summary>The system Back key closes an open subscription editor before it leaves the screen.</summary>
    private bool CloseSubscriptionEditor()
    {
        if (_advShellOverlay is not { IsVisible: true } || _advShellSelectedTab != AdvancedTab.Subscribe) return false;
        if (_editing is not { } draft) return false;
        DiscardSubscriptionDraft(draft);
        return true;
    }

    private void DiscardSubscriptionDraft(AndroidSubscriptionEditor draft)
    {
        void Close()
        {
            if (!ReferenceEquals(draft, _editing)) return;
            _editing = null;
            RebuildSubsList();
        }
        if (!draft.Changed) Close();
        else MainActivity.Instance?.ConfirmProfileChange(CoreStrings.AndroidDraftDiscard,
            CoreStrings.AndroidDraftDiscardBody, CoreStrings.AndroidDiscardEdits, Close, CoreStrings.AndroidKeepEditing);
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
            ColumnDefinitions = new ColumnDefinitions("14,*,54,48"),
            ColumnSpacing = 8,
            Margin = new Thickness(13, 2, 13, 4),
        };
        Grid.SetColumn(_subsAggColServer, 1);
        Grid.SetColumn(_subsAggColPing, 2);
        headerGrid.Children.Add(_subsAggColServer);
        headerGrid.Children.Add(_subsAggColPing);

        var headerHost = _subsHeaders = new Border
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
            MinHeight = 48,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = GetBrush("AccentBgMutedBrush"),
            Foreground = GetBrush("AccentFgBrush"),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
        };
        ToolTip.SetTip(_subsAggTestAllBtn, CoreStrings.AndroidProbesOnly);
        _subsAggTestAllBtn.Click += async (_, _) => await OnSubsAggTestAllClicked();

        _subsAggStatusText = new TextBlock
        {
            Text = string.Empty,
            FontSize = UiScale.Fs(10),
            Foreground = GetBrush("TextMutedBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };

        _subsRefreshAllBtn = new Avalonia.Controls.Button
        {
            Content = Localization.AdvSubscribeRefreshAll,
            FontSize = UiScale.Fs(10),
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(12, 6),
            MinHeight = 48,
            VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
            Background = GetBrush("AccentBgMutedBrush"),
            BorderThickness = new Thickness(0),
            Foreground = GetBrush("AccentFgBrush"),
        };
        _subsRefreshAllBtn.Click += OnSubsRefreshAllClicked;

        return _subsProbeActions = new Border
        {
            BorderBrush = GetBrush("BorderDefaultBrush"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Background = GetBrush("SurfaceBaseBrush"),
            Padding = new Thickness(10, 6, 10, 6),
            Child = AndroidActionLayout.Wrap(6, default, _subsAggTestAllBtn,
                _subsRefreshAllBtn, _subsAggStatusText),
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
        if (_subsHeaders != null) _subsHeaders.IsVisible = rows.Length != 0;
        bool canTest = rows.Length > 1 || _subsAggTestAllCts != null;
        var refreshTargets = AndroidSubscriptionRefresh.BulkRefreshTargets(_subs, _editing != null);
        bool canRefresh = refreshTargets.Length != 0;
        if (_subsProbeActions != null) _subsProbeActions.IsVisible = _subs.Count > 0 && (canTest || canRefresh);
        if (_subsAggTestAllBtn != null)
        {
            _subsAggTestAllBtn.IsVisible = canTest;
            _subsAggTestAllBtn.IsEnabled = _subsAggTestAllCts != null || _subsAggTestingKeys.Count == 0;
        }
        if (_subsRefreshAllBtn != null)
        {
            _subsRefreshAllBtn.IsVisible = canRefresh;
            _subsRefreshAllBtn.IsEnabled = !refreshTargets.Any(s => _refreshing.Contains(TokenFor(s)));
        }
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
        if (_subsAggTestingKeys.Count != 0) return;
        var aggregated = AggregatedSubscriptionExits().Select(row => row.Row).ToList();
        if (aggregated.Count < 2) return;

        _subsAggTestAllCts = new CancellationTokenSource();
        var ct = _subsAggTestAllCts.Token;
        _subsAggResults = AndroidStorage.GetServerTestResults();

        try
        {
            var total = aggregated.Count;
            foreach (var srv in aggregated)
                _subsAggTestingKeys.Add(AndroidStorage.BuildServerKey(srv));
            RebuildAggregatedServerList();
            UpdateAggregatedProgressText(0, total);
            if (_subsAggTestAllBtn is not null)
                _subsAggTestAllBtn.Content = Core.Localization.Strings.AndroidStopProbe;

            var feeds = _subs;
            var status = _subsAggStatusText;
            bool Current() => ReferenceEquals(feeds, _subs) && ReferenceEquals(status, _subsAggStatusText);
            var replies = await AndroidServerProbeBatch.CountRepliesAsync(aggregated, TcpTlsProbe.ProbeServerAsync,
                Current, (srv, result, done) =>
                {
                    ApplyAggregatedResult(srv, result);
                    UpdateAggregatedProgressText(done, total);
                }, ct);
            if (Current() && status is not null)
                status.Text = replies.HasValue ? string.Format(Localization.SrvProgressDoneFmt, replies.Value, total)
                    : CoreStrings.AndroidProbeStopped;
        }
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

    private async Task TestSingleAggregatedServerAsync(VlessServerEntry srv)
    {
        var key = AndroidStorage.BuildServerKey(srv);
        if (_subsAggTestAllCts != null || _subsAggTestingKeys.Contains(key)) return;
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
        if (_subsAggStatusText is null) return;
        _subsAggStatusText.Text = string.Format(Localization.SrvProgressFmt, done, total);
    }

    private void StopAggregateProbe()
    {
        _subsAggTestAllCts?.Cancel();
        if (_subsAggStatusText != null) _subsAggStatusText.Text = string.Empty;
    }

    private void ReloadSubscriptions()
    {
        StopAggregateProbe();
        _subs = AndroidStorage.GetSubscriptions();
        ResetSubscriptionDraftsIfImported();
    }

    private void ReseedSubscribeTabState()
    {
        ReloadSubscriptions();
        if (_subsAggTestingKeys.Count == 0)
            _subsAggResults = AndroidStorage.GetServerTestResults();
        if (_subsAggTestAllBtn is not null)
            _subsAggTestAllBtn.Content = _subsAggTestAllCts is null ? Localization.AdvServersTestAll : CoreStrings.AndroidStopProbe;
        RebuildSubsList();
        RebuildAggregatedServerList();
    }

    private void RebuildSubsList()
    {
        if (_subsListStack is null || _subsEmptyHint is null) return;
        if (_editing is { } draft && !draft.Current(_subs, _subscribeRevision))
        {
            _editing = null;
            ShowMenuFeedback(CoreStrings.AndroidDraftReset);
        }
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
        if (_subsListScroller is not null) _subsListScroller.MaxHeight = _editing is null ? 208 : double.PositiveInfinity;
        Control? editing = null;
        foreach (var sub in _subs)
        {
            var card = BuildSubCard(sub, _subsListStack.Children.Count + 1);
            if (_editing?.Matches(sub) == true) editing = card;
            _subsListStack.Children.Add(card);
        }
        if (editing is not null) Dispatcher.UIThread.Post(() => editing.BringIntoView(), DispatcherPriority.Background);
        RebuildAggregatedServerList();
    }

    private TextBlock SubscriptionErrorLabel()
    {
        var error = HomeText("", 11, "DangerFgBrush");
        error.IsVisible = false;
        AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Polite);
        return error;
    }

    private static void ShowSubscriptionError(TextBlock error, string message, Control? action)
    {
        error.Text = message;
        error.IsVisible = true;
        AndroidActionLayout.RevealChange(error, action);
    }

    private Control BuildSubCard(SubscriptionEntry sub, int position)
    {
        var enabledChk = new Avalonia.Controls.CheckBox
        {
            IsChecked = sub.Enabled,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AndroidActionLayout.AlignToggle(enabledChk);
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
            Text = SubscriptionDisplayName(sub),
            FontSize = UiScale.Fs(11),
            FontWeight = FontWeight.SemiBold,
            Foreground = GetBrush("TextPrimaryBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        // Distinguish identically named subscriptions without including their addresses.
        var sourceName = $"{position}. {nameText.Text}";
        AutomationProperties.SetName(enabledChk, sourceName);
        var metadataText = new TextBlock
        {
            Text = FormatSubMetadata(sub),
            FontSize = UiScale.Fs(9),
            Foreground = GetBrush("TextMutedBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
        };
        if (!IsManualServerList(sub)) ToolTip.SetTip(metadataText, Localization.TipSubscriptionMetadata);
        if (!IsManualServerList(sub)) nameText.MaxLines = 2;
        nameText.TextWrapping = TextWrapping.Wrap;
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
                            Foreground = GetBrush("AccentFgBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
            }
        }
        var openServers = new Avalonia.Controls.Button
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = infoPanel,
        };
        AutomationProperties.SetName(openServers, $"{Localization.AdvServersSubTabServers} · {sourceName} · {metadataText.Text}");
        openServers.Click += (_, _) => OpenServerListOverlay(sub);

        var spinner = new Avalonia.Controls.ProgressBar
        {
            IsVisible = _refreshing.Contains(TokenFor(sub)),
            IsIndeterminate = true,
            Height = 3,
            Width = 40,
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0),
            Foreground = GetBrush("AccentSolidBrush"),
        };

        infoPanel.Children.Add(spinner);

        var editBtn = StyledRowActionButton(UiIcons.Pencil, CoreStrings.AndroidSubscribeTitle, sourceName);
        editBtn.IsVisible = !IsManualServerList(sub) && _editing == null;
        editBtn.Click += (s, e) => StartEditUrl(sub);

        var refreshBtn = StyledRowActionButton(UiIcons.RefreshCw, Localization.TipRefreshSubscription, sourceName);
        refreshBtn.IsVisible = !IsManualServerList(sub) && _editing?.Matches(sub) != true;
        refreshBtn.IsEnabled = !_refreshing.Contains(TokenFor(sub));
        refreshBtn.Click += async (s, e) => await RefreshOneAsync(sub);

        var deleteBtn = StyledRowActionButton(UiIcons.Trash, DeleteSourceLabel(sub), sourceName);
        deleteBtn.IsVisible = _editing?.Matches(sub) != true;
        deleteBtn.Click += (s, e) => OnDeleteSubClicked(sub, sourceName);

        var topGrid = AndroidActionLayout.SubscriptionRow(enabledChk, openServers, editBtn, refreshBtn, deleteBtn);

        Control? editorRow = null;
        if (_editing is { } draft && draft.Matches(sub))
        {
            var nameBox = new TextBox
            {
                Text = draft.Name,
                FontSize = UiScale.Fs(12),
                MinHeight = 48,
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
                MinHeight = 48,
                Padding = new Thickness(10, 8),
                VerticalContentAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
                Background = GetBrush("SurfaceSunkenBrush"),
                BorderBrush = GetBrush("BorderSubtleBrush"),
                BorderThickness = new Thickness(1),
            };
            AutomationProperties.SetName(nameBox, CoreStrings.AndroidSubscribeNameHint);
            AutomationProperties.SetName(urlBox, Localization.AdvSubscribeUrlLabel);
            var changeNotice = HomeText(CoreStrings.AndroidSaveNewSource, 10, "WarningFgBrush");
            var editError = SubscriptionErrorLabel();
            changeNotice.TextWrapping = TextWrapping.Wrap;
            // Refresh can rebuild the list while the user is typing.
            var saveBtn = new Avalonia.Controls.Button
            {
                Content = Localization.SubsSaveEdit,
                FontSize = UiScale.Fs(12),
                FontWeight = FontWeight.SemiBold,
                Padding = new Thickness(16, 7),
                MinHeight = 48,
                VerticalContentAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(GetRadius("RadiusXs")),
                BorderThickness = new Thickness(0),
            };
            saveBtn.BindToken(Avalonia.Controls.Button.BackgroundProperty, "AccentSolidBrush");
            saveBtn.BindToken(Avalonia.Controls.Button.ForegroundProperty, "AccentOnSolidBrush");
            void Changed()
            {
                if (!ReferenceEquals(_editing, draft)) return;
                draft.Name = nameBox.Text;
                draft.Url = urlBox.Text;
                editError.IsVisible = false;
                changeNotice.IsVisible = draft.ChangesAddress && sub.Servers?.Count > 0;
                saveBtn.IsEnabled = draft.Changed && !string.IsNullOrWhiteSpace(draft.Url);
            }
            nameBox.TextChanging += (_, _) => Changed();
            urlBox.TextChanging += (_, _) => Changed();
            Changed();
            saveBtn.Click += (_, _) =>
            {
                if (!ReferenceEquals(_editing, draft)) return;
                var revision = AndroidStorage.SubscriptionImportRevision;
                AndroidSubscriptionEditor.Failure? failure = null;
                if (!AndroidStorage.EditSubscriptions(feeds => (failure = draft.Save(feeds, revision)) == null))
                {
                    ShowSubscriptionError(editError, failure switch
                    {
                        AndroidSubscriptionEditor.Failure.Invalid => CoreStrings.AndroidInvalidSubscriptionUrl,
                        AndroidSubscriptionEditor.Failure.Changed => CoreStrings.AndroidDraftReset,
                        AndroidSubscriptionEditor.Failure.Duplicate => CoreStrings.AndroidQuickAddDuplicate,
                        AndroidSubscriptionEditor.Failure.Disabled => CoreStrings.AndroidQuickAddDisabled,
                        _ => CoreStrings.AndroidProfileSaveFailed,
                    }, saveBtn);
                    return;
                }
                _editing = null;
                PublishSubscriptionEdits();
            };
            var cancelBtn = StyledSecondaryButton(Localization.SubsCancelEdit);
            cancelBtn.MinHeight = 48;
            cancelBtn.VerticalContentAlignment = VerticalAlignment.Center;
            cancelBtn.Click += (_, _) => DiscardSubscriptionDraft(draft);
            var btnRow = new AndroidActionPair(cancelBtn, saveBtn);
            cancelBtn.HorizontalAlignment = saveBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            cancelBtn.HorizontalContentAlignment = saveBtn.HorizontalContentAlignment = HorizontalAlignment.Center;
            editorRow = new StackPanel
            {
                Spacing = 6,
                Margin = new Thickness(0, 6, 0, 6),
                Children =
                {
                    HomeText($"{CoreStrings.AndroidSubscribeTitle} · {sourceName}", 11, "TextPrimaryBrush", strong: true),
                    HomeText(CoreStrings.AndroidSubscribeNameHint, 10, "TextSecondaryBrush"), nameBox,
                    HomeText(Localization.AdvSubscribeUrlLabel, 10, "TextSecondaryBrush"), urlBox,
                    editError, changeNotice, btnRow,
                },
            };
        }

        var content = new StackPanel
        {
            Spacing = 0,
            Children = { topGrid },
        };
        if (_failedRefreshes.Contains(TokenFor(sub)) && !_refreshing.Contains(TokenFor(sub)))
        {
            var message = sub.CacheRejected ? CoreStrings.AndroidRefreshUnavailable :
                sub.Servers is { Count: > 0 } ? CoreStrings.AndroidInlineRefreshCached : CoreStrings.AndroidInlineRefreshFailed;
            var alert = HomeText(message, 10, "WarningFgBrush");
            alert.TextWrapping = TextWrapping.Wrap;
            alert.Margin = new Thickness(4, 2, 4, 6);
            content.Children.Add(alert);
        }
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
        if (IsManualServerList(sub)) return Localization.SmpKindServers(sub.Servers?.Count ?? 0);
        var host = AndroidSubscriptionRefresh.SubscriptionHost(sub.Url);
        var n = sub.Servers?.Count ?? 0;
        string time;
        if (sub.LastRefreshedAt is null || sub.LastRefreshedAt.Value.Year < 2000)
        {
            time = Localization.SubsNeverRefreshed;
        }
        else
        {
            time = sub.LastRefreshedAt.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        }
        var nFmt = Localization.SmpKindServers(n);
        return host is null || host == SubscriptionDisplayName(sub)
            ? $"{nFmt} · {time}" : $"{nFmt} · {host} · {time}";
    }

    private Avalonia.Controls.Button StyledRowActionButton(string icon, string tooltip, string sourceName)
    {
        var btn = new Avalonia.Controls.Button
        {
            Content = IconContent(icon, UiScale.Ic(18)),
            FontSize = UiScale.Fs(11),
            Padding = new Thickness(2),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = GetBrush("TextMutedBrush"),
        };
        ToolTip.SetTip(btn, tooltip);
        AutomationProperties.SetName(btn, $"{tooltip} · {sourceName}");
        return btn;
    }

    private void StartEditUrl(SubscriptionEntry sub)
    {
        if (IsManualServerList(sub)) return;
        if (_editing != null)
        {
            ShowMenuFeedback(CoreStrings.AndroidEditPending);
            return;
        }
        _editing = new AndroidSubscriptionEditor(sub, _subscribeRevision);
        RebuildSubsList();
    }

    private static string DeleteSourceLabel(SubscriptionEntry sub) =>
        IsManualServerList(sub) ? CoreStrings.AndroidDeleteList : Localization.TipRemoveSubscription;

    private void OnDeleteSubClicked(SubscriptionEntry sub, string sourceName)
    {
        var id = sub.Id;
        var url = sub.Url;
        var warning = IsManualServerList(sub)
            ? CoreStrings.AndroidDeleteListConfirm : CoreStrings.AndroidRemoveSubscriptionConfirm;
        MainActivity.Instance?.ConfirmProfileChange(DeleteSourceLabel(sub),
            $"{sourceName} · {CoreStrings.SmpKindServers(sub.Servers?.Count ?? 0)}\n\n{warning}",
            Localization.CustomRulesDelete, () =>
        {
            if (!SaveSubscriptionEdits(feeds => feeds.RemoveAll(s => s.Id == id && s.Url == url) == 1))
                ReloadServerListFromStorage();
        });
    }

    private bool SaveSubscriptionEdits(Func<List<SubscriptionEntry>, bool> edit, Func<string>? failure = null)
    {
        if (!AndroidStorage.EditSubscriptions(edit))
        {
            ShowMenuFeedback(failure?.Invoke() ?? CoreStrings.AndroidProfileSaveFailed);
            return false;
        }
        PublishSubscriptionEdits();
        return true;
    }

    private void PublishSubscriptionEdits()
    {
        ReloadServerListFromStorage();
        // A new active source hides the editor. Do not use a hidden draft on Connect.
        RefreshConfigModeUiFromStorage(preserveInputEdit: !HasSavedSimpleConfig());
        UpdateConfigSummary();
    }

    private void OnSubscribeQrScanClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (MainActivity.Instance is not { } activity || MainActivity.PendingQrScanCallback != null ||
            _editing != null || _subsNewUrl is not { } input) return;
        var before = input.Text;
        var revision = AndroidStorage.SubscriptionImportRevision;
        HideAndroidSoftKeyboard();
        MainActivity.PendingQrScanCallback = (success, text) => Dispatcher.UIThread.Post(() =>
        {
            if (_advShellOverlay is not { IsVisible: true } || _advShellSelectedTab != AdvancedTab.Subscribe ||
                !ReferenceEquals(_subsNewUrl, input) || _editing != null || input.Text != before ||
                revision != AndroidStorage.SubscriptionImportRevision) return;
            if (success || text == "cancelled") ClearCameraDenial();
            if (!success)
            {
                if (text != "cancelled") ShowMenuFeedback(ScanFailure(text));
                return;
            }
            var url = text?.Trim();
            if (!AndroidSubscriptionRefresh.IsSubscriptionUrl(url))
            {
                ShowMenuFeedback(CoreStrings.AndroidScanUrlOnly);
                return;
            }
            // This scanner belongs to the add form. It must not select a source or start a connection.
            input.Text = url;
            input.BringIntoView();
        });
        activity.RequestQrCodeScan(subscriptionOnly: true);
    }

    private async void OnSubsAddClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_subsNewUrl is null || _editing != null) return;
        var url = (_subsNewUrl.Text ?? string.Empty).Trim();
        if (!AndroidSubscriptionRefresh.IsSubscriptionUrl(url))
        {
            if (_subsNewError != null) ShowSubscriptionError(_subsNewError, CoreStrings.AndroidInvalidSubscriptionUrl, _subsAddBtn);
            return;
        }

        var name = (_subsNewName?.Text ?? string.Empty).Trim();
        var input = new AndroidQuickAdd(url, []);
        AndroidQuickAdd.Error? error = null;
        SubscriptionEntry? entry = null;
        if (!SaveSubscriptionEdits(feeds =>
        {
            error = input.AddTo(feeds, out entry);
            if (error != null || entry == null) return false;
            entry.Name = name.Length != 0 && !name.Contains("://", StringComparison.Ordinal)
                ? name : AndroidSubscriptionRefresh.SubscriptionHost(url) ?? CoreStrings.SmpKindSubscription;
            return true;
        }, () => error.HasValue ? QuickAddMessage(error.Value) : CoreStrings.AndroidProfileSaveFailed) || entry == null) return;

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
            ReloadSubscriptions();
            if (!rejected) _failedRefreshes.Remove(new FeedToken(refreshed.Id, refreshed.Url, revision));
            _cachedServers = AndroidStorage.GetServers();
            UpdateServerListView();
            if (_srvCurrentSub is { } open && AndroidSubscriptionRefresh.AppliesTo(open, refreshed, rejected))
            {
                StopServersTabBackgroundWork();
                _srvCurrentSub = _subs.Find(s => s.Id == open.Id && s.Url == open.Url);
                RebuildServerList();
            }
            // Single and bulk page refreshes redraw once in their completion handlers.
            if (selectingCommand != null) RebuildSubsList();
        }, candidate => _subs.Find(feed => feed.Id == candidate.Id && feed.Url == candidate.Url)?.LastRefreshedAt);
    }

    private async Task<int> RefreshListedSourceAsync(SubscriptionEntry sub, FeedToken token)
    {
        int count;
        try { count = await RefreshStoredSubscriptionAsync(sub, null, token.Revision); }
        catch (Exception) { count = 0; } // Raw fetch errors can include the subscription link.
        if (!token.Present(_subs, AndroidStorage.SubscriptionImportRevision)) return 0;
        if (count > 0) _failedRefreshes.Remove(token);
        else _failedRefreshes.Add(token);
        return count;
    }

    private async Task<bool> RefreshOneAsync(SubscriptionEntry sub)
    {
        if (sub is null || string.IsNullOrWhiteSpace(sub.Url) || _editing?.Matches(sub) == true) return false;
        ResetSubscriptionDraftsIfImported();
        var token = TokenFor(sub);
        if (!token.Present(_subs, _subscribeRevision) || !_refreshing.Add(token)) return false;
        RebuildSubsList();
        try
        {
            return await RefreshListedSourceAsync(sub, token) > 0;
        }
        finally
        {
            _refreshing.Remove(token);
            RebuildSubsList();
            UpdateConfigSummary();
        }
    }

    private async void OnSubsRefreshAllClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var enabled = AndroidSubscriptionRefresh.BulkRefreshTargets(_subs, _editing != null)
            .Select(s => (Source: s, Token: TokenFor(s))).ToList();
        if (enabled.Count == 0 || enabled.Any(row => _refreshing.Contains(row.Token))) return;

        foreach (var row in enabled) _refreshing.Add(row.Token);
        RebuildSubsList();
        ShowSubsRefreshAllStatus(Localization.SubsRefreshing);
        try
        {
            var results = await Task.WhenAll(enabled.Select(row => RefreshListedSourceAsync(row.Source, row.Token)));
            var revision = AndroidStorage.SubscriptionImportRevision;
            if (enabled.All(row => row.Token.Present(_subs, revision)))
            {
                var updated = results.Count(n => n > 0);
                ShowSubsRefreshAllStatus(updated == enabled.Count
                    ? string.Format(Localization.SubsRefreshAllDone, results.Sum())
                    : CoreStrings.AndroidSubscriptionRefreshIncomplete(updated, enabled.Count));
            }
        }
        finally
        {
            foreach (var row in enabled) _refreshing.Remove(row.Token);
            RebuildSubsList();
            UpdateConfigSummary();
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
        if (_subsQrButton is not null)
        {
            ToolTip.SetTip(_subsQrButton, CoreStrings.AndroidQrForSubscription);
            AutomationProperties.SetName(_subsQrButton, CoreStrings.AndroidQrForSubscription);
        }
        if (_subsSectionLabel is not null) _subsSectionLabel.Text = Localization.SubscriptionsSection;
        if (_subsRefreshAllBtn is not null) _subsRefreshAllBtn.Content = Localization.AdvSubscribeRefreshAll;
        if (_subsAddBtn is not null) _subsAddBtn.Content = IconText(UiIcons.Plus, Localization.AddSubscription, 14);
        if (_subsNewName is not null)
        {
            _subsNewName.PlaceholderText = CoreStrings.AndroidSubscribeNameHint;
            AutomationProperties.SetName(_subsNewName, CoreStrings.AndroidSubscribeNameHint);
        }
        if (_subsNewUrl is not null) AutomationProperties.SetName(_subsNewUrl, Localization.AdvSubscribeUrlLabel);
        if (_subsNewUrl is not null) _subsNewUrl.PlaceholderText = Localization.AdvSubscribeUrlLabel;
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
        if (_subsAggTestAllBtn is not null)
        {
            _subsAggTestAllBtn.Content = _subsAggTestAllCts is null ? Localization.AdvServersTestAll : CoreStrings.AndroidStopProbe;
            ToolTip.SetTip(_subsAggTestAllBtn, CoreStrings.AndroidProbesOnly);
        }

        if (_subsListStack is not null) RebuildSubsList();
    }
}

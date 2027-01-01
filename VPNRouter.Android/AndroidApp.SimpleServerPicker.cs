using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using VPNRouter.App.ViewModels.Internals;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.UI.Controls;
using Button = Avalonia.Controls.Button;
using Strings = VPNRouter.Core.Localization.Strings;
using ToggleButton = Avalonia.Controls.Primitives.ToggleButton;

namespace VPNRouter.Android;

public partial class AndroidApp
{
    private const double HomePickerTouchTarget = 48;

    private ToggleButton? _homeSearchToggle;
    private IconLabel? _homeSearchToggleLabel;
    private StackPanel? _homeSearchPanel;
    private TextBox? _homeServerSearch;
    private Button? _homeClearSearch;
    private TextBlock? _homeSearchLabel;
    private TextBlock? _homePickerSelection;
    private AndroidServerPickerList? _homeServerList;
    private TextBlock? _homeServerCount;
    private TextBlock? _homePickerEmptyState;
    private Button? _homeManageSubscriptions;
    private Dictionary<string, AndroidStorage.ServerTestResultDto> _homeProbeResults = new(StringComparer.OrdinalIgnoreCase);

    private StackPanel BuildHomeServerPicker()
    {
        _homePickerSelection = PickerText(string.Empty, 9, "TextSecondaryBrush", strong: true);
        _homePickerSelection.TextTrimming = TextTrimming.PrefixCharacterEllipsis;
        _homeSearchToggleLabel = IconText(UiIcons.Search, string.Empty, 14);
        _homeSearchToggleLabel.TextBlock.BindToken(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        _homeSearchToggleLabel.IconView.BindToken(IconView.ForegroundProperty, "TextSecondaryBrush");
        _homeSearchToggle = new ToggleButton
        {
            Content = _homeSearchToggleLabel,
            MinHeight = HomePickerTouchTarget,
            Padding = new Thickness(8, 4),
            FontSize = UiScale.Fs(9),
        };
        _homeSearchToggle.Classes.Add("home-picker-search");
        Grid.SetColumn(_homeSearchToggle, 1);
        _homeSearchLabel = PickerText(string.Empty, 9, "TextSecondaryBrush", strong: true);
        _homeClearSearch = HomeGhostButton(string.Empty);
        _homeClearSearch.IsVisible = false;
        _homeClearSearch.Content = IconContent(UiIcons.X, 18);
        _homeClearSearch.Click += (_, _) =>
        {
            _homeServerSearch!.Text = string.Empty;
            _homeServerSearch.Focus();
        };
        _homeServerSearch = new TextBox
        {
            MinHeight = HomePickerTouchTarget, FontSize = UiScale.Fs(10),
            VerticalContentAlignment = VerticalAlignment.Center, InnerRightContent = _homeClearSearch
        };
        _homeServerSearch.TextChanged += (_, _) => RebuildHomeServerList();
        _homeSearchPanel = new StackPanel { IsVisible = false, Spacing = 6, Children = { _homeSearchLabel, _homeServerSearch } };
        _homeSearchToggle.Click += (_, _) =>
        {
            _homeSearchPanel.IsVisible = _homeSearchToggle.IsChecked == true;
            if (_homeSearchPanel.IsVisible) _homeServerSearch.Focus();
            else _homeServerSearch.Text = string.Empty;
        };

        _homeServerList = new AndroidServerPickerList(320,
            row => BuildHomePickerRow(row.Choice, row.IsSelected));
        _homeServerCount = HomeText(string.Empty, 9, "TextMutedBrush");
        _homePickerEmptyState = HomeText(string.Empty, 9, "WarningFgBrush");
        AutomationProperties.SetLiveSetting(_homeServerCount, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_homePickerEmptyState, AutomationLiveSetting.Polite);
        _homeManageSubscriptions = HomeGhostButton(string.Empty);
        _homeManageSubscriptions.MinHeight = HomePickerTouchTarget;
        _homeManageSubscriptions.HorizontalAlignment = HorizontalAlignment.Left;
        _homeManageSubscriptions.Click += (_, _) =>
        {
            CloseHomeServerPicker();
            OpenAdvancedShell(AdvancedTab.Subscribe);
        };
        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 6,
            Children = { _homePickerSelection, _homeSearchToggle },
        };
        return new StackPanel
        {
            IsVisible = false,
            Margin = new Thickness(12, 8, 12, 10),
            Spacing = 8,
            Children = { header, _homeSearchPanel, _homeServerList, _homePickerEmptyState,
                _homeServerCount, _homeManageSubscriptions },
        };
    }

    private void RefreshHomePickerStrings()
    {
        _homeSearchToggleLabel!.Text = Strings.SmpSearchServers;
        AutomationProperties.SetName(_homeSearchToggle!, Strings.SmpSearchServers);
        _homeSearchLabel!.Text = Strings.SmpSearchLabel;
        _homeServerSearch!.PlaceholderText = Strings.SmpSearchHint;
        AutomationProperties.SetName(_homeServerSearch, Strings.SmpSearchLabel);
        AutomationProperties.SetName(_homeClearSearch!, Strings.SmpClearSearch);
        _homeManageSubscriptions!.Content = Strings.AndroidHomeManageSubscriptions;
    }

    private void RebuildHomeServerList()
    {
        if (_homeSources is not { } sources) return;
        _homeSearchToggle!.IsVisible = sources.Rows.Count > 0;
        _homeSearchPanel!.IsVisible = _homePickerOpen && _homeSearchToggle.IsVisible && _homeSearchToggle.IsChecked == true;
        var query = _homeSearchPanel.IsVisible ? _homeServerSearch!.Text?.Trim() ?? string.Empty : string.Empty;
        var filtering = query.Length > 0;
        _homeClearSearch!.IsVisible = _homeSearchPanel.IsVisible && _homeServerSearch!.Text is { Length: > 0 };
        if (filtering) CancelAutoPick(home: true);
        RefreshAutoPickRow(_homeAutoPick, home: true, !filtering && _homeSourceButton?.IsVisible == true &&
            sources.Rows.Any(choice => SubscriptionServerPreference.CanAutoSelect(choice.Row)));
        if (!_homePickerOpen) return;

        var selected = sources.Selected?.Row;
        var auto = sources.AutoPickSelected;
        _homePickerSelection!.IsVisible = !auto;
        _homePickerSelection.Text = selected is null ? string.Empty : AndroidStorage.GetAutoSelectBestServer()
            ? ServerDisplayName(selected)
            : $"{Strings.SmpPinnedServer} · {ServerDisplayName(selected)}";
        ToolTip.SetTip(_homePickerSelection, _homePickerSelection.Text);
        var empty = sources.Rows.Count == 0;
        _homePickerEmptyState!.IsVisible = empty && sources.HasOnlyHops;
        _homePickerEmptyState.Text = Strings.SmpTurnRelayOnlyHops;
        _homeServerCount!.IsVisible = filtering || (empty && !sources.HasOnlyHops);
        IReadOnlyList<AndroidSubscriptionRefresh.FeedRow> rows = filtering
            ? sources.Rows.Where(choice => HomeServerMatches(choice, query)).ToArray()
            : sources.Rows;
        _homeServerCount.Text = filtering
            ? rows.Count == 0 ? Strings.SmpNoMatchingServers : Strings.SmpKindServers(rows.Count)
            : empty ? Strings.SmpEmptySubTitle : string.Empty;
        _homeServerList!.SetRows(rows, selected, auto);
    }

    private static bool HomeServerMatches(AndroidSubscriptionRefresh.FeedRow choice, string query) =>
        ServerDisplayName(choice.Row).Contains(query, StringComparison.OrdinalIgnoreCase) ||
        ServerCountryFlags.MatchesCountry(HomeServerCountry(choice.Row), query) ||
        (HomeServerHasTurnRelayHop(choice) && ("turnrelay".Contains(query, StringComparison.OrdinalIgnoreCase) ||
            Strings.SmpTurnRelayBadge.Contains(query, StringComparison.OrdinalIgnoreCase)));

    private static string HomeServerCountry(VlessServerEntry server) =>
        ServerCountryFlags.Code(server.Name) is { Length: > 0 } country ? country :
        BundledServerIpCountry.Code(server.Server);

    private static bool HomeServerHasTurnRelayHop(AndroidSubscriptionRefresh.FeedRow choice) =>
        !string.IsNullOrWhiteSpace(choice.Row.DetourVia) && choice.Feed.Servers?.Any(hop =>
            hop is { IsTurnRelay: true } && string.Equals(hop.OutboundId, choice.Row.DetourVia, StringComparison.OrdinalIgnoreCase)) == true;

    private Button BuildHomePickerRow(AndroidSubscriptionRefresh.FeedRow choice, bool isSelected)
    {
        var server = choice.Row;
        var radio = BuildHomePickerRadio(isSelected);
        var countryCode = HomeServerCountry(server);
        var flag = ServerCountryFlags.Flag(countryCode);
        var endpoint = server.Port > 0 ? $"{server.Server}:{server.Port}" : server.Server;
        var subtitle = countryCode.Length > 0 ? $"{ServerCountryFlags.CountryName(countryCode)} · {endpoint}" : endpoint;
        var location = PickerText(subtitle, 9, "TextMutedBrush");
        var name = PickerText(ServerDisplayName(server), 10, "TextPrimaryBrush", strong: true);
        name.TextTrimming = TextTrimming.PrefixCharacterEllipsis;
        var detail = new WrapPanel { ItemSpacing = 6, LineSpacing = 2, Children = { location } };
        if (HomeServerHasTurnRelayHop(choice))
            detail.Children.Add(new Border
            {
                Padding = new Thickness(6, 1),
                Child = HomeText(Strings.SmpTurnRelayBadge, 8, "PillNeutralFgBrush"),
            }.BindToken(Border.BackgroundProperty, "PillNeutralBgBrush").BindToken(Border.CornerRadiusProperty, "RadiusPill"));
        var title = new StackPanel { Spacing = 2, Children = { name, detail }, VerticalAlignment = VerticalAlignment.Center };
        var emblem = new Grid
        {
            Width = UiScale.Ic(24), Height = UiScale.Ic(18), VerticalAlignment = VerticalAlignment.Center,
            Children = { flag is null ? HomePickerDisc(ProtocolGroups.Of(server), 18) : new Image { Source = flag, Stretch = Stretch.Uniform } },
        };
        var key = AndroidStorage.BuildServerKey(server);
        _homeProbeResults.TryGetValue(key, out var result);
        var probe = BuildProbeBadge(result, _srvTestingKeys.Contains(key) || _subsAggTestingKeys.Contains(key),
            compact: true, out var probeName);
        Grid.SetColumn(emblem, 1);
        Grid.SetColumn(title, 2);
        Grid.SetColumn(probe, 3);
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"),
            ColumnSpacing = 6,
            Children = { radio, emblem, title, probe },
        };
        var button = HomeButton(grid, isSelected ? "AccentBgMutedBrush" : null);
        button.Classes.Add("home-row");
        button.MinHeight = HomePickerTouchTarget;
        button.Padding = new Thickness(8, 5);
        button.BindToken(Button.CornerRadiusProperty, "RadiusMd");
        if (isSelected)
        {
            button.Classes.Add("home-picker-selected");
            button.BorderThickness = new Thickness(1);
            button.BindToken(Button.BorderBrushProperty, "AccentBorderBrush");
        }
        AutomationProperties.SetName(button, isSelected
            ? $"{name.Text} · {subtitle} · {Strings.SmpPickerRowSelected} · {probeName}"
            : $"{name.Text} · {subtitle} · {probeName}");
        button.Click += (_, _) =>
        {
            if (!ApplyServerSelection(choice.Feed, server)) return;
            CloseHomeServerPicker();
            _homeSourceButton?.Focus();
        };
        return button;
    }

    private static Grid BuildHomePickerRadio(bool isSelected)
    {
        var marker = new Grid { Width = UiScale.Ic(13), Height = UiScale.Ic(13), VerticalAlignment = VerticalAlignment.Center };
        var foreground = isSelected ? "SuccessFgBrush" : "TextMutedBrush";
        marker.Children.Add(new IconView(UiIcons.Circle, UiScale.Ic(13)).BindToken(IconView.ForegroundProperty, foreground));
        if (isSelected)
            marker.Children.Add(new Ellipse
            {
                Width = UiScale.Ic(5.4), Height = UiScale.Ic(5.4),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            }.BindToken(Shape.FillProperty, foreground));
        return marker;
    }

    private static Border HomePickerDisc(ProtocolGroup group, double size)
    {
        var prefix = ProtocolGroups.TokenPrefix(group);
        return new Border
        {
            Width = UiScale.Ic(size), Height = UiScale.Ic(size), CornerRadius = new CornerRadius(UiScale.Ic(size / 2)),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = new IconView(ProtocolGroups.Icon(group), UiScale.Ic(12)).BindToken(IconView.ForegroundProperty, prefix + "FgBrush"),
        }.BindToken(Border.BackgroundProperty, prefix + "BgBrush");
    }

    private static Border BuildProbeBadge(AndroidStorage.ServerTestResultDto? result, bool testing,
        bool compact, out string description)
    {
        var status = testing || result is null ? ServerProbeStatus.Unknown : (ServerProbeStatus)result.Status;
        var display = testing ? "…" : Strings.ProbeLabel(status, result?.LatencyMs ?? 0, result?.Error);
        description = testing ? Strings.AndroidProbeRunning : Strings.ProbeExplanation(status, result?.LatencyMs ?? 0, result?.Error);
        (string? Background, string Foreground) appearance = status switch
        {
            ServerProbeStatus.Ok => ("SuccessBgBrush", "PillFastFgBrush"),
            ServerProbeStatus.Slow or ServerProbeStatus.Implausible => ("WarningBgBrush", "PillSlowFgBrush"),
            ServerProbeStatus.Unreachable or ServerProbeStatus.Timeout or ServerProbeStatus.TlsFailed => ("DangerBgBrush", "PillDangerFgBrush"),
            _ => (null, "PillNeutralFgBrush"),
        };
        if (status is ServerProbeStatus.Ok or ServerProbeStatus.Slow && result?.Error == TcpTlsProbe.UdpNoReplyNote)
            appearance = ("WarningBgBrush", "PillSlowFgBrush");
        var text = PickerText(display, compact ? 9 : 10, appearance.Foreground, strong: true);
        text.FontFamily = new FontFamily("monospace");
        text.TextAlignment = TextAlignment.Center;
        var badge = new Border
        {
            MinWidth = compact ? (appearance.Background is null ? 0 : 42) : 54,
            Padding = appearance.Background is null ? new Thickness(2, 1) : new Thickness(6, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = text,
        }.BindToken(Border.CornerRadiusProperty, "RadiusPill");
        if (appearance.Background is { } background) badge.BindToken(Border.BackgroundProperty, background);
        ToolTip.SetTip(badge, description);
        AutomationProperties.SetName(badge, description);
        return badge;
    }

    private static TextBlock PickerText(string text, double size, string token, bool strong = false)
    {
        var label = HomeText(text, size, token, strong);
        label.TextWrapping = TextWrapping.NoWrap;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        return label;
    }
}

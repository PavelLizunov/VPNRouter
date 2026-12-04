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
    private const double HomePickerTouchTarget = 44;

    private ToggleButton? _homeSearchToggle;
    private IconLabel? _homeSearchToggleLabel;
    private StackPanel? _homeSearchPanel;
    private TextBox? _homeServerSearch;
    private TextBlock? _homeSearchLabel;
    private TextBlock? _homePickerSelection;
    private StackPanel? _homeServerGroups;
    private TextBlock? _homeServerCount;
    private TextBlock? _homePickerEmptyState;
    private Button? _homeManageSubscriptions;
    private Dictionary<string, AndroidStorage.ServerTestResultDto> _homeProbeResults = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ProtocolGroup, bool> _homeGroupExpansion = [];

    private StackPanel BuildHomeServerPicker()
    {
        _homePickerSelection = PickerText(string.Empty, 9, "TextSecondaryBrush", strong: true);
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
        _homeServerSearch = new TextBox { MinHeight = HomePickerTouchTarget, FontSize = UiScale.Fs(10) };
        _homeServerSearch.TextChanged += (_, _) => RebuildHomeServerGroups();
        _homeSearchPanel = new StackPanel { IsVisible = false, Spacing = 6, Children = { _homeSearchLabel, _homeServerSearch } };
        _homeSearchToggle.Click += (_, _) =>
        {
            _homeSearchPanel.IsVisible = _homeSearchToggle.IsChecked == true;
            if (_homeSearchPanel.IsVisible) _homeServerSearch.Focus();
            else _homeServerSearch.Text = string.Empty;
        };

        _homeServerGroups = new StackPanel { Spacing = 4 };
        var autoPick = _homeAutoPick = BuildAutoPickRow(home: true);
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
            Children = { header, _homeSearchPanel, autoPick.Button, _homeServerGroups, _homePickerEmptyState,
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
        _homeManageSubscriptions!.Content = Strings.AndroidHomeManageSubscriptions;
    }

    private void RebuildHomeServerGroups()
    {
        if (!_homePickerOpen || _homeSources is not { } sources) return;
        var selected = sources.Selected?.Row;
        var auto = CurrentAutoPickResult() != null;
        _homePickerSelection!.IsVisible = !auto;
        _homePickerSelection.Text = selected is null ? string.Empty : AndroidStorage.GetAutoSelectBestServer()
            ? ServerDisplayName(selected)
            : $"{ServerDisplayName(selected)} · {Strings.SmpPinnedServer}";
        ToolTip.SetTip(_homePickerSelection, _homePickerSelection.Text);
        _homeSearchToggle!.IsVisible = sources.Rows.Count > 0;
        _homeSearchPanel!.IsVisible = _homeSearchToggle.IsVisible && _homeSearchToggle.IsChecked == true;
        var query = _homeSearchPanel.IsVisible ? _homeServerSearch!.Text?.Trim() ?? string.Empty : string.Empty;
        var filtering = query.Length > 0;
        if (filtering) CancelAutoPick(home: true);
        RefreshAutoPickRow(_homeAutoPick, home: true, !filtering &&
            sources.Rows.Any(choice => SubscriptionServerPreference.CanAutoSelect(choice.Row)));
        _homeServerGroups!.Children.Clear();
        var empty = sources.Rows.Count == 0;
        _homePickerEmptyState!.IsVisible = empty && sources.HasOnlyHops;
        _homePickerEmptyState.Text = Strings.SmpTurnRelayOnlyHops;
        _homeServerCount!.IsVisible = filtering || (empty && !sources.HasOnlyHops);
        _homeServerCount.Text = empty ? Strings.SmpEmptySubTitle : string.Empty;

        if (filtering)
        {
            var matches = sources.Rows.Where(choice => HomeServerMatches(choice, query))
                .OrderByDescending(choice => ReferenceEquals(choice.Row, selected)).ToArray();
            var results = new StackPanel();
            foreach (var choice in matches) results.Children.Add(BuildHomePickerRow(choice, selected));
            _homeServerGroups.Children.Add(results);
            _homeServerCount.Text = matches.Length == 0 ? Strings.SmpNoMatchingServers : Strings.SmpKindServers(matches.Length);
            return;
        }

        var groups = ProtocolGroups.Group(sources.Rows, choice => choice.Row);
        var defaultGroup = selected is null ? groups.FirstOrDefault()?.Key : ProtocolGroups.Of(selected);
        foreach (var group in groups)
        {
            var expanded = _homeGroupExpansion.TryGetValue(group.Key, out var requested) ? requested :
                sources.Rows.Count <= ProtocolGroups.ExpandedListLimit || group.Key == defaultGroup;
            var groupName = ProtocolGroups.Name(group.Key);
            var protocols = ProtocolGroups.Describe(group.Key, group.Select(choice => choice.Row));
            var label = PickerText(protocols, 9, "TextMutedBrush");
            Grid.SetColumn(label, 1);
            var labels = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 6,
                Children = { PickerText(groupName, 9, "TextSecondaryBrush", strong: true), label },
            };
            var disc = HomePickerDisc(group.Key, 22);
            Grid.SetColumn(labels, 1);
            var category = HomeButton(new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8,
                Children = { disc, labels },
            });
            category.Classes.Add("home-row");
            category.MinHeight = HomePickerTouchTarget;
            category.Padding = new Thickness(6, 4);
            var arrow = IconContent(UiIcons.ChevronDown, 14).BindToken(IconView.ForegroundProperty, "AccentFgBrush");
            var disclosure = HomeButton(arrow);
            disclosure.Classes.Add("home-row");
            disclosure.Width = disclosure.MinHeight = HomePickerTouchTarget;
            disclosure.Padding = default;
            Grid.SetColumn(disclosure, 1);
            var header = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 2,
                Children = { category, disclosure },
            };
            var items = new StackPanel { Margin = new Thickness(4, 0, 0, 2) };

            void RefreshDisclosure()
            {
                items.IsVisible = expanded;
                SetDisclosureChevron(arrow, expanded);
                var action = $"{groupName} · {(expanded ? Strings.SmpCollapseCategory : Strings.SmpExpandCategory)}";
                AutomationProperties.SetName(category, action);
                AutomationProperties.SetName(disclosure, action);
                if (expanded && items.Children.Count == 0)
                    foreach (var choice in group.OrderByDescending(choice => ReferenceEquals(choice.Row, selected)))
                        items.Children.Add(BuildHomePickerRow(choice, auto ? null : selected));
            }

            void ToggleGroup()
            {
                expanded = !expanded;
                _homeGroupExpansion[group.Key] = expanded;
                RefreshDisclosure();
            }

            category.Click += (_, _) => ToggleGroup();
            disclosure.Click += (_, _) => ToggleGroup();
            RefreshDisclosure();
            _homeServerGroups.Children.Add(new StackPanel { Spacing = 4, Children = { header, items } });
        }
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

    private Button BuildHomePickerRow(AndroidSubscriptionRefresh.FeedRow choice, VlessServerEntry? selected)
    {
        var server = choice.Row;
        var isSelected = ReferenceEquals(server, selected);
        var radio = BuildHomePickerRadio(isSelected);
        var countryCode = HomeServerCountry(server);
        var flag = ServerCountryFlags.Flag(countryCode);
        var endpoint = server.Port > 0 ? $"{server.Server}:{server.Port}" : server.Server;
        var subtitle = countryCode.Length > 0 ? $"{ServerCountryFlags.CountryName(countryCode)} · {endpoint}" : endpoint;
        var location = PickerText(subtitle, 9, "TextMutedBrush");
        var name = PickerText(ServerDisplayName(server), 10, "TextPrimaryBrush", strong: true);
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
        var probe = BuildHomePickerProbe(server);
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
            ? $"{name.Text} · {subtitle} · {Strings.SmpPickerRowSelected}"
            : $"{name.Text} · {subtitle}");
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

    private Border BuildHomePickerProbe(VlessServerEntry server)
    {
        var key = AndroidStorage.BuildServerKey(server);
        _homeProbeResults.TryGetValue(key, out var result);
        var testing = _srvTestingKeys.Contains(key);
        var (display, _) = ResolveLatencyDisplay(result, testing);
        var status = testing || result is null ? ServerProbeStatus.Unknown : (ServerProbeStatus)result.Status;
        (string? Background, string Foreground) appearance = status switch
        {
            ServerProbeStatus.Ok => ("SuccessBgBrush", "PillFastFgBrush"),
            ServerProbeStatus.Slow or ServerProbeStatus.Implausible => ("WarningBgBrush", "PillSlowFgBrush"),
            ServerProbeStatus.Unreachable or ServerProbeStatus.Timeout or ServerProbeStatus.TlsFailed => ("DangerBgBrush", "PillDangerFgBrush"),
            _ => (null, "PillNeutralFgBrush"),
        };
        if (!testing && result?.Error == TcpTlsProbe.UdpNoReplyNote)
        {
            display = "UDP ?";
            appearance = ("WarningBgBrush", "PillSlowFgBrush");
        }
        var text = PickerText(display, 8, appearance.Foreground, strong: true);
        text.FontFamily = new FontFamily("monospace");
        text.TextAlignment = TextAlignment.Center;
        var badge = new Border
        {
            MinWidth = appearance.Background is null ? 0 : 42,
            Padding = appearance.Background is null ? new Thickness(2, 1) : new Thickness(7, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = text,
        }.BindToken(Border.CornerRadiusProperty, "RadiusPill");
        if (appearance.Background is { } background) badge.BindToken(Border.BackgroundProperty, background);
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

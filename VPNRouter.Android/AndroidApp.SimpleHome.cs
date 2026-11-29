using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.UI.Controls;
using Button = Avalonia.Controls.Button;
using RadioButton = Avalonia.Controls.RadioButton;
using Orientation = Avalonia.Layout.Orientation;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Android;

public partial class AndroidApp
{
    private Button? _homeSourceButton;
    private Border? _homeSourceIcon;
    private IconView? _homeSourceGlyph;
    private IconView? _homeSourceChevron;
    private TextBlock? _homeSourceKind;
    private TextBlock? _homeSourceName;
    private TextBlock? _homeSourceAction;
    private StackPanel? _homePicker;
    private StackPanel? _homeServerGroups;
    private TextBox? _homeServerSearch;
    private TextBlock? _homeServerCount;
    private Button? _homeManageSubscriptions;
    private AndroidSimpleHomeSources? _homeSources;
    private bool _homePickerOpen;
    private RadioButton? _homeApps;
    private RadioButton? _homeAll;
    private TextBlock? _homeRoutingLabel;
    private TextBlock? _homeRoutingHint;
    private TextBlock? _homeRoutingSummary;
    private Button? _homeAppRules;

    private Border BuildHomeConnectionCard()
    {
        _homeSourceKind = HomeText(string.Empty, 8, "TextMutedBrush");
        _homeSourceName = HomeText(string.Empty, 11, "TextPrimaryBrush", strong: true);
        _homeSourceName.MaxLines = 2;
        _homeSourceName.TextTrimming = TextTrimming.CharacterEllipsis;
        _homeSourceGlyph = IconContent(UiIcons.Flag, 16);
        _homeSourceIcon = new Border
        {
            Width = 30,
            Height = 30,
            VerticalAlignment = VerticalAlignment.Center,
            Child = _homeSourceGlyph,
        };
        _homeSourceAction = HomeText(string.Empty, 9, "AccentFgBrush", strong: true);
        _homeSourceAction.TextAlignment = TextAlignment.Right;
        _homeSourceAction.MaxWidth = UiScale.Ic(105);
        _homeSourceChevron = IconContent(UiIcons.ChevronDown, 14);
        _homeSourceChevron.BindToken(IconView.ForegroundProperty, "AccentFgBrush");
        var labels = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { _homeSourceKind, _homeSourceName },
        };
        var action = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { _homeSourceAction, _homeSourceChevron },
        };
        var header = HomeRowGrid(_homeSourceIcon, labels, action);
        header.ColumnSpacing = 10;
        _homeSourceButton = HomeButton(header);
        _homeSourceButton.Classes.Add("home-row");
        _homeSourceButton.Margin = new Thickness(4, 2);
        _homeSourceButton.Padding = new Thickness(8, 6);
        _homeSourceButton.BindToken(Button.CornerRadiusProperty, "RadiusLg");
        AutomationProperties.SetAutomationId(_homeSourceButton, "Simple.ShowServers");
        _homeSourceButton.Click += OnHomeSourceClicked;

        _homeServerSearch = new TextBox { MinHeight = 48, FontSize = UiScale.Fs(11) };
        _homeServerSearch.TextChanged += (_, _) => RebuildHomeServerGroups();
        _homeServerCount = HomeText(string.Empty, 10, "TextSecondaryBrush");
        _homeServerGroups = new StackPanel { Spacing = 4 };
        _homeManageSubscriptions = HomeButton(HomeText(string.Empty, 10, "AccentFgBrush", strong: true));
        _homeManageSubscriptions.Click += (_, _) =>
        {
            CloseHomeServerPicker();
            OpenAdvancedShell(AdvancedTab.Subscribe);
        };
        _homePicker = new StackPanel
        {
            IsVisible = false,
            Margin = new Thickness(12, 2, 12, 8),
            Spacing = 6,
            Children = { _homeServerSearch, _homeServerCount, _homeServerGroups, _homeManageSubscriptions },
        };
        var pickerDivider = HomeDivider();
        pickerDivider.Bind(Visual.IsVisibleProperty, _homePicker.GetObservable(Visual.IsVisibleProperty));
        var divider = HomeDivider();
        divider.Bind(Visual.IsVisibleProperty, _homeSourceButton.GetObservable(Visual.IsVisibleProperty));
        return HomeCard(new StackPanel
        {
            Children = { _homeSourceButton, pickerDivider, _homePicker, divider, BuildHomeRouting() },
        }, "SurfaceBaseBrush");
    }

    private void OnHomeSourceClicked(object? sender, RoutedEventArgs e)
    {
        if (_homeSources is not { } sources) return;
        if (sources.Rows.Count == 0 && !sources.HasRefreshableSubscriptions)
        {
            OpenServersFromHome(sources.Mode == "custom");
            return;
        }

        if (CloseHomeServerPicker()) return;
        _homePickerOpen = true;
        _homePicker!.IsVisible = true;
        RebuildHomeServerGroups();
        RefreshHomeSourceAction();
    }

    private void OpenServersFromHome(bool custom = false)
    {
        _srvCurrentSub = null;
        SetServersSubTab(custom ? "custom" : "servers");
        OpenAdvancedShell(AdvancedTab.Servers);
    }

    private bool CloseHomeServerPicker()
    {
        if (!_homePickerOpen) return false;
        _homePickerOpen = false;
        _homePicker!.IsVisible = false;
        _homeServerSearch!.Text = string.Empty;
        _homeServerGroups!.Children.Clear();
        RefreshHomeSourceAction();
        return true;
    }

    private void RefreshHomeSourceAction()
    {
        if (_homeSourceAction is null || _homeSources is not { } sources) return;
        var showsPicker = sources.Rows.Count > 0 || sources.HasRefreshableSubscriptions;
        _homeSourceAction.Text = !showsPicker ? Strings.SmpConfigRowChange :
            _homePickerOpen ? Strings.SmpCollapseCategory : Strings.SmpExpandCategory;
        _homeSourceChevron!.Icon = showsPicker ? UiIcons.ChevronDown : UiIcons.ChevronRight;
        SetDisclosureChevron(_homeSourceChevron, showsPicker && _homePickerOpen);
        AutomationProperties.SetName(_homeSourceButton!, string.Join(" · ",
            _homeSourceKind!.Text, _homeSourceName!.Text, _homeSourceAction.Text));
    }

    private void RebuildHomeServerGroups()
    {
        if (!_homePickerOpen || _homeSources is not { } sources) return;
        var query = _homeServerSearch!.Text?.Trim() ?? string.Empty;
        var rows = sources.Rows.Where(row => query.Length == 0 ||
            ServerDisplayName(row.Row).Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        _homeServerSearch.IsVisible = sources.Rows.Count > 0;
        _homeServerCount!.Text = rows.Length > 0 ? Strings.SmpKindServers(rows.Length) :
            query.Length != 0 ? Strings.SmpNoMatchingServers :
            sources.HasOnlyHops ? Strings.SmpTurnRelayOnlyHops : Strings.SmpEmptySubTitle;
        _homeServerCount.IsVisible = query.Length != 0 || rows.Length == 0;
        _homeServerGroups!.Children.Clear();
        var groups = ProtocolGroups.Group(rows, row => row.Row);
        var selected = sources.Selected?.Row;
        var defaultGroup = selected == null ? groups.FirstOrDefault()?.Key : ProtocolGroups.Of(selected);

        foreach (var group in groups)
        {
            var items = new StackPanel();
            foreach (var choice in group.OrderByDescending(choice => ReferenceEquals(choice.Row, selected)))
            {
                var active = ReferenceEquals(choice.Row, selected);
                var name = HomeText(ServerDisplayName(choice.Row), 11, active ? "AccentFgBrush" : "TextPrimaryBrush", active);
                var source = HomeText(SubscriptionDisplayName(choice.Feed), 9, "TextMutedBrush");
                var check = IconContent(UiIcons.Check, 16);
                check.IsVisible = active;
                check.BindToken(IconView.ForegroundProperty, "AccentFgBrush");
                var content = HomeRowGrid(BuildProtocolDisc(group.Key),
                    new StackPanel { Spacing = 2, Children = { name, source } }, check);
                var button = HomeButton(content, active ? "AccentBgSubtleBrush" : null);
                AutomationProperties.SetName(button, active ?
                    $"{name.Text} · {source.Text} · {Strings.SmpCurrentServer}" : $"{name.Text} · {source.Text}");
                button.Click += (_, _) =>
                {
                    if (ApplyServerSelection(choice.Feed, choice.Row))
                    {
                        CloseHomeServerPicker();
                        _homeSourceButton?.Focus();
                    }
                };
                items.Children.Add(button);
            }

            var expanded = rows.Length <= ProtocolGroups.ExpandedListLimit || group.Key == defaultGroup || query.Length > 0;
            var groupName = ProtocolGroups.Name(group.Key);
            var expander = new Expander
            {
                Header = HomeText($"{groupName} · {ProtocolGroups.Describe(group.Key, group.Select(choice => choice.Row))}",
                    11, "TextPrimaryBrush", strong: true),
                Content = items,
                IsExpanded = expanded,
                MinHeight = 48,
                Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
            };
            AutomationProperties.SetName(expander, groupName);
            _homeServerGroups.Children.Add(expander);
        }
    }

    private static string ServerDisplayName(VlessServerEntry row) =>
        string.IsNullOrWhiteSpace(row.Name) ? row.Server ?? string.Empty : row.Name;

    private Control BuildHomeRouting()
    {
        _homeRoutingLabel = HomeText(Strings.SmpTunnelModeLabel, 9, "TextSecondaryBrush", strong: true);
        _homeRoutingHint = HomeText(string.Empty, 9, "TextMutedBrush");
        _homeRoutingHint.LineHeight = UiScale.Lh(14);
        _homeRoutingSummary = HomeText(string.Empty, 9, "TextMutedBrush");
        _homeApps = HomeSegment("SimpleRouting", "Simple.RouteApps");
        _homeAll = HomeSegment("SimpleRouting", "Simple.RouteAll");
        _homeApps.Click += (_, _) => SelectHomeRouting(split: true);
        _homeAll.Click += (_, _) => SelectHomeRouting(split: false);
        _homeAppRules = HomeGhostButton(Strings.SmpApplicationRules);
        _homeAppRules.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetAutomationId(_homeAppRules, "Simple.ConfigureApps");
        _homeAppRules.Click += (_, _) => ShowAppPicker();
        return new StackPanel
        {
            Margin = new Thickness(16, 14, 16, 8),
            Spacing = 8,
            Children = { _homeRoutingLabel, HomeSegments(_homeApps, _homeAll),
                _homeRoutingHint, _homeRoutingSummary, _homeAppRules },
        };
    }

    private void SelectHomeRouting(bool split)
    {
        if (!SetHomeRouting(split)) ShowMenuFeedback(Strings.AssistantApplyFailed);
    }

    private bool SetHomeRouting(bool split)
    {
        var saved = AndroidStorage.SetRoutingMode(split ? "split" : "full");
        UpdatePerAppSummary();
        return saved;
    }

    private void UpdatePerAppSummary()
    {
        var savedMode = AndroidStorage.GetPerAppMode();
        var active = AndroidStorage.GetActivePerAppPolicy();
        var packages = AndroidStorage.GetPerAppPackages();
        var policy = Strings.PerAppPolicySummary(active, savedMode, packages);
        if (_appPickerModeHint is not null)
            _appPickerModeHint.Text = _appPickerMode == savedMode ? policy : policy + "\n" + Localization.PerAppSaveModeHint;
        if (_homeApps == null || _homeAll == null) return;

        var split = PerAppFilterMode.IsSplit(savedMode);
        StyleHomeSegment(_homeApps, split);
        StyleHomeSegment(_homeAll, !split);
        _homeAppRules!.IsVisible = split;
        _homeRoutingHint!.Text = AndroidSimpleHomeState.RoutingHint(savedMode, packages.Count);
        _homeRoutingSummary!.Text = policy;
        _homeRoutingSummary.IsVisible = active is not null;
    }

    private void UpdateConfigSummary()
    {
        if (_homeSourceButton == null) return;
        var sources = _homeSources = AndroidStorage.ReadSimpleHomeSources();
        var hasConfig = HasSavedSimpleConfig();
        _homeSourceButton.IsVisible = hasConfig;
        var custom = sources.Mode == "custom";
        var subscription = sources.HasSubscription;
        _homeSourceKind!.Text = custom ? Strings.SmpKindCustom :
            subscription ? $"{Strings.SmpKindSubscription} · {Strings.SmpKindServers(sources.Rows.Count)}" :
            Strings.SmpKindServer;
        var customName = custom ? AndroidStorage.GetCustomConfigName() : null;
        _homeSourceName!.Text = sources.Server is { } server ? ServerDisplayName(server) :
            custom ? (customName is null or "" or "custom" ? Strings.SmpKindCustom : customName) :
            subscription ? (sources.HasOnlyHops ? Strings.SmpTurnRelayOnlyHopsTitle :
                sources.Rows.Count > 0 ? Strings.SmpSelectionUnavailableTitle : Strings.SmpEmptySubTitle) :
            Strings.SmpHeroAddConfigTitle;
        if (sources.Server is { } active)
        {
            var group = ProtocolGroups.Of(active);
            var prefix = ProtocolGroups.TokenPrefix(group);
            _homeSourceGlyph!.Icon = ProtocolGroups.Icon(group);
            _homeSourceGlyph.BindToken(IconView.ForegroundProperty, prefix + "FgBrush");
            _homeSourceIcon!.BindToken(Border.CornerRadiusProperty, "RadiusPill");
            _homeSourceIcon.BindToken(Border.BackgroundProperty, prefix + "BgBrush");
        }
        else
        {
            var dnstt = custom && CustomConfigInjector.HasDnsttSshRoute(AndroidStorage.GetCustomConfigJson());
            _homeSourceGlyph!.Icon = dnstt ? UiIcons.Link : UiIcons.Flag;
            _homeSourceGlyph.BindToken(IconView.ForegroundProperty, "AccentFgBrush");
            _homeSourceIcon!.BindToken(Border.CornerRadiusProperty, "RadiusSm");
            _homeSourceIcon.BindToken(Border.BackgroundProperty, "AccentBgSubtleBrush");
        }

        if (!hasConfig || (sources.Rows.Count == 0 && !sources.HasRefreshableSubscriptions))
            CloseHomeServerPicker();
        RefreshHomeSourceAction();
        RebuildHomeServerGroups();
        RefreshHomeAssistantEligibility(sources.CanUseAssistant);
        UpdatePerAppSummary();
        UpdateInputCardVisibility();
        RefreshHomeHero();
        RefreshHomeAutostartStatus();
        RefreshHomeConnectEnabled();
    }

    private void RefreshHomeConnectEnabled()
    {
        if (_ctaConnect != null && _inputCard != null)
            _ctaConnect.IsEnabled = !_inputCard.IsVisible || !string.IsNullOrWhiteSpace(_serverInput?.Text);
    }

    private Control BuildHomeSecondaryRows()
    {
        _autostartCardTitleText = HomeText(Localization.SmpAutostartCardTitle, 11, "TextPrimaryBrush", strong: true);
        _autostartCardSubText = HomeText(Strings.AndroidHomeAutostartUnknown, 9, "TextMutedBrush");
        var startup = HomeNavigationRow(UiIcons.Power, _autostartCardTitleText, _autostartCardSubText);
        startup.Click += (_, _) =>
        {
            OpenAdvancedShell(AdvancedTab.Settings);
            SelectSettingsSubSection(AutostartSubSection);
        };
        _homeVideosLabel = HomeText(Strings.HelpVideosTitle, 11, "TextPrimaryBrush", strong: true);
        var videos = HomeNavigationRow(UiIcons.Play, _homeVideosLabel);
        videos.Click += (_, _) => OpenHomeVideos();
        _advCardTitle = HomeText(Strings.SmpAdvCardTitle, 11, "TextPrimaryBrush", strong: true);
        var advanced = HomeNavigationRow(UiIcons.SlidersHorizontal, _advCardTitle);
        advanced.Click += (_, _) => OpenAdvancedShell();
        var divider = HomeDivider();
        divider.Margin = new Thickness(42, 2, 12, 2);
        var card = HomeCard(new StackPanel { Children = { startup, divider, videos, advanced } });
        card.Padding = new Thickness(4);
        return card;
    }

    private TextBlock? _homeVideosLabel;

    private void OpenHomeVideos()
    {
        try
        {
            var activity = MainActivity.Instance;
            if (activity == null) return;
            using var intent = new global::Android.Content.Intent(global::Android.Content.Intent.ActionView,
                global::Android.Net.Uri.Parse(Strings.HelpVideosLink(null, Localization.Ru)));
            activity.StartActivity(intent);
        }
        catch (global::Android.Content.ActivityNotFoundException)
        {
            ShowMenuFeedback(Strings.AndroidHomeBrowserUnavailable);
        }
    }

    private void RefreshHomeStrings()
    {
        if (_homeRoutingLabel == null) return;
        _homeRoutingLabel.Text = Strings.SmpTunnelModeLabel;
        _homeApps!.Content = HomeSegmentLabel(UiIcons.LayoutGrid, Strings.AndroidHomeApps);
        _homeAll!.Content = HomeSegmentLabel(UiIcons.Globe, Strings.SmpSegFull);
        AutomationProperties.SetName(_homeApps, Strings.AndroidHomeApps);
        AutomationProperties.SetName(_homeAll, Strings.SmpSegFull);
        _homeAppRules!.Content = Strings.SmpApplicationRules;
        _homeServerSearch!.PlaceholderText = Strings.SmpSearchHint;
        AutomationProperties.SetName(_homeServerSearch, Strings.SmpSearchLabel);
        ((TextBlock)_homeManageSubscriptions!.Content!).Text = Strings.AndroidHomeManageSubscriptions;
        _homeVideosLabel!.Text = Strings.HelpVideosTitle;
        RefreshHomeAssistantStrings();
    }

    private RadioButton HomeSegment(string group, string automationId)
    {
        var segment = new RadioButton
        {
            GroupName = group,
            MinHeight = 48,
            Padding = new Thickness(6, 4),
            FontSize = UiScale.Fs(10),
            FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        segment.BindToken(RadioButton.CornerRadiusProperty, "RadiusPill");
        segment.Classes.Add("home-segment");
        AutomationProperties.SetAutomationId(segment, automationId);
        return segment;
    }

    private Border HomeSegments(RadioButton left, RadioButton right)
    {
        Grid.SetColumn(right, 1);
        return new Border
        {
            Padding = new Thickness(3),
            Child = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"),
                ColumnSpacing = 4, Children = { left, right } },
        }.BindToken(Border.CornerRadiusProperty, "RadiusPill")
         .BindToken(Border.BackgroundProperty, "SurfaceSunkenBrush");
    }

    private static void StyleHomeSegment(RadioButton segment, bool selected) => segment.IsChecked = selected;

    private static void SetHomeSegmentLabel(RadioButton segment, string label)
    {
        segment.Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        AutomationProperties.SetName(segment, label);
    }

    private static Control HomeSegmentLabel(string icon, string label)
    {
        var content = IconText(icon, label, 14);
        content.TextBlock.TextWrapping = TextWrapping.Wrap;
        return content;
    }

    private static TextBlock HomeText(string text, double size, string token, bool strong = false) =>
        new TextBlock
        {
            Text = text,
            FontSize = UiScale.Fs(size),
            FontWeight = strong ? FontWeight.SemiBold : FontWeight.Normal,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        }.BindToken(TextBlock.ForegroundProperty, token);

    private Button HomeButton(Control content, string? background = null)
    {
        var button = new Button
        {
            Content = content,
            MinHeight = 48,
            Padding = new Thickness(12, 5),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        if (background != null)
            button.BindToken(Button.BackgroundProperty, background);
        return button;
    }

    private static Button HomeGhostButton(string label)
    {
        var button = new Button
        {
            Content = label,
            MinWidth = 48,
            MinHeight = 48,
            Padding = new Thickness(10, 6),
            FontSize = UiScale.Fs(9),
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        button.Classes.Add("home-ghost");
        return button;
    }

    private Button HomeNavigationRow(string icon, TextBlock title, TextBlock? subtitle = null, bool accent = false)
    {
        var glyph = IconContent(icon, 18).BindToken(IconView.ForegroundProperty, accent ? "AccentFgBrush" : "TextSecondaryBrush");
        var arrow = IconContent(UiIcons.ChevronRight, 16).BindToken(IconView.ForegroundProperty, "TextMutedBrush");
        var labels = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { title } };
        if (subtitle != null) labels.Children.Add(subtitle);
        var content = HomeRowGrid(glyph, labels, arrow);
        content.ColumnSpacing = 12;
        var button = HomeButton(content);
        button.Classes.Add("home-row");
        button.Padding = new Thickness(12, 8);
        button.BindToken(Button.CornerRadiusProperty, "RadiusLg");
        button.Bind(AutomationProperties.NameProperty, title.GetObservable(TextBlock.TextProperty));
        return button;
    }

    private static Grid HomeRowGrid(Control start, Control middle, Control end)
    {
        Grid.SetColumn(middle, 1);
        Grid.SetColumn(end, 2);
        return new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 8,
            Children = { start, middle, end },
        };
    }

    private Border HomeCard(Control content, string? background = null)
    {
        var card = new Border
        {
            BorderThickness = new Thickness(1),
            Child = content,
        }.BindToken(Border.CornerRadiusProperty, "RadiusXl")
         .BindToken(Border.BorderBrushProperty, "BorderDefaultBrush");
        if (background != null) card.BindToken(Border.BackgroundProperty, background);
        return card;
    }

    private static Border HomeDivider() =>
        new Border { Height = 1 }.BindToken(Border.BackgroundProperty, "BorderSubtleBrush");
}

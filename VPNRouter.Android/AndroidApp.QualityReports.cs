using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using VPNRouter.Core.Services;
using VPNRouter.UI.Controls;
using Button = Avalonia.Controls.Button;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Android;

public partial class AndroidApp
{
    private Border? _homeQualityReportsBanner;
    private Button? _homeQualityReportsButton;
    private Border? _homeQualityReportsDot;
    private IconView? _homeQualityReportsIcon;
    private TextBlock? _homeQualityReportsLabel;
    private IconView? _homeQualityReportsArrow;

    private Border? _advQualityReportsBanner;
    private Button? _advQualityReportsButton;
    private Border? _advQualityReportsDot;
    private IconView? _advQualityReportsIcon;
    private TextBlock? _advQualityReportsLabel;
    private IconView? _advQualityReportsArrow;

    private Button? _menuQualityReportsItem;
    private Button? _homeReportsHeader;
    private Button? _advReportsHeader;

    private Grid? _qualityReportsOverlay;
    private Border? _qualityReportsSheet;
    private ScrollViewer? _qualityReportsScroller;
    private TextBlock? _reportsTitleText;
    private Border? _reportsStateBadge;
    private Border? _reportsBadgeDot;
    private TextBlock? _reportsStatusText;
    private TextBlock? _reportsIntroText;
    private TextBlock? _reportsScopeHeading;
    private TextBlock? _reportsNetworkHeading;
    private TextBlock? _reportsStopHeading;
    private TextBlock? _reportsScopeText;
    private TextBlock? _reportsNetworkText;
    private TextBlock? _reportsStopText;
    private Button? _reportsExampleToggle;
    private IconView? _reportsExampleChevron;
    private TextBlock? _reportsExampleToggleLabel;
    private StackPanel? _reportsExamplePanel;
    private TextBlock? _reportsExampleLabel;
    private TextBlock? _reportsSampleText;
    private TextBlock? _reportsEndpointText;
    private Border? _reportsErrorBanner;
    private TextBlock? _reportsErrorText;
    private Button? _reportsActionButton;
    private TextBlock? _reportsActionLabel;
    private Button? _reportsCloseButton;
    private TextBlock? _reportsCloseLabel;
    private readonly AndroidTapGuard _reportTaps = new();
    private bool? _reportsFailedChoice;
    private bool _reportsExampleExpanded;
    private bool _qualityReportsHomeEnabled = true;
    private bool _qualityReportsAdvEnabled = true;

    private bool QualityReportsEnabled() => QualityReports?.Enabled == true;

    private bool ShouldShowQualityReportsBanner() => QualityReportsEnabled() || _reportsFailedChoice.HasValue;

    private string QualityReportsStatus(bool enabled) =>
        _reportsFailedChoice == false ? Localization.ReportsRetryOff : Localization.ReportsStatus(enabled);

    private string QualityReportsBannerText(bool enabled) =>
        enabled ? Localization.ReportsActiveBanner : QualityReportsStatus(enabled);

    private Border BuildQualityReportsRow(bool advanced)
    {
        var dot = new Border
        {
            Width = 7,
            Height = 7,
            CornerRadius = new CornerRadius(999),
            VerticalAlignment = VerticalAlignment.Center,
        }.BindToken(Border.BackgroundProperty, "SuccessSolidBrush");

        var icon = IconContent(UiIcons.Activity, 16);
        var label = HomeText(QualityReportsBannerText(QualityReportsEnabled()), 11, "SuccessFgBrush", strong: true);
        AutomationProperties.SetLiveSetting(label, AutomationLiveSetting.Polite);
        var arrow = IconContent(UiIcons.ChevronRight, 16);

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"),
            ColumnSpacing = 8,
        };
        Grid.SetColumn(dot, 0);
        Grid.SetColumn(icon, 1);
        Grid.SetColumn(label, 2);
        Grid.SetColumn(arrow, 3);
        grid.Children.Add(dot);
        grid.Children.Add(icon);
        grid.Children.Add(label);
        grid.Children.Add(arrow);

        var button = HomeButton(grid);
        button.Classes.Add("home-row");
        button.Padding = new Thickness(12, 8);
        button.MinHeight = 48;
        button.BindToken(Button.CornerRadiusProperty, "RadiusLg");
        AutomationProperties.SetAutomationId(button, advanced ? "Advanced.ConnectionReports" : "Simple.ConnectionReports");
        button.Click += (_, _) => OpenQualityReportsSheet();

        var banner = new Border
        {
            BorderThickness = new Thickness(1),
            Child = button,
        }.BindToken(Border.CornerRadiusProperty, "RadiusLg");

        if (advanced)
        {
            _advQualityReportsBanner = banner;
            _advQualityReportsButton = button;
            _advQualityReportsDot = dot;
            _advQualityReportsIcon = icon;
            _advQualityReportsLabel = label;
            _advQualityReportsArrow = arrow;
        }
        else
        {
            _homeQualityReportsBanner = banner;
            _homeQualityReportsButton = button;
            _homeQualityReportsDot = dot;
            _homeQualityReportsIcon = icon;
            _homeQualityReportsLabel = label;
            _homeQualityReportsArrow = arrow;
        }

        ApplyQualityReportsBannerState(advanced);
        return banner;
    }

    // While typing, the footer is hidden and the Home form needs the space.
    // Keep the VPN badge and use the title's slot for the same consent dialog.
    private Grid BuildReportsHeaderTitle(TextBlock title, bool advanced)
    {
        var label = HomeText(Localization.ReportsOn, 10, "SuccessFgBrush", strong: true);
        var button = HomeButton(label, "SuccessBgBrush");
        button.IsVisible = false;
        button.MinHeight = 32;
        button.Padding = new Thickness(6, 2);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetAutomationId(button, advanced ? "Advanced.ReportsHeader" : "Simple.ReportsHeader");
        button.Click += (_, _) => OpenQualityReportsSheet();
        if (advanced) _advReportsHeader = button;
        else _homeReportsHeader = button;
        return new Grid { Children = { title, button } };
    }

    private void UpdateQualityReportsBannerVisibility()
    {
        var show = ShouldShowQualityReportsBanner();
        var compact = show && _imeVisible;
        if (_homeQualityReportsBanner is not null)
            _homeQualityReportsBanner.IsVisible = show && !compact;
        if (_advQualityReportsBanner is not null)
            _advQualityReportsBanner.IsVisible = show && !compact;
        if (_brandTitle is not null) _brandTitle.IsVisible = !compact;
        if (_advBrandTitle is not null) _advBrandTitle.IsVisible = !compact;
        if (_homeReportsHeader is not null) _homeReportsHeader.IsVisible = compact;
        if (_advReportsHeader is not null) _advReportsHeader.IsVisible = compact;
    }

    private void ApplyQualityReportsBannerState(bool advanced)
    {
        var banner = advanced ? _advQualityReportsBanner : _homeQualityReportsBanner;
        var button = advanced ? _advQualityReportsButton : _homeQualityReportsButton;
        var dot = advanced ? _advQualityReportsDot : _homeQualityReportsDot;
        var icon = advanced ? _advQualityReportsIcon : _homeQualityReportsIcon;
        var label = advanced ? _advQualityReportsLabel : _homeQualityReportsLabel;
        var arrow = advanced ? _advQualityReportsArrow : _homeQualityReportsArrow;
        if (banner is null || button is null || dot is null || icon is null || label is null || arrow is null)
            return;

        var enabled = QualityReportsEnabled();
        var text = QualityReportsBannerText(enabled);
        var fg = enabled ? "SuccessFgBrush" : "DangerFgBrush";
        banner.BindToken(Border.BackgroundProperty, enabled ? "SuccessBgBrush" : "DangerBgBrush");
        banner.BindToken(Border.BorderBrushProperty, enabled ? "SuccessBorderBrush" : "DangerBorderBrush");
        dot.IsVisible = enabled;
        icon.BindToken(IconView.ForegroundProperty, fg);
        label.BindToken(TextBlock.ForegroundProperty, fg);
        arrow.BindToken(IconView.ForegroundProperty, fg);
        label.Text = text;
        AutomationProperties.SetName(button, text);
        var header = advanced ? _advReportsHeader : _homeReportsHeader;
        if (header?.Content is TextBlock compact)
        {
            compact.Text = enabled ? Localization.ReportsOn : text;
            compact.BindToken(TextBlock.ForegroundProperty, fg);
            header.BindToken(Button.BackgroundProperty, enabled ? "SuccessBgBrush" : "DangerBgBrush");
            AutomationProperties.SetName(header, text);
        }
        UpdateQualityReportsBannerVisibility();
    }

    private Grid BuildQualityReportsOverlay()
    {
        var radiusSm = GetRadius("RadiusSm");
        var radiusXs = GetRadius("RadiusXs");

        var handle = new Border
        {
            Width = 36,
            Height = 4,
            CornerRadius = new CornerRadius(2),
            HorizontalAlignment = HorizontalAlignment.Center,
        }.BindToken(Border.BackgroundProperty, "BorderStrongBrush");

        _reportsTitleText = new TextBlock
        {
            Text = Localization.ReportsTitle,
            FontSize = UiScale.Fs(14),
            FontWeight = FontWeight.Bold,
            TextWrapping = TextWrapping.Wrap,
        }.BindToken(TextBlock.ForegroundProperty, "TextPrimaryBrush");

        _reportsBadgeDot = new Border
        {
            Width = 6,
            Height = 6,
            CornerRadius = new CornerRadius(999),
            VerticalAlignment = VerticalAlignment.Center,
        }.BindToken(Border.BackgroundProperty, "SuccessSolidBrush");

        _reportsStatusText = new TextBlock
        {
            Text = QualityReportsStatus(QualityReportsEnabled()),
            FontSize = UiScale.Fs(10),
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetLiveSetting(_reportsStatusText, AutomationLiveSetting.Polite);
        Grid.SetColumn(_reportsStatusText, 1);
        var badgeRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 6,
            Children = { _reportsBadgeDot, _reportsStatusText },
        };
        _reportsStateBadge = new Border
        {
            Padding = new Thickness(10, 3),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = badgeRow,
        };
        _reportsStateBadge.BindToken(Border.CornerRadiusProperty, "RadiusPill");

        _reportsIntroText = ReportsBodyText(Localization.ReportsIntro, 12, "TextPrimaryBrush", 18);
        _reportsScopeHeading = HomeText(Strings.ReportDataHeading, 11, "TextPrimaryBrush", strong: true);
        _reportsNetworkHeading = HomeText(Strings.ReportIpHeading, 11, "TextPrimaryBrush", strong: true);
        _reportsStopHeading = HomeText(Strings.ReportStopHeading, 11, "TextPrimaryBrush", strong: true);
        _reportsScopeText = ReportsBodyText(Localization.ReportsScope, 11, "TextPrimaryBrush", 16);
        _reportsNetworkText = ReportsBodyText(Localization.ReportsNetwork, 11, "TextSecondaryBrush", 16);
        _reportsStopText = ReportsBodyText(Localization.ReportsStop, 11, "TextSecondaryBrush", 16);
        var privacyCard = ReportsCard(new StackPanel
        {
            Spacing = 6,
            Children = { _reportsScopeHeading, _reportsScopeText, _reportsNetworkHeading, _reportsNetworkText,
                _reportsStopHeading, _reportsStopText },
        });

        _reportsEndpointText = new TextBlock
        {
            Text = Localization.ReportsEndpoint,
            FontFamily = new FontFamily("monospace"),
            FontSize = UiScale.Fs(10),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Top,
        }.BindToken(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        var endpointIcon = IconContent(UiIcons.Globe, 14)
            .BindToken(IconView.ForegroundProperty, "TextMutedBrush");
        endpointIcon.VerticalAlignment = VerticalAlignment.Top;
        var endpointGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 8,
        };
        Grid.SetColumn(endpointIcon, 0);
        Grid.SetColumn(_reportsEndpointText, 1);
        endpointGrid.Children.Add(endpointIcon);
        endpointGrid.Children.Add(_reportsEndpointText);
        var endpointCard = ReportsCard(endpointGrid);

        _reportsExampleChevron = IconContent(UiIcons.ChevronRight, 14)
            .BindToken(IconView.ForegroundProperty, "AccentFgBrush");
        _reportsExampleToggleLabel = new TextBlock
        {
            Text = Localization.ReportsShowExample,
            FontSize = UiScale.Fs(11),
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        }.BindToken(TextBlock.ForegroundProperty, "AccentFgBrush");
        var toggleGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 6,
        };
        Grid.SetColumn(_reportsExampleChevron, 0);
        Grid.SetColumn(_reportsExampleToggleLabel, 1);
        toggleGrid.Children.Add(_reportsExampleChevron);
        toggleGrid.Children.Add(_reportsExampleToggleLabel);

        _reportsExampleToggle = HomeButton(toggleGrid);
        _reportsExampleToggle.Padding = new Thickness(0, 2);
        _reportsExampleToggle.MinHeight = 48;
        _reportsExampleToggle.Click += (_, _) =>
        {
            SetQualityReportsExampleExpanded(!_reportsExampleExpanded);
            if (_reportsExampleExpanded && _reportsExamplePanel != null)
                AndroidActionLayout.RevealChange(_reportsExamplePanel);
        };
        AutomationProperties.SetAutomationId(_reportsExampleToggle, "ConnectionReports.ToggleExample");

        _reportsExampleLabel = new TextBlock
        {
            Text = Localization.ReportsExample,
            FontSize = UiScale.Fs(11),
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        }.BindToken(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        _reportsSampleText = new TextBlock
        {
            Text = Localization.ReportsSampleJson,
            FontFamily = new FontFamily("monospace"),
            FontSize = UiScale.Fs(10),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = UiScale.Lh(15),
        }.BindToken(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var sampleBorder = new Border
        {
            Padding = new Thickness(8, 6),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(radiusXs),
            Child = _reportsSampleText,
        }.BindToken(Border.BackgroundProperty, "SurfaceBaseBrush")
         .BindToken(Border.BorderBrushProperty, "BorderSubtleBrush");
        _reportsExamplePanel = new StackPanel
        {
            IsVisible = false,
            Spacing = 6,
            Margin = new Thickness(0, 6, 0, 0),
            Children = { _reportsExampleLabel, sampleBorder },
        };
        var exampleCard = ReportsCard(new StackPanel
        {
            Spacing = 0,
            Children = { _reportsExampleToggle, _reportsExamplePanel },
        });

        var content = new StackPanel
        {
            Spacing = 10,
            Margin = new Thickness(0, 0, 4, 0),
            Children = { handle, _reportsTitleText, _reportsStateBadge, _reportsIntroText, privacyCard,
                endpointCard, exampleCard },
        };
        _qualityReportsScroller = new ScrollViewer
        {
            Content = content,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = Brushes.Transparent,
        };

        AttachTouchScrolling(_qualityReportsScroller);

        _reportsErrorText = new TextBlock
        {
            FontSize = UiScale.Fs(11),
            TextWrapping = TextWrapping.Wrap,
        }.BindToken(TextBlock.ForegroundProperty, "DangerFgBrush");
        AutomationProperties.SetLiveSetting(_reportsErrorText, AutomationLiveSetting.Assertive);
        _reportsErrorBanner = new Border
        {
            IsVisible = false,
            Padding = new Thickness(10, 8),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(radiusSm),
            Child = _reportsErrorText,
        }.BindToken(Border.BackgroundProperty, "DangerBgBrush")
         .BindToken(Border.BorderBrushProperty, "DangerBorderBrush");

        _reportsActionLabel = new TextBlock
        {
            FontSize = UiScale.Fs(12),
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
        }.BindToken(TextBlock.ForegroundProperty, "AccentOnSolidBrush");
        _reportsActionButton = new Button
        {
            Content = _reportsActionLabel,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            MinHeight = 48,
            Padding = new Thickness(14, 10),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(radiusSm),
        };
        _reportsActionButton.BindToken(Button.BackgroundProperty, "AccentSolidBrush");
        _reportsActionButton.Click += OnQualityReportsActionClicked;
        AutomationProperties.SetAutomationId(_reportsActionButton, "ConnectionReports.Action");

        _reportsCloseLabel = new TextBlock
        {
            Text = Localization.AboutCloseBtn,
            FontSize = UiScale.Fs(11),
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
        }.BindToken(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        _reportsCloseButton = new Button
        {
            Content = _reportsCloseLabel,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            MinHeight = 48,
            Padding = new Thickness(12, 8),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(radiusSm),
        };
        _reportsCloseButton.BindToken(Button.BackgroundProperty, "SurfaceRaisedBrush");
        _reportsCloseButton.BindToken(Button.BorderBrushProperty, "BorderDefaultBrush");
        _reportsCloseButton.Click += (_, _) => CloseQualityReportsSheet();
        AutomationProperties.SetAutomationId(_reportsCloseButton, "ConnectionReports.Close");

        var footer = new StackPanel
        {
            Spacing = 8,
            Children = { _reportsErrorBanner, _reportsActionButton, _reportsCloseButton },
        };
        var body = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
            RowSpacing = 10,
        };
        Grid.SetRow(footer, 1);
        body.Children.Add(_qualityReportsScroller);
        body.Children.Add(footer);

        _qualityReportsSheet = HomeCard(body, "SurfaceBaseBrush")
            .BindToken(Border.CornerRadiusProperty, "RadiusSheetTop")
            .BindToken(Border.BorderBrushProperty, "BorderStrongBrush");
        _qualityReportsSheet.BorderThickness = new Thickness(1, 1, 1, 0);
        _qualityReportsSheet.MaxWidth = 460;
        _qualityReportsSheet.VerticalAlignment = VerticalAlignment.Bottom;
        _qualityReportsSheet.HorizontalAlignment = HorizontalAlignment.Stretch;
        _qualityReportsSheet.Padding = new Thickness(16, 8, 16, 12);
        _qualityReportsSheet.PointerPressed += (_, e) => e.Handled = true;
        KeyboardNavigation.SetTabNavigation(_qualityReportsSheet, KeyboardNavigationMode.Cycle);

        var scrim = new Border().BindToken(Border.BackgroundProperty, "ModalScrimBrush");
        scrim.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            CloseQualityReportsSheet();
        };

        _qualityReportsOverlay = new Grid
        {
            IsVisible = false,
            Children = { scrim, _qualityReportsSheet },
        };
        _qualityReportsOverlay.SizeChanged += (_, e) => SetQualityReportsMaxHeight(e.NewSize.Height);
        _qualityReportsOverlay.KeyDown += (_, e) =>
        {
            // Android Back is also reported as Escape. The activity already handles that key on release.
            if (e.PhysicalKey != PhysicalKey.Escape || !CloseQualityReportsSheet()) return;
            e.Handled = true;
        };
        return _qualityReportsOverlay;
    }

    private void SetQualityReportsExampleExpanded(bool expanded)
    {
        _reportsExampleExpanded = expanded;
        if (_reportsExamplePanel is not null) _reportsExamplePanel.IsVisible = expanded;
        if (_reportsExampleChevron is not null)
            _reportsExampleChevron.Icon = expanded ? UiIcons.ChevronDown : UiIcons.ChevronRight;
        var label = expanded ? Localization.ReportsHideExample : Localization.ReportsShowExample;
        if (_reportsExampleToggleLabel is not null) _reportsExampleToggleLabel.Text = label;
        if (_reportsExampleToggle is not null) AutomationProperties.SetName(_reportsExampleToggle, label);
    }

    private static TextBlock ReportsBodyText(string text, double size, string token, double lineHeight)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = UiScale.Fs(size),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = UiScale.Lh(lineHeight),
        };
        block.BindToken(TextBlock.ForegroundProperty, token);
        return block;
    }

    private static Border ReportsCard(Control content)
    {
        var card = new Border
        {
            Padding = new Thickness(12, 10),
            BorderThickness = new Thickness(1),
            Child = content,
        };
        card.BindToken(Border.CornerRadiusProperty, "RadiusSm");
        card.BindToken(Border.BackgroundProperty, "SurfaceSunkenBrush");
        card.BindToken(Border.BorderBrushProperty, "BorderSubtleBrush");
        return card;
    }

    private void OnMenuQualityReportsClicked(object? sender, RoutedEventArgs e) => OpenQualityReportsSheet();

    private void OpenQualityReportsSheet()
    {
        if (_qualityReportsOverlay is not { IsVisible: false }) return;
        // A second tap in the same gesture must not land on the newly displayed action.
        AcceptTap(_reportTaps);
        if (_kebabPopup is not null) _kebabPopup.IsOpen = false;
        HideAndroidSoftKeyboard();
        SetQualityReportsExampleExpanded(false);
        RefreshQualityReportsStrings();
        if (_homeLayout is not null)
        {
            _qualityReportsHomeEnabled = _homeLayout.IsEnabled;
            _homeLayout.IsEnabled = false;
        }
        if (_advShellOverlay is not null)
        {
            _qualityReportsAdvEnabled = _advShellOverlay.IsEnabled;
            _advShellOverlay.IsEnabled = false;
        }
        _qualityReportsOverlay.IsVisible = true;
        if (_qualityReportsOverlay.Bounds.Height > 0)
            SetQualityReportsMaxHeight(_qualityReportsOverlay.Bounds.Height);
        if (_qualityReportsScroller is not null) _qualityReportsScroller.Offset = default;
        Dispatcher.UIThread.Post(() =>
        {
            if (_qualityReportsOverlay?.IsVisible == true)
                _reportsCloseButton?.Focus();
        }, DispatcherPriority.Loaded);
    }

    private bool CloseQualityReportsSheet()
    {
        if (_qualityReportsOverlay?.IsVisible != true) return false;
        _qualityReportsOverlay.IsVisible = false;
        if (_homeLayout is not null) _homeLayout.IsEnabled = _qualityReportsHomeEnabled;
        if (_advShellOverlay is not null) _advShellOverlay.IsEnabled = _qualityReportsAdvEnabled;
        HideAndroidSoftKeyboard();
        var bannerTarget = _advShellOverlay is { IsVisible: true } ? _advQualityReportsButton : _homeQualityReportsButton;
        var target = bannerTarget is { IsEffectivelyVisible: true } ? bannerTarget
            : _advShellOverlay is { IsVisible: true } ? null : _kebabMenuButton;
        Dispatcher.UIThread.Post(() =>
        {
            if (_qualityReportsOverlay?.IsVisible != true && target is { IsEffectivelyVisible: true })
                target.Focus();
        }, DispatcherPriority.Loaded);
        return true;
    }

    private void ApplyQualityReportsSafeArea(Thickness insets)
    {
        if (_qualityReportsSheet is null) return;
        _qualityReportsSheet.Padding =
            new Thickness(16 + insets.Left, 8, 16 + insets.Right, Math.Max(12.0, insets.Bottom + 12.0));
        if (_qualityReportsOverlay is { Bounds.Height: > 0 })
            SetQualityReportsMaxHeight(_qualityReportsOverlay.Bounds.Height);
    }

    private void SetQualityReportsMaxHeight(double height)
    {
        if (_qualityReportsSheet is null || height <= 0) return;
        var available = Math.Max(0, height - _currentSafeArea.Top - 12);
        _qualityReportsSheet.MaxHeight = _imeVisible ? available : Math.Min(available, height * 0.82);
    }

    private void OnQualityReportsActionClicked(object? sender, RoutedEventArgs e)
    {
        if (_qualityReportsOverlay?.IsVisible != true || _reportsActionButton?.IsEnabled != true ||
            QualityReports is null || !AcceptTap(_reportTaps)) return;
        var enabled = QualityReportsEnabled();
        var target = !enabled && _reportsFailedChoice != false;
        var saved = SaveQualityReportsConsent(target);
        _reportsFailedChoice = saved ? null : target;
        RefreshQualityReportsState();
    }

    private void RefreshQualityReportsStrings()
    {
        if (_reportsTitleText is not null) _reportsTitleText.Text = Localization.ReportsTitle;
        if (_reportsIntroText is not null) _reportsIntroText.Text = Localization.ReportsIntro;
        if (_reportsScopeHeading != null) _reportsScopeHeading.Text = Strings.ReportDataHeading;
        if (_reportsNetworkHeading != null) _reportsNetworkHeading.Text = Strings.ReportIpHeading;
        if (_reportsStopHeading != null) _reportsStopHeading.Text = Strings.ReportStopHeading;
        if (_reportsScopeText is not null) _reportsScopeText.Text = Localization.ReportsScope;
        if (_reportsNetworkText is not null) _reportsNetworkText.Text = Localization.ReportsNetwork;
        if (_reportsStopText is not null) _reportsStopText.Text = Localization.ReportsStop;
        if (_reportsExampleLabel is not null) _reportsExampleLabel.Text = Localization.ReportsExample;
        if (_reportsSampleText is not null) _reportsSampleText.Text = Localization.ReportsSampleJson;
        if (_reportsEndpointText is not null) _reportsEndpointText.Text = Localization.ReportsEndpoint;
        if (_reportsCloseLabel is not null) _reportsCloseLabel.Text = Localization.AboutCloseBtn;
        if (_reportsCloseButton is not null)
            AutomationProperties.SetName(_reportsCloseButton, Localization.AboutCloseBtn);
        if (_qualityReportsSheet is not null)
            AutomationProperties.SetName(_qualityReportsSheet, Localization.ReportsTitle);
        SetQualityReportsExampleExpanded(_reportsExampleExpanded);
        RefreshQualityReportsState();
    }

    private void RefreshQualityReportsState()
    {
        var enabled = QualityReportsEnabled();
        var status = QualityReportsStatus(enabled);
        var isRevoke = enabled || _reportsFailedChoice == false;
        var action = Localization.ReportsAction(isRevoke);
        var error = _reportsFailedChoice is bool failed ? Localization.ReportsSaveError(failed) : string.Empty;

        ApplyQualityReportsBannerState(advanced: false);
        ApplyQualityReportsBannerState(advanced: true);
        if (_menuQualityReportsItem is not null)
        {
            SetMenuItemText(_menuQualityReportsItem, status);
            AutomationProperties.SetName(_menuQualityReportsItem, status);
            ToolTip.SetTip(_menuQualityReportsItem, Localization.ReportsTitle);
        }
        if (_reportsBadgeDot is not null) _reportsBadgeDot.IsVisible = enabled;
        if (_reportsStatusText is not null)
        {
            _reportsStatusText.Text = status;
            _reportsStatusText.BindToken(TextBlock.ForegroundProperty,
                enabled ? "SuccessFgBrush" : "TextSecondaryBrush");
        }
        if (_reportsStateBadge is not null)
        {
            _reportsStateBadge.BindToken(Border.BackgroundProperty,
                enabled ? "SuccessBgBrush" : "SurfaceSunkenBrush");
            _reportsStateBadge.BindToken(Border.BorderBrushProperty,
                enabled ? "SuccessBorderBrush" : "BorderDefaultBrush");
        }
        if (_reportsActionLabel is not null)
        {
            _reportsActionLabel.Text = action;
            _reportsActionLabel.BindToken(TextBlock.ForegroundProperty,
                isRevoke ? "TextPrimaryBrush" : "AccentOnSolidBrush");
        }
        if (_reportsActionButton is not null)
        {
            _reportsActionButton.IsEnabled = QualityReports is not null;
            _reportsActionButton.BorderThickness = new Thickness(isRevoke ? 1 : 0);
            _reportsActionButton.BindToken(Button.BackgroundProperty,
                isRevoke ? "SurfaceRaisedBrush" : "AccentSolidBrush");
            _reportsActionButton.BindToken(Button.BorderBrushProperty,
                isRevoke ? "BorderStrongBrush" : "AccentSolidBrush");
            AutomationProperties.SetName(_reportsActionButton, action);
        }
        if (_reportsErrorText is not null) _reportsErrorText.Text = error;
        if (_reportsErrorBanner is not null) _reportsErrorBanner.IsVisible = error.Length != 0;
    }
}

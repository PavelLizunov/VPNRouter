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

namespace VPNRouter.Android;

public partial class AndroidApp
{
    private Button? _homeQualityReportsButton;
    private TextBlock? _homeQualityReportsLabel;
    private Button? _advQualityReportsButton;
    private TextBlock? _advQualityReportsLabel;
    private Button? _menuQualityReportsItem;

    private Grid? _qualityReportsOverlay;
    private Border? _qualityReportsSheet;
    private ScrollViewer? _qualityReportsScroller;
    private TextBlock? _reportsTitleText;
    private Border? _reportsStateBadge;
    private TextBlock? _reportsStatusText;
    private TextBlock? _reportsIntroText;
    private TextBlock? _reportsScopeText;
    private TextBlock? _reportsNetworkText;
    private TextBlock? _reportsStopText;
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
    private bool _qualityReportsHomeEnabled = true;
    private bool _qualityReportsAdvEnabled = true;

    private bool QualityReportsEnabled() => QualityReports?.Enabled == true;

    private string QualityReportsStatus(bool enabled) =>
        _reportsFailedChoice == false ? Localization.ReportsRetryOff : Localization.ReportsStatus(enabled);

    private Button BuildQualityReportsRow(bool advanced)
    {
        var label = HomeText(QualityReportsStatus(QualityReportsEnabled()), 11, "TextPrimaryBrush", strong: true);
        AutomationProperties.SetLiveSetting(label, AutomationLiveSetting.Polite);
        var button = HomeNavigationRow(UiIcons.Activity, label);
        button.Padding = new Thickness(4);
        button.MinHeight = 44;
        AutomationProperties.SetAutomationId(button, advanced ? "Advanced.ConnectionReports" : "Simple.ConnectionReports");
        button.Click += (_, _) => OpenQualityReportsSheet();
        if (advanced)
        {
            _advQualityReportsLabel = label;
            _advQualityReportsButton = button;
        }
        else
        {
            _homeQualityReportsLabel = label;
            _homeQualityReportsButton = button;
        }
        return button;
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

        _reportsStatusText = new TextBlock
        {
            Text = QualityReportsStatus(QualityReportsEnabled()),
            FontSize = UiScale.Fs(10),
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetLiveSetting(_reportsStatusText, AutomationLiveSetting.Polite);
        _reportsStateBadge = new Border
        {
            Padding = new Thickness(10, 3),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = _reportsStatusText,
        };
        _reportsStateBadge.BindToken(Border.CornerRadiusProperty, "RadiusPill");

        _reportsIntroText = ReportsBodyText(Localization.ReportsIntro, 12, "TextPrimaryBrush", 18);
        _reportsScopeText = ReportsBodyText(Localization.ReportsScope, 11, "TextPrimaryBrush", 16);
        _reportsNetworkText = ReportsBodyText(Localization.ReportsNetwork, 11, "TextSecondaryBrush", 16);
        _reportsStopText = ReportsBodyText(Localization.ReportsStop, 11, "TextSecondaryBrush", 16);
        var privacyCard = ReportsCard(new StackPanel
        {
            Spacing = 8,
            Children = { _reportsScopeText, _reportsNetworkText, _reportsStopText },
        });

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
        var exampleCard = ReportsCard(new StackPanel
        {
            Spacing = 6,
            Children = { _reportsExampleLabel, sampleBorder },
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

        var content = new StackPanel
        {
            Spacing = 10,
            Margin = new Thickness(0, 0, 4, 0),
            Children = { handle, _reportsTitleText, _reportsStateBadge, _reportsIntroText, privacyCard,
                exampleCard, endpointCard },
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
            MinHeight = 44,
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
            if (e.Key != Key.Escape || !CloseQualityReportsSheet()) return;
            e.Handled = true;
        };
        return _qualityReportsOverlay;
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
        var target = _advShellOverlay is { IsVisible: true } ? _advQualityReportsButton : _homeQualityReportsButton;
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
        RefreshQualityReportsState();
    }

    private void RefreshQualityReportsState()
    {
        var enabled = QualityReportsEnabled();
        var status = QualityReportsStatus(enabled);
        var action = Localization.ReportsAction(enabled || _reportsFailedChoice == false);
        var error = _reportsFailedChoice is bool failed ? Localization.ReportsSaveError(failed) : string.Empty;

        if (_homeQualityReportsLabel is not null) _homeQualityReportsLabel.Text = status;
        if (_advQualityReportsLabel is not null) _advQualityReportsLabel.Text = status;
        if (_menuQualityReportsItem is not null)
        {
            SetMenuItemText(_menuQualityReportsItem, status);
            AutomationProperties.SetName(_menuQualityReportsItem, status);
            ToolTip.SetTip(_menuQualityReportsItem, Localization.ReportsTitle);
        }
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
        if (_reportsActionLabel is not null) _reportsActionLabel.Text = action;
        if (_reportsActionButton is not null)
        {
            _reportsActionButton.IsEnabled = QualityReports is not null;
            AutomationProperties.SetName(_reportsActionButton, action);
        }
        if (_reportsErrorText is not null) _reportsErrorText.Text = error;
        if (_reportsErrorBanner is not null) _reportsErrorBanner.IsVisible = error.Length != 0;
    }
}

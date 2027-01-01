using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.UI.Controls;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Android;

internal static class StyledElementResourceExtensions
{
    public static T BindToken<T>(this T element, AvaloniaProperty prop, string key)
        where T : AvaloniaObject
    {
        element.Bind(prop, new DynamicResourceExtension(key));
        return element;
    }
}

public partial class AndroidApp : Avalonia.Application
{
    private StatusCard? _statusCard;

    private TextBlock? _statusHealthCheck;
    private TextBlock? _statusErrorOneLiner;
    private IconView? _statusHealthIcon;
    private DispatcherTimer? _diagnosticsTimer;
    private DateTime? _connectionStartedAt;
    private string? _lastError;
    private DateTime _lastErrorAt;
    private static readonly TimeSpan ErrorDisplayWindow = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan HealthProbeInterval = TimeSpan.FromSeconds(30);
    private DateTime _lastHealthProbeAt;
    private bool _lastHealthOk;
    private bool _firstProbePending;
    private string? _lastFormattedUptimeTitle;

    private Border? _inputCard;
    private TextBox? _serverInput;
    private TextBlock? _serverInputLabel;
    private Avalonia.Controls.Button? _smpQrButton;
    private TextBlock? _serverInputError;
    private TextBlock? _serverListHeader;
    private ListBox? _serverList;

    private Avalonia.Controls.Button? _ccModeSubBtn;
    private Avalonia.Controls.Button? _ccModeManualBtn;
    private Avalonia.Controls.Button? _ccModeCustomBtn;
    private StackPanel? _ccModeRow;
    private StackPanel? _ccCustomSection;
    private StackPanel? _ccUriSection;
    private TextBlock? _ccCustomLabel;
    private TextBlock? _ccCustomHint;
    private TextBox? _ccCustomInput;
    private TextBlock? _ccCustomStatus;
    private Avalonia.Controls.Button? _ccValidateBtn;
    private Avalonia.Controls.Button? _ccSaveCustomBtn;
    private Avalonia.Controls.Button? _ccClearCustomBtn;
    private string _ccMode = "manual";

    private Avalonia.Controls.Button? _ctaConnect;
    private Avalonia.Controls.Button? _ctaConnecting;
    private Avalonia.Controls.Button? _ctaDisconnect;

    private TextBlock? _advCardTitle;

    private TextBlock? _brandTitle;
    private TextBlock? _vpnChip;
    private TextBlock? _zapretChip;
    private Border? _homeVpnBadge;
    private Ellipse? _homeVpnDot;
    private Border? _homeHeader;
    private Grid? _homeLayout;
    private Avalonia.Controls.Button? _quickAddButton;
    private Avalonia.Controls.Button? _kebabMenuButton;
    private AndroidMenuPopup? _kebabPopup;
    private Avalonia.Controls.Button? _menuLangRu;
    private Avalonia.Controls.Button? _menuLangEn;
    private Avalonia.Controls.Button? _menuThemeLight;
    private Avalonia.Controls.Button? _menuThemeDark;
    private Avalonia.Controls.Button? _menuOpenLogItem;
    private Avalonia.Controls.Button? _menuExportDiagItem;
    private Avalonia.Controls.Button? _menuCopyLogPathItem;
    private Avalonia.Controls.Button? _menuViewCrashLogItem;
#if !VPNROUTER_PLAY
    private Avalonia.Controls.Button? _menuUpdateCheckItem;
#endif
    private Avalonia.Controls.Button? _menuResetSettingsItem;
    private Avalonia.Controls.Button? _menuVersionItem;
    private TextBlock? _menuAboutLabel;
    private TextBlock? _menuVersionPill;
    private Avalonia.Controls.Button? _menuAdvancedToggleBtn;
    private Avalonia.Controls.Button? _menuCheckLeaksItem;
    private Avalonia.Controls.Button? _menuHealthCheckItem;
    private Avalonia.Controls.Button? _menuAddTileItem;
    private Avalonia.Controls.Button? _menuRestartSafeModeItem;
    private TextBlock? _menuSectionView;
    private TextBlock? _menuSectionDiagnostics;
    private TextBlock? _menuSectionTroubleshooting;
    private TextBlock? _menuSectionAbout;
    private TextBlock? _menuFeedback;

    private Thickness _currentSafeArea;
    private ScrollViewer? _mainScroller;
    private Grid? _mainContentGrid;
    private Grid? _pageRoot;
    private double _imeBottom;
    private bool _imeVisible;
#if !VPNROUTER_PLAY
    private Border? _updateBanner;
    private TextBlock? _updateBannerTitle;
    private TextBlock? _updateBannerSubtitle;
    private Avalonia.Controls.Button? _updateBannerAction;
    private Avalonia.Controls.Button? _updateBannerDismiss;
#endif

    private Border? _logOverlay;
    private TextBlock? _logViewerContent;
    private TextBlock? _logViewerEmptyState;
    private ScrollViewer? _logViewerScroller;
    private TextBlock? _logViewerTitle;
    private Avalonia.Controls.Button? _logViewerCloseBtn;
    private Avalonia.Controls.Button? _logViewerRefreshBtn;

    private Avalonia.Controls.RadioButton? _settingsSplitRadio;
    private Avalonia.Controls.RadioButton? _settingsFullRadio;
    private Avalonia.Controls.CheckBox? _settingsBypassRu;
    private Avalonia.Controls.CheckBox? _settingsSuperStrict;
    private Avalonia.Controls.TextBlock? _settingsSuperStrictStatus;
    private Avalonia.Controls.Border? _settingsSuperStrictGuideCard;
    private StackPanel? _settingsRegularRouting;
    private TextBlock? _settingsSplitHint;
    private Avalonia.Controls.ComboBox? _settingsDpiBypassMode;
    private AndroidBackComboBox? _settingsDnsStrategy;
    private Avalonia.Controls.CheckBox? _settingsBlockAds;
#if !VPNROUTER_PLAY
    private Avalonia.Controls.CheckBox? _settingsReceivePrereleases;
    private TextBlock? _settingsCurrentVersion;
    private TextBlock? _settingsUpdateResult;
    private Avalonia.Controls.Button? _settingsCheckUpdates;
#endif
    private Avalonia.Controls.Button? _menuSettingsItem;
    private TextBlock? _reliabilityBatteryStatusLabel;
    private IconView? _reliabilityBatteryStatusIcon;
    private Avalonia.Controls.Button? _reliabilityBatteryButton;
    private Avalonia.Controls.CheckBox? _reliabilityAutoReconnect;
    private readonly AndroidExternalControl _externalControl = new(
        AndroidStorage.ReadExternalControl, AndroidStorage.SetExternalControlEnabled);
    private Avalonia.Controls.CheckBox? _externalControlToggle;
    private bool _settingsLoading = false;

    private readonly Avalonia.Controls.Button?[] _settingsSubSectionButtons = new Avalonia.Controls.Button?[6];
    private readonly Control?[] _settingsSubSectionPanels = new Control?[6];
    private int _settingsSelectedSubSection = 0;

    private readonly AndroidSettingsApply _settingsApply = new();
    private string? _lastInputCommand;
    private Border? _settingsFooter;
    private Border? _settingsAutoSavedBadge;
    private TextBlock? _settingsSavedText;
    private IconView? _settingsAutoSavedCheck;
    private Avalonia.Controls.Button? _settingsApplyButton;

    private Border? _profilesOverlay;
    private TextBlock? _profilesOverlayTitle;
    private TextBlock? _profilesOverlayIntro;
    private Avalonia.Controls.Button? _profilesCloseBtn;
    private StackPanel? _profilesList;

    private TextBox? _appPickerSearch;
    private Avalonia.Controls.CheckBox? _appPickerSystemToggle;
    private TextBlock? _appPickerCount;
    private TextBlock? _appPickerShowingCount;
    private ListBox? _appPickerList;
    private Avalonia.Controls.Button? _appPickerSaveBtn;
    private TextBlock? _autostartCardTitleText;
    private TextBlock? _autostartCardSubText;
    private List<AppListLoader.AppEntry> _appPickerCache = new();
    private AndroidAppPickerDraft _appPickerDraft = new("off", "include", []);
    private HashSet<string> _appPickerSelected => _appPickerDraft.Packages;
    private bool _appPickerSystemAppsVisible = false;
    private Avalonia.Controls.Button? _appPickerModeIncludeBtn;
    private Avalonia.Controls.Button? _appPickerModeExcludeBtn;
    private TextBlock? _appPickerModeLabel;
    private TextBlock? _appPickerModeHint;
    private string _appPickerMode => _appPickerDraft.Mode;

    private string? _advAppsActiveCategoryId;
    private List<CustomCategory> _advAppsCustomCategories = [];
    private string? _categoryRevision;
    private Control? _categoryChooser;
    private StackPanel? _categoryOptions;
    private StackPanel? _pickerRouting;
    private StackPanel? _pickerMembership;
    private Grid? _pickerBody;
    private TextBox? _categoryNameInput;
    private TextBlock? _categoryInputError;
    private TextBlock? _currentCategoryTitle;
    private TextBlock? _categoryMembershipTitle;
    private Avalonia.Controls.Button? _editCategoryMembers;
    private bool _changingMembership;
    private bool _pickerLoadFailed;

    private List<VlessServerEntry> _cachedServers = new();

    private enum ChipState { Off, Connecting, On }
    private ChipState _vpnChipState = ChipState.Off;
    private ChipState _zapretChipState = ChipState.Off;
    private System.Threading.CancellationTokenSource? _zapretPulseCts;
    private System.Threading.CancellationTokenSource? _vpnPulseCts;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        SingBoxFeatures.SetEmbeddedCoreVersion(ReadEmbeddedCoreVersion());
        try { AndroidStorage.RepairAllOnLoad(); }
        catch (Exception ex)
        {
            try
            {
                global::Android.Util.Log.Warn("VpnRouter.SelfRepair",
                    $"RepairAllOnLoad in OnFrameworkInitialization failed: {ex.GetType().Name}: {ex.Message}");
            }
            catch { }
        }

        Localization.LoadFromStorage();
        ApplyTheme();

        if (ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.ISingleViewApplicationLifetime singleView)
        {
            var view = BuildSimplePageView();
            singleView.MainView = view;
            AttachLifecycleEvents();
            UpdateConfigSummary();
            UpdateConnectionState(MainActivity.IntendedConnected);
            ReloadServerList();

#if !VPNROUTER_PLAY
            Avalonia.Threading.Dispatcher.UIThread.Post(() => { _ = RunUpdateCheckAsync(manual: false); });
#endif

            MainActivity.SafeAreaChanged += OnMainActivitySafeAreaChanged;
            MainActivity.ImeChanged += (ime, visible) => Avalonia.Threading.Dispatcher.UIThread.Post(() => ApplyImeInset(ime, visible));
            ApplySafeArea(MainActivity.CurrentSafeArea);

            view.AttachedToVisualTree += (sender, _) =>
            {
                try
                {
                    DetachTopLevelInsets();
                    var topLevel = TopLevel.GetTopLevel(sender as Visual);
                    if (topLevel?.InsetsManager is { } insetsMgr)
                    {
                        // SafeAreaPadding is in dp only once the top level has its real render scaling. At attach time
                        // it is still 1.0, so the first value is in pixels and no insets event follows to correct it
                        // (a Pixel on Android 15+ showed a 134 dp gap at the top). Always read the property again when
                        // the insets, the scaling or the size change.
                        _avaloniaInsetsActive = true;
                        void Reapply() => ApplySafeArea(insetsMgr.SafeAreaPadding);
                        void OnSafeAreaChanged(object? _, EventArgs __) => Reapply();
                        void OnScalingChanged(object? _, EventArgs __) => Reapply();
                        void OnTopLevelPropertyChanged(object? _, AvaloniaPropertyChangedEventArgs e)
                        {
                            if (e.Property == TopLevel.ClientSizeProperty) Reapply();
                        }
                        insetsMgr.SafeAreaChanged += OnSafeAreaChanged;
                        topLevel.ScalingChanged += OnScalingChanged;
                        topLevel.PropertyChanged += OnTopLevelPropertyChanged;
                        _detachTopLevelInsets = () =>
                        {
                            insetsMgr.SafeAreaChanged -= OnSafeAreaChanged;
                            topLevel.ScalingChanged -= OnScalingChanged;
                            topLevel.PropertyChanged -= OnTopLevelPropertyChanged;
                        };
                        Reapply();
                    }
                }
                catch { }
            };

            view.DetachedFromVisualTree += (_, _) => DetachTopLevelInsets();

            EventHandler<Avalonia.VisualTreeAttachmentEventArgs>? attachHandler = null;
            attachHandler = (sender, _) =>
            {
                if (attachHandler != null && sender is Control c)
                    c.AttachedToVisualTree -= attachHandler;
                try { ConsumeAndSurfaceRecoveryNotice(); }
                catch (Exception ex)
                {
                    global::Android.Util.Log.Warn("VpnRouter.SelfRepair",
                        $"recovery notice surfacing failed: {ex.GetType().Name}: {ex.Message}");
                }
            };
            view.AttachedToVisualTree += attachHandler;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private bool _avaloniaInsetsActive;
    private Action? _detachTopLevelInsets;

    private void DetachTopLevelInsets()
    {
        var detach = _detachTopLevelInsets;
        _detachTopLevelInsets = null;
        if (detach is null) return;
        try { detach(); }
        catch { }
    }

    private void OnMainActivitySafeAreaChanged(Thickness insets)
    {
        if (_avaloniaInsetsActive) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => ApplySafeArea(insets));
    }

    internal static void RefreshTextScale() => Dispatcher.UIThread.Post(() =>
    {
        if (Current is AndroidApp { _pageRoot: { } root }) UiScale.Refresh(root);
    });

    /// <summary>
    /// Makes room for the on-screen keyboard: the whole page ends above it, and the bottom system-bar inset (which the
    /// keyboard covers) is not added on top of that.
    /// </summary>
    internal void ApplyImeInset(double imeBottom, bool visible)
    {
        _imeBottom = Math.Max(0.0, imeBottom);
        _imeVisible = visible;
        if (_pageRoot is not null) _pageRoot.Margin = new Thickness(0, 0, 0, _imeBottom);
        ApplySafeArea(_currentSafeArea);
        RevealHomeFocusedTextBox();
    }

    private void RevealHomeFocusedTextBox()
    {
        if (!_imeVisible) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!_imeVisible || _advShellOverlay is { IsVisible: true }) return;
            if (_quickAddOverlay is { IsVisible: true } && _quickAddInput is { IsFocused: true })
            {
                _quickAddInput.BringIntoView();
                return;
            }
            var scroller = _mainScroller;
            if (scroller is null) return;
            if (TopLevel.GetTopLevel(scroller)?.FocusManager?.GetFocusedElement() is TextBox focused &&
                focused.IsVisible && scroller.IsVisualAncestorOf(focused))
                focused.BringIntoView();
        }, Avalonia.Threading.DispatcherPriority.Background);
    }

    internal void ApplySafeArea(Thickness rawInsets)
    {
        _currentSafeArea = rawInsets;
        var insets = new Thickness(rawInsets.Left, rawInsets.Top, rawInsets.Right, _imeVisible ? 0.0 : rawInsets.Bottom);
        if (_homeHeader != null)
            _homeHeader.Padding = new Thickness(14 + insets.Left, 6 + insets.Top, 14 + insets.Right, 6);
        if (_mainContentGrid != null)
            _mainContentGrid.Margin = new Thickness(16 + insets.Left, 10, 16 + insets.Right, insets.Bottom);

#if !VPNROUTER_PLAY
        if (_updateBanner is not null)
            _updateBanner.IsVisible = !_imeVisible && _updates.PendingOffer is not null;
#endif

        if (_menuFeedback is not null)
            _menuFeedback.Margin = new Thickness(16 + insets.Left, 0, 16 + insets.Right, insets.Bottom + 8);

        UpdateQualityReportsBannerVisibility();
        ApplyAdvancedShellSafeArea(insets);
        ApplyOverlaySafeArea(insets);
    }

    private void ApplyOverlaySafeArea(Thickness insets)
    {
        var pad = new Thickness(0, Math.Max(0.0, insets.Top), 0, Math.Max(0.0, insets.Bottom));
        var documentPad = new Thickness(Math.Max(0, insets.Left), pad.Top, Math.Max(0, insets.Right), pad.Bottom);
        if (_logOverlay is not null) _logOverlay.Padding = documentPad;
        if (_aboutOverlay is not null) _aboutOverlay.Padding = documentPad;
        if (_cfgExportOverlay is not null) _cfgExportOverlay.Padding = pad;
        if (_cfgImportOverlay is not null) _cfgImportOverlay.Padding = pad;
        if (_profilesOverlay is not null) _profilesOverlay.Padding = pad;
        ApplyQuickAddSafeArea(insets);
        ApplyHomeAssistantSafeArea(insets);
        ApplyQualityReportsSafeArea(insets);
    }

    private void ApplyTheme()
    {
        var pref = AndroidStorage.GetTheme();
        RequestedThemeVariant = pref switch
        {
            "dark" => ThemeVariant.Dark,
            "system" => ThemeVariant.Default,
            _ => ThemeVariant.Light,
        };

        try
        {
            MainActivity.Instance?.SetSystemBarsAppearance(RequestedThemeVariant == ThemeVariant.Dark);
        }
        catch { }
    }

    private IBrush GetBrush(string key)
    {
        if (Resources.TryGetResource(key, ActualThemeVariant, out var v) && v is IBrush b)
            return b;
        return Brushes.Transparent;
    }

    private double GetRadius(string key)
    {
        if (Resources.TryGetResource(key, ActualThemeVariant, out var v))
        {
            return v switch
            {
                double d => d,
                int i => i,
                _ => 8.0
            };
        }
        return 8.0;
    }

    private Control BuildSimplePageView()
    {
        var radiusMd = GetRadius("RadiusMd");

        _homeHeader = new Border
        {
            Padding = new Thickness(14, 6),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = BuildSimpleHeaderRow(),
        }.BindToken(Border.BackgroundProperty, "SurfaceBaseBrush").BindToken(Border.BorderBrushProperty, "BorderSubtleBrush");

        var statusCard = BuildSimpleStatusCard();

        _ccMode = AndroidStorage.GetConfigMode();
        if (_ccMode != "subscribe" && _ccMode != "manual" && _ccMode != "custom")
            _ccMode = "manual";

        var inputCard = HomeCard(BuildServerInputSection(GetRadius("RadiusLg")), "SurfaceBaseBrush");
        inputCard.Padding = new Thickness(16, 14, 16, 16);
        inputCard.IsVisible = !HasSavedSimpleConfig();
        _inputCard = inputCard;

        BuildConnectButtons();

        var connection = BuildHomeConnectionCard();
        var assistant = BuildHomeAssistantEntry();
        var secondary = BuildHomeSecondaryRows();

        _menuFeedback = new TextBlock
        {
            Text = string.Empty,
            FontSize = UiScale.Fs(11),
            Padding = new Thickness(12, 8),
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false,
        };
        _menuFeedback.BindToken(TextBlock.ForegroundProperty, "TextMutedBrush");
        AutomationProperties.SetLiveSetting(_menuFeedback, AutomationLiveSetting.Polite);
        _menuFeedback.BindToken(TextBlock.BackgroundProperty, "SurfaceSunkenBrush");

#if !VPNROUTER_PLAY
        BuildUpdateBanner(radiusMd);
#endif

        var body = new StackPanel
        {
            Spacing = 10,
            Margin = new Thickness(0, 8, 0, 16),
            Children = { inputCard, connection, BuildConnectionTip(), assistant, secondary },
        };
#if !VPNROUTER_PLAY
        body.Children.Insert(0, _updateBanner!);
#endif
        _mainScroller = new ScrollViewer
        {
            Content = body,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Focusable = true,
        };
        var mainScroller = _mainScroller;
        var hero = new StackPanel
        {
            Spacing = 5,
            Margin = new Thickness(0, 0, 0, 6),
            Children = { statusCard, _ctaConnect, _ctaConnecting, _ctaDisconnect, BuildQualityReportsRow(advanced: false) },
        };
        Grid.SetRow(mainScroller, 1);
        _mainContentGrid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            MaxWidth = 400,
            Margin = new Thickness(16, 10, 16, 0),
            Children = { hero, mainScroller },
        };
        // Leave room for the link/search field when the keyboard or a short window takes most of the height.
        _mainContentGrid.SizeChanged += (_, e) => statusCard.IsVisible = e.NewSize.Height >= 320;

        mainScroller.SizeChanged += (_, _) => RevealHomeFocusedTextBox();
        mainScroller.AddHandler(InputElement.GotFocusEvent, (_, _) => RevealHomeFocusedTextBox(),
            RoutingStrategies.Bubble, handledEventsToo: true);
        AttachTouchScrolling(mainScroller);

        _logOverlay = BuildLogOverlay();
        _aboutOverlay = BuildAboutOverlay();

        _cfgExportOverlay = BuildExportOverlay();
        _cfgImportOverlay = BuildImportOverlay();

        _profilesOverlay = BuildProfilesOverlay();

        _advShellOverlay = BuildAdvancedShellOverlay();

        _quickAddOverlay = BuildQuickAddOverlay();
        var assistantOverlay = BuildHomeAssistantOverlay();
        _qualityReportsOverlay = BuildQualityReportsOverlay();
        RefreshHomeStrings();
        RefreshQualityReportsStrings();

        Grid.SetRow(_mainContentGrid, 1);
        _homeLayout = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            Children = { _homeHeader, _mainContentGrid },
        };
        // A multi-line result must not cover an action at the bottom of Home.
        // Collapsing the text block returns the whole row to the active page.
        Grid.SetRow(_menuFeedback, 1);
        Grid.SetRowSpan(assistantOverlay, 2);
        Grid.SetRowSpan(_qualityReportsOverlay, 2);
        _pageRoot = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
            Children = { _homeLayout, _advShellOverlay, _logOverlay, _aboutOverlay,
                         _cfgExportOverlay, _cfgImportOverlay, _profilesOverlay, _quickAddOverlay,
                         _menuFeedback, assistantOverlay, _qualityReportsOverlay }
        };
        _pageRoot.BindToken(Grid.BackgroundProperty, "SurfaceAppBrush");
        // Put the shared popup outside the Home scroller and both headers.
        _kebabPopup!.AttachTo(_pageRoot);
        return _pageRoot;
    }

    private Grid BuildSimpleHeaderRow()
    {
        using var logo = AssetLoader.Open(new Uri("avares://VPNRouter.Android/Assets/penguin_logo.png"));
        var brandImage = new Image { Source = new Bitmap(logo), Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapInterpolationMode(brandImage, BitmapInterpolationMode.HighQuality);
        var mascot = new Border
        {
            Width = 40,
            Height = 40,
            VerticalAlignment = VerticalAlignment.Center,
            ClipToBounds = true,
            Child = brandImage,
        }.BindToken(Border.CornerRadiusProperty, "RadiusLg");

        _brandTitle = new TextBlock
        {
            Text = Localization.BrandTitle,
            FontSize = UiScale.Fs(12),
            FontWeight = FontWeight.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _brandTitle.BindToken(TextBlock.ForegroundProperty, "TextPrimaryBrush");

        _vpnChip = MakeChip("VPN", "SurfaceSunkenBrush", "TextMutedBrush");
        _vpnChip.Background = Brushes.Transparent;
        _vpnChip.Padding = default;
        _zapretChip = MakeChip("Zapret", "SurfaceSunkenBrush", "TextMutedBrush");
        _homeVpnDot = new Ellipse
        {
            Width = 5,
            Height = 5,
            VerticalAlignment = VerticalAlignment.Center,
        }.BindToken(Shape.FillProperty, "TextMutedBrush");
        _homeVpnBadge = new Border
        {
            Padding = new Thickness(8, 3),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal,
                Spacing = 4,
                Children = { _homeVpnDot, _vpnChip },
            },
        }.BindToken(Border.CornerRadiusProperty, "RadiusPill")
         .BindToken(Border.BackgroundProperty, "SurfaceSunkenBrush");

        var brandStack = new StackPanel
        {
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { BuildReportsHeaderTitle(_brandTitle, advanced: false), _homeVpnBadge },
        };

        _kebabMenuButton = new Avalonia.Controls.Button
        {
            Content = IconContent(UiIcons.Ellipsis, 18),
            Width = 48,
            Height = 48,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _kebabMenuButton.BindToken(Avalonia.Controls.Button.ForegroundProperty, "TextSecondaryBrush");
        _kebabMenuButton.Click += OnKebabMenuClicked;
        RefreshMenuButtonAccessibility();

        var isDark = AndroidStorage.GetTheme() == "dark";
        _menuThemeLight = MakeSegmentButton(Localization.MenuSegLight, !isDark, OnMenuThemeLightClicked);
        _menuThemeDark  = MakeSegmentButton(Localization.MenuSegDark,   isDark,  OnMenuThemeDarkClicked);
        var themeRow = MakeSegmentRow(_menuThemeLight, _menuThemeDark);

        _menuLangRu = MakeSegmentButton(Localization.MenuSegRu, Localization.Ru, OnMenuLangRuClicked);
        _menuLangEn = MakeSegmentButton(Localization.MenuSegEn, !Localization.Ru, OnMenuLangEnClicked);
        var langRow = MakeSegmentRow(_menuLangRu, _menuLangEn);

        _menuSettingsItem = null;
        _menuOpenLogItem  = MakeMenuItem(Localization.MenuItemOpenLogs,
                                         "TextPrimaryBrush", OnMenuOpenLogClicked, UiIcons.FileText);
        _menuExportDiagItem = MakeMenuItem(Localization.MenuItemExportDiag,
                                           "TextPrimaryBrush", OnMenuExportDiagClicked, UiIcons.Upload);
        var qualityReportsItem = MakeMenuItem(QualityReportsStatus(QualityReportsEnabled()),
                                              "TextPrimaryBrush", OnMenuQualityReportsClicked, UiIcons.Activity);
        _menuQualityReportsItem = qualityReportsItem;
        AutomationProperties.SetAutomationId(qualityReportsItem, "ConnectionReports.MenuItem");
        AutomationProperties.SetName(qualityReportsItem, QualityReportsStatus(QualityReportsEnabled()));
        _menuCopyLogPathItem = null;
        _menuViewCrashLogItem = null;
#if !VPNROUTER_PLAY
        _menuUpdateCheckItem = MakeMenuItem(Localization.MenuItemUpdateCheck,
                                            "TextPrimaryBrush", OnMenuUpdateCheckClicked, UiIcons.RefreshCw);
#endif
        _menuExportConfigItem = null;
        _menuImportConfigItem = null;
        _menuResetSettingsItem = MakeMenuItem(Localization.MenuItemResetSettings,
                                              "DangerFgBrush", OnMenuResetSettingsClicked, UiIcons.Trash);
        _menuCheckLeaksItem = MakeMenuItem(Localization.MenuItemCheckLeaks,
                                           "TextPrimaryBrush", OnMenuCheckLeaksClicked, UiIcons.ShieldCheck);
        _menuHealthCheckItem = MakeMenuItem(Localization.MenuItemHealthCheck,
                                            "TextPrimaryBrush", OnMenuHealthCheckClicked, UiIcons.Activity);
        _menuRestartSafeModeItem = MakeMenuItem(Localization.MenuItemSafeMode,
                                                "TextPrimaryBrush", OnMenuRestartSafeModeClicked, UiIcons.LifeBuoy);
        _menuAboutLabel = new TextBlock
        {
            Text = Localization.SmpMenuAbout,
            FontSize = UiScale.Fs(11),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _menuAboutLabel.BindToken(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        _menuVersionPill = new TextBlock
        {
            Text = VPNRouter.Core.AppVersion.Version,
            FontSize = UiScale.Fs(9),
            FontFamily = new FontFamily("Consolas, 'SF Mono', 'Cascadia Code', 'Ubuntu Mono', monospace"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _menuVersionPill.BindToken(TextBlock.ForegroundProperty, "TextMutedBrush");
        var aboutIcon = IconContent(UiIcons.Info, UiScale.Ic(16));
        aboutIcon.BindToken(IconView.ForegroundProperty, "TextPrimaryBrush");
        aboutIcon.VerticalAlignment = VerticalAlignment.Center;
        var aboutGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 6,
        };
        Grid.SetColumn(aboutIcon, 0);
        Grid.SetColumn(_menuAboutLabel, 1);
        Grid.SetColumn(_menuVersionPill, 2);
        aboutGrid.Children.Add(aboutIcon);
        aboutGrid.Children.Add(_menuAboutLabel);
        aboutGrid.Children.Add(_menuVersionPill);
        _menuVersionItem = new Avalonia.Controls.Button
        {
            Content = aboutGrid,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
            MinHeight = 48,
            Padding = new Thickness(12, 8),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(GetRadius("RadiusXs")),
        };
        _menuVersionItem.Click += OnMenuAboutClicked;
        AutomationProperties.SetName(_menuVersionItem, Localization.SmpMenuAbout);

        var menuStack = new StackPanel
        {
            Spacing = 1,
        };

        AppendMenuSectionWithControls(menuStack, Localization.MenuSectionView,
                                      new Control[] { themeRow, langRow });
        AppendMenuSection(menuStack, Localization.MenuSectionDiagnostics,
                          new[] { _menuOpenLogItem, _menuExportDiagItem, qualityReportsItem, _menuCheckLeaksItem,
#if !VPNROUTER_PLAY
                                  _menuUpdateCheckItem,
#endif
                          });
        AppendMenuSection(menuStack, Localization.MenuSectionTroubleshooting,
                          new[] { _menuHealthCheckItem, _menuRestartSafeModeItem });
        menuStack.Children.Add(_menuResetSettingsItem);
        AppendMenuDivider(menuStack);
        _menuAddTileItem = MakeMenuItem(Localization.MenuItemAddTile,
                                        "TextPrimaryBrush", OnMenuAddTileClicked, UiIcons.SquarePlus);
        menuStack.Children.Add(_menuAddTileItem);
        menuStack.Children.Add(_menuVersionItem);

        var advancedToggleBtn = new Avalonia.Controls.Button
        {
            Content = IconText(UiIcons.ChevronRight, Localization.SmpToggleToAdvanced, 14, iconAfter: true),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(0, 8),
            Margin = new Thickness(0, 6, 0, 0),
            FontSize = UiScale.Fs(11),
            FontWeight = FontWeight.SemiBold,
            MinHeight = 48,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
        };
        advancedToggleBtn.BindToken(Avalonia.Controls.Button.BackgroundProperty, "AccentSolidBrush");
        advancedToggleBtn.BindToken(Avalonia.Controls.Button.ForegroundProperty, "AccentOnSolidBrush");
        advancedToggleBtn.Click += (_, _) =>
        {
            if (_kebabPopup is not null) _kebabPopup.IsOpen = false;
            if (_advShellOverlay is { IsVisible: true }) CloseAdvancedShell();
            else OpenAdvancedShell();
        };
        _menuAdvancedToggleBtn = advancedToggleBtn;
        menuStack.Children.Add(advancedToggleBtn);

        var menuPanel = new Border
        {
            Width = 288,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(GetRadius("RadiusMd")),
            Padding = new Thickness(6),
        };
        menuPanel.BindToken(Border.BackgroundProperty, "SurfaceBaseBrush");
        menuPanel.BindToken(Border.BorderBrushProperty, "BorderDefaultBrush");
        menuPanel.BindToken(Border.BoxShadowProperty, "ShadowMd");

        _kebabPopup = new AndroidMenuPopup(menuPanel, menuStack);

        _quickAddButton = new Avalonia.Controls.Button
        {
            Content = IconContent(UiIcons.Plus, 18),
            Width = 48,
            Height = 48,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _quickAddButton.BindToken(Avalonia.Controls.Button.ForegroundProperty, "TextPrimaryBrush");
        ToolTip.SetTip(_quickAddButton, QuickAddTitleText);
        AutomationProperties.SetName(_quickAddButton, QuickAddTitleText);
        _quickAddButton.Click += (_, _) => OpenQuickAddOverlay();

        var headerRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"),
            ColumnSpacing = 4,
        };
        mascot.Margin = new Thickness(0, 0, 8, 0);
        Grid.SetColumn(mascot, 0);
        Grid.SetColumn(brandStack, 1);
        Grid.SetColumn(_quickAddButton, 2);
        Grid.SetColumn(_kebabMenuButton, 3);
        headerRow.Children.Add(mascot);
        headerRow.Children.Add(brandStack);
        headerRow.Children.Add(_quickAddButton);
        headerRow.Children.Add(_kebabMenuButton);

        return headerRow;
    }

    private StackPanel BuildSimpleStatusCard()
    {
        _statusCard = new StatusCard
        {
            IsOff = true,
            IsOn = false,
            IsWarn = false,
            Emblem = LoadMascot(onLightGround: true),
        };
        _statusCard.Clicked += (s, e) =>
        {
            if (_ctaConnect is { IsVisible: true, IsEnabled: true } || _ctaDisconnect?.IsVisible == true)
                OnConnectClicked(s, new RoutedEventArgs());
        };

        _statusHealthCheck = new TextBlock
        {
            Text = string.Empty,
            FontSize = UiScale.Fs(10),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(8, 0, 8, 0),
            LineHeight = UiScale.Lh(14),
            IsVisible = false,
        };
        _statusHealthCheck.BindToken(TextBlock.ForegroundProperty, "TextMutedBrush");
        var healthRow = WithStatusIcon(_statusHealthCheck, out var healthIcon, centered: true);
        _statusHealthIcon = healthIcon;

        _statusErrorOneLiner = new TextBlock
        {
            Text = string.Empty,
            FontSize = UiScale.Fs(10),
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(8, 0, 8, 0),
            LineHeight = UiScale.Lh(14),
            IsVisible = false,
        };
        _statusErrorOneLiner.BindToken(TextBlock.ForegroundProperty, "DangerFgBrush");

        var statusCard = new StackPanel
        {
            Spacing = 6,
            Children = { _statusCard, healthRow, _statusErrorOneLiner },
        };

        return statusCard;
    }

    private StackPanel BuildServerInputSection(double radiusLg)
    {
        _serverInputLabel = new TextBlock
        {
            Text = Localization.SmpInputLabel,
            FontSize = UiScale.Fs(9),
            FontWeight = FontWeight.SemiBold,
        };
        _serverInputLabel.BindToken(TextBlock.ForegroundProperty, "TextSecondaryBrush");

        var linkIcon = IconContent(UiIcons.Link, 16).BindToken(IconView.ForegroundProperty, "TextMutedBrush");
        linkIcon.Margin = new Thickness(12, 0, 0, 0);
        _serverInput = new TextBox
        {
            FontSize = UiScale.Fs(10),
            MinHeight = 48,
            Padding = new Thickness(8, 10, 12, 10),
            VerticalContentAlignment = VerticalAlignment.Center,
            InnerLeftContent = linkIcon,
            AcceptsReturn = true,
            MaxLines = 2,
            CornerRadius = new CornerRadius(radiusLg),
            PlaceholderText = Localization.SmpInputWatermark,
        };
        BindSimpleInput();
        AutomationProperties.SetName(_serverInput, Localization.SmpInputLabel);
        _serverInput.TextChanged += (_, _) =>
        {
            if (_serverInputError != null) _serverInputError.IsVisible = false;
            RefreshHomeConnectEnabled();
        };

        var smpQrButton = _smpQrButton = new Avalonia.Controls.Button
        {
            Content = IconContent(UiIcons.ScanQrCode, 22),
            Width = 48,
            MinHeight = 48,
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            CornerRadius = new CornerRadius(radiusLg),
        };
        smpQrButton.BindToken(Avalonia.Controls.Button.BackgroundProperty, "AccentBgSubtleBrush");
        smpQrButton.BindToken(Avalonia.Controls.Button.ForegroundProperty, "AccentFgBrush");
        ToolTip.SetTip(smpQrButton, Strings.AndroidHomeScanSource);
        AutomationProperties.SetName(smpQrButton, Strings.AndroidHomeScanSource);
        smpQrButton.Click += OnSimpleQrScanClicked;

        var inputRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 6,
        };
        Grid.SetColumn(_serverInput, 0);
        Grid.SetColumn(smpQrButton, 1);
        inputRow.Children.Add(_serverInput);
        inputRow.Children.Add(smpQrButton);

        _serverInputError = new TextBlock
        {
            FontSize = UiScale.Fs(10),
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false,
        };
        _serverInputError.BindToken(TextBlock.ForegroundProperty, "DangerFgBrush");
        AutomationProperties.SetLiveSetting(_serverInputError, AutomationLiveSetting.Polite);

        _openSavedSubscriptions = HomeGhostButton(string.Empty);
        _openSavedSubscriptions.IsVisible = false;
        _openSavedSubscriptions.Click += (_, _) => OpenAdvancedShell(AdvancedTab.Subscribe);

        var inputSection = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                _openSavedSubscriptions,
                _serverInputLabel,
                inputRow,
                _serverInputError,
            },
        };

        return inputSection;
    }

    private void BuildConnectButtons()
    {
        const double ctaMinHeight = 48;

        _ctaConnect = new Avalonia.Controls.Button
        {
            Content = Localization.ButtonConnect,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            MinHeight = ctaMinHeight,
            Padding = new Thickness(8, 8),
            FontSize = UiScale.Fs(13),
            FontWeight = FontWeight.SemiBold,
            BorderThickness = new Thickness(0),
            IsVisible = true,
        };
        _ctaConnect.Classes.Add("home-cta");
        _ctaConnect.Classes.Add("home-connect");
        _ctaConnect.BindToken(Avalonia.Controls.Button.CornerRadiusProperty, "RadiusPill");
        _ctaConnect.BindToken(Avalonia.Controls.Button.BackgroundProperty, "AccentSolidBrush");
        _ctaConnect.BindToken(Avalonia.Controls.Button.ForegroundProperty, "AccentOnSolidBrush");
        AutomationProperties.SetAutomationId(_ctaConnect, "Simple.Connect");
        _ctaConnect.Click += OnHomeAction;

        _ctaConnecting = new Avalonia.Controls.Button
        {
            Content = VPNRouter.Core.Localization.Strings.SmpCtaWait,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            MinHeight = ctaMinHeight,
            Padding = new Thickness(8, 8),
            FontSize = UiScale.Fs(13),
            FontWeight = FontWeight.SemiBold,
            BorderThickness = new Thickness(0),
            IsEnabled = false,
            Focusable = false,
            IsHitTestVisible = false,
            IsVisible = false,
        };
        _ctaConnecting.Classes.Add("home-cta");
        _ctaConnecting.Click += (_, _) => CancelSubscriptionConnect();
        _ctaConnecting.BindToken(Avalonia.Controls.Button.CornerRadiusProperty, "RadiusPill");
        _ctaConnecting.BindToken(Avalonia.Controls.Button.BackgroundProperty, "SurfaceSunkenBrush");
        _ctaConnecting.BindToken(Avalonia.Controls.Button.ForegroundProperty, "TextSecondaryBrush");

        _ctaDisconnect = new Avalonia.Controls.Button
        {
            Content = Localization.ButtonDisconnect,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            MinHeight = ctaMinHeight,
            Padding = new Thickness(8, 8),
            FontSize = UiScale.Fs(13),
            FontWeight = FontWeight.SemiBold,
            BorderThickness = new Thickness(1),
            IsVisible = false,
        };
        _ctaDisconnect.Classes.Add("home-cta");
        _ctaDisconnect.BindToken(Avalonia.Controls.Button.CornerRadiusProperty, "RadiusPill");
        _ctaDisconnect.BindToken(Avalonia.Controls.Button.BackgroundProperty, "SurfaceBaseBrush");
        _ctaDisconnect.BindToken(Avalonia.Controls.Button.ForegroundProperty, "TextPrimaryBrush");
        _ctaDisconnect.BindToken(Avalonia.Controls.Button.BorderBrushProperty, "BorderStrongBrush");
        AutomationProperties.SetAutomationId(_ctaDisconnect, "Simple.Disconnect");
        _ctaDisconnect.Click += OnConnectClicked;
    }

    private void AttachTouchScrolling(ScrollViewer mainScroller)
    {
        const double scrollStartDistance = 8.0;
        bool isDragging = false;
        double dragStartY = 0;
        double lastY = 0;
        IPointer? activePointer = null;
        mainScroller.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            var p = e.GetCurrentPoint(mainScroller);
            if (p.Pointer.Type != PointerType.Touch && p.Pointer.Type != PointerType.Pen)
                return;
            // A popup can route through a logical parent outside its visual tree.
            if (e.Source is not Visual source ||
                (source != mainScroller && !mainScroller.IsVisualAncestorOf(source)) ||
                source.FindAncestorOfType<AndroidServerPickerList>(includeSelf: true) != null)
                return;

            isDragging = false;
            dragStartY = p.Position.Y;
            lastY = p.Position.Y;
            activePointer = e.Pointer;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        mainScroller.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            var p = e.GetCurrentPoint(mainScroller);
            if (p.Pointer.Type != PointerType.Touch && p.Pointer.Type != PointerType.Pen)
                return;
            if (activePointer != e.Pointer) return;
            var totalDeltaY = p.Position.Y - dragStartY;
            if (!isDragging)
            {
                if (System.Math.Abs(totalDeltaY) < scrollStartDistance) return;
                isDragging = true;
                e.Pointer.Capture(mainScroller);
                try
                {
                    var topLevel = global::Avalonia.Controls.TopLevel.GetTopLevel(mainScroller);
                    var focused = topLevel?.FocusManager?.GetFocusedElement();
                    if (focused is Avalonia.Controls.TextBox)
                    {
                        mainScroller.Focus();
                        HideAndroidSoftKeyboard();
                    }
                }
                catch
                {
                }
            }
            var dy = p.Position.Y - lastY;
            lastY = p.Position.Y;
            var maxOffset = System.Math.Max(0,
                mainScroller.Extent.Height - mainScroller.Viewport.Height);
            var newY = System.Math.Max(0,
                System.Math.Min(mainScroller.Offset.Y - dy, maxOffset));
            mainScroller.Offset = new Vector(mainScroller.Offset.X, newY);
            e.Handled = true;
        }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        mainScroller.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            if (activePointer != e.Pointer) return;
            if (isDragging)
            {
                e.Pointer.Capture(null);
                e.Handled = true;
            }
            isDragging = false;
            activePointer = null;
        }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        mainScroller.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) =>
        {
            isDragging = false;
            activePointer = null;
        }, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private static Bitmap? _mascotLight;
    private static Bitmap? _mascotDark;

    private Bitmap LoadMascot(bool onLightGround = false)
    {
        if (_mascotLight is null)
        {
            try
            {
                using var stream = AssetLoader.Open(new Uri("avares://VPNRouter.Android/Assets/penguin_mascot.png"));
                _mascotLight = new Bitmap(stream);
            }
            catch
            {
                var wb = new WriteableBitmap(new PixelSize(1, 1), new Vector(96, 96),
                    PixelFormat.Bgra8888, AlphaFormat.Unpremul);
                _mascotLight = wb;
            }
        }
        if (!onLightGround && ActualThemeVariant == ThemeVariant.Dark)
        {
            _mascotDark ??= TryBuildInverted(_mascotLight) ?? _mascotLight;
            return _mascotDark;
        }
        return _mascotLight;
    }

    private static Bitmap? TryBuildInverted(Bitmap source)
    {
        try
        {
            var size = source.PixelSize;
            var wb = new WriteableBitmap(size, source.Dpi, PixelFormat.Bgra8888, AlphaFormat.Unpremul);
            using var fb = wb.Lock();
            int byteCount = fb.RowBytes * size.Height;
            source.CopyPixels(new PixelRect(size), fb.Address, byteCount, fb.RowBytes);
            var bytes = new byte[byteCount];
            System.Runtime.InteropServices.Marshal.Copy(fb.Address, bytes, 0, byteCount);
            for (int i = 0; i + 3 < bytes.Length; i += 4)
            {
                bytes[i + 0] = (byte)(255 - bytes[i + 0]);
                bytes[i + 1] = (byte)(255 - bytes[i + 1]);
                bytes[i + 2] = (byte)(255 - bytes[i + 2]);
            }
            System.Runtime.InteropServices.Marshal.Copy(bytes, 0, fb.Address, byteCount);
            return wb;
        }
        catch
        {
            return null;
        }
    }

    private TextBlock MakeChip(string label, string bgKey, string fgKey)
    {
        var tb = new TextBlock
        {
            Text = label,
            FontSize = UiScale.Fs(9),
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(7, 2),
            VerticalAlignment = VerticalAlignment.Center,
        };
        tb.BindToken(TextBlock.ForegroundProperty, fgKey);
        tb.BindToken(TextBlock.BackgroundProperty, bgKey);
        AddChipTransitions(tb);
        return tb;
    }

    private Avalonia.Controls.Button StyledSecondaryButton(string label)
    {
        var btn = new Avalonia.Controls.Button
        {
            Content = label,
            FontSize = UiScale.Fs(12),
            FontWeight = FontWeight.Medium,
            Padding = new Thickness(14, 7),
            CornerRadius = new CornerRadius(GetRadius("RadiusXs")),
            BorderThickness = new Thickness(1),
        };
        btn.BindToken(Avalonia.Controls.Button.BackgroundProperty, "SurfaceRaisedBrush");
        btn.BindToken(Avalonia.Controls.Button.ForegroundProperty, "TextPrimaryBrush");
        btn.BindToken(Avalonia.Controls.Button.BorderBrushProperty, "BorderDefaultBrush");
        return btn;
    }

    /// <summary>A down chevron that points up while its section is open (the "Hide" state).</summary>
    private static void SetDisclosureChevron(IconView? chevron, bool open)
    {
        if (chevron is null) return;
        if (chevron.Transitions is null && UiMotion.Enabled)
        {
            chevron.Transitions = new Avalonia.Animation.Transitions
            {
                new Avalonia.Animation.TransformOperationsTransition
                {
                    Property = Visual.RenderTransformProperty,
                    Duration = TimeSpan.FromMilliseconds(180),
                    Easing = new Avalonia.Animation.Easings.CubicEaseOut(),
                },
            };
        }
        chevron.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse(open ? "rotate(180deg)" : "rotate(0deg)");
    }

    private void OnSimpleQrScanClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (MainActivity.Instance is not { } activity || MainActivity.PendingQrScanCallback != null ||
            _serverInput is not { } input || LoadingSubscription) return;
        var before = input.Text;
        var revision = AndroidStorage.SubscriptionImportRevision;
        var saved = AndroidStorage.SavedServerInput();
        HideAndroidSoftKeyboard();
        MainActivity.PendingQrScanCallback = (success, text) => Dispatcher.UIThread.Post(() =>
        {
            if (_homeLayout?.IsVisible != true || _inputCard?.IsVisible != true ||
                !ReferenceEquals(_serverInput, input) || input.Text != before || LoadingSubscription ||
                revision != AndroidStorage.SubscriptionImportRevision || saved != AndroidStorage.SavedServerInput()) return;
            if (success || text == "cancelled") ClearCameraDenial();
            if (!success && text == "cancelled") return;
            var error = AndroidQuickAdd.Error.Invalid;
            if (!success || AndroidQuickAdd.Parse(text, out error) == null)
            {
                if (_serverInputError == null) return;
                _serverInputError.Text = success ? QuickAddMessage(error) : ScanFailure(text);
                _serverInputError.IsVisible = true;
                _serverInputError.BringIntoView();
                return;
            }
            // Scan is an input method. Only the separate Connect action may save or contact a provider.
            input.Text = text!.Trim();
            input.CaretIndex = 0;
            input.BringIntoView();
            RefreshHomeConnectEnabled();
            ShowMenuFeedback(Strings.AndroidScanReview);
        });
        activity.RequestQrCodeScan();
    }

    // A one-time grant is enough to open the scanner. Cancelling the scan
    // must not leave the previous denial visible or clear a validation error.
    private void ClearCameraDenial()
    {
        foreach (var error in new[] { _serverInputError, _quickAddError })
            if (error is { IsVisible: true } && error.Text == Localization.SmpQrPermissionDenied)
            {
                error.IsVisible = false;
                error.Text = string.Empty;
            }
    }

    private static string ScanFailure(string? reason) => reason switch
    {
        "permission_denied" => Localization.SmpQrPermissionDenied,
        "camera_unavailable" => Strings.AndroidCameraUnavailable,
        _ => Localization.SmpQrNotRecognized,
    };

    private static void HideAndroidSoftKeyboard()
    {
        try
        {
            var ctx = global::Android.App.Application.Context;
            if (ctx is null) return;
            var imm = (global::Android.Views.InputMethods.InputMethodManager?)
                ctx.GetSystemService(global::Android.Content.Context.InputMethodService);
            if (imm is null) return;
            var activity = global::VPNRouter.Android.MainActivity.Instance;
            var token = activity?.Window?.DecorView?.WindowToken;
            if (token is null) return;
            imm.HideSoftInputFromWindow(token, global::Android.Views.InputMethods.HideSoftInputFlags.None);
        }
        catch
        {
        }
    }

    private bool TrySaveServerInput(string command)
    {
        if (_serverInput is null || _serverInputError is null || !AndroidStorage.IsCurrentUiCommand(command)) return false;
        var raw = (_serverInput.Text ?? string.Empty).Trim();
        _serverInputError.IsVisible = false;

        if (raw.Split(['\r', '\n']).Any(AndroidSubscriptionRefresh.IsRetiredUri))
        {
            _serverInputError.Text = Localization.RetiredTransport;
            _serverInputError.IsVisible = true;
            return false;
        }

        bool SaveSelection(Func<bool> save)
        {
            try { if (save()) return true; }
            catch (Exception) { /* Never include pasted credentials in the error. */ }
            _serverInputError.Text = VPNRouter.Core.Localization.Strings.AndroidProfileSaveFailed;
            _serverInputError.IsVisible = true;
            return false;
        }

        if (raw.IndexOfAny(['\r', '\n']) >= 0 && !ServerUriParser.IsWireGuardConf(raw))
        {
            string targetUri;
            VlessServerEntry[]? pair;
            try { pair = ServerUriParser.ParseTurnRelayPair(raw, out targetUri); }
            catch (Exception) { pair = null; targetUri = string.Empty; }
            if (pair == null)
            {
                _serverInputError.Text = VPNRouter.Core.Localization.Strings.SmpTurnRelayChainRequired;
                _serverInputError.IsVisible = true;
                return false;
            }
            if (!SaveSelection(() => AndroidStorage.SelectServerLinks(pair, targetUri, command))) return false;
            _serverInput.Text = targetUri;
            PublishSavedServerInput();
            return true;
        }

        if (ServerUriParser.IsSupportedScheme(raw))
        {
            try
            {
                var parsed = ServerUriParser.Parse(raw);
                if (string.IsNullOrEmpty(parsed.Server) || parsed.Port <= 0)
                {
                    _serverInputError.Text = Localization.SaveStatusUriBadHost;
                    _serverInputError.IsVisible = true;
                    return false;
                }
                if (parsed.IsTurnRelay || !string.IsNullOrEmpty(parsed.DetourVia))
                {
                    _serverInputError.Text = VPNRouter.Core.Localization.Strings.SmpTurnRelayChainRequired;
                    _serverInputError.IsVisible = true;
                    return false;
                }
                if (!SaveSelection(() => AndroidStorage.SelectSingleServer(parsed, raw, command))) return false;
                PublishSavedServerInput();
                return true;
            }
            catch (PlaceholderConfigException ex)
            {
                global::Android.Util.Log.Warn("VpnRouter.Simple",
                    $"Paste: placeholder rejected — field={ex.OffendingField}");
                _serverInputError.Text = Localization.PlaceholderCredentialRejected;
                _serverInputError.IsVisible = true;
            }
            catch (Exception)
            {
                _serverInputError.Text = Strings.AndroidQuickAddInvalid;
                _serverInputError.IsVisible = true;
            }
            return false;
        }

        if (raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            if (!AndroidSubscriptionRefresh.IsSubscriptionUrl(raw))
            {
                _serverInputError.Text = Strings.AndroidInvalidSubscriptionUrl;
                _serverInputError.IsVisible = true;
                return false;
            }
            if (!SaveSelection(() => AndroidStorage.SaveSubscriptionInput(raw, command))) return false;
            RefreshConfigModeUiFromStorage();
            UpdateConfigSummary();
            return true;
        }

        _serverInputError.Text = Localization.SaveStatusUnknown;
        _serverInputError.IsVisible = true;
        return false;
    }

    private void PublishSavedServerInput()
    {
        RefreshConfigModeUiFromStorage();
        _cachedServers = AndroidStorage.GetServers();
        UpdateServerListView();
        UpdateConfigSummary();
    }


    private void OnMenuCheckLeaksClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_kebabPopup is not null) _kebabPopup.IsOpen = false;
        try
        {
            var intent = new global::Android.Content.Intent(
                global::Android.Content.Intent.ActionView,
                global::Android.Net.Uri.Parse("https://ipleak.net/"));
            intent.SetFlags(global::Android.Content.ActivityFlags.NewTask);
            global::Android.App.Application.Context.StartActivity(intent);
        }
        catch (Exception)
        {
            ShowMenuFeedback(Strings.AndroidHomeBrowserUnavailable);
        }
    }

    private async void OnMenuHealthCheckClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_kebabPopup is not null) _kebabPopup.IsOpen = false;
        if (_menuHealthCheckItem?.IsEnabled == false || !OpenLogDocument(checking: true)) return;
        var session = _documentSession;
        if (_menuHealthCheckItem is not null) _menuHealthCheckItem.IsEnabled = false;
        try
        {
            var (rows, report, saved) = await Task.Run(() =>
            {
                var results = HealthCheck.RunAll();
                var formatted = HealthCheck.FormatReport(results);
                var written = false;
                try
                {
                    var path = global::Android.App.Application.Context.FilesDir?.AbsolutePath ?? VPNRouter.Core.AppPaths.DataDir;
                    System.IO.Directory.CreateDirectory(path);
                    System.IO.File.WriteAllText(System.IO.Path.Combine(path, "last-health-check.txt"), formatted);
                    written = true;
                }
                catch (Exception ex)
                {
                    global::Android.Util.Log.Warn("VpnRouter", $"Could not store check report ({ex.GetType().Name})");
                }
                return (results, formatted, written);
            });
            if (_documentSession != session) return;
            _checkSummary!.Text = AndroidHealthSummary.Describe(rows) + (saved ? "" : "\n\n" + Strings.AndroidCheckRawMissing);
            _logViewerContent!.Text = report;
            _logViewerEmptyState!.IsVisible = false;
            _logViewerScroller!.IsVisible = true;
            _logViewerScroller.Offset = default;
        }
        catch (Exception)
        {
            if (_documentSession == session) ShowLogEmptyState(Strings.SetupWizardCheckFailed);
        }
        finally
        {
            if (_menuHealthCheckItem is not null) _menuHealthCheckItem.IsEnabled = true;
        }
    }

    private void OnMenuRestartSafeModeClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_kebabPopup is not null) _kebabPopup.IsOpen = false;
        try
        {
            try { AndroidStorage.SetSafeModeOnNextLaunch(true); }
            catch { }

            var ctx = global::Android.App.Application.Context;
            var pkg = ctx.PackageName;
            if (string.IsNullOrEmpty(pkg)) return;
            var launchIntent = ctx.PackageManager?.GetLaunchIntentForPackage(pkg);
            if (launchIntent is null) return;
            launchIntent.AddFlags(global::Android.Content.ActivityFlags.ClearTop
                                | global::Android.Content.ActivityFlags.NewTask);
            ctx.StartActivity(launchIntent);
            global::Java.Lang.JavaSystem.Exit(0);
        }
        catch (Exception)
        {
            ShowMenuFeedback(Strings.AndroidRestartFailed);
        }
    }

    private void ToggleLanguageAndRefresh()
    {
        Localization.ToggleAndPersist();
        if (_brandTitle is not null) _brandTitle.Text = Localization.BrandTitle;
        if (_menuThemeLight is not null) _menuThemeLight.Content = Localization.MenuSegLight;
        if (_menuThemeDark is not null) _menuThemeDark.Content = Localization.MenuSegDark;
        if (_menuSettingsItem is not null) SetMenuItemText(_menuSettingsItem, Localization.MenuItemSettings);
        if (_menuOpenLogItem is not null) SetMenuItemText(_menuOpenLogItem, Localization.MenuItemOpenLogs);
        if (_menuExportDiagItem is not null) SetMenuItemText(_menuExportDiagItem, Localization.MenuItemExportDiag);
        if (_menuCopyLogPathItem is not null) SetMenuItemText(_menuCopyLogPathItem, Localization.MenuItemCopyLogPath);
        if (_menuViewCrashLogItem is not null) SetMenuItemText(_menuViewCrashLogItem, Localization.MenuItemViewCrashLog);
#if !VPNROUTER_PLAY
        if (_menuUpdateCheckItem is not null) SetMenuItemText(_menuUpdateCheckItem, Localization.MenuItemUpdateCheck);
#endif
        if (_menuResetSettingsItem is not null)
            SetMenuItemText(_menuResetSettingsItem, Localization.MenuItemResetSettings);
        if (_menuAboutLabel is not null) _menuAboutLabel.Text = Localization.SmpMenuAbout;
        if (_menuVersionItem is not null) AutomationProperties.SetName(_menuVersionItem, Localization.SmpMenuAbout);
        if (_menuAdvancedToggleBtn is not null)
            UpdateMenuAdvancedToggle();
        if (_autostartCardTitleText is not null)
            _autostartCardTitleText.Text = Localization.SmpAutostartCardTitle;
        if (_menuSectionView is not null) _menuSectionView.Text = Localization.MenuSectionView;
        if (_menuSectionDiagnostics is not null) _menuSectionDiagnostics.Text = Localization.MenuSectionDiagnostics;
        if (_menuSectionTroubleshooting is not null) _menuSectionTroubleshooting.Text = Localization.MenuSectionTroubleshooting;
        if (_menuSectionAbout is not null) _menuSectionAbout.Text = Localization.MenuSectionAbout;
        RefreshAdvancedShellStrings();
        if (_menuCheckLeaksItem is not null) SetMenuItemText(_menuCheckLeaksItem, Localization.MenuItemCheckLeaks);
        if (_menuHealthCheckItem is not null) SetMenuItemText(_menuHealthCheckItem, Localization.MenuItemHealthCheck);
        if (_menuAddTileItem is not null) SetMenuItemText(_menuAddTileItem, Localization.MenuItemAddTile);
        if (_menuRestartSafeModeItem is not null) SetMenuItemText(_menuRestartSafeModeItem, Localization.MenuItemSafeMode);
        if (_profilesOverlayTitle is not null) _profilesOverlayTitle.Text = Localization.ProfilesOverlayTitle;
        if (_profilesOverlayIntro is not null) _profilesOverlayIntro.Text = Localization.ProfilesIntro;
        RefreshConfigShareLocalization();
        ApplyHealthCheckDisplay();
        ApplyErrorOneLinerDisplay();
        if (_serverInputLabel is not null) _serverInputLabel.Text = Localization.SmpInputLabel;
        if (_smpQrButton is not null)
        {
            ToolTip.SetTip(_smpQrButton, Strings.AndroidHomeScanSource);
            AutomationProperties.SetName(_smpQrButton, Strings.AndroidHomeScanSource);
        }
        if (_serverInput is not null)
        {
            _serverInput.PlaceholderText = Localization.SmpInputWatermark;
            AutomationProperties.SetName(_serverInput, Localization.SmpInputLabel);
        }
        if (_ccModeSubBtn is not null) _ccModeSubBtn.Content = Localization.CcModeSubscription;
        if (_ccModeManualBtn is not null) _ccModeManualBtn.Content = Localization.CcModeManual;
        if (_ccModeCustomBtn is not null) _ccModeCustomBtn.Content = Localization.CcModeCustom;
        if (_ccCustomLabel is not null) _ccCustomLabel.Text = Localization.CcCustomLabel;
        if (_ccCustomHint is not null) _ccCustomHint.Text = Localization.CcCustomHint;
        if (_ccCustomInput is not null) _ccCustomInput.PlaceholderText = Localization.CcCustomWatermark;
        if (_ccValidateBtn is not null) _ccValidateBtn.Content = Localization.CcValidateButton;
        if (_ccSaveCustomBtn is not null) _ccSaveCustomBtn.Content = Localization.CcSaveButton;
        if (_ccClearCustomBtn is not null) _ccClearCustomBtn.Content = Localization.CcClearButton;
        if (_serverListHeader is not null) _serverListHeader.Text = Localization.AvailableServers;
        if (_advCardTitle is not null) _advCardTitle.Text = Localization.SmpAdvCardTitle;
        RefreshHomeConnectEnabled();
        SetSubscriptionConnectProgress(_subscriptionConnectProgress);
        if (_ctaDisconnect is not null) _ctaDisconnect.Content = Localization.ButtonDisconnect;
        RefreshSubsLocalizedStrings();
#if !VPNROUTER_PLAY
        PaintUpdateOffer();
#endif
        RefreshServerListLocalizedStrings();
        RefreshQuickAddLocalization();
        RefreshHomeStrings();
        RefreshQualityReportsStrings();
        RefreshMenuButtonAccessibility();
        UpdateConfigSummary();
    }

}

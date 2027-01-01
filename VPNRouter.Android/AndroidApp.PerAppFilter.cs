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
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.UI.Controls;
using Strings = VPNRouter.Core.Localization.Strings;
using Button = Avalonia.Controls.Button;

namespace VPNRouter.Android;

public partial class AndroidApp
{
    internal static void RefreshPerAppSelection() =>
        Dispatcher.UIThread.Post(() => (Current as AndroidApp)?.UpdatePerAppSummary());

    private void ShowAppPicker()
    {
        OpenAdvancedShell(AdvancedTab.Applications);
    }

    private void ReseedAppPickerTabState()
    {
        if (!_appPickerDraft.HasEdits || !AndroidStorage.IsCurrentPickerDraft(_appPickerDraft))
        {
            if (_appPickerDraft.HasEdits) ShowMenuFeedback(Strings.AndroidPickerChanged);
            _appPickerDraft = AndroidStorage.ReadAppPickerDraft();
        }
        ApplyPickerModeVisuals();

        if (_appPickerSearch is not null) _appPickerSearch.Text = string.Empty;
        if (_appPickerSystemToggle is not null)
            _appPickerSystemToggle.IsChecked = _appPickerSystemAppsVisible;

        _changingMembership = false;
        _categoryRevision = AndroidStorage.SubscriptionImportRevision;
        _advAppsCustomCategories = AndroidStorage.GetCustomCategories();
        var savedActiveId = AndroidStorage.GetApplicationsActiveCategory();
        _advAppsActiveCategoryId = ResolveActiveCategoryId(savedActiveId)
            ?? AndroidCategoryDefaults.CustomCatchAllId;
        ShowAppCategoryChooser(false);
        _ = ReloadAppPickerCacheAsync();
    }

    private string? ResolveActiveCategoryId(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        if (AndroidCategoryDefaults.Find(id) is not null) return id;
        if (IsUserDefinedCategory(id)) return id;
        return null;
    }

    private void OnAppPickerSaveClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_pickerLoadFailed)
        {
            _ = ReloadAppPickerCacheAsync();
            return;
        }
        if (_changingMembership)
        {
            SetMembershipMode(false);
            return;
        }
        if (!_appPickerDraft.Ready) return;
        if (_appPickerDraft.NeedsConfirmation) _appPickerDraft.Confirm(SavePicker);
        UpdatePerAppSummary();
        RefreshPickerActions();
        if (!_appPickerDraft.SaveFailed) CloseAdvancedShell();
        else ShowMenuFeedback(Localization.PerAppSaveFailed);
    }

    private bool SavePicker(string mode, IEnumerable<string> packages) =>
        mode == _appPickerDraft.Mode && ReferenceEquals(packages, _appPickerDraft.Packages) &&
        AndroidStorage.SavePickerDraft(_appPickerDraft);

    private void OnAppPickerModeIncludeClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_appPickerMode == "include") return;
        _appPickerDraft.SelectMode("include");
        ApplyPickerModeVisuals();
    }

    private void OnAppPickerModeExcludeClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_appPickerMode == "exclude") return;
        _appPickerDraft.SelectMode("exclude");
        ApplyPickerModeVisuals();
    }

    private void ApplyPickerModeVisuals()
    {
        var includeActive = _appPickerMode == "include";
        var excludeActive = _appPickerMode == "exclude";
        StyleSegment(_appPickerModeIncludeBtn, includeActive);
        StyleSegment(_appPickerModeExcludeBtn, excludeActive);
        if (_appPickerModeIncludeBtn != null)
            AutomationProperties.SetName(_appPickerModeIncludeBtn, Strings.AppsVia + (includeActive ? " · " + Strings.AndroidSavedRowAvailable : ""));
        if (_appPickerModeExcludeBtn != null)
            AutomationProperties.SetName(_appPickerModeExcludeBtn, Strings.AppsDirect + (excludeActive ? " · " + Strings.AndroidSavedRowAvailable : ""));
        UpdatePerAppSummary();
        RefreshPickerActions();
    }

    private void StyleSegment(Avalonia.Controls.Button? btn, bool active)
    {
        if (btn is null) return;
        btn.Background = active ? GetBrush("AccentBgSubtleBrush") : GetBrush("SurfaceSunkenBrush");
        btn.Foreground = active ? GetBrush("AccentFgBrush") : GetBrush("TextSecondaryBrush");
        btn.BorderBrush = active ? GetBrush("BorderAccentBrush") : GetBrush("BorderSubtleBrush");
        btn.FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal;
    }

    private void OnAppPickerSystemToggleChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var newValue = _appPickerSystemToggle?.IsChecked == true;
        if (newValue == _appPickerSystemAppsVisible) return;
        _appPickerSystemAppsVisible = newValue;
        _ = ReloadAppPickerCacheAsync();
    }

    private async System.Threading.Tasks.Task ReloadAppPickerCacheAsync()
    {
        if (_appPickerList is null) return;
        var draft = _appPickerDraft;
        var scan = draft.BeginScan();
        var showSystem = _appPickerSystemAppsVisible;
        _pickerLoadFailed = false;
        RefreshPickerActions();
        _appPickerList.ItemsSource = new[] { Localization.PerAppLoading };
        List<AppListLoader.AppEntry> apps;
        try
        {
            apps = await Task.Run(() => showSystem ? AppListLoader.ListAllApps() : AppListLoader.ListUserApps());
        }
        catch
        {
            if (draft == _appPickerDraft && scan == draft.Scan)
            {
                _pickerLoadFailed = true;
                RefreshPickerActions();
                _appPickerList.ItemsSource = new[] { HomeText(Localization.PerAppLoadFailed, 11, "WarningFgBrush") };
            }
            return;
        }
        if (draft != _appPickerDraft || !draft.CompleteScan(scan)) return;
        _appPickerCache = apps;
        RefreshPickerActions();
        ApplyAppPickerFilter();
    }

    private void OnAppPickerSearchChanged(object? sender, Avalonia.Controls.TextChangedEventArgs e)
    {
        if (_appPickerSearch == null)
        {
            ApplyAppPickerFilter();
            return;
        }

        if (_appPickerSearch.Tag is not DispatcherTimer timer)
        {
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                ApplyAppPickerFilter();
            };
            _appPickerSearch.Tag = timer;
        }

        timer.Stop();
        timer.Start();
    }

    private void ApplyAppPickerFilter()
    {
        if (_appPickerList is null || !_appPickerDraft.Ready) return;
        var search = _appPickerSearch?.Text?.Trim() ?? string.Empty;

        var custom = ActiveUserCategory();
        var members = new HashSet<string>(custom?.Apps ?? [], StringComparer.OrdinalIgnoreCase);
        var savedOutsideScan = _appPickerSelected.Union(members, StringComparer.OrdinalIgnoreCase)
            .Except(_appPickerCache.Select(app => app.PackageName), StringComparer.OrdinalIgnoreCase)
            .Where(package => !string.IsNullOrWhiteSpace(package))
            .Select(package => new AppListLoader.AppEntry
            {
                PackageName = package,
                Label = Localization.PerAppSavedPackage,
            });
        var all = _appPickerCache.Concat(savedOutsideScan);
        var scoped = _changingMembership ? all : ScopeAppsToActiveCategory(all);
        var filtered = string.IsNullOrEmpty(search)
            ? scoped
            : scoped.Where(a =>
                a.Label.Contains(search, System.StringComparison.OrdinalIgnoreCase)
                || a.PackageName.Contains(search, System.StringComparison.OrdinalIgnoreCase));

        var selectedRows = new List<AppListLoader.AppEntry>();
        var availableRows = new List<AppListLoader.AppEntry>();
        foreach (var app in filtered)
        {
            if ((_changingMembership ? members : _appPickerSelected).Contains(app.PackageName))
                selectedRows.Add(app);
            else
                availableRows.Add(app);
        }

        // Initial order is checked first. Keep each row under the user's finger as it changes.
        var rows = new List<Control>(selectedRows.Count + availableRows.Count);
        foreach (var app in selectedRows.Concat(availableRows)) rows.Add(BuildAppRow(app));
        if (rows.Count == 0)
        {
            string message = search.Length > 0 ? Strings.AndroidPickerNoMatches :
                custom != null && !_changingMembership && members.Count == 0 ? Strings.AndroidPickerEmptyCustom :
                Strings.AndroidPickerNoCategoryApps;
            rows.Add(HomeText(message, 11, "TextSecondaryBrush"));
        }
        _appPickerList.ItemsSource = rows;
        UpdateAppPickerCount();
        if (_appPickerShowingCount != null)
            _appPickerShowingCount.Text = string.Format(Localization.PerAppShowingCount, selectedRows.Count + availableRows.Count);
    }

    private IEnumerable<AppListLoader.AppEntry> ScopeAppsToActiveCategory(IEnumerable<AppListLoader.AppEntry> source)
    {
        if (string.IsNullOrEmpty(_advAppsActiveCategoryId))
            return System.Linq.Enumerable.Empty<AppListLoader.AppEntry>();

        if (AndroidCategoryDefaults.IsCustomCatchAll(_advAppsActiveCategoryId)) return source;
        if (ActiveUserCategory() is { } category)
        {
            var members = new HashSet<string>(category.Apps ?? [], StringComparer.OrdinalIgnoreCase);
            return source.Where(app => members.Contains(app.PackageName));
        }

        var def = AndroidCategoryDefaults.Find(_advAppsActiveCategoryId);
        if (def is null || def.PackageHints.Count == 0)
            return System.Linq.Enumerable.Empty<AppListLoader.AppEntry>();

        var hintSet = new HashSet<string>(def.PackageHints, System.StringComparer.OrdinalIgnoreCase);
        return source.Where(a => hintSet.Contains(a.PackageName));
    }

    private bool IsUserDefinedCategory(string id) =>
        _advAppsCustomCategories.Any(c => string.Equals(c.Name, id, StringComparison.OrdinalIgnoreCase));

    private CustomCategory? ActiveUserCategory() => AndroidCategoryDefaults.Find(_advAppsActiveCategoryId) != null ? null :
        _advAppsCustomCategories.Find(c => string.Equals(c.Name, _advAppsActiveCategoryId, StringComparison.OrdinalIgnoreCase));

    private Control BuildAppRow(AppListLoader.AppEntry app)
    {
        var label = new TextBlock
        {
            Text = app.Label,
            FontSize = UiScale.Fs(12),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        label.BindToken(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var pkgLine = new TextBlock
        {
            Text = app.PackageName,
            FontSize = UiScale.Fs(9),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        pkgLine.BindToken(TextBlock.ForegroundProperty, "TextMutedBrush");
        var rowText = new StackPanel
        {
            Spacing = 1,
            Children = { label, pkgLine },
            VerticalAlignment = VerticalAlignment.Center,
        };

        var iconImage = new Image
        {
            Width = 32,
            Height = 32,
            VerticalAlignment = VerticalAlignment.Center,
            Stretch = Stretch.Uniform,
            Source = app.IconBitmap,
        };
        RenderOptions.SetBitmapInterpolationMode(iconImage, BitmapInterpolationMode.HighQuality);

        Grid.SetColumn(rowText, 1);
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { iconImage, rowText },
        };
        var membership = _changingMembership;
        var active = _advAppsActiveCategoryId;
        var draft = _appPickerDraft;
        var scan = draft.Scan;
        bool Checked() => membership
            ? ActiveUserCategory()?.Apps?.Contains(app.PackageName, StringComparer.OrdinalIgnoreCase) == true
            : draft.Packages.Contains(app.PackageName);
        var checkbox = new Avalonia.Controls.CheckBox
        {
            Content = grid,
            IsChecked = Checked(),
            Padding = new Thickness(8, 6),
            MinHeight = 48,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        AndroidActionLayout.AlignToggle(checkbox);
        AutomationProperties.SetName(checkbox, $"{app.Label} · {app.PackageName}");
        bool updating = false;
        checkbox.IsCheckedChanged += (_, _) =>
        {
            if (updating || draft != _appPickerDraft || scan != draft.Scan || !draft.Ready ||
                active != _advAppsActiveCategoryId || membership != _changingMembership) return;
            if (membership)
            {
                if (ActiveUserCategory() is not { } target ||
                    !SaveCategories(AndroidPickerCategories.Change(_advAppsCustomCategories, target,
                        app.PackageName, checkbox.IsChecked == true), target.Name))
                {
                    updating = true;
                    try { checkbox.IsChecked = Checked(); }
                    finally { updating = false; }
                }
            }
            else
            {
                draft.SetChecked(app.PackageName, checkbox.IsChecked == true, SavePicker);
                UpdatePerAppSummary();
                if (draft.SaveFailed) ShowMenuFeedback(Localization.PerAppSaveFailed);
            }
            RefreshPickerActions();
            if (checkbox.IsChecked != true && !_appPickerCache.Any(
                    entry => StringComparer.OrdinalIgnoreCase.Equals(entry.PackageName, app.PackageName)))
                ApplyAppPickerFilter();
        };
        var row = new Border
        {
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
            Margin = new Thickness(0, 0, 0, 4),
            Child = checkbox,
        };
        return row.BindToken(Border.BackgroundProperty, "SurfaceSunkenBrush");
    }

    private void UpdateAppPickerCount()
    {
        if (_appPickerCount != null)
            _appPickerCount.Text = _changingMembership
                ? string.Format(Strings.AndroidMemberCount, ActiveUserCategory()?.Apps?.Count ?? 0)
                : string.Format(Localization.PerAppCount, _appPickerSelected.Count);
    }

    private void RefreshPickerActions()
    {
        UpdateAppPickerCount();
        if (_appPickerSaveBtn == null) return;
        _appPickerSaveBtn.IsEnabled = _pickerLoadFailed || _appPickerDraft.Ready;
        _appPickerSaveBtn.Content = _pickerLoadFailed ? Strings.AndroidPickerRetry :
            !_changingMembership && _appPickerDraft.NeedsConfirmation ? Strings.AndroidPickerConfirm : Localization.PerAppSaveButton;
    }

    private Control BuildAppPickerTabContent()
    {
        _appPickerModeLabel = new TextBlock
        {
            Text = Strings.AndroidPickerModeThrough,
            TextWrapping = TextWrapping.Wrap,
            FontSize = UiScale.Fs(10),
            FontWeight = FontWeight.SemiBold,
            Foreground = GetBrush("TextMutedBrush"),
            Margin = new Thickness(8, 6, 8, 2),
        };
        _appPickerModeIncludeBtn = MakeSegmentButton(
            Strings.AppsVia,
            _appPickerMode == "include",
            OnAppPickerModeIncludeClicked);
        _appPickerModeExcludeBtn = MakeSegmentButton(
            Strings.AppsDirect,
            _appPickerMode == "exclude",
            OnAppPickerModeExcludeClicked);
        _appPickerModeIncludeBtn.MinHeight = _appPickerModeExcludeBtn.MinHeight = 48;
        var modeRow = new AndroidActionPair(_appPickerModeIncludeBtn, _appPickerModeExcludeBtn)
        {
            Margin = new Thickness(8, 0, 8, 4),
        };
        _appPickerModeHint = new TextBlock
        {
            FontSize = UiScale.Fs(10),
            Foreground = GetBrush("TextSecondaryBrush"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(8, 0, 8, 4),
        };

        _pickerRouting = new StackPanel { Children = { _appPickerModeLabel, modeRow, _appPickerModeHint } };
        _categoryMembershipTitle = HomeText(string.Empty, 12, "TextPrimaryBrush", strong: true);
        _pickerMembership = new StackPanel
        {
            IsVisible = false,
            Margin = new Thickness(8, 6),
            Children = { _categoryMembershipTitle, HomeText(Strings.AndroidEditCategoryMembers, 10, "TextSecondaryBrush") },
        };

        var clear = HomeGhostButton(string.Empty);
        clear.Content = IconContent(UiIcons.X, 18);
        clear.IsVisible = false;
        AutomationProperties.SetName(clear, Strings.SmpClearSearch);
        _appPickerSearch = new TextBox
        {
            PlaceholderText = Localization.PerAppSearchHint,
            InnerRightContent = clear,
            VerticalContentAlignment = VerticalAlignment.Center,
            MinHeight = 48,
            FontSize = UiScale.Fs(12),
            Padding = new Thickness(10, 6),
            CornerRadius = new CornerRadius(GetRadius("RadiusXs")),
            BorderThickness = new Thickness(1),
        };
        _appPickerSearch.BindToken(TextBox.BackgroundProperty, "SurfaceSunkenBrush");
        _appPickerSearch.BindToken(TextBox.BorderBrushProperty, "BorderSubtleBrush");
        AutomationProperties.SetName(_appPickerSearch, Localization.PerAppSearchHint);
        _appPickerSearch.TextChanged += OnAppPickerSearchChanged;
        _appPickerSearch.TextChanging += (_, _) => clear.IsVisible = _appPickerSearch.Text is { Length: > 0 };
        clear.Click += (_, _) =>
        {
            _appPickerSearch.Text = string.Empty;
            _appPickerSearch.Focus();
        };

        var systemToggleLabel = new TextBlock
        {
            Text = Localization.PerAppSystemAppsToggle,
            FontSize = UiScale.Fs(11),
            TextWrapping = TextWrapping.Wrap,
        };
        systemToggleLabel.BindToken(TextBlock.ForegroundProperty, "TextSecondaryBrush");

        _appPickerSystemToggle = new Avalonia.Controls.CheckBox
        {
            Content = systemToggleLabel,
            IsChecked = _appPickerSystemAppsVisible,
            MinHeight = 48,
            Padding = new Thickness(4, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AndroidActionLayout.AlignToggle(_appPickerSystemToggle);
        _appPickerSystemToggle.IsCheckedChanged += OnAppPickerSystemToggleChanged;

        _appPickerCount = new TextBlock
        {
            Text = string.Format(Localization.PerAppCount, 0),
            FontSize = UiScale.Fs(10),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _appPickerCount.BindToken(TextBlock.ForegroundProperty, "TextMutedBrush");

        _appPickerShowingCount = new TextBlock
        {
            Text = string.Format(Localization.PerAppShowingCount, 0),
            FontSize = UiScale.Fs(10),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _appPickerShowingCount.BindToken(TextBlock.ForegroundProperty, "TextMutedBrush");

        var filterRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8,
            Margin = new Thickness(8, 6, 8, 0),
        };
        Grid.SetColumn(_appPickerSearch, 0);
        Grid.SetColumn(_appPickerCount, 1);
        filterRow.Children.Add(_appPickerSearch);
        filterRow.Children.Add(_appPickerCount);

        _currentCategoryTitle = HomeText(Strings.AndroidAllApps, 11, "AccentFgBrush", strong: true);
        var arrow = IconContent(UiIcons.ChevronDown, 14);
        var category = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 6,
            Children = { _currentCategoryTitle, arrow },
        };
        Grid.SetColumn(arrow, 1);
        var filters = HomeButton(category, "AccentBgSubtleBrush");
        filters.Click += (_, _) => ShowAppCategoryChooser(true);
        _editCategoryMembers = HomeGhostButton(Strings.AndroidCategoryMembers);
        _editCategoryMembers.Click += (_, _) => SetMembershipMode(true);
        _editCategoryMembers.IsVisible = false;
        Grid.SetColumn(_editCategoryMembers, 1);
        var categoryBar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 6,
            Margin = new Thickness(8, 4),
            Children = { filters, _editCategoryMembers },
        };
        Grid.SetColumn(_appPickerShowingCount, 1);
        var togglesRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8,
            Margin = new Thickness(8, 0),
            Children = { _appPickerSystemToggle, _appPickerShowingCount },
        };

        _appPickerList = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
        };
        _appPickerList.Classes.Add("app-picker");

        _appPickerSaveBtn = new Avalonia.Controls.Button
        {
            Content = Localization.PerAppSaveButton,
            IsEnabled = false,
            MinHeight = 48,
            FontSize = UiScale.Fs(12),
            FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(0, 12),
            Margin = new Thickness(8, 6, 8, 8),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
            BorderThickness = new Thickness(0),
        };
        _appPickerSaveBtn.BindToken(Avalonia.Controls.Button.BackgroundProperty, "AccentSolidBrush");
        _appPickerSaveBtn.BindToken(Avalonia.Controls.Button.ForegroundProperty, "AccentOnSolidBrush");
        _appPickerSaveBtn.Click += OnAppPickerSaveClicked;

        // A large font, a long policy hint or extra categories must not consume
        // the list viewport. Keep the list virtualized and the save action pinned.
        var options = new ScrollViewer
        {
            Content = new StackPanel
            {
                Children = { _pickerRouting, _pickerMembership, filterRow, categoryBar, togglesRow },
            },
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Focusable = true,
        };
        AttachTouchScrolling(options);
        Grid.SetRow(_appPickerList, 1);
        Grid.SetRow(_appPickerSaveBtn, 2);
        var body = _pickerBody = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            Children = { options, _appPickerList, _appPickerSaveBtn },
        };
        body.SizeChanged += (_, e) =>
        {
            // A short membership editor yields the unused space to the app list.
            if (e.NewSize.Height > 0) options.MaxHeight = Math.Max(72, (e.NewSize.Height - 62) * .55);
        };
        body.BindToken(Grid.BackgroundProperty, "SurfaceAppBrush");
        _categoryChooser = BuildCategoryChooser();
        return new Grid { Children = { body, _categoryChooser } };
    }

    private Control BuildCategoryChooser()
    {
        _categoryOptions = new StackPanel { Spacing = 4 };
        _categoryNameInput = new TextBox
        {
            PlaceholderText = Localization.AdvAppsCategoryNamePlaceholder,
            MinHeight = 48,
            FontSize = UiScale.Fs(11),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(_categoryNameInput, Localization.AdvAppsCategoryNamePlaceholder);
        var create = HomeGhostButton(string.Empty);
        create.Content = IconContent(UiIcons.Plus, 18);
        create.IsEnabled = false;
        AutomationProperties.SetName(create, Localization.AdvAppsAddCategoryButton);
        _categoryInputError = HomeText("", 11, "DangerFgBrush");
        _categoryInputError.IsVisible = false;
        AutomationProperties.SetLiveSetting(_categoryInputError, AutomationLiveSetting.Polite);
        _categoryNameInput.TextChanging += (_, _) =>
        {
            _categoryInputError.IsVisible = false;
            create.IsEnabled = !string.IsNullOrWhiteSpace(_categoryNameInput.Text);
        };
        create.Click += (_, _) => AddAppCategory();
        _categoryNameInput.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (create.IsEnabled) AddAppCategory();
        };
        Grid.SetColumn(create, 1);
        var input = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,48"),
            ColumnSpacing = 6,
            Children = { _categoryNameInput, create },
        };
        var scroll = new ScrollViewer
        {
            Content = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    HomeText(Localization.AdvAppsAddCategoryButton, 11, "TextSecondaryBrush"),
                    input, _categoryInputError, _categoryOptions,
                },
            },
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        AttachTouchScrolling(scroll);
        var back = HomeGhostButton(Strings.AndroidPickerCategoryBack);
        back.HorizontalAlignment = HorizontalAlignment.Stretch;
        back.Click += (_, _) => ShowAppCategoryChooser(false);
        Grid.SetRow(scroll, 1);
        Grid.SetRow(back, 2);
        return new Grid
        {
            IsVisible = false,
            Margin = new Thickness(12, 6),
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            RowSpacing = 6,
            Children = { HomeText(Strings.AndroidChooseCategory, 13, "TextPrimaryBrush", strong: true), scroll, back },
        };
    }

    private void ShowAppCategoryChooser(bool show)
    {
        if (_categoryChooser == null || _pickerBody == null) return;
        _pickerBody.IsVisible = !show;
        _categoryChooser.IsVisible = show;
        HideAndroidSoftKeyboard();
        if (show) RebuildCategoryChoices();
        else UpdatePickerCategory();
    }

    private bool CloseAppPickerLayer()
    {
        if (_advShellOverlay is not { IsVisible: true } || _advShellSelectedTab != AdvancedTab.Applications) return false;
        if (_categoryChooser?.IsVisible == true) ShowAppCategoryChooser(false);
        else if (_changingMembership) SetMembershipMode(false);
        else return false;
        return true;
    }

    private void SetMembershipMode(bool editing)
    {
        _changingMembership = editing && ActiveUserCategory() != null;
        if (_appPickerSearch != null) _appPickerSearch.Text = string.Empty;
        UpdatePickerCategory();
        ApplyAppPickerFilter();
    }

    private void UpdatePickerCategory()
    {
        var category = ActiveUserCategory();
        if (category == null) _changingMembership = false;
        if (_currentCategoryTitle != null)
            _currentCategoryTitle.Text = category?.Name ?? (AndroidCategoryDefaults.IsCustomCatchAll(_advAppsActiveCategoryId)
                ? Strings.AndroidAllApps : Localization.GroupDisplayName(_advAppsActiveCategoryId ?? ""));
        if (_categoryMembershipTitle != null)
            _categoryMembershipTitle.Text = $"{Strings.AndroidCategoryMembers} · {category?.Name}";
        if (_editCategoryMembers != null) _editCategoryMembers.IsVisible = category != null && !_changingMembership;
        if (_pickerRouting != null) _pickerRouting.IsVisible = !_changingMembership;
        if (_pickerMembership != null) _pickerMembership.IsVisible = _changingMembership;
        RefreshPickerActions();
    }

    private void RebuildCategoryChoices()
    {
        if (_categoryOptions == null) return;
        _categoryOptions.Children.Clear();
        void Add(string id, string name, int count, CustomCategory? custom = null)
        {
            var current = string.Equals(_advAppsActiveCategoryId, id, StringComparison.OrdinalIgnoreCase);
            var label = HomeText(name, 11, current ? "AccentFgBrush" : "TextPrimaryBrush", strong: current);
            var detail = HomeText(custom != null
                ? string.Format(Strings.AndroidCategoryTotals, custom.Apps?.Count ?? 0, count)
                : string.Format(Localization.PerAppCount, count), 10, "TextSecondaryBrush");
            var choice = HomeButton(new StackPanel { Children = { label, detail } },
                current ? "AccentBgSubtleBrush" : "SurfaceSunkenBrush");
            AutomationProperties.SetName(choice, $"{name} · {detail.Text}" + (current ? " · " + Strings.AndroidCurrentCategory : ""));
            choice.Click += (_, _) => SelectAppCategory(id);
            if (custom == null)
            {
                _categoryOptions.Children.Add(choice);
                return;
            }
            var remove = StyledRowActionButton(UiIcons.Trash, Strings.AndroidDeleteCategory, name);
            remove.MinHeight = remove.MinWidth = 48;
            remove.Click += (_, _) => PromptDeleteCustomCategory(custom);
            choice.AddHandler(InputElement.HoldingEvent, (_, e) =>
            {
                if (e.HoldingState != HoldingState.Started) return;
                e.Handled = true;
                PromptDeleteCustomCategory(custom);
            });
            Grid.SetColumn(remove, 1);
            _categoryOptions.Children.Add(new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,48"),
                ColumnSpacing = 6,
                Children = { choice, remove },
            });
        }

        Add(AndroidCategoryDefaults.CustomCatchAllId, Strings.AndroidAllApps, _appPickerSelected.Count);
        foreach (var category in _advAppsCustomCategories)
        {
            if (string.IsNullOrWhiteSpace(category.Name)) continue;
            Add(category.Name, category.Name, category.Apps?.Count(_appPickerSelected.Contains) ?? 0, category);
        }
        foreach (var category in AndroidCategoryDefaults.All)
        {
            if (AndroidCategoryDefaults.IsCustomCatchAll(category.Id)) continue;
            Add(category.Id, Localization.GroupDisplayName(category.Id), category.PackageHints.Count(_appPickerSelected.Contains));
        }
    }

    private void SelectAppCategory(string id, bool edit = false)
    {
        if (!AndroidStorage.SetApplicationsActiveCategory(id))
        {
            ShowMenuFeedback(Strings.AndroidCategoryFailed);
            return;
        }
        _advAppsActiveCategoryId = id;
        ShowAppCategoryChooser(false);
        SetMembershipMode(edit);
    }

    private bool SaveCategories(List<CustomCategory>? next, string active)
    {
        if (next == null || !AndroidStorage.SaveCategoryEdit(_advAppsCustomCategories, next, active, _categoryRevision))
        {
            ShowMenuFeedback(Strings.AndroidCategoryFailed);
            return false;
        }
        _advAppsCustomCategories = next;
        _advAppsActiveCategoryId = active;
        return true;
    }

    private void PromptDeleteCustomCategory(CustomCategory target)
    {
        var expected = _advAppsCustomCategories;
        var active = _advAppsActiveCategoryId;
        MainActivity.Instance?.ConfirmProfileChange(Strings.AndroidCategoryDelete,
            $"{target.Name}\n\n{Strings.AndroidCategoryOnly}", Strings.AndroidDeleteCategory, () =>
        {
            if (_categoryChooser?.IsVisible != true || !ReferenceEquals(expected, _advAppsCustomCategories) ||
                active != _advAppsActiveCategoryId) return;
            var reset = string.Equals(active, target.Name, StringComparison.OrdinalIgnoreCase);
            if (!SaveCategories(AndroidPickerCategories.Change(expected, target),
                reset ? AndroidCategoryDefaults.CustomCatchAllId : active ?? AndroidCategoryDefaults.CustomCatchAllId)) return;
            RebuildCategoryChoices();
            UpdatePickerCategory();
            ApplyAppPickerFilter();
        });
    }

    private void AddAppCategory()
    {
        var name = _categoryNameInput?.Text?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        var next = AndroidPickerCategories.Add(_advAppsCustomCategories, name);
        if (next == null || string.Equals(name, Strings.AndroidAllApps, StringComparison.OrdinalIgnoreCase) ||
            AndroidCategoryDefaults.All.Where(d => !AndroidCategoryDefaults.IsCustomCatchAll(d.Id))
                .Any(d => string.Equals(name, Localization.GroupDisplayName(d.Id), StringComparison.OrdinalIgnoreCase)))
        {
            if (_categoryInputError != null)
            {
                _categoryInputError.Text = Strings.AndroidCategoryExists;
                _categoryInputError.IsVisible = true;
                Dispatcher.UIThread.Post(() => _categoryInputError.BringIntoView(), DispatcherPriority.Background);
            }
            return;
        }
        if (!SaveCategories(next, name)) return;
        _categoryNameInput!.Text = string.Empty;
        ShowAppCategoryChooser(false);
        SetMembershipMode(true);
    }

#if !VPNROUTER_PLAY
    private void OnMenuUpdateCheckClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_kebabPopup is not null) _kebabPopup.IsOpen = false;
        _ = RunUpdateCheckAsync(manual: true);
    }
#endif

    private void OnMenuResetSettingsClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        MainActivity.Instance?.ConfirmProfileChange(Core.Localization.Strings.AndroidResetTitle,
            Localization.MenuItemResetConfirm, Core.Localization.Strings.AndroidResetAction, () =>
        {
            try
            {
                AndroidStorage.ResetServerSelection();
                if (_ccCustomInput is not null) _ccCustomInput.Text = string.Empty;
                ReloadServerListFromStorage();
                RefreshConfigModeUiFromStorage();
                UpdateConfigSummary();
                ShowMenuFeedback(Localization.MenuItemResetDone);
            }
            catch (Exception)
            {
                ShowMenuFeedback(Core.Localization.Strings.AndroidProfileSaveFailed);
            }
        });
    }

    private void OnMenuRepoClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_kebabPopup is not null) _kebabPopup.IsOpen = false;
        try
        {
            var intent = new global::Android.Content.Intent(global::Android.Content.Intent.ActionView,
                global::Android.Net.Uri.Parse("https://github.com/PavelLizunov/VPNRouter"));
            intent.SetFlags(global::Android.Content.ActivityFlags.NewTask);
            global::Android.App.Application.Context.StartActivity(intent);
        }
        catch (Exception ex)
        {
            ShowMenuFeedback($"Error: {ex.GetType().Name}");
        }
    }
}

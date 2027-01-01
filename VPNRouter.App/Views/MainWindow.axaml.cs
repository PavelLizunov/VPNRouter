using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Platform;
using Avalonia.VisualTree;
using VPNRouter.App.Controls;
using VPNRouter.App.ViewModels;
using VPNRouter.Core.Services;

namespace VPNRouter.App.Views;

public partial class MainWindow : Window
{
    private readonly WindowWorkArea _workArea;
    private int _quickAddRevision;
    private bool _quickAddSaving;
    private (Button Link, StackPanel Home, StackPanel Page)? _menuSection;
    internal ConnectionReportsWindow? ReportsDialog { get; private set; }
    internal BackgroundProbesWindow? ProbesDialog { get; private set; }

    public MainWindow()
    {
        InitializeComponent();
        _workArea = new WindowWorkArea(this);
        WindowViewport.SizeChanged += (_, e) =>
        {
            // Keep list viewports finite even when the display is shorter than the normal minimum.
            var shortScreen = e.NewSize.Height < WindowLayout.MinHeight;
            var narrow = e.NewSize.Width < WindowLayout.MinWidth;
            NoticesViewport.MaxHeight = Math.Clamp(e.NewSize.Height - 370, 150, 360);
            WindowLayout.Height = shortScreen ? WindowLayout.MinHeight : double.NaN;
            WindowLayout.Width = narrow ? WindowLayout.MinWidth : double.NaN;
            WindowViewport.VerticalScrollBarVisibility = shortScreen ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            WindowViewport.HorizontalScrollBarVisibility = narrow ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        };
        if (QuickAddButton?.Flyout is { } quickAddFlyout)
        {
            quickAddFlyout.Opened += OnQuickAddFlyoutOpened;
            quickAddFlyout.Closed += OnQuickAddFlyoutClosed;
        }
        if (QuickAddInput != null)
        {
            QuickAddInput.TextChanging += (_, _) =>
            {
                _quickAddRevision++;
                RefreshQuickAddSubmit();
                if (QuickAddError != null)
                {
                    QuickAddError.Text = string.Empty;
                    QuickAddError.IsVisible = false;
                }
                if (QuickAddNotice != null)
                {
                    QuickAddNotice.Text = string.Empty;
                    QuickAddNotice.IsVisible = false;
                }
            };
        }
        RefreshMenuLabels();

        Opened += (_, _) =>
        {
            try { LaunchFailureCounter.MarkStable(); }
            catch { }
        };

        if (System.OperatingSystem.IsLinux())
        {
            try
            {
                using var stream = AssetLoader.Open(
                    new System.Uri("avares://VPNRouter.App/Assets/penguin_logo.png"));
                this.Icon = new WindowIcon(stream);
            }
            catch { }
        }

        Closed += (_, _) =>
        {
            if (DataContext is MainWindowViewModel vm)
            {
                vm.PropertyChanged -= OnViewModelPropertyChanged;
                vm.ConnectionReportsRequested -= OnConnectionReportsRequested;
                vm.BackgroundProbesRequested -= OnBackgroundProbesRequested;
                try { vm.Dispose(); }
                catch { }
            }
        };
    }

    internal const double PreferredHeight = 820;

    // Back to the default size (width 520, the tall default fitted to the screen) after the window was squeezed or stretched; bound to a
    // double click on the brand tile and to a menu item.
    internal void ResetWindowSize()
    {
        if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        Width = 520;
        Height = PreferredHeight;
        _workArea.Fit();
    }

    private void OnBrandTileDoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        ResetWindowSize();
        e.Handled = true;
    }

    // Click precedes Command. Keep the menu attached until the command runs.
    private void OnMenuNavigationClick(object? sender, RoutedEventArgs e) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() => OverflowMenuButton.Flyout?.Hide());

    private void OnFooterSetupClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel { OfferSetupInFooter: true, CanToggleConnection: true } vm) return;
        vm.SelectedTabIndex = 0;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (DataContext != vm || !vm.IsServersTabSelected || vm.IsSimpleMode || !vm.NeedsInitialSetup) return;
            var input = this.GetVisualDescendants().OfType<TextBox>()
                .FirstOrDefault(t => t.Name == "ManualLinks" && t.IsEffectivelyVisible);
            input?.Focus();
            input?.BringIntoView();
        }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void OnResetWindowSizeClick(object? sender, RoutedEventArgs e)
    {
        OverflowMenuButton.Flyout?.Hide();
        ResetWindowSize();
    }

    private void OnOverflowMenuOpening(object? sender, EventArgs e)
    {
        // Build once, but never reopen inside a previously selected section.
        if (sender is not Flyout { Content: Border host }) return;
        host.Child ??= ((IDataTemplate)host.Resources["OverflowMenuContent"]!).Build(DataContext);
        if (host.Child is ScrollViewer scroll)
        {
            scroll.MaxHeight = Math.Clamp(ClientSize.Height - 80, 220, 520);
            scroll.ScrollToHome();
        }
    }

    private void OnMenuSectionClick(object? sender, RoutedEventArgs e)
    {
        if (_menuSection != null ||
            sender is not Button { Parent: StackPanel home, CommandParameter: StackPanel page } link) return;

        _menuSection = (link, home, page);
        page.IsVisible = true;
        home.IsVisible = false;
        page.FindAncestorOfType<ScrollViewer>()?.ScrollToHome();
        page.Children.OfType<Button>().First().Focus();
    }

    private void OnMenuBackClick(object? sender, RoutedEventArgs e) => ReturnToMenu(restoreFocus: true);

    private void OnOverflowMenuClosed(object? sender, EventArgs e) => ReturnToMenu(restoreFocus: false);

    private void OnOverflowKeyDown(object? sender, KeyEventArgs e)
    {
        if (_menuSection == null || e.KeyModifiers != KeyModifiers.None ||
            e.Key is not (Key.Left or Key.Back)) return;
        ReturnToMenu(restoreFocus: true);
        e.Handled = true;
    }

    private void ReturnToMenu(bool restoreFocus)
    {
        if (_menuSection is not { } current) return;
        _menuSection = null;
        // Closing detaches the flyout from its inherited data context before Closed.
        if (DataContext is MainWindowViewModel vm) vm.DisarmConfigReset();
        current.Home.IsVisible = true;
        current.Page.IsVisible = false;
        if (restoreFocus)
        {
            current.Link.Focus();
            current.Link.BringIntoView();
        }
    }

    private void OnOpenVersionHistoryClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (this.FindControl<Button>("OverflowMenuButton")?.Flyout is { } flyout)
            flyout.Hide();
        if (DataContext is MainWindowViewModel vm)
            vm.OpenVersionHistoryFromMenu();
    }

    private void RefreshMenuLabels()
    {
        var russian = (DataContext as MainWindowViewModel)?.IsRussian ?? VPNRouter.Core.Localization.Strings.Lang == "ru";
        var addTitle = russian ? "Добавить подписку или сервер" : "Add subscription or server";
        if (QuickAddButton != null)
        {
            ToolTip.SetTip(QuickAddButton, addTitle);
            AutomationProperties.SetName(QuickAddButton, addTitle);
        }
        if (QuickAddTitle != null)
            QuickAddTitle.Text = addTitle;
        if (QuickAddInput != null)
            AutomationProperties.SetName(QuickAddInput, addTitle);
        if (QuickAddPasteButton != null)
            QuickAddPasteButton.Content = VPNRouter.Core.Localization.Strings.SmpPasteLink;
        if (QuickAddCancelButton != null)
            QuickAddCancelButton.Content = VPNRouter.Core.Localization.Strings.CommonCancel;
        if (QuickAddSaveButton != null)
            QuickAddSaveButton.Content = russian ? "Добавить" : "Add";
    }

    private void OnQuickAddFlyoutOpened(object? sender, EventArgs e)
    {
        _quickAddRevision++;
        RefreshMenuLabels();
        if (QuickAddInput != null)
        {
            QuickAddInput.Text = string.Empty;
            QuickAddInput.IsEnabled = !_quickAddSaving;
        }
        if (QuickAddError != null)
        {
            QuickAddError.Text = string.Empty;
            QuickAddError.IsVisible = false;
        }
        if (QuickAddNotice != null)
        {
            QuickAddNotice.Text = string.Empty;
            QuickAddNotice.IsVisible = false;
        }
        if (QuickAddProgress != null)
            QuickAddProgress.IsVisible = _quickAddSaving;
        RefreshQuickAddSubmit();
        QuickAddInput?.Focus();
    }

    private void OnQuickAddFlyoutClosed(object? sender, EventArgs e) => _quickAddRevision++;

    private void OnQuickAddPasteClick(object? sender, RoutedEventArgs e)
    {
        if (QuickAddInput == null || _quickAddSaving) return;
        QuickAddInput.Focus();
        QuickAddInput.SelectAll();
        try { QuickAddInput.Paste(); }
        catch
        {
            QuickAddError.Text = VPNRouter.Core.Localization.Strings.SmpPasteFailed;
            QuickAddError.IsVisible = true;
        }
    }

    private void OnQuickAddCancelClick(object? sender, RoutedEventArgs e)
    {
        _quickAddRevision++;
        QuickAddButton?.Flyout?.Hide();
    }

    private void OnQuickAddInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _quickAddRevision++;
            QuickAddButton?.Flyout?.Hide();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            _ = SaveQuickAddAsync();
        }
    }

    private void OnQuickAddSaveClick(object? sender, RoutedEventArgs e) => _ = SaveQuickAddAsync();

    private async Task SaveQuickAddAsync()
    {
        if (_quickAddSaving || DataContext is not MainWindowViewModel vm || QuickAddInput == null) return;

        var input = QuickAddInput.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(input)) return;
        var revision = _quickAddRevision;
        _quickAddSaving = true;
        SetQuickAddBusy(true);
        try
        {
            var result = await vm.SaveSimpleLinkDetailedAsync(
                input,
                () => _quickAddRevision == revision && ReferenceEquals(DataContext, vm));
            if (_quickAddRevision != revision || !ReferenceEquals(DataContext, vm)) return;

            if (result.Error != null)
            {
                if (QuickAddError != null)
                {
                    QuickAddError.Text = result.Error;
                    QuickAddError.IsVisible = true;
                }
                QuickAddInput.Focus();
                return;
            }

            if (result.Notice == VPNRouter.Core.Localization.Strings.SmpLinkAlreadySaved)
            {
                if (QuickAddNotice != null)
                {
                    QuickAddNotice.Text = result.Notice;
                    QuickAddNotice.IsVisible = true;
                }
                return;
            }

            QuickAddInput.Text = string.Empty;
            QuickAddButton?.Flyout?.Hide();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "[MainWindow] QuickAdd save failed");
            if (_quickAddRevision == revision && QuickAddError != null)
            {
                QuickAddError.Text = VPNRouter.Core.Localization.Strings.SmpInvalidServerLink;
                QuickAddError.IsVisible = true;
            }
        }
        finally
        {
            _quickAddSaving = false;
            SetQuickAddBusy(false);
        }
    }

    private void SetQuickAddBusy(bool busy)
    {
        if (QuickAddProgress != null) QuickAddProgress.IsVisible = busy;
        if (QuickAddInput != null) QuickAddInput.IsEnabled = !busy;
        if (QuickAddPasteButton != null) QuickAddPasteButton.IsEnabled = !busy;
        RefreshQuickAddSubmit();
    }

    private void RefreshQuickAddSubmit()
    {
        if (QuickAddSaveButton != null)
            QuickAddSaveButton.IsEnabled = !_quickAddSaving && !string.IsNullOrWhiteSpace(QuickAddInput?.Text);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DataContextProperty)
        {
            if (change.OldValue is MainWindowViewModel old)
            {
                old.PropertyChanged -= OnViewModelPropertyChanged;
                old.ConnectionReportsRequested -= OnConnectionReportsRequested;
                old.BackgroundProbesRequested -= OnBackgroundProbesRequested;
            }
            if (change.NewValue is MainWindowViewModel current)
            {
                current.PropertyChanged += OnViewModelPropertyChanged;
                current.ConnectionReportsRequested += OnConnectionReportsRequested;
                current.BackgroundProbesRequested += OnBackgroundProbesRequested;
            }
            RefreshMenuLabels();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.IsRussian))
        {
            RefreshMenuLabels();
        }
    }

    private void OnConnectionReportsRequested() => _ = ShowConnectionReportsAsync();

    private void OnBackgroundProbesRequested() => _ = ShowBackgroundProbesAsync();

    private async Task ShowBackgroundProbesAsync()
    {
        if (ProbesDialog != null || DataContext is not MainWindowViewModel vm) return;
        try
        {
            if (OverflowMenuButton?.Flyout is { } overflow) overflow.Hide();
            if (QuickAddButton?.Flyout is { } quickAdd) quickAdd.Hide();
            ProbesDialog = new BackgroundProbesWindow { DataContext = vm };
            await ProbesDialog.ShowDialog(this);
        }
        catch (Exception ex)
        {
            vm.CloseBackgroundProbes();
            Serilog.Log.Warning(ex, "[MainWindow] Background probes dialog failed");
        }
        finally
        {
            ProbesDialog = null;
        }
    }

    private async Task ShowConnectionReportsAsync()
    {
        if (ReportsDialog != null || DataContext is not MainWindowViewModel vm) return;
        try
        {
            if (OverflowMenuButton?.Flyout is { } overflow) overflow.Hide();
            if (QuickAddButton?.Flyout is { } quickAdd) quickAdd.Hide();
            ReportsDialog = new ConnectionReportsWindow { DataContext = vm };
            await ReportsDialog.ShowDialog(this);
        }
        catch (Exception ex)
        {
            vm.CloseConnectionReports();
            Serilog.Log.Warning(ex, "[MainWindow] Connection reports dialog failed");
        }
        finally
        {
            ReportsDialog = null;
        }
    }

    internal int ReleaseInactivePages()
    {
        var seen = new HashSet<object?>(ReferenceEqualityComparer.Instance);
        var toUnload = new List<DeferredPage>();

        void Consider(DeferredPage page)
        {
            if (seen.Add(page) && !page.IsActive && page.Content != null)
                toUnload.Add(page);
        }

        foreach (var page in this.GetLogicalDescendants().OfType<DeferredPage>())
            Consider(page);

        foreach (var page in this.GetVisualDescendants().OfType<DeferredPage>())
            Consider(page);

        var released = 0;
        foreach (var page in toUnload)
        {
            if (!page.IsActive && page.Content != null)
            {
                page.UnloadIfInactive();
                if (page.Content == null)
                    released++;
            }
        }

        return released;
    }
}

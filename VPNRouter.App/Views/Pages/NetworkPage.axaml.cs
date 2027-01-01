using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.LogicalTree;
using VPNRouter.App.ViewModels;

namespace VPNRouter.App.Views.Pages;

public partial class NetworkPage : UserControl
{
    private const double NarrowBreakpoint = 700.0;

    public NetworkPage()
    {
        InitializeComponent();
        RuleTextEditor.AddHandler(ScrollViewer.ScrollChangedEvent, (_, e) =>
        {
            if (e.Source is ScrollViewer scroll)
                Canvas.SetTop(RuleLineNumbers, -scroll.Offset.Y);
        });
        SizeChanged += OnPageSizeChanged;
        AttachedToVisualTree += (_, _) => UpdateNarrowState();
    }

    private void OnMtuKey(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || e.KeyModifiers != KeyModifiers.None) return;
        if (e.Key == Key.Escape) vm.DiscardMtuDraft();
        else if (e.Key == Key.Enter)
        {
            if (!vm.CommitMtuDraft()) MtuError.BringIntoView();
        }
        else return;
        e.Handled = true;
    }

    private void OnMtuInputLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { IsDisposed: false } vm) vm.CommitMtuDraft();
    }

    private void OnPageSizeChanged(object? sender, Avalonia.Controls.SizeChangedEventArgs e)
    {
        UpdateNarrowState();
    }

    private void OnSettingsSectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(sender, e.Source) && SettingsViewport is { } viewport)
            viewport.Offset = default;
    }

    private void UpdateNarrowState()
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var width = Bounds.Width;
        if (width <= 0) return;
        vm.IsRulesNarrow = width < NarrowBreakpoint;
    }

    // Close the flyout after the button Command runs: Avalonia raises Click before executing Command.
    private void OnBulkItemClick(object? sender, RoutedEventArgs e)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            BulkBtnWide?.Flyout?.Hide();
            BulkBtnNarrow?.Flyout?.Hide();
        });
    }
}

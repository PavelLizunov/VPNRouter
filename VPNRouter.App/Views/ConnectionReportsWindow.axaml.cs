using System;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using VPNRouter.App.ViewModels;

namespace VPNRouter.App.Views;

public partial class ConnectionReportsWindow : Window
{
    private bool _exampleExpanded;

    public ConnectionReportsWindow()
    {
        InitializeComponent();
        _ = new WindowWorkArea(this);
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        Opened += (_, _) =>
        {
            UpdateExampleVisibility();
            CloseReportsButton.Focus();
        };
        Closed += OnWindowClosed;
    }

    private void OnToggleExampleClick(object? sender, RoutedEventArgs e)
    {
        _exampleExpanded = !_exampleExpanded;
        UpdateExampleVisibility();
        if (_exampleExpanded)
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (_exampleExpanded && IsVisible) ReportsViewport.ScrollToEnd();
            }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void UpdateExampleVisibility()
    {
        ReportsExamplePanel.IsVisible = _exampleExpanded;
        ShowExampleLabel.IsVisible = !_exampleExpanded;
        HideExampleLabel.IsVisible = _exampleExpanded;
        ExampleChevron.Id = _exampleExpanded ? "chevron-down" : "chevron-right";
        if (DataContext is MainWindowViewModel vm)
            AutomationProperties.SetName(ToggleExampleButton, _exampleExpanded ? vm.ReportsHideExample : vm.ReportsShowExample);
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
            vm.CloseConnectionReports();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}

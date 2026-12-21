using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using VPNRouter.App.ViewModels;

namespace VPNRouter.App.Views;

public partial class ConnectionReportsWindow : Window
{
    public ConnectionReportsWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        Opened += (_, _) => CloseReportsButton.Focus();
        Closed += OnWindowClosed;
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

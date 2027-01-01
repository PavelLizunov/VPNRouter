using System;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using VPNRouter.App.ViewModels;

namespace VPNRouter.App.Views;

public partial class BackgroundProbesWindow : Window
{
    private bool _exampleExpanded;

    public BackgroundProbesWindow()
    {
        InitializeComponent();
        _ = new WindowWorkArea(this);
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        Opened += (_, _) =>
        {
            if (DataContext is MainWindowViewModel { ProbesShowUnsupportedNotice: true, ProbesCanChangeConsent: false })
                Height = Math.Min(Height, 360);
            UpdateExampleVisibility();
            CloseProbesButton.Focus();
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
                if (_exampleExpanded && IsVisible) ProbesViewport.ScrollToEnd();
            }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void UpdateExampleVisibility()
    {
        ProbesExamplePanel.IsVisible = _exampleExpanded;
        ShowProbesExampleLabel.IsVisible = !_exampleExpanded;
        HideProbesExampleLabel.IsVisible = _exampleExpanded;
        ProbesExampleChevron.Id = _exampleExpanded ? "chevron-down" : "chevron-right";
        if (DataContext is MainWindowViewModel vm)
            AutomationProperties.SetName(ToggleProbesExampleButton,
                _exampleExpanded ? vm.ProbesHideExample : vm.ProbesShowExample);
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
            vm.CloseBackgroundProbes();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}

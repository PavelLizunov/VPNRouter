#nullable enable
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Threading;
using VPNRouter.App.ViewModels;

namespace VPNRouter.App.Views;

public partial class SetupWizardWindow : Window
{
    public SetupWizardWindow()
    {
        InitializeComponent();
        _ = new WindowWorkArea(this);
    }

    public SetupWizardWindow(SetupWizardViewModel viewModel) : this()
    {
        DataContext = viewModel;
        viewModel.CloseRequested += CloseFromViewModel;
        viewModel.PropertyChanged += OnStepChanged;
        Closed += (_, _) =>
        {
            viewModel.CloseRequested -= CloseFromViewModel;
            viewModel.PropertyChanged -= OnStepChanged;
        };
    }

    private void OnStepChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SetupWizardViewModel.CurrentStep)) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (IsVisible) WizardScroll.Offset = default;
        }, DispatcherPriority.Loaded);
    }

    private void CloseFromViewModel() => Close();
}

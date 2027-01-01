using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using VPNRouter.App.ViewModels;

namespace VPNRouter.App.Views.Pages;

public partial class FreeConfigsPage : UserControl
{
    public FreeConfigsPage()
    {
        InitializeComponent();
        var options = this.FindControl<ScrollViewer>("PublicSearchOptions")!;
        this.FindControl<Grid>("PublicSearch")!.SizeChanged += (_, e) =>
            options.MaxHeight = Math.Max(0, Math.Min(e.NewSize.Height * 0.6, e.NewSize.Height - 90));
        SizeChanged += (s, e) =>
        {
            Classes.Set("narrow", e.NewSize.Width < 420);
        };
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private void GoToSearch(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        vm.FreeConfigsVm.SelectedFreeTabIndex = 0;
        var target = this.FindControl<Button>(vm.FreeConfigsVm.CanStopOperation
            ? "StopPublicOperation" : "FindPublicServers")!;
        target.Focus();
        target.BringIntoView();
    }

    private void ConfigsList_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is MainWindowViewModel mainVm)
        {
            var fcVm = mainVm.FreeConfigsVm;
            if (fcVm.SelectedItem != null && !fcVm.IsBusy)
            {
                if (fcVm.ApplySelectedCommand.CanExecute(null))
                    fcVm.ApplySelectedCommand.Execute(null);
            }
        }
    }
}

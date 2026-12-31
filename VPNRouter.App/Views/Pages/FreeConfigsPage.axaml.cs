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
            options.MaxHeight = e.NewSize.Height * 0.6;
        SizeChanged += (s, e) =>
        {
            Classes.Set("narrow", e.NewSize.Width < 420);
        };
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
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

using Avalonia.Controls;

namespace VPNRouter.App.Views.Pages;

public partial class DpiBypassPage : UserControl
{
    public DpiBypassPage()
    {
        InitializeComponent();
        SizeChanged += (_, e) => ToolEmblem.IsVisible = e.NewSize.Height >= 420;
    }
}

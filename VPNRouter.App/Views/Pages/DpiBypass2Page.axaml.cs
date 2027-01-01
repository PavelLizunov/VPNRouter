using Avalonia.Controls;

namespace VPNRouter.App.Views.Pages;

public partial class DpiBypass2Page : UserControl
{
    public DpiBypass2Page()
    {
        InitializeComponent();
        SizeChanged += (_, e) => ToolEmblem.IsVisible = e.NewSize.Height >= 420;
    }
}

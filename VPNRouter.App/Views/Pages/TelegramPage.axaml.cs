using Avalonia.Controls;

namespace VPNRouter.App.Views.Pages;

public partial class TelegramPage : UserControl
{
    public TelegramPage()
    {
        InitializeComponent();
        SizeChanged += (_, e) => ToolEmblem.IsVisible = e.NewSize.Height >= 420;
    }
}

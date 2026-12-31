using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using VPNRouter.Android;

namespace VPNRouter.Tests;

[Trait("Category", "UI")]
public sealed class AndroidMenuPopupTests
{
    [AvaloniaFact]
    public void OverlayExposesActionsOnceAndResetsBetweenHeaders()
    {
        var home = new Button { Content = "Home" };
        var advanced = new Button { Content = "Advanced" };
        var root = new Grid { Children = { new StackPanel { Children = { home, advanced } } } };
        var items = new StackPanel();
        for (int i = 0; i < 12; i++)
        {
            var item = new Button { Content = new Grid(), Height = 44 };
            AutomationProperties.SetName(item, $"Action {i}");
            items.Children.Add(item);
        }
        var panel = new Border { Width = 260, MaxHeight = 180 };
        var popup = new AndroidMenuPopup(panel, items);
        popup.AttachTo(root);
        var window = new Window { Width = 360, Height = 540, Content = root };
        window.Show();
        try
        {
            popup.PrepareFor(home);
            popup.Open();
            Dispatcher.UIThread.RunJobs();
            var placeholder = ControlAutomationPeer.CreatePeerForElement(popup);
            Assert.False(placeholder.IsControlElement());
            Assert.Empty(placeholder.GetChildren());
            Assert.True(popup.IsUsingOverlayLayer);
            var actions = ControlAutomationPeer.CreatePeerForElement(items).GetChildren();
            Assert.Equal(12, actions.Count);
            Assert.Equal("Action 11", actions[^1].GetName());
            var scroll = Assert.IsType<ScrollViewer>(panel.Child);
            Assert.False(scroll.IsScrollChainingEnabled);
            scroll.ScrollToEnd();
            Dispatcher.UIThread.RunJobs();
            Assert.True(scroll.Offset.Y > 0);
            popup.Close();
            popup.PrepareFor(advanced);
            popup.Open();
            Dispatcher.UIThread.RunJobs();
            Assert.Same(advanced, popup.PlacementTarget);
            Assert.Equal(0, scroll.Offset.Y);
            root.Height = 460;
            window.UpdateLayout();
            Assert.True(popup.IsOpen);
            root.Width = 320;
            window.UpdateLayout();
            Assert.False(popup.IsOpen);
        }
        finally { window.Close(); }
    }
}

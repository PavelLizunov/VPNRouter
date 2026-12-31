using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;

namespace VPNRouter.Android;

internal sealed class AndroidMenuPopup : Popup
{
    private readonly ScrollViewer _scroll;

    internal AndroidMenuPopup(Border panel, Control content)
    {
        Placement = PlacementMode.BottomEdgeAlignedRight;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        IsLightDismissEnabled = true;
        ShouldUseOverlayLayer = true;
        _scroll = new ScrollViewer
        {
            Content = content,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            IsScrollChainingEnabled = false,
        };
        panel.Child = _scroll;
        Child = panel;
    }

    internal void AttachTo(Grid root)
    {
        root.Children.Add(this);
        root.SizeChanged += (_, e) =>
        {
            // Rotation invalidates the anchor. A keyboard-only height change does not.
            if (e.WidthChanged && IsOpen) Close();
        };
    }

    internal void PrepareFor(Control? target)
    {
        PlacementTarget = target;
        _scroll.ScrollToHome();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new PlaceholderPeer(this);

    // The overlay exposes the visible actions. The logical placeholder would repeat them.
    private sealed class PlaceholderPeer(AndroidMenuPopup owner) : ControlAutomationPeer(owner)
    {
        protected override IReadOnlyList<AutomationPeer>? GetChildrenCore() => null;
        protected override bool IsControlElementCore() => false;
        protected override bool IsContentElementCore() => false;
    }
}

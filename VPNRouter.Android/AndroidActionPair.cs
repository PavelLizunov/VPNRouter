using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ToggleButton = Avalonia.Controls.Primitives.ToggleButton;

namespace VPNRouter.Android;

internal static class AndroidActionLayout
{
    // Measure after expansion. Include the action following the message,
    // but on a short screen always start with the reason for the change.
    // A dismissed or replaced form must not scroll the next page.
    internal static void RevealChange(Control first, Control? last = null)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!first.IsEffectivelyVisible || !first.IsAttachedToVisualTree()) return;
            var height = first.Bounds.Height;
            if (last is { IsEffectivelyVisible: true } &&
                last.TranslatePoint(new Point(0, last.Bounds.Height), first) is { } end)
                height = Math.Max(height, end.Y);
            foreach (var parent in first.GetVisualAncestors())
                if (parent is ScrollViewer { Viewport.Height: > 0 } scroller)
                    height = Math.Min(height, scroller.Viewport.Height);
            first.BringIntoView(new Rect(0, 0, first.Bounds.Width, height));
        }, DispatcherPriority.Background);
    }

    // Keep unsent text (including a deliberate empty edit) only for the same document.
    // No disk or clipboard copy. A replacement must wait for the new selection to be loaded.
    internal static bool RestoreEditor(TextBox? previous, TextBox? next, bool sameSource)
    {
        if (!sameSource || previous == null || next == null) return false;
        next.Text = previous.Text;
        next.CaretIndex = previous.CaretIndex;
        next.SelectionStart = previous.SelectionStart;
        next.SelectionEnd = previous.SelectionEnd;
        return true;
    }

    // Let the control handle pointer release, capture loss and Space. A press on a scrolling
    // card must not toggle a setting before Android recognizes the drag.
    internal static ToggleButton Setting(ToggleButton toggle, TextBlock title, TextBlock hint)
    {
        title.TextWrapping = hint.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        toggle.Content = new StackPanel { Spacing = 2, Children = { title, hint } };
        AlignToggle(toggle);
        toggle.HorizontalAlignment = HorizontalAlignment.Stretch;
        toggle.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        toggle.VerticalContentAlignment = VerticalAlignment.Center;
        toggle.VerticalAlignment = VerticalAlignment.Stretch;
        toggle.Padding = new Thickness(10, 8);
        toggle.Margin = default;
        Avalonia.Automation.AutomationProperties.SetLabeledBy(toggle, title);
        Avalonia.Automation.AutomationProperties.SetHelpText(toggle, hint.Text ?? "");
        return toggle;
    }

    // Fluent positions the indicator in its own top-aligned row. Give it
    // the same first line box as the touch target, even on a short label.
    internal static void AlignToggle(ToggleButton toggle)
    {
        toggle.Resources[toggle is Avalonia.Controls.RadioButton ? "RadioButtonMinHeight" : "CheckBoxMinHeight"] = 48d;
        toggle.MinHeight = Math.Max(48, toggle.MinHeight);
        toggle.VerticalContentAlignment = VerticalAlignment.Center;
    }

    internal static WrapPanel SubTabs(params Control[] buttons)
    {
        var tabs = new VPNRouter.App.Controls.TabRows { ItemSpacing = 6, LineSpacing = 4, Margin = new Thickness(8, 4) };
        foreach (var button in buttons)
        {
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            if (button is ContentControl content)
            {
                content.HorizontalContentAlignment = HorizontalAlignment.Center;
                content.VerticalContentAlignment = VerticalAlignment.Center;
            }
            tabs.Children.Add(button);
        }
        return tabs;
    }

    internal static WrapPanel Wrap(double gap, Thickness margin, params Control[] actions)
    {
        var panel = new WrapPanel { ItemSpacing = gap, LineSpacing = gap, Margin = margin };
        foreach (var action in actions) panel.Children.Add(action);
        return panel;
    }

    // Let portrait navigation wrap all five destinations. In a short landscape
    // window, preserve a single scrollable row and reveal the current tab.
    internal static ScrollViewer TabStrip(Panel tabs, bool compact = true)
    {
        var strip = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            IsScrollChainingEnabled = false,
            Content = tabs,
        };
        SetCompactNavigation(strip, compact);
        return strip;
    }

    internal static void SetCompactNavigation(ScrollViewer strip, bool compact)
    {
        strip.HorizontalScrollBarVisibility = compact ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        if (!compact) strip.Offset = default;
    }

    internal static Grid SubscriptionRow(Control enabled, Control source, Control edit, Control refresh, Control remove)
    {
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto"),
            ColumnSpacing = 2,
            Children = { enabled, source, edit, refresh, remove },
        };
        for (var i = 0; i < row.Children.Count; i++)
        {
            var action = row.Children[i];
            Grid.SetColumn(action, i);
            action.MinWidth = action.MinHeight = 48;
        }
        return row;
    }

    internal static Grid ConnectionRow(Control dot, TextBlock status, Control action)
    {
        status.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        status.MaxLines = 2;
        status.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
        Grid.SetColumn(status, 1);
        Grid.SetColumn(action, 2);
        return new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 8,
            Children = { dot, status, action },
        };
    }
}

// Keep two actions side by side only while both full labels fit at the current text size.
internal sealed class AndroidActionPair : Panel
{
    private const double Gap = 6;
    private bool _stack;

    internal AndroidActionPair(Control first, Control second)
    {
        Children.Add(first);
        Children.Add(second);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var first = Children[0];
        var second = Children[1];
        if (!first.IsVisible || !second.IsVisible)
        {
            var remaining = first.IsVisible ? first : second;
            remaining.Measure(availableSize);
            return remaining.DesiredSize;
        }
        var unconstrained = new Size(double.PositiveInfinity, double.PositiveInfinity);
        first.Measure(unconstrained);
        second.Measure(unconstrained);
        var width = Math.Max(first.DesiredSize.Width, second.DesiredSize.Width);
        _stack = 2 * width + Gap > availableSize.Width;
        if (!_stack)
            return new Size(2 * width + Gap, Math.Max(first.DesiredSize.Height, second.DesiredSize.Height));

        var row = new Size(availableSize.Width, double.PositiveInfinity);
        first.Measure(row);
        second.Measure(row);
        return new Size(availableSize.Width, first.DesiredSize.Height + Gap + second.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (!Children[0].IsVisible || !Children[1].IsVisible)
        {
            var remaining = Children[0].IsVisible ? Children[0] : Children[1];
            remaining.Arrange(new Rect(finalSize));
        }
        else if (_stack)
        {
            double height = Children[0].DesiredSize.Height;
            Children[0].Arrange(new Rect(0, 0, finalSize.Width, height));
            Children[1].Arrange(new Rect(0, height + Gap, finalSize.Width, Children[1].DesiredSize.Height));
        }
        else
        {
            double width = Math.Max(0, (finalSize.Width - Gap) / 2);
            Children[0].Arrange(new Rect(0, 0, width, finalSize.Height));
            Children[1].Arrange(new Rect(width + Gap, 0, width, finalSize.Height));
        }
        return finalSize;
    }
}

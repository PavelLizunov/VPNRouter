using Avalonia;
using Avalonia.Controls;

namespace VPNRouter.App.Controls;

/// <summary>Wrap whole tab labels and distribute the visible tabs evenly across rows.</summary>
public sealed class TabRows : WrapPanel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var tab in Children) tab.Measure(Size.Infinity);
        return LayoutRows(availableSize.Width, arrange: false);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        LayoutRows(finalSize.Width, arrange: true);
        return finalSize;
    }

    private Size LayoutRows(double width, bool arrange)
    {
        // A hidden platform-specific tab must not take up a column. Prefer 3+2 to 4+1.
        var tabs = Children.Where(tab => tab.IsVisible).ToArray();
        if (tabs.Length == 0) return default;
        var height = tabs.Max(t => t.DesiredSize.Height);
        for (var rows = 1; rows <= tabs.Length; rows++)
        {
            double widest = 0;
            var start = 0;
            for (var row = 0; row < rows; row++)
            {
                var count = tabs.Length / rows + (row < tabs.Length % rows ? 1 : 0);
                var space = ItemSpacing * (count - 1);
                double largest = 0;
                for (var i = start; i < start + count; i++)
                {
                    space += tabs[i].DesiredSize.Width;
                    largest = Math.Max(largest, tabs[i].DesiredSize.Width);
                }
                if (space > width && count > 1) break;
                widest = Math.Max(widest, space);
                if (arrange)
                {
                    var equal = (width - ItemSpacing * (count - 1)) / count;
                    var x = 0d;
                    for (var i = start; i < start + count; i++)
                    {
                        var cell = largest <= equal ? equal : tabs[i].DesiredSize.Width + (width - space) / count;
                        tabs[i].Arrange(new Rect(x, row * (height + LineSpacing), cell, height));
                        x += cell + ItemSpacing;
                    }
                }
                start += count;
            }
            if (start == tabs.Length)
                return new Size(Math.Min(width, widest), rows * height + (rows - 1) * LineSpacing);
        }
        return default;
    }
}

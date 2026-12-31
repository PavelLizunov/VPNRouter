using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using VPNRouter.Android;

namespace VPNRouter.Tests;

public sealed class AndroidLayoutTests
{
    [AvaloniaFact]
    public void PairedActionsReflowWithoutTruncatingEitherLabel()
    {
        var left = new Border { MinWidth = 160, MinHeight = 48 };
        var right = new Border { MinWidth = 114, MinHeight = 48 };
        var pair = new AndroidActionPair(left, right);
        foreach (var width in new[] { 380, 274, 440 })
        {
            pair.Measure(new Size(width, double.PositiveInfinity));
            pair.Arrange(new Rect(0, 0, width, pair.DesiredSize.Height));
            Assert.True(left.Bounds.Width >= left.MinWidth);
            Assert.True(right.Bounds.Width >= right.MinWidth);
            Assert.True(right.Bounds.Right <= width);
            Assert.True(right.Bounds.Bottom <= pair.Bounds.Height);
            if (width < 320) Assert.True(left.Bounds.Bottom < right.Bounds.Top);
            else Assert.True(left.Bounds.Right < right.Bounds.Left);
        }
    }

    [AvaloniaFact]
    public void LiveTypeScalePreservesDraftAndResizesLocalValuesOnceAcrossBothTrees()
    {
        var input = new TextBox { Text = "draft", FontSize = 14 };
        var inherited = new TextBlock { Text = "label" };
        var button = new Button { Content = inherited, FontSize = 16 };
        var hidden = new TextBlock { IsVisible = false, FontSize = 13, LineHeight = 18 };
        var root = new StackPanel { Children = { input, button, hidden } };
        var window = new Window { Width = 320, Height = 520, Content = root };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            input.CaretIndex = 3;
            AndroidTextScale.Apply(root, 1, 2);
            Assert.Equal(19.6, input.FontSize);
            Assert.Equal(22.4, button.FontSize);
            Assert.False(inherited.IsSet(TextBlock.FontSizeProperty));
            Assert.Equal(18.2, hidden.FontSize);
            Assert.Equal(25.2, hidden.LineHeight);
            AndroidTextScale.Apply(root, 2, 1.15);
            AndroidTextScale.Apply(root, 1.15, 1);
            Assert.Equal(14, input.FontSize);
            Assert.Equal(13, hidden.FontSize);
            Assert.Equal(18, hidden.LineHeight);
            Assert.Equal("draft", input.Text);
            Assert.Equal(3, input.CaretIndex);
        }
        finally { window.Close(); }
    }
}

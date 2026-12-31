using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using VPNRouter.Android;

namespace VPNRouter.Tests;

public sealed class AndroidLayoutTests
{
    [AvaloniaFact]
    public void EditorActionsAndFooterStayInsideTheViewportWhenLabelsGrow()
    {
        var validate = new Border { Width = 130, Height = 48 };
        var save = new Border { Width = 122, Height = 48 };
        var clear = new Border { Width = 106, Height = 48 };
        var buttons = AndroidActionLayout.Wrap(8, default, validate, save, clear);
        var status = new TextBlock { Text = "Disconnected from the selected server", FontSize = 22 };
        var connect = new Border { Width = 160, Height = 48 };
        var footer = AndroidActionLayout.ConnectionRow(new Border { Width = 8, Height = 8 }, status, connect);
        foreach (var width in new[] { 400, 296, 500 })
        {
            foreach (var panel in new Panel[] { buttons, footer })
            {
                panel.Measure(new Size(width, double.PositiveInfinity));
                panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));
                foreach (var child in panel.Children)
                {
                    Assert.True(child.Bounds.Width > 0);
                    Assert.True(child.Bounds.Right <= width);
                    Assert.True(child.Bounds.Bottom <= panel.Bounds.Height);
                }
            }
            Assert.True(status.Bounds.Right < connect.Bounds.Left);
            Assert.Equal(160, connect.Bounds.Width);
            if (width < 374) Assert.True(clear.Bounds.Top > save.Bounds.Bottom);
            else Assert.Equal(save.Bounds.Top, clear.Bounds.Top);
        }
    }

    [AvaloniaFact]
    public void SubscriptionActionsLeaveRoomForTheSourceAndManualRowsReuseHiddenColumns()
    {
        var source = new Button
        {
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            Content = new Border { Width = 500 },
        };
        var edit = new Button();
        var refresh = new Button();
        var row = AndroidActionLayout.SubscriptionRow(new CheckBox(), source, edit, refresh, new Button());
        foreach (var width in new[] { 280, 370 })
        {
            double previous = 0;
            foreach (var manual in new[] { false, true })
            {
                edit.IsVisible = refresh.IsVisible = !manual;
                row.Measure(new Size(width, double.PositiveInfinity));
                row.Arrange(new Rect(0, 0, width, row.DesiredSize.Height));
                double right = 0;
                foreach (var action in row.Children.Where(c => c.IsVisible))
                {
                    Assert.True(action.Bounds.Width >= 48 && action.Bounds.Height >= 48);
                    Assert.InRange(action.Bounds.Left, right, width);
                    Assert.True(action.Bounds.Right <= width);
                    right = action.Bounds.Right;
                }
                Assert.True(source.Bounds.Width >= previous + (manual ? 96 : 72));
                previous = source.Bounds.Width;
            }
        }
    }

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

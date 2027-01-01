using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using VPNRouter.Android;

namespace VPNRouter.Tests;

[Trait("Category", "UI")]
public sealed class AndroidLayoutTests
{
    [AvaloniaTheory]
    [InlineData(182, false)]
    [InlineData(96, false)]
    [InlineData(182, true)]
    public void ExpandingFeedbackKeepsTheReasonAndReachableActionsInView(int height, bool dismissed)
    {
        var message = new Border { Height = 68, IsVisible = false };
        var retry = new Button { Content = "Retry", Height = 48 };
        var viewer = new ScrollViewer
        {
            Content = new StackPanel
            {
                Spacing = 6,
                Children = { new Border { Height = 340 }, message, retry, new Border { Height = 128 } },
            },
        };
        var window = new Window { Width = 328, Height = height, Content = viewer };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            viewer.Offset = default;
            message.IsVisible = true;
            AndroidActionLayout.RevealChange(message, retry);
            if (dismissed) message.IsVisible = false;
            Dispatcher.UIThread.RunJobs();
            if (dismissed)
            {
                Assert.Equal(0, viewer.Offset.Y);
                return;
            }
            var top = message.TranslatePoint(default, viewer)!.Value.Y;
            Assert.InRange(top, -1, viewer.Viewport.Height - message.Bounds.Height + 1);
            if (height >= 128)
                Assert.True(retry.TranslatePoint(default, viewer)!.Value.Y + retry.Bounds.Height <= viewer.Viewport.Height + 1);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(true, "new.example/1\nnew.example/2")]
    [InlineData(true, "")]
    [InlineData(false, "old.example")]
    public void RebuildingAnEditorHonorsTheSourceAndKeepsTheSelection(bool same, string draft)
    {
        var previous = new TextBox { Text = draft, AcceptsReturn = true };
        previous.SelectionStart = Math.Min(1, draft.Length);
        previous.SelectionEnd = Math.Min(6, draft.Length);
        var next = new TextBox { Text = "current", AcceptsReturn = true };
        Assert.Equal(same, AndroidActionLayout.RestoreEditor(previous, next, same));
        Assert.Equal(same ? draft : "current", next.Text);
        if (same) Assert.Equal(previous.SelectedText, next.SelectedText);
        Assert.False(AndroidActionLayout.RestoreEditor(null, next, true));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void SettingsGestureCommitsOnceOnReleaseAndNeverOnAnAbandonedPress(bool radio)
    {
        var title = new TextBlock { Text = "Обработка трафика", FontSize = 17 };
        var hint = new TextBlock { Text = "Проверьте правила, прежде чем менять режим.", FontSize = 16 };
        var toggle = AndroidActionLayout.Setting(radio ? new RadioButton() : new CheckBox(), title, hint);
        var window = new Window
        {
            Width = 320, Height = 520,
            Content = new StackPanel { Children = { toggle } },
        };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            int changes = 0;
            toggle.IsCheckedChanged += (_, _) => changes++;
            Assert.True(toggle.Bounds.Height >= 48);
            Assert.True(hint.Bounds.Height > 16);
            var point = hint.TranslatePoint(new Point(18, 8), window)!.Value;
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            Assert.Equal(0, changes);
            var outside = new Point(35, 430);
            window.MouseMove(outside);
            window.MouseUp(outside, MouseButton.Left);
            Assert.Equal(0, changes);
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            Assert.Equal(0, changes);
            window.MouseUp(point, MouseButton.Left);
            Assert.Equal(1, changes);
            Assert.True(toggle.IsChecked);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(320, 11)]
    [InlineData(390, 14)]
    [InlineData(700, 11)]
    public void SettingsTabsUseWholeRowsAndSkipTheUnavailableSection(int width, int font)
    {
        var tabs = new App.Controls.TabRows { ItemSpacing = 4, LineSpacing = 4 };
        foreach (var name in new[] { "Маршрутизация", "Правила", "Защита от утечек", "Реклама", "Обновления", "Автозапуск" })
            tabs.Children.Add(new Button
            {
                Content = name, Padding = new Thickness(8, 4), FontSize = font, MinHeight = 48,
                IsVisible = name != "Правила",
            });
        var window = new Window { Width = width, Height = 520, Content = new StackPanel { Children = { tabs } } };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var shown = tabs.Children.Where(x => x.IsVisible).ToArray();
            Assert.Equal(5, shown.Length);
            foreach (var tab in shown)
            {
                Assert.True(tab.Bounds.Height >= 48);
                Assert.True(tab.Bounds.Right <= width + 1);
                Assert.True(tab.Bounds.Width >= tab.DesiredSize.Width - 1);
                Assert.DoesNotContain(shown, other => tab != other && tab.Bounds.Intersects(other.Bounds));
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void PortraitNavigationWrapsAllFiveDestinationsThenFitsOneRowAfterResize()
    {
        var tabs = new App.Controls.TabRows { LineSpacing = 4 };
        foreach (var label in new[] { "Серверы", "Подписка", "Настройки", "Приложения", "Публичные" })
            tabs.Children.Add(new Button
            {
                Content = label, FontSize = 17, MinHeight = 48, MinWidth = 94,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            });
        var viewer = AndroidActionLayout.TabStrip(tabs, compact: false);
        var window = new Window { Width = 400, Height = 300, Content = viewer };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.True(tabs.Children[4].Bounds.Y > tabs.Children[0].Bounds.Y);
            Assert.True(viewer.Extent.Width <= viewer.Viewport.Width + 1);
            Assert.All(tabs.Children, button =>
            {
                Assert.True(button.Bounds.Right <= viewer.Viewport.Width + 1);
                Assert.True(button.Bounds.Height >= 48);
            });
            AndroidActionLayout.SetCompactNavigation(viewer, true);
            Dispatcher.UIThread.RunJobs();
            Assert.True(viewer.Extent.Width > viewer.Viewport.Width);
            tabs.Children[4].BringIntoView();
            Dispatcher.UIThread.RunJobs();
            Assert.True(viewer.Offset.X > 0);
            AndroidActionLayout.SetCompactNavigation(viewer, false);
            window.Width = 750;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, viewer.Offset.X);
            Assert.All(tabs.Children, button => Assert.Equal(0, button.Bounds.Y));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void RelatedSubTabsFillTheirRowAndCenterBothLabels()
    {
        var first = new Button { Content = "Search", MinHeight = 48 };
        var second = new Button { Content = "Saved", MinHeight = 48 };
        var tabs = AndroidActionLayout.SubTabs(first, second);
        var window = new Window { Width = 400, Height = 160, Content = tabs };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(first.Bounds.Width, second.Bounds.Width);
            Assert.Equal(tabs.Bounds.Width, second.Bounds.Right);
            Assert.Equal(Avalonia.Layout.VerticalAlignment.Center, first.VerticalContentAlignment);
            Assert.Equal(Avalonia.Layout.HorizontalAlignment.Center, second.HorizontalContentAlignment);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void DnsBackClosesOnlyTheListWithoutWritingASelection()
    {
        var choice = new AndroidBackComboBox { ItemsSource = new[] { "A", "B", "C" }, SelectedIndex = 1 };
        var window = new Window { Width = 360, Height = 500, Content = choice };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            int changes = 0;
            choice.SelectionChanged += (_, _) => changes++;
            Assert.True(choice.Focus());
            choice.IsDropDownOpen = true;
            Dispatcher.UIThread.RunJobs();
            for (var index = 0; index < 3; index++)
            {
                var row = Assert.IsType<ComboBoxItem>(choice.ContainerFromIndex(index));
                Assert.True(row.Bounds.Height >= 48);
                Assert.Equal(Avalonia.Layout.VerticalAlignment.Center, row.VerticalContentAlignment);
            }
            // The logical key-down must leave Back for the activity on release.
            window.KeyPress(Key.Escape, RawInputModifiers.None, default, null);
            window.KeyRelease(Key.Escape, RawInputModifiers.None, default, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(choice.IsDropDownOpen);
            Assert.True(choice.DismissForBack());
            Assert.False(choice.IsDropDownOpen);
            Assert.False(choice.DismissForBack());

            // A gesture has no preceding key-down.
            choice.IsDropDownOpen = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(choice.DismissForBack());
            Assert.False(choice.IsDropDownOpen);

            choice.Focus();
            choice.IsDropDownOpen = true;
            Dispatcher.UIThread.RunJobs();
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(choice.IsDropDownOpen);
            Assert.Equal(1, choice.SelectedIndex);
            Assert.Equal(0, changes);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void NarrowTabStripRevealsEveryActionWithoutShrinkingTargets()
    {
        var tabs = new UniformGrid { Columns = 5, Rows = 1 };
        var targets = Enumerable.Range(0, 5)
            .Select(i => new Button { MinHeight = 48, MinWidth = 92, Content = i.ToString() }).ToArray();
        foreach (var button in targets) tabs.Children.Add(button);
        var scroll = AndroidActionLayout.TabStrip(tabs);
        var window = new Window { Width = 320, Height = 90, Content = scroll };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.True(scroll.Extent.Width > scroll.Viewport.Width);
            foreach (var button in targets.Reverse())
            {
                button.BringIntoView();
                Dispatcher.UIThread.RunJobs();
                var left = button.TranslatePoint(default, scroll)!.Value.X;
                Assert.True(button.Bounds.Width >= 92 && button.Bounds.Height >= 48);
                Assert.InRange(left, -1, scroll.Bounds.Width - button.Bounds.Width + 1);
            }
            window.Width = 600;
            Dispatcher.UIThread.RunJobs();
            Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 1);
        }
        finally { window.Close(); }
    }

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
    public void HidingTheSelectionActionGivesAddTheFullWidthUntilTheNextSelection()
    {
        var remove = new Border { MinWidth = 160, MinHeight = 48 };
        var add = new Border { MinHeight = 48 };
        var pair = new AndroidActionPair(remove, add);
        foreach (var width in new[] { 280, 380 })
        foreach (var selected in new[] { true, false, true })
        {
            remove.IsVisible = selected;
            pair.Measure(new Size(width, double.PositiveInfinity));
            pair.Arrange(new Rect(0, 0, width, pair.DesiredSize.Height));
            Assert.Equal(width, add.Bounds.Right);
            Assert.True(add.Bounds.Bottom <= pair.Bounds.Height);
            if (!selected) Assert.Equal(new Rect(0, 0, width, 48), add.Bounds);
            else Assert.True(remove.Bounds.Bottom < add.Bounds.Top || remove.Bounds.Right < add.Bounds.Left);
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

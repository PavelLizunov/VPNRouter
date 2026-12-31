using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VPNRouter.Android;
using VPNRouter.Core.Models;

namespace VPNRouter.Tests;

[Trait("Category", "UI")]
public sealed class AndroidServerPickerListTests
{
    [AvaloniaFact]
    public void FlatList_PutsTheExactPinFirstAndKeepsOtherRowsInFeedOrder()
    {
        var first = new SubscriptionEntry { Id = "first" };
        var second = new SubscriptionEntry { Id = "second" };
        var firstMatch = new VlessServerEntry { Name = "Shared name", Server = "first.example", Protocol = "vless" };
        var other = new VlessServerEntry { Name = "Other", Server = "other.example", Protocol = "hysteria2" };
        var exactPin = new VlessServerEntry { Name = "Shared name", Server = "second.example", Protocol = "tuic" };
        var list = new AndroidServerPickerList(180, _ => new Button());
        AndroidSubscriptionRefresh.FeedRow[] rows = [new(first, firstMatch), new(first, other), new(second, exactPin)];

        list.SetRows(rows, exactPin, auto: false);

        var manualRows = Assert.IsType<AndroidServerPickerList.PickerRow[]>(list.ItemsSource);
        Assert.Equal(new[] { exactPin, firstMatch, other }, manualRows.Select(row => row.Choice.Row));
        var manual = Assert.Single(manualRows, row => row.IsSelected);
        Assert.Same(second, manual.Choice.Feed);
        Assert.Same(exactPin, manual.Choice.Row);

        list.SetRows(rows, exactPin, auto: true);

        var autoRows = Assert.IsType<AndroidServerPickerList.PickerRow[]>(list.ItemsSource);
        Assert.Same(exactPin, autoRows[0].Choice.Row);
        Assert.DoesNotContain(autoRows, row => row.IsSelected);

        list.SetRows([], null, auto: false);
        Assert.False(list.IsVisible);
    }

    [AvaloniaFact]
    public void FlatList_RealizesOnlyTheViewportAndInvokesTheScrolledRow()
    {
        var feed = new SubscriptionEntry { Id = "feed" };
        var rows = Enumerable.Range(0, 250)
            .Select(i => new AndroidSubscriptionRefresh.FeedRow(feed,
                new VlessServerEntry { Name = $"Server {i}", Server = $"server{i}.example" })).ToArray();
        AndroidSubscriptionRefresh.FeedRow? invoked = null;
        var built = 0;
        var list = new AndroidServerPickerList(180, row =>
        {
            built++;
            var button = new Button { Content = row.Choice.Row.Name, Height = 44 };
            button.Click += (_, _) => invoked = row.Choice;
            return button;
        });
        list.SetRows(rows, null, auto: true);
        var window = new Window
        {
            Width = 350,
            Height = 450,
            Content = new StackPanel { Children = { list } },
        };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.InRange(built, 1, 20);
            Assert.IsType<VirtualizingStackPanel>(list.ItemsPanelRoot);

            list.ScrollIntoView(rows.Length - 1);
            Dispatcher.UIThread.RunJobs();

            var last = Assert.Single(list.GetVisualDescendants().OfType<Button>(),
                button => Equals(button.Content, rows[^1].Row.Name));
            last.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Same(rows[^1], invoked);
        }
        finally
        {
            window.Close();
        }
    }
}

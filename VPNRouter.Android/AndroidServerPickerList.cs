using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using VPNRouter.Core.Models;

namespace VPNRouter.Android;

internal sealed class AndroidServerPickerList : ItemsControl
{
    internal readonly record struct PickerRow(AndroidSubscriptionRefresh.FeedRow Choice, bool IsSelected);

    internal AndroidServerPickerList(double maxHeight, Func<PickerRow, Control> buildRow)
    {
        MaxHeight = maxHeight;
        ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel());
        ItemTemplate = new FuncDataTemplate<PickerRow>((row, _) => buildRow(row), supportsRecycling: false);
        Template = new FuncControlTemplate((owner, names) =>
        {
            var presenter = new ItemsPresenter
            {
                Name = "PART_ItemsPresenter",
                ItemsPanel = ((ItemsControl)owner).ItemsPanel,
            };
            names.Register(presenter.Name, presenter);
            return new ScrollViewer
            {
                Content = presenter,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
        });
    }

    internal void SetRows(
        IReadOnlyList<AndroidSubscriptionRefresh.FeedRow> rows,
        VlessServerEntry? selected,
        bool auto)
    {
        ItemsSource = rows.OrderByDescending(choice => ReferenceEquals(choice.Row, selected))
            .Select(choice => new PickerRow(choice, !auto && ReferenceEquals(choice.Row, selected)))
            .ToArray();
        IsVisible = rows.Count > 0;
    }
}

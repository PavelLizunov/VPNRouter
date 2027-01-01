using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using VPNRouter.App.ViewModels;

namespace VPNRouter.App.Views.Pages;

public partial class ServersPage : UserControl
{
    private MainWindowViewModel? _subscribedVm;

    public ServersPage()
    {
        InitializeComponent();
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || !ServerEditor.IsEffectivelyVisible ||
                DataContext is not MainWindowViewModel vm) return;
            vm.CloseServerDetailCommand.Execute(null);
            ServerList.Focus();
            e.Handled = true;
        };
        ServerArea.SizeChanged += (_, _) => FitEditor();
        ServerEditor.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty)
            {
                ServerEditorViewport.Offset = default;
                FitEditor();
            }
        };
        AttachedToVisualTree += (_, _) => Bind(DataContext as MainWindowViewModel);
        DetachedFromVisualTree += (_, _) => Bind(null);
        DataContextChanged += (_, _) =>
        {
            if (this.IsAttachedToVisualTree()) Bind(DataContext as MainWindowViewModel);
        };
    }

    private void FitEditor()
    {
        // Keep a useful list above the six fields only when both can fit.
        // In a short window the close button stays outside the scrolling form.
        var editorOnly = ServerEditor.IsVisible && ServerArea.Bounds.Height < 400;
        ServerCard.IsVisible = !editorOnly;
        EmptyServerIcon.IsVisible = ServerArea.Bounds.Height >= 170;
        // The link field immediately below already describes multiline input.
        EmptyServerHelp.IsVisible = ServerArea.Bounds.Height >= 88;
        var rows = ServerArea.RowDefinitions;
        rows[0].Height = editorOnly ? GridLength.Auto : GridLength.Star;
        rows[1].Height = editorOnly ? GridLength.Star : GridLength.Auto;
    }

    private void Bind(MainWindowViewModel? vm)
    {
        if (ReferenceEquals(_subscribedVm, vm)) return;
        if (_subscribedVm is not null)
            _subscribedVm.ActiveServerChanged -= OnActiveServerChanged;
        _subscribedVm = vm;
        if (_subscribedVm is not null)
            _subscribedVm.ActiveServerChanged += OnActiveServerChanged;
    }

    private void OnActiveServerChanged(ServerViewModel? active)
    {
        if (active == null) return;
        var list = this.FindControl<ListBox>("ServerList");
        if (list == null || !list.Items.Cast<object?>().Contains(active)) return;

        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            try { list.ScrollIntoView(active); } catch { }
        });
    }

    private void ServerList_ContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;

        if (e.Source is ILogical logical)
        {
            var item = logical.GetSelfAndLogicalAncestors()
                              .OfType<ListBoxItem>()
                              .FirstOrDefault();
            if (item?.DataContext is ServerViewModel server)
            {
                vm.OpenServerDetailCommand.Execute(server);
                e.Handled = true;
            }
        }
    }
}

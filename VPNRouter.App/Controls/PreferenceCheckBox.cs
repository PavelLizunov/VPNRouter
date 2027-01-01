using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace VPNRouter.App.Controls;

/// <summary>A two-way checkbox whose setter may reject a change synchronously.</summary>
public sealed class PreferenceCheckBox : CheckBox
{
    protected override Type StyleKeyOverride => typeof(CheckBox);

    protected override void OnIsCheckedChanged(RoutedEventArgs e)
    {
        base.OnIsCheckedChanged(e);
        if (!IsLoaded || DataContext == null) return;

        // A rejected value can match the binding's cached source even though
        // the control has already toggled. Re-read it after the setter returns.
        var context = DataContext;
        Dispatcher.UIThread.Post(() =>
        {
            if (IsLoaded && ReferenceEquals(DataContext, context))
                BindingOperations.GetBindingExpressionBase(this, IsCheckedProperty)?.UpdateTarget();
        });
    }
}

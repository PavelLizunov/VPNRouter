using Avalonia.Controls;
using Avalonia.Input;

namespace VPNRouter.Android;

// Android Back also produces a logical Escape on key-down. The activity
// handles the navigation request on release, including gesture-only Back.
internal sealed class AndroidBackComboBox : ComboBox
{
    protected override Type StyleKeyOverride => typeof(ComboBox);

    protected override void PrepareContainerForItemOverride(Control element, object? item, int index)
    {
        base.PrepareContainerForItemOverride(element, item, index);
        if (element is ComboBoxItem row)
        {
            row.MinHeight = Math.Max(48, row.MinHeight);
            row.VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (IsDropDownOpen && e.Key == Key.Escape && e.PhysicalKey != PhysicalKey.Escape)
            return;

        base.OnKeyDown(e);
    }

    internal bool DismissForBack()
    {
        if (!IsDropDownOpen) return false;
        SetCurrentValue(IsDropDownOpenProperty, false);
        return true;
    }
}

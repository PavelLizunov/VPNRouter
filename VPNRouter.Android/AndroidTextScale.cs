using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Diagnostics;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using VPNRouter.Core.Services;

namespace VPNRouter.Android;

internal static class AndroidTextScale
{
    internal static void Apply(Control root, double previous, double current)
    {
        var before = UiTypeScale.ClampFactor(previous);
        var after = UiTypeScale.ClampFactor(current);
        if (before == after) return;

        // Include hidden pages and instantiated item templates. Preserve the controls
        // themselves so focus, drafts and pending permission requests survive a change.
        var controls = root.GetLogicalDescendants().OfType<Control>()
            .Concat(root.GetVisualDescendants().OfType<Control>()).Prepend(root).Distinct().ToArray();
        foreach (var control in controls)
        {
            if (control is TextBlock or TemplatedControl)
                ScaleLocal(control, TextBlock.FontSizeProperty);
            if (control is TextBlock)
                ScaleLocal(control, TextBlock.LineHeightProperty);
        }

        void ScaleLocal(Control control, StyledProperty<double> property)
        {
            if (!control.IsSet(property) || control.GetDiagnostic(property).Priority != BindingPriority.LocalValue)
                return;
            var value = control.GetValue(property);
            if (!double.IsFinite(value) || value <= 0) return;
            // UiScale uses integral design sizes plus the shared lift. Recover the
            // design size first so repeatedly changing scale cannot accumulate drift.
            double design = Math.Round(value / before);
            if (Math.Round(design * before, 1) == value)
                control.SetCurrentValue(property, Math.Round(design * after, 1));
        }
    }
}

using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace VPNRouter.App;

public class BoolToStatusColorConverter : IValueConverter
{
    private static readonly IBrush ActiveBrush =
        new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromRgb(34, 197, 94));
    private static readonly IBrush InactiveBrush =
        new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromRgb(161, 161, 170));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is true ? ActiveBrush : InactiveBrush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class BoolToLangConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is true ? "EN" : "RU";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class BoolToFontWeightConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is true ? Avalonia.Media.FontWeight.Bold : Avalonia.Media.FontWeight.Normal;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class BoolTo10or05Converter : IValueConverter
{
    public static readonly BoolTo10or05Converter Instance = new();
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool b && b ? 1.0 : 0.5;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class FullTunnelCursorConverter : IValueConverter
{
    public static readonly FullTunnelCursorConverter Instance = new();
    private static readonly Avalonia.Input.Cursor _no =
        new(Avalonia.Input.StandardCursorType.No);
    private static readonly Avalonia.Input.Cursor _arrow =
        new(Avalonia.Input.StandardCursorType.Arrow);
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool b && b ? _no : _arrow;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class ActionToTokenBrushConverter : IValueConverter
{
    public static readonly ActionToTokenBrushConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var action = (value as string ?? "direct").ToLowerInvariant();
        var role = parameter as string ?? "Bg";

        var key = (action, role) switch
        {
            ("direct", "Bg")     => "SurfaceSunkenBrush",
            ("direct", "Fg")     => "TextSecondaryBrush",
            ("direct", "Border") => "BorderDefaultBrush",
            ("proxy", "Bg")      => "AccentBgSubtleBrush",
            ("proxy", "Fg")      => "AccentFgBrush",
            ("proxy", "Border")  => "AccentBorderBrush",
            ("block", "Bg")      => "DangerBgBrush",
            ("block", "Fg")      => "DangerFgBrush",
            ("block", "Border")  => "DangerBorderBrush",
            _ => (string?)null,
        };
        if (key == null) return Avalonia.AvaloniaProperty.UnsetValue;

        var app = Avalonia.Application.Current;
        if (app != null
            && app.TryGetResource(key, app.ActualThemeVariant, out var res)
            && res is IBrush brush)
            return brush;
        return Avalonia.AvaloniaProperty.UnsetValue;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class BoolToBrushConverter : IValueConverter
{
    public static readonly BoolToBrushConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var isTrue = value is bool b && b;
        var raw = parameter as string;
        if (string.IsNullOrEmpty(raw)) return Avalonia.AvaloniaProperty.UnsetValue;
        var sep = raw.IndexOf('|');
        if (sep < 0 || raw.IndexOf('|', sep + 1) >= 0) return Avalonia.AvaloniaProperty.UnsetValue;
        var keySpan = isTrue ? raw.AsSpan(0, sep) : raw.AsSpan(sep + 1);
        if (keySpan.Equals("Transparent", StringComparison.Ordinal))
            return Brushes.Transparent;
        var key = keySpan.ToString();
        var app = Avalonia.Application.Current;
        if (app != null
            && app.TryGetResource(key, app.ActualThemeVariant, out var res)
            && res is IBrush brush)
            return brush;
        return Avalonia.AvaloniaProperty.UnsetValue;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

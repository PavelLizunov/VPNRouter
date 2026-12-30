using Android.Content;
using Android.Content.Res;
using Android.Views;
using Avalonia;
using Avalonia.Input;
using Avalonia.Platform;

namespace VPNRouter.Android;

// Configuration.Locales is only available on API 24 and later.
internal sealed class Android6PlatformSettings(Context context) : DefaultPlatformSettings
{
    private string _language = ReadLanguage();
    private PlatformColorValues _colors = ReadColors(context);

    public override string PreferredApplicationLanguage => _language;
    public override PlatformColorValues GetColorValues() => _colors;
    public override TimeSpan HoldWaitDuration => TimeSpan.FromMilliseconds(ViewConfiguration.LongPressTimeout);

    public override Size GetTapSize(PointerType type) =>
        type == PointerType.Mouse ? base.GetTapSize(type) : TouchSize(ViewConfiguration.Get(context)!.ScaledTouchSlop);

    public override Size GetDoubleTapSize(PointerType type) =>
        type == PointerType.Mouse ? base.GetDoubleTapSize(type) : TouchSize(ViewConfiguration.Get(context)!.ScaledDoubleTapSlop);

    private Size TouchSize(int pixels)
    {
        var size = 2 * pixels / (context.Resources?.DisplayMetrics?.Density ?? 1);
        return new Size(size, size);
    }

    private static string ReadLanguage() => Java.Util.Locale.Default?.ToLanguageTag() ?? string.Empty;

    private static PlatformColorValues ReadColors(Context context) => new()
    {
        ThemeVariant = (context.Resources?.Configuration?.UiMode & UiMode.NightMask) == UiMode.NightYes
            ? PlatformThemeVariant.Dark : PlatformThemeVariant.Light
    };

    internal void Refresh()
    {
        var language = ReadLanguage();
        if (language != _language)
        {
            _language = language;
            OnPreferredApplicationLanguageChanged();
        }
        var colors = ReadColors(context);
        if (colors != _colors)
        {
            _colors = colors;
            OnColorValuesChanged(colors);
        }
    }
}

using System;
using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Avalonia.Platform;

namespace VPNRouter.Android;

[Application]
public class MainApplication : AvaloniaAndroidApplication<AndroidApp>
{
    private Android6PlatformSettings? _legacySettings;

    protected MainApplication(IntPtr javaReference, JniHandleOwnership transfer)
        : base(javaReference, transfer)
    {
    }

    public override void OnCreate()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(24))
            Android6FrameClock.Install();

        base.OnCreate();
        AndroidStorage.RegisterRestoreSourceCheck();
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        builder = base.CustomizeAppBuilder(builder).WithInterFont();
        if (!OperatingSystem.IsAndroidVersionAtLeast(24))
        {
            // Replace the lazy registration before Application resolves its theme.
            builder.AfterPlatformServicesSetup(_ =>
            {
                _legacySettings = new Android6PlatformSettings(this);
                AvaloniaLocator.CurrentMutable.Bind<IPlatformSettings>().ToConstant(_legacySettings);
            });
        }
        return builder;
    }

    public override void OnConfigurationChanged(global::Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        _legacySettings?.Refresh();
    }
}

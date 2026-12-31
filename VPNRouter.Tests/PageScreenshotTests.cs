using Avalonia.Headless.XUnit;
using VPNRouter.App.ViewModels;
using VPNRouter.App.Views;
using VPNRouter.App.Views.Pages;
using VPNRouter.Core.Models;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public class PageScreenshotTests
{
    private static MainWindowViewModel GetVm() =>
        new(new InMemorySettingsStore());

    [AvaloniaFact]
    public void DesktopSimpleAndSubscription_NarrowAndDefault()
    {
        using var vm = GetVm();
        vm.SetLanguageRussianCommand.Execute(null);
        foreach (var width in new[] { 380, 520 })
        {
            ScreenshotHelper.CapturePage(new SimplePage { DataContext = vm },
                $"simple-clean-{width}", width: width, height: 720, appBackground: true);
            ScreenshotHelper.CapturePage(new SubscribePage { DataContext = vm },
                $"subscribe-compact-{width}", width: width, height: 720, appBackground: true);
        }
    }

    [AvaloniaFact]
    public void DesktopAdvancedTabs_StayNamedInNarrowWindow()
    {
        foreach (var width in new[] { 380, 520 })
        {
            using var vm = GetVm();
            vm.SetLanguageRussianCommand.Execute(null);
            vm.IsSimpleMode = false;
            ScreenshotHelper.Capture(new MainWindow { DataContext = vm, Width = width, Height = 720 },
                $"advanced-tabs-{width}");
        }
    }

    [AvaloniaFact]
    public void NetworkPage_SuperStrict_Russian()
    {
        var previousLanguage = VPNRouter.App.Localization.Strings.Lang;
        try
        {
            using var vm = GetVm();
            vm.SetLanguageRussianCommand.Execute(null);
            vm.SelectedSettingsIndex = 0;
            Assert.Equal("Суперстрогий режим", vm.SuperStrictModeLabel);
            var store = new InMemorySettingsStore();
            var saved = new AppSettings();
            saved.App.SuperStrictMode = true;
            saved.App.Language = "en";
            store.Save(saved, VPNRouter.Core.AppPaths.ConfigYamlPath);
            using var restored = new MainWindowViewModel(store);
            restored.SetLanguageRussianCommand.Execute(null);
            restored.SelectedSettingsIndex = 0;
            Assert.True(restored.SuperStrictMode);
            Assert.Equal("Защита ОС не подтверждена", restored.SuperStrictStatusText);
            restored.SetLanguageEnglishCommand.Execute(null);
            Assert.Equal("OS protection unverified", restored.SuperStrictStatusText);
            restored.SetLanguageRussianCommand.Execute(null);
            Assert.Equal("Защита ОС не подтверждена", restored.SuperStrictStatusText);
            ScreenshotHelper.CapturePage(new NetworkPage { DataContext = restored },
                "network-super-strict-ru-restored", width: 529, height: 800, appBackground: true);
            foreach (var width in new[] { 529, 720 })
            {
                var page = new NetworkPage { DataContext = vm };
                ScreenshotHelper.CapturePage(page, $"network-super-strict-ru-{width}",
                    width: width, height: 800, appBackground: true);
            }
        }
        finally
        {
            VPNRouter.App.Localization.Strings.Lang = previousLanguage;
        }
    }
}

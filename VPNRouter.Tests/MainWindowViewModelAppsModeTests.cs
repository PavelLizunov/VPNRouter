using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using VPNRouter.App.ViewModels;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

public class MainWindowViewModelAppsModeTests
{
    private static MainWindowViewModel MakeVm() => new(new InMemorySettingsStore());

    private static AppSettings GetSettings(MainWindowViewModel vm)
    {
        var field = typeof(MainWindowViewModel).GetField(
            "_settings",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return (AppSettings)field!.GetValue(vm)!;
    }

    private static void InvokeSetAppCheckedInCurrentMode(
        MainWindowViewModel vm, string processName, bool isChecked)
    {
        var method = typeof(MainWindowViewModel).GetMethod(
            "SetAppCheckedInCurrentMode",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        method!.Invoke(vm, new object?[] { processName, isChecked });
    }

    [AvaloniaFact]
    public void SetAppCheckedInCurrentMode_WritesToActiveMode_OnlyTouchesActiveList()
    {
        var vm = MakeVm();
        var settings = GetSettings(vm);
        settings.App.RoutingAppsInclude = new List<string>();
        settings.App.RoutingAppsExclude = new List<string>();
        settings.App.RoutingAppsMode = "include";
        vm.RoutingAppsMode = "include";

        InvokeSetAppCheckedInCurrentMode(vm, "Discord.exe", true);
        Assert.Contains("Discord.exe", settings.App.RoutingAppsInclude);
        Assert.Empty(settings.App.RoutingAppsExclude);

        settings.App.RoutingAppsMode = "exclude";
        vm.RoutingAppsMode = "exclude";
        InvokeSetAppCheckedInCurrentMode(vm, "Steam.exe", true);
        Assert.Contains("Steam.exe", settings.App.RoutingAppsExclude);
        Assert.DoesNotContain("Steam.exe", settings.App.RoutingAppsInclude);
        Assert.Contains("Discord.exe", settings.App.RoutingAppsInclude);
    }

    [AvaloniaFact]
    public void Saved_exclusion_rows_keep_exact_names_and_can_be_removed_independently()
    {
        using var vm = MakeVm();
        var settings = GetSettings(vm);
        settings.CustomApps = ["Imported.exe"];
        settings.App.RoutingAppsExclude = ["Imported.exe", "Game.exe", "GAME.exe"];
        settings.App.RoutingAppsInclude = ["Game.exe"];
        typeof(MainWindowViewModel).GetMethod("LoadApps", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(vm, null);

        var rows = vm.BypassAppGroups.Single(group => group.IsCustomGroup).Apps;
        var game = Assert.Single(rows.Where(row => row.ProcessName.Equals("Game.exe", StringComparison.OrdinalIgnoreCase)));
        Assert.True(game.IsCustom && game.IsChecked);
        Assert.Single(rows.Where(row => row.ProcessName.StartsWith("Imported", StringComparison.OrdinalIgnoreCase)));
        Assert.Contains(rows, row => row.IsChecked && row.ProcessName == "Imported.exe");
        vm.RemoveCustomAppCommand.Execute(game);
        Assert.DoesNotContain(game, rows);
        Assert.Equal(new[] { "Imported.exe" }, settings.App.RoutingAppsExclude);
        Assert.Equal(new[] { "Game.exe" }, settings.App.RoutingAppsInclude);
    }
}

public class AppItemViewModelBridgeTests
{
}

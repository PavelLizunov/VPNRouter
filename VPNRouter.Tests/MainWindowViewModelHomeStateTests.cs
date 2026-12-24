using System.Collections.Generic;
using System.Reflection;
using Avalonia.Headless.XUnit;
using VPNRouter.App.Localization;
using VPNRouter.App.ViewModels;
using VPNRouter.Core.Models;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

// The home screen (Simple page, concept A) binds to these read-only projections; they must follow the state they read.
public class MainWindowViewModelHomeStateTests
{
    private static void AddServer(MainWindowViewModel vm, string name)
    {
        var server = new ServerViewModel(new VlessServerEntry { Name = name, Server = "203.0.113.10", Port = 443 });
        vm.Servers.Add(server);
        vm.SelectedServer = server;
    }

    [AvaloniaFact]
    public void ConnectionStates_MapToOneHeroState()
    {
        using var vm = new MainWindowViewModel(new InMemorySettingsStore());
        AddServer(vm, "Frankfurt 1");

        vm.IsConnecting = true;
        Assert.True(vm.SmpHeroIsBusy);
        Assert.False(vm.SmpHeroIsIdle);

        vm.IsConnecting = false;
        vm.IsConnected = true;
        Assert.True(vm.SmpHeroIsOn);
        Assert.Equal(Strings.SmpStatusProtected, vm.SmpHomeTitle);
        Assert.Equal(Strings.SmpCtaDisconnect, vm.SimpleCtaText);

        vm.IsConnected = false;
        vm.SmpErrorText = "boom";
        Assert.True(vm.SmpHeroIsError);
        Assert.False(vm.SmpHeroIsIdle);
        Assert.Equal(Strings.SmpHeroErrorTitle, vm.SmpHomeTitle);
        Assert.Equal("boom", vm.SmpHomeSubline);
    }
}

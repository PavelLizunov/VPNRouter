using System.Collections.ObjectModel;
using System.Reflection;
using CommunityToolkit.Mvvm.Input;
using VPNRouter.App.ViewModels;

namespace VPNRouter.Tests;

public sealed class MainWindowViewModelCharacterizationTests
{
    [Theory]
    [InlineData("IsConnected", typeof(bool), true)]
    [InlineData("IsConnecting", typeof(bool), true)]
    [InlineData("CanToggleConnection", typeof(bool), false)]
    [InlineData("ToggleConnectionCommand", typeof(IAsyncRelayCommand), false)]
    [InlineData("IsSimpleMode", typeof(bool), true)]
    [InlineData("ToggleUiModeCommand", typeof(IRelayCommand), false)]
    [InlineData("SelectedTabIndex", typeof(int), true)]
    [InlineData("SmpInput", typeof(string), true)]
    [InlineData("SmpHomeTitle", typeof(string), false)]
    [InlineData("SmpCanConnect", typeof(bool), false)]
    [InlineData("SmpFormExpanded", typeof(bool), true)]
    [InlineData("SmpToggleConnectCommand", typeof(IAsyncRelayCommand), false)]
    [InlineData("SubscriptionServers", typeof(ObservableCollection<ServerViewModel>), false)]
    [InlineData("SelectedSubscriptionServer", typeof(ServerViewModel), true)]
    [InlineData("RefreshAllSubscriptionsCommand", typeof(IAsyncRelayCommand), false)]
    public void DesktopBinding_RetainsPublicTypeAndAccessors(string memberName, Type memberType, bool writable)
    {
        var property = typeof(MainWindowViewModel).GetProperty(memberName,
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        Assert.NotNull(property);
        Assert.Equal(memberType, property.PropertyType);
        Assert.NotNull(property.GetGetMethod());
        Assert.Equal(writable, property.GetSetMethod() is not null);
    }
}

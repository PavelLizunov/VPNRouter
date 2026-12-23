using System.Collections.ObjectModel;
using System.Reflection;
using CommunityToolkit.Mvvm.Input;
using VPNRouter.App.ViewModels;

namespace VPNRouter.Tests;

public sealed class MainWindowViewModelCharacterizationTests
{
    [Theory]
    [InlineData("ReportsTitle", typeof(string), false)]
    [InlineData("ReportsIntro", typeof(string), false)]
    [InlineData("ReportsScope", typeof(string), false)]
    [InlineData("ReportsNetwork", typeof(string), false)]
    [InlineData("ReportsStop", typeof(string), false)]
    [InlineData("ReportsExample", typeof(string), false)]
    [InlineData("ReportsSampleJson", typeof(string), false)]
    [InlineData("ReportsAction", typeof(string), false)]
    [InlineData("ReportsStatus", typeof(string), false)]
    [InlineData("ReportsBannerText", typeof(string), false)]
    [InlineData("ReportsShowExample", typeof(string), false)]
    [InlineData("ReportsHideExample", typeof(string), false)]
    [InlineData("ReportsSaveError", typeof(string), false)]
    [InlineData("ReportsEndpoint", typeof(string), false)]
    [InlineData("ReportsClose", typeof(string), false)]
    [InlineData("ReportsEnabled", typeof(bool), false)]
    [InlineData("ReportsAvailable", typeof(bool), false)]
    [InlineData("HasReportsSaveError", typeof(bool), false)]
    [InlineData("ShowReportsBanner", typeof(bool), false)]
    [InlineData("ReportsIsRevokeAction", typeof(bool), false)]
    [InlineData("ShowConnectionReportsCommand", typeof(IRelayCommand), false)]
    [InlineData("ChangeReportsConsentCommand", typeof(IRelayCommand), false)]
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

using VPNRouter.App.ViewModels;
using Xunit;

namespace VPNRouter.Tests;

public sealed class ConnectionSyncPolicyTests
{
    private static RuntimeSyncAction Sync(
        bool vpnRunning = false, bool uiConnected = false, bool inTransition = false, bool failedStart = false,
        bool engineRunning = false, double secondsSinceConnect = 600, bool connectedBefore = true,
        bool externalTunnel = false) =>
        ConnectionSyncPolicy.DecideRuntimeSync(
            vpnRunning, uiConnected, externalTunnel, inTransition, failedStart, engineRunning, secondsSinceConnect, connectedBefore);

    [Fact]
    public void ServiceOwnedTunnel_IsShownAsConnectedViaService()
    {
        Assert.Equal(RuntimeSyncAction.MarkConnectedViaService, Sync(vpnRunning: true, uiConnected: false, engineRunning: false));
        Assert.Equal(RuntimeSyncAction.MarkConnectedViaService, Sync(vpnRunning: true, uiConnected: true, failedStart: true, engineRunning: false));
        Assert.Equal(RuntimeSyncAction.MarkConnectedViaService, Sync(vpnRunning: true, uiConnected: true));
        Assert.Equal(RuntimeSyncAction.None, Sync(vpnRunning: true, uiConnected: true, externalTunnel: true));
        Assert.Equal(RuntimeSyncAction.AdoptRunningEngine, Sync(vpnRunning: true, uiConnected: true, engineRunning: true, externalTunnel: true));
    }

    [Fact]
    public void TunnelGone_AfterTheGracePeriod_MarksDisconnected()
    {
        Assert.Equal(RuntimeSyncAction.MarkDisconnected, Sync(vpnRunning: false, uiConnected: true, secondsSinceConnect: 60));
    }
}

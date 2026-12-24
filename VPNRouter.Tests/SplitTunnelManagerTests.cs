#nullable enable

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using VPNRouter.Core.Services;
using Xunit;

using P = VPNRouter.Core.Services.SplitTunnelDriverProtocol;

namespace VPNRouter.Tests;

public class SplitTunnelManagerTests
{
    private const string Ours = @"C:\Program Files\VPNRouter\app\driver\mullvad-split-tunnel.sys";

    [Fact]
    public void ClassifyServiceBinPath_RealMullvad_BailForeign()
    {
        const string existing = @"C:\Program Files\Mullvad VPN\resources\mullvad-split-tunnel.sys";
        Assert.Equal(P.ServiceCollisionAction.BailForeign,
            SplitTunnelPolicy.ClassifyServiceBinPath(existing, Ours));
    }

    [Fact]
    public async Task EngageAsync_DriverFileMissing_ReturnsFalse_FailOpen_NoThrow()
    {
        if (!OperatingSystem.IsWindows()) return;

        using var mgr = new SplitTunnelDriverManager(driverDir: NonexistentDir());
        var req = new SplitTunnelEngageRequest(
            new[] { @"C:\Windows\System32\curl.exe" }, TunnelIpv4: "172.19.0.2", TunnelIpv6: null);

        bool engaged = await mgr.EngageAsync(req, CancellationToken.None);

        Assert.False(engaged);
        Assert.False(mgr.IsEngaged);
        Assert.True(mgr.IsPumpHealthy);
    }

    private static string NonexistentDir()
        => Path.Combine(Path.GetTempPath(), "vpnrouter-split-none-" + Guid.NewGuid().ToString("N"));
}

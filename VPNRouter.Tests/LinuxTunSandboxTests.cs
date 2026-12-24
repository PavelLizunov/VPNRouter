using System.Text.Json.Nodes;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class LinuxTunSandboxTests
{
    [Theory]
    [InlineData("/opt/VPN Router/sing-box")]
    [InlineData("/opt/vpn=1/sing-box")]
    public void PkexecArguments_AuthorizeTheExactExecutable(string executable)
    {
        const string configPath = "/home/test user/TUN config.json";

        Assert.Equal(new[] { executable, "run", "-c", configPath },
            SingBoxManager.BuildPkexecRuntimeArguments(executable, configPath));
    }
}

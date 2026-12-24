using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Platform.Linux;
using VPNRouter.Core.Platform.macOS;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

public sealed class CommittedFirewallConfigTests
{






    [Fact]
    public void ParseServerIps_ExtractsOutboundsAndWireguardPeers_BothV4AndV6()
    {
        var fake = new FakeProcessRunner();
        var linuxSut = new LinuxFirewallManager(runner: fake);
        var macSut = new MacFirewallManager(runner: fake);

        var configJson = """
        {
          "outbounds": [
            { "type": "vless", "tag": "proxy", "server": "198.51.100.1" },
            { "type": "shadowsocks", "tag": "ss", "server": "2001:db8::1" }
          ],
          "endpoints": [
            {
              "type": "wireguard",
              "address": [ "172.16.0.2/32" ],
              "peers": [
                { "address": "198.51.100.2", "allowed_ips": [ "0.0.0.0/0" ] },
                { "address": "2001:db8::2" }
              ]
            }
          ]
        }
        """;

        var linuxIps = linuxSut.ParseServerIps(configJson);
        var macIps = macSut.ParseServerIps(configJson);

        var expected = new[] { "198.51.100.1", "2001:db8::1", "198.51.100.2", "2001:db8::2" };

        Assert.Equal(expected, linuxIps);
        Assert.Equal(expected, macIps);
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SubscriptionFetcherCollection.Name)]
public class AppConfigDetourTests
{
    private static AppSettings CreateSettingsWithServers(params VlessServerEntry[] servers)
    {
        var settings = new AppSettings
        {
            App = new AppConfig { LogLevel = "info" },
            Tun = new TunSettings(),
            Dns = new DnsSettings { VpnDns = "https://1.1.1.1/dns-query" },
            SingBox = new SingBoxSettings(),
            Vless = new VlessConfig
            {
                Servers = new List<VlessServerEntry>(servers)
            }
        };

        if (servers.Length > 0)
        {
            settings.Vless.ActiveServer = servers[0].Name;
        }

        return settings;
    }

    private static Profile CreateTestProfile()
    {
        return new Profile
        {
            Name = "DetourTestProfile",
            DnsMode = "vpn_only",
            Processes = new List<ProcessRule>
            {
                new() { Name = "Discord.exe", ScanPatterns = new[] { "Discord.exe" } }
            }
        };
    }

    [Fact]
    public void Generate_ChainedTarget_EmitsUpstreamAndTargetProxyWithExactDetour()
    {
        var upstream = new VlessServerEntry
        {
            Name = "Upstream-Node",
            Server = "100.64.0.1",
            Port = 443,
            Uuid = "2d54442d-158f-49e2-b225-67ba1a5b77f4",
            Security = "reality",
            Reality = new VlessRealityConfig { PublicKey = "vJgL2dRZSp_DOaXEm9wYwK0pH-c5fJqr1L3y7zT8xK4", ShortId = "deadbeef" },
            OutboundId = "upstream-node-1"
        };

        var target = new VlessServerEntry
        {
            Name = "Target-Chained",
            Server = "194.87.222.111",
            Port = 443,
            Uuid = "3e65553e-269f-50f3-c336-78cb2b6c88f5",
            Security = "reality",
            Reality = new VlessRealityConfig { PublicKey = "vJgL2dRZSp_DOaXEm9wYwK0pH-c5fJqr1L3y7zT8xK4", ShortId = "deadbeef" },
            OutboundId = "target-node-1",
            DetourVia = "upstream-node-1"
        };

        var settings = CreateSettingsWithServers(upstream, target);
        settings.Vless.ActiveServer = "Target-Chained";

        var profile = CreateTestProfile();
        var processes = new[] { "Discord.exe" };

        var config = ConfigGenerator.Generate(profile, processes, settings);

        var proxy = Assert.Single(config.Outbounds, outbound => outbound.Tag == "proxy");
        Assert.Equal("proxy", config.Outbounds[0].Tag);
        Assert.Equal("chain-entry", proxy.Detour);

        using var document = System.Text.Json.JsonDocument.Parse(ConfigGenerator.Serialize(config));
        var proxyJson = document.RootElement.GetProperty("outbounds").EnumerateArray()
            .Single(outbound => outbound.GetProperty("tag").GetString() == "proxy");
        Assert.Equal("chain-entry", proxyJson.GetProperty("detour").GetString());

        var upstreamOutbound = Assert.Single(config.Outbounds, outbound => outbound.Tag == "chain-entry");
        Assert.Equal("vless", upstreamOutbound.Type);
        Assert.Equal("100.64.0.1", upstreamOutbound.Server);
    }

    [Fact]
    public void Generate_MissingUpstream_FailsClosedWithException()
    {
        var target = new VlessServerEntry
        {
            Name = "Orphan-Target",
            Server = "194.87.222.111",
            Port = 443,
            Uuid = "3e65553e-269f-50f3-c336-78cb2b6c88f5",
            Security = "reality",
            Reality = new VlessRealityConfig { PublicKey = "vJgL2dRZSp_DOaXEm9wYwK0pH-c5fJqr1L3y7zT8xK4", ShortId = "deadbeef" },
            OutboundId = "target-node-1",
            DetourVia = "missing-upstream-node-id"
        };

        var settings = CreateSettingsWithServers(target);
        settings.Vless.ActiveServer = "Orphan-Target";

        var profile = CreateTestProfile();
        var processes = new[] { "Discord.exe" };

        Assert.Throws<InvalidOperationException>(() => ConfigGenerator.Generate(profile, processes, settings));
    }

    [Fact]
    public void Generate_ChainedXhttpTarget_FailsClosedInsteadOfUsingUpstreamDirectly()
    {
        var upstream = new VlessServerEntry
        {
            Name = "Upstream-Node",
            Server = "100.64.0.1",
            Port = 443,
            Uuid = "2d54442d-158f-49e2-b225-67ba1a5b77f4",
            Protocol = "vless",
            OutboundId = "upstream-node-1"
        };
        var target = new VlessServerEntry
        {
            Name = "Unsupported-Chained-Target",
            Server = "194.87.222.111",
            Port = 443,
            Uuid = "3e65553e-269f-50f3-c336-78cb2b6c88f5",
            Protocol = "vless",
            OutboundId = "target-node-1",
            DetourVia = "upstream-node-1",
            Transport = new VlessTransportConfig { Type = "xhttp" }
        };
        var settings = CreateSettingsWithServers(upstream, target);
        settings.Vless.ActiveServer = target.Name;

        Assert.Throws<InvalidOperationException>(() =>
            ConfigGenerator.Generate(CreateTestProfile(), new[] { "Discord.exe" }, settings));
    }
}

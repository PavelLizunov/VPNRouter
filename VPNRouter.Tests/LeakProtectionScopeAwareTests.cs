using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class LeakProtectionScopeAwareTests
{
    private static SingBoxConfig CreateValidConfig(
        string proxyServer = "1.2.3.4",
        int proxyPort = 443,
        string proxyUuid = "test-uuid")
    {
        return new SingBoxConfig
        {
            Dns = new SingBoxDns
            {
                Strategy = "ipv4_only",
                Final = "local-dns",
                Servers = new List<DnsServer>
                {
                    new() { Tag = "vpn-dns", Type = "https", Server = "1.1.1.1", Detour = "proxy" },
                    new() { Tag = "local-dns", Type = "local" }
                },
                Rules = new List<DnsRule>
                {
                    new() { ProcessName = new List<string> { "Discord.exe" }, Action = "route", Server = "vpn-dns" }
                }
            },
            Inbounds = new List<SingBoxInbound>
            {
                new()
                {
                    Type = "tun",
                    Tag = "tun-in",
                    StrictRoute = false,
                    Address = new List<string> { "172.19.0.1/30" }
                }
            },
            Outbounds = new List<SingBoxOutbound>
            {
                new()
                {
                    Type = "vless",
                    Tag = "proxy",
                    Server = proxyServer,
                    ServerPort = proxyPort,
                    Uuid = proxyUuid,
                },
                new() { Type = "direct", Tag = "direct" }
            },
            Route = new SingBoxRoute
            {
                Rules = new List<RouteRule>
                {
                    new() { Action = "sniff", Timeout = "300ms" },
                    new() { Protocol = "dns", Action = "hijack-dns" },
                    new()
                    {
                        ProcessName = new List<string> { "Discord.exe" },
                        Action = "route",
                        Outbound = "proxy"
                    }
                },
                Final = "direct"
            }
        };
    }

    private static AppSettings BuildStasLikeSettings()
    {
        var settings = new AppSettings();
        settings.App.ConfigMode = "generated";

        settings.App.Subscriptions.Add(new SubscriptionEntry
        {
            Name = "simple",
            Url = "https://example.com/api/v1/app/config/abc",
            Enabled = true,
            Servers = new List<VlessServerEntry>
            {
                new()
                {
                    Name = "de-01 443 Khunrath",
                    Server = "104.194.156.93",
                    Port = 443,
                    Uuid = "9029d44f-232f-4283-b055-d39f8448f43b",
                },
                new()
                {
                    Name = "is-01 443 Khunrath",
                    Server = "93.95.226.167",
                    Port = 443,
                    Uuid = "b9c26f53-d1bf-4f8e-8aa4-68684aa0e0f0",
                },
            }
        });

        settings.Vless.Server = "195.135.255.216";
        settings.Vless.Port = 443;
        settings.Vless.Uuid = "352714f4-7ecc-4c22-805f-ed5c5239f5bb";
        settings.Vless.Servers = new List<VlessServerEntry>
        {
            new()
            {
                Name = "khunrath_ln",
                Server = "195.135.255.216",
                Port = 443,
                Uuid = "352714f4-7ecc-4c22-805f-ed5c5239f5bb",
            },
        };
        settings.Vless.ActiveServer = "khunrath_ln";

        return settings;
    }

    [Fact]
    public void CustomMode_MissingProxyOutbound_Fails()
    {
        var settings = new AppSettings();
        settings.App.ConfigMode = "custom";

        var config = CreateValidConfig();
        config.Outbounds = new List<SingBoxOutbound>
        {
            new() { Type = "direct", Tag = "direct" },
        };

        var result = LeakProtection.ValidateConfig(config, settings);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e =>
            e.Contains("config_mode=custom") && e.Contains("proxy"));
    }

    [Fact]
    public void CustomMode_NullOutbounds_FailsClosed()
    {
        var settings = new AppSettings();
        settings.App.ConfigMode = "custom";
        var config = CreateValidConfig();
        config.Outbounds = null!;

        var result = LeakProtection.ValidateConfig(config, settings);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e =>
            e.Contains("config_mode=custom") && e.Contains("proxy"));
    }

    [Fact]
    public void GeneratedMode_WithSubscription_SameIpDifferentUuid_FailsValidation()
    {
        var settings = new AppSettings();
        settings.App.ConfigMode = "generated";
        settings.App.Subscriptions.Add(new SubscriptionEntry
        {
            Name = "sub-1",
            Url = "https://example.com/sub",
            Enabled = true,
            Servers = new List<VlessServerEntry>
            {
                new()
                {
                    Server = "104.194.156.93",
                    Port = 443,
                    Uuid = "9029d44f-232f-4283-b055-d39f8448f43b",
                },
            }
        });

        var config = CreateValidConfig(
            proxyServer: "104.194.156.93",
            proxyPort: 443,
            proxyUuid: "00000000-0000-0000-0000-000000000000");

        var result = LeakProtection.ValidateConfig(config, settings);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e =>
            e.Contains("104.194.156.93")
            && (e.Contains("scope") || e.Contains("legacy")));
    }

    [Fact]
    public void GeneratedMode_WithSubscription_AwgEndpointOutOfScope_FailsValidation()
    {
        var settings = BuildStasLikeSettings();
        var config = CreateValidConfig(
            proxyServer: "104.194.156.93",
            proxyPort: 443,
            proxyUuid: "9029d44f-232f-4283-b055-d39f8448f43b");

        config.Endpoints = new List<SingBoxEndpoint>
        {
            new()
            {
                Type = "wireguard",
                Tag = "proxy-awg",
                Address = new List<string> { "10.66.0.2/32" },
                PrivateKey = "aPrivateKeyBase64==",
                Peers = new List<WireGuardPeer>
                {
                    new() { Address = "203.0.113.99", Port = 51820, PublicKey = "peerPubKey==" }
                }
            }
        };

        var result = LeakProtection.ValidateConfig(config, settings);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e =>
            e.Contains("203.0.113.99") && e.Contains("AWG endpoint") && e.Contains("active subscription"));
    }
}

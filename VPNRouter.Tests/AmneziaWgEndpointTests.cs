using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

[Collection("SingBoxFeaturesSerial")]
public sealed class AmneziaWgEndpointTests : IDisposable
{
    public AmneziaWgEndpointTests() => SingBoxFeatures.OverrideAwg = true;
    public void Dispose() => SingBoxFeatures.ResetForTests();

    private const string ImportedProfile = """
        [Interface]
        PrivateKey = fixture-private-key
        Address = 10.8.0.2/32
        [Peer]
        PublicKey = fixture-peer-key
        Endpoint = 192.0.2.42:51820

        """;

    [Fact]
    public void ImportWireGuard_SingleDefaultPeer_SurvivesEndpointGeneration()
    {
        var entry = ServerUriParser.Parse(ImportedProfile + "AllowedIPs = 0.0.0.0/0 # IPv4 default");
        var endpoint = ConfigGenerator.BuildAmneziaWgEndpoint(entry, "proxy");
        var peer = Assert.Single(endpoint.Peers!);
        Assert.Equal("192.0.2.42", peer.Address);
        Assert.Equal("fixture-peer-key", peer.PublicKey);
        Assert.Equal("0.0.0.0/0", Assert.Single(peer.AllowedIps!));
    }

    [Theory]
    [InlineData("")]
    [InlineData("AllowedIPs =")]
    [InlineData("AllowedIPs = 10.8.0.0/24")]
    [InlineData("AllowedIPs = 0.0.0.0/0, ::/0")]
    [InlineData("AllowedIPs = 10.0.0.0/8\nAllowedIPs = 0.0.0.0/0")]
    public void ImportWireGuard_UnsupportedAllowedIps_FailsInsteadOfReplacingThem(string declaration)
    {
        var error = Assert.Throws<FormatException>(() => ServerUriParser.Parse(ImportedProfile + declaration));
        Assert.Contains("AllowedIPs", error.Message);
    }

    [Theory]
    [InlineData("[Peer]\nEndpoint = 192.0.2.43:51900")]
    [InlineData("[pEeR] # another peer\nPublicKey = fixture-other-key")]
    [InlineData("[Peer]")]
    public void ImportWireGuard_AdditionalPeer_IsNeverMerged(string secondPeer)
    {
        var error = Assert.Throws<FormatException>(() =>
            ServerUriParser.Parse(ImportedProfile + "AllowedIPs = 0.0.0.0/0\n" + secondPeer));
        Assert.Contains("one [Peer]", error.Message);
    }

    private static VlessServerEntry Entry() => new()
    {
        Protocol = "amneziawg", Server = "1.2.3.4", Port = 51820,
        Awg = new AwgConfig
        {
            PrivateKey = "PRIVKEYBASE64", Address = new() { "10.13.13.2/32" },
            PeerPublicKey = "PUBKEYBASE64", Keepalive = 25,
            Jc = 4, Jmin = 40, Jmax = 70, S1 = 86, S2 = 574,
            H1 = "43613244-384550127",
        },
    };

    [Fact]
    public void Build_PopulatesInterfaceAndPeer()
    {
        var ep = ConfigGenerator.BuildAmneziaWgEndpoint(Entry(), "proxy");
        Assert.Equal("wireguard", ep.Type);
        Assert.Equal("proxy", ep.Tag);
        Assert.Equal("PRIVKEYBASE64", ep.PrivateKey);
        Assert.Equal(new[] { "10.13.13.2/32" }, ep.Address);
        var peer = Assert.Single(ep.Peers);
        Assert.Equal("1.2.3.4", peer.Address);
        Assert.Equal(51820, peer.Port);
        Assert.Equal("PUBKEYBASE64", peer.PublicKey);
        Assert.Equal(25, peer.PersistentKeepaliveInterval);
        Assert.Equal(new[] { "0.0.0.0/0" }, peer.AllowedIps);
    }

    [Fact]
    public void Serialize_MatchesVerifiedSchema_OmitsUnsetFields()
    {
        var json = JsonSerializer.Serialize(ConfigGenerator.BuildAmneziaWgEndpoint(Entry(), "proxy"));
        Assert.Contains("\"type\":\"wireguard\"", json);
        Assert.Contains("\"jc\":4", json);
        Assert.Contains("\"s2\":574", json);
        Assert.Contains("\"h1\":\"43613244-384550127\"", json);
        Assert.Contains("\"persistent_keepalive_interval\":25", json);
        Assert.DoesNotContain("\"s3\"", json);
        Assert.DoesNotContain("\"h2\"", json);
        Assert.DoesNotContain("\"i1\"", json);
        Assert.DoesNotContain("pre_shared_key", json);
    }

    [Fact]
    public void Build_DefaultsKeepaliveTo25_WhenUnset()
    {
        var e = Entry(); e.Awg!.Keepalive = 0;
        var ep = ConfigGenerator.BuildAmneziaWgEndpoint(e, "proxy");
        Assert.Equal(25, ep.Peers[0].PersistentKeepaliveInterval);
    }

    [Fact]
    public void Generate_AwgActiveServer_EmitsProxyEndpoint_NotVlessOutbound()
    {
        var cfg = ConfigGenerator.Generate(
            new Profile { Name = "t", DnsMode = "vpn_only" }, System.Array.Empty<string>(), AwgSettings());

        Assert.NotNull(cfg.Endpoints);
        var ep = Assert.Single(cfg.Endpoints!);
        Assert.Equal("wireguard", ep.Type);
        Assert.Equal("proxy", ep.Tag);
        Assert.Equal(4, ep.Jc);
        Assert.DoesNotContain(cfg.Outbounds, o => o.Tag == "proxy");
        Assert.DoesNotContain(cfg.Outbounds, o => o.Tag == "proxy-udp");
        Assert.Contains(cfg.Outbounds, o => o.Tag == "direct");
        Assert.Equal("proxy", cfg.Route.Final);
    }

    [Fact]
    public void Parse_AwgUri_PopulatesEntry()
    {
        var e = ServerUriParser.Parse(
            "awg://PEERPUB@1.2.3.4:51820?private_key=PRIV&address=10.13.13.2/32&keepalive=25" +
            "&jc=4&jmin=40&jmax=70&s1=86&s2=574&h1=43613244-384550127#Helsinki");
        Assert.Equal("amneziawg", e.Protocol);
        Assert.Equal("1.2.3.4", e.Server);
        Assert.Equal(51820, e.Port);
        Assert.Equal("Helsinki", e.Name);
        Assert.NotNull(e.Awg);
        Assert.Equal("PEERPUB", e.Awg!.PeerPublicKey);
        Assert.Equal("PRIV", e.Awg.PrivateKey);
        Assert.Equal(new[] { "10.13.13.2/32" }, e.Awg.Address);
        Assert.Equal(25, e.Awg.Keepalive);
        Assert.Equal(4, e.Awg.Jc);
        Assert.Equal(574, e.Awg.S2);
        Assert.Equal("43613244-384550127", e.Awg.H1);
    }

    [Fact]
    public void Parse_AwgUri_PreservesPlusInKeys()
    {
        var e = ServerUriParser.Parse(
            "awg://PEER@1.2.3.4:51820?private_key=ab+cd/ef==&preshared_key=gh+ij/kl==&address=10.13.13.2/32#H");
        Assert.Equal("ab+cd/ef==", e.Awg!.PrivateKey);
        Assert.Equal("gh+ij/kl==", e.Awg.PresharedKey);
    }

    [Fact]
    public void Parse_AwgUri_MissingPrivateKey_Throws()
    {
        Assert.Throws<FormatException>(() => ServerUriParser.Parse(
            "awg://PEER@1.2.3.4:51820?address=10.13.13.2/32#H"));
    }

    [Fact]
    public void Parse_AwgUri_MissingAddress_Throws()
    {
        Assert.Throws<FormatException>(() => ServerUriParser.Parse(
            "awg://PEER@1.2.3.4:51820?private_key=PRIV#H"));
    }

    [Fact]
    public void Parse_AwgUri_PeerPubkeyWithSlash_NotTruncated()
    {
        var e = ServerUriParser.Parse(
            "awg://aB/cD+eF/gH0=@104.194.156.93:51820?private_key=PRIV&address=10.66.0.22/32#n");
        Assert.Equal("aB/cD+eF/gH0=", e.Awg!.PeerPublicKey);
        Assert.Equal("104.194.156.93", e.Server);
        Assert.Equal(51820, e.Port);
    }

    [Fact]
    public void ConfigSanityCheck_AwgEndpointConfig_IsNotDead()
    {
        var cfg = ConfigGenerator.Generate(
            new Profile { Name = "t", DnsMode = "vpn_only" }, System.Array.Empty<string>(), AwgSettings());
        var node = System.Text.Json.Nodes.JsonNode.Parse(
            System.Text.Json.JsonSerializer.Serialize(cfg))!.AsObject();
        var result = new ConfigSanityCheck().CheckBeforeStart(node);
        Assert.False(result.IsDead, "AWG endpoint config flagged dead: " + result.Reason);
    }

    [Fact]
    public void Generate_ActiveVless_SameHostAwgSibling_DoesNotEmitEndpoint()
    {
        var cfg = ConfigGenerator.Generate(
            new Profile { Name = "t", DnsMode = "vpn_only" }, System.Array.Empty<string>(),
            SameHostMixed("v"));
        Assert.Null(cfg.Endpoints);
        Assert.Contains(cfg.Outbounds, o => o.Tag == "proxy" && o.Type == "vless");
    }

    [Fact]
    public void Generate_ActiveAwg_SameHostVlessSibling_EmitsEndpoint()
    {
        var cfg = ConfigGenerator.Generate(
            new Profile { Name = "t", DnsMode = "vpn_only" }, System.Array.Empty<string>(),
            SameHostMixed("awg"));
        Assert.NotNull(cfg.Endpoints);
        Assert.Equal("proxy", Assert.Single(cfg.Endpoints!).Tag);
    }

    private static AppSettings SameHostMixed(string active) => new()
    {
        App = new AppConfig { LogLevel = "info", RoutingMode = "full" },
        Dns = new DnsSettings { VpnDns = "https://1.1.1.1/dns-query" },
        SingBox = new SingBoxSettings(),
        Tun = new TunSettings(),
        Vless = new VlessConfig
        {
            ActiveServer = active,
            Servers = new List<VlessServerEntry>
            {
                new()
                {
                    Name = "v", Protocol = "vless", Server = "1.2.3.4", Port = 443,
                    Uuid = "11111111-1111-1111-1111-111111111111",
                    Security = "reality", Flow = "xtls-rprx-vision",
                    Reality = new VlessRealityConfig { PublicKey = "KEY", ShortId = "01ab" },
                },
                new()
                {
                    Name = "awg", Protocol = "amneziawg", Server = "1.2.3.4", Port = 51820,
                    Awg = new AwgConfig
                    {
                        PrivateKey = "PRIV", Address = new() { "10.13.13.2/32" },
                        PeerPublicKey = "PUB", Jc = 4, H1 = "1234567890",
                    },
                },
            },
        },
    };

    [Fact]
    public void Generate_AwgConfig_PassesLeakProtection()
    {
        var cfg = ConfigGenerator.Generate(
            new Profile { Name = "t", DnsMode = "vpn_only" }, System.Array.Empty<string>(), AwgSettings());
        var result = LeakProtection.ValidateConfig(cfg);
        Assert.True(result.IsValid, "AWG config rejected by LeakProtection: " + string.Join("; ", result.Errors));
        Assert.DoesNotContain(result.Errors, e => e.Contains("proxy outbound"));
    }

    [Fact]
    public void Generate_AwgFullTunnel_DoesNotRejectQuic()
    {
        var cfg = ConfigGenerator.Generate(
            new Profile { Name = "t", DnsMode = "vpn_only" }, System.Array.Empty<string>(), AwgSettings());
        Assert.DoesNotContain(cfg.Route.Rules,
            r => r.Protocol == "quic" && r.Action == "reject");
    }

    [Fact]
    public void Build_Awg3_NormalizesHeaderProtectionKeyAndPadsS1S4()
    {
        var entry = Entry();
        entry.Awg!.HeaderProtectionKey = "Z3R4VmlnQ05yTnlkTE5LMTJ2VjM4T0N4S1lXczM3aFU=";
        entry.Awg.ContentPaddingAddition = "10-100";
        entry.Awg.RandomTrailers = true;
        entry.Awg.DisableCookies = true;
        entry.Awg.S1 = 5;
        entry.Awg.S4 = 0;

        var ep = ConfigGenerator.BuildAmneziaWgEndpoint(entry, "proxy");
        Assert.Equal("677478566967434e724e79644c4e4b3132765633384f43784b59577333376855", ep.HeaderProtectionKey);
        Assert.Equal("10-100", ep.ContentPaddingAddition);
        Assert.True(ep.RandomTrailers);
        Assert.True(ep.DisableCookies);
        Assert.Equal(12, ep.S1);
        Assert.Equal(12, ep.S4);
    }

    [Fact]
    public void Serialize_Awg3_EmitsHeaderProtectionAndContentPadding()
    {
        var entry = Entry();
        entry.Awg!.HeaderProtectionKey = "677478566967434e724e79644c4e4b3132765633384f43784b59577333376855";
        entry.Awg.ContentPaddingAddition = "20-80";
        entry.Awg.RandomTrailers = true;
        entry.Awg.DisableCookies = true;

        var json = JsonSerializer.Serialize(ConfigGenerator.BuildAmneziaWgEndpoint(entry, "proxy"));
        Assert.Contains("\"header_protection_key\":\"677478566967434e724e79644c4e4b3132765633384f43784b59577333376855\"", json);
        Assert.Contains("\"content_padding_addition\":\"20-80\"", json);
        Assert.Contains("\"random_trailers\":true", json);
        Assert.Contains("\"disable_cookies\":true", json);
    }

    [Fact]
    public void Parse_Awg3Uri_PopulatesAwg3Fields()
    {
        var e = ServerUriParser.Parse(
            "awg3://PEERPUB@1.2.3.4:51820?private_key=PRIV&address=10.13.13.2/32" +
            "&header_protection_key=Z3R4VmlnQ05yTnlkTE5LMTJ2VjM4T0N4S1lXczM3aFU=" +
            "&content_padding_addition=10-100&random_trailers=true&disable_cookies=1#AWG3-Node");

        Assert.Equal("amneziawg", e.Protocol);
        Assert.Equal("1.2.3.4", e.Server);
        Assert.Equal(51820, e.Port);
        Assert.Equal("AWG3-Node", e.Name);
        Assert.NotNull(e.Awg);
        Assert.Equal("Z3R4VmlnQ05yTnlkTE5LMTJ2VjM4T0N4S1lXczM3aFU=", e.Awg!.HeaderProtectionKey);
        Assert.Equal("10-100", e.Awg.ContentPaddingAddition);
        Assert.True(e.Awg.RandomTrailers);
        Assert.True(e.Awg.DisableCookies);
    }

    [Fact]
    public void Parse_WireGuardConf_PopulatesEntry()
    {
        const string conf = """
            [Interface]
            Address = 10.8.1.7/32
            PrivateKey = PRIVKEY123=
            DNS = 1.1.1.1
            Jc = 4
            Jmin = 10
            Jmax = 50
            S1 = 55
            S2 = 42
            S3 = 40
            S4 = 12
            H1 = 1
            H2 = 2
            H3 = 3
            H4 = 4
            HeaderProtectionKey = HPKBASE64=
            ContentPaddingAddition = 15-75
            RandomTrailers = true
            DisableCookies = true

            [Peer]
            PublicKey = PEERPUB456=
            Endpoint = 77.239.123.44:30565
            AllowedIPs = 0.0.0.0/0
            PersistentKeepalive = 25
            """;

        Assert.True(ServerUriParser.IsWireGuardConf(conf));
        var e = ServerUriParser.Parse(conf);
        Assert.Equal("amneziawg", e.Protocol);
        Assert.Equal("77.239.123.44", e.Server);
        Assert.Equal(30565, e.Port);
        Assert.NotNull(e.Awg);
        Assert.Equal("PRIVKEY123=", e.Awg!.PrivateKey);
        Assert.Equal("PEERPUB456=", e.Awg.PeerPublicKey);
        Assert.Equal(new[] { "10.8.1.7/32" }, e.Awg.Address);
        Assert.Equal(4, e.Awg.Jc);
        Assert.Equal(10, e.Awg.Jmin);
        Assert.Equal(50, e.Awg.Jmax);
        Assert.Equal(55, e.Awg.S1);
        Assert.Equal(42, e.Awg.S2);
        Assert.Equal(40, e.Awg.S3);
        Assert.Equal(12, e.Awg.S4);
        Assert.Equal("1", e.Awg.H1);
        Assert.Equal("2", e.Awg.H2);
        Assert.Equal("3", e.Awg.H3);
        Assert.Equal("4", e.Awg.H4);
        Assert.Equal("HPKBASE64=", e.Awg.HeaderProtectionKey);
        Assert.Equal("15-75", e.Awg.ContentPaddingAddition);
        Assert.True(e.Awg.RandomTrailers);
        Assert.True(e.Awg.DisableCookies);
        Assert.Equal(25, e.Awg.Keepalive);
    }

    private static AppSettings AwgSettings() => new()
    {
        App = new AppConfig { LogLevel = "info", RoutingMode = "full" },
        Dns = new DnsSettings { VpnDns = "https://1.1.1.1/dns-query" },
        SingBox = new SingBoxSettings(),
        Tun = new TunSettings(),
        Vless = new VlessConfig
        {
            ActiveServer = "awg",
            Servers = new List<VlessServerEntry>
            {
                new()
                {
                    Name = "awg", Protocol = "amneziawg", Server = "1.2.3.4", Port = 51820,
                    Awg = new AwgConfig
                    {
                        PrivateKey = "PRIV", Address = new() { "10.13.13.2/32" }, PeerPublicKey = "PUB",
                        Jc = 4, Jmin = 40, Jmax = 70, S1 = 86, S2 = 574, H1 = "1234567890",
                    },
                },
            },
        },
    };
}

using VPNRouter.App.Services;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class BusinessDefaultsTests
{
    internal const string SampleConnection = "vless://test-user@192.0.2.1:443?security=tls&type=tcp#Pilot";
    internal const string MultiServerConnection = SampleConnection +
        "\nvless://reserve-user@192.0.2.2:443?security=tls&type=tcp#Reserve%20server%20for%20the%20office";
    internal const string ReserveName = "Reserve server for the office";
    internal const string SiblingConnection =
        "vless://test-user@192.0.2.1:443?security=tls&type=tcp&flow=xtls-rprx-vision#Primary" +
        "\nvless://primary-udp@192.0.2.1:2443?security=tls&type=tcp#Primary-UDP" +
        "\nvless://reserve-user@192.0.2.2:443?security=tls&type=tcp&flow=xtls-rprx-vision#Reserve" +
        "\nvless://reserve-udp@192.0.2.2:2443?security=tls&type=tcp#Reserve-UDP";

    [Theory]
    [InlineData("security=unknown")]
    [InlineData("security=none")]
    [InlineData("encryption=unsupported")]
    [InlineData("pqv=unsupported")]
    [InlineData("mldsa65_verify=unsupported")]
    public void BusinessVless_UnsupportedOrAmbiguousOptionsAreNeverSilentlyDropped(string option)
    {
        var uri = SampleConnection.Replace("#Pilot", "&" + option + "#Pilot");
        Assert.Throws<UnsupportedServerOptionException>(() => VlessUriParser.Parse(uri));
        Assert.ThrowsAny<Exception>(() => BusinessClientConfiguration.ValidateResponse(uri));
    }

    [Fact]
    public void BusinessVless_ExplicitNoEncryptionRetainsTransportSecurity()
    {
        var uri = SampleConnection.Replace("#Pilot", "&encryption=none#Pilot");
        Assert.Equal("tls", Assert.Single(BusinessDefaults.ParseConnection(uri)).Security);
    }

    [Theory]
    [InlineData("Shared", "Shared")]
    [InlineData("Shared", "shared")]
    [InlineData("", "")]
    public void Preset_RejectsAmbiguousLabelsBeforeChangingSettings(string firstName, string secondName)
    {
        var settings = new AppSettings();
        settings.Vless.ActiveServer = "Existing choice";
        var connection = $"vless://test-a@192.0.2.1:443?security=tls#{firstName}\n" +
                         $"vless://test-b@192.0.2.2:443?security=tls#{secondName}";

        Assert.Throws<InvalidDataException>(() => BusinessDefaults.Apply(settings, connection, BusinessBootstrap.ReadRules()));
        Assert.Equal("Existing choice", settings.Vless.ActiveServer);
    }

    [Fact]
    public void Preset_NodeChoiceKeepsTcpAndUdpSiblingsOnChosenHost()
    {
        var settings = new AppSettings();
        settings.Vless.ActiveServer = "Reserve-UDP";
        BusinessDefaults.Apply(settings, SiblingConnection, BusinessBootstrap.ReadRules());
        settings.App.BypassRussianTraffic = false;

        Assert.Equal(4, settings.Vless.Servers.Count);
        Assert.Equal(new[] { "Primary", "Reserve" }, BusinessDefaults.GetServerChoices(settings.Vless.Servers).Select(s => s.Name));
        Assert.Equal("Reserve", settings.Vless.ActiveServer);
        var config = ConfigGenerator.Generate(new Profile(), [], settings);
        Assert.Equal("192.0.2.2", Assert.Single(config.Outbounds, o => o.Tag == "proxy").Server);
        Assert.Equal(443, Assert.Single(config.Outbounds, o => o.Tag == "proxy").ServerPort);
        Assert.Equal("192.0.2.2", Assert.Single(config.Outbounds, o => o.Tag == "proxy-udp").Server);
        Assert.Equal(2443, Assert.Single(config.Outbounds, o => o.Tag == "proxy-udp").ServerPort);
    }

    [Theory]
    [InlineData("Reserve server for the office", "Reserve server for the office")]
    [InlineData("reserve SERVER for the OFFICE", "Reserve server for the office")]
    [InlineData("Removed server", "Pilot")]
    [InlineData("", "Pilot")]
    public void Preset_RetainsOnlyChoicesPresentInRefreshedBundle(string savedName, string expectedName)
    {
        var settings = new AppSettings();
        settings.Vless.ActiveServer = savedName;
        settings.Vless.Servers = [new VlessServerEntry
        {
            Name = savedName, Server = "192.0.2.99", Uuid = "stale-credential"
        }];
        settings.App.RoutingMode = "full";

        BusinessDefaults.Apply(settings, MultiServerConnection, BusinessBootstrap.ReadRules());

        Assert.Equal(expectedName, settings.Vless.ActiveServer);
        Assert.Equal("full", settings.App.RoutingMode);
        Assert.Equal(2, settings.Vless.Servers.Count);
        Assert.DoesNotContain(settings.Vless.Servers, s => s.Uuid == "stale-credential");
        settings.App.BypassRussianTraffic = false;
        var config = ConfigGenerator.Generate(new Profile(), [], settings);
        var proxy = Assert.Single(config.Outbounds, o => o.Tag == "proxy");
        Assert.Equal(expectedName == "Pilot" ? "192.0.2.1" : "192.0.2.2", proxy.Server);
        Assert.Equal("proxy", config.Route.Final);
        Assert.Contains(config.Route.Rules, r => r.DomainSuffix?.Contains("in-mag.ru") == true && r.Outbound == "direct");
    }

    [Fact]
    public void EmbeddedRules_ResolveOwnerConflictAndPreserveAllSourceProcesses()
    {
        var rules = BusinessBootstrap.ReadRules();
        Assert.Equal(44, rules.Count);
        Assert.All(rules, r => Assert.True(r.Enabled));
        Assert.Equal("direct", Assert.Single(rules, r => r.Value == "in-mag.ru").Action);
        Assert.Equal("direct", Assert.Single(rules, r => r.Value == "mkvt24.ru").Action);
        Assert.Empty(CustomRulesParser.DetectConflicts(rules));
        Assert.Equal(new[] { "Telegram.exe", "WhatsApp.exe", "Discord.exe", "AnyDesk.exe", "Claude.exe", "iMe.exe" },
            rules.Where(r => r.Type == "process_name").Select(r => r.Value));
    }

    [Theory]
    [InlineData("split", "direct")]
    [InlineData("full", "proxy")]
    public void Preset_ReusesGeneratorWithDirectExceptionsInBothModes(string mode, string final)
    {
        var settings = new AppSettings();
        BusinessDefaults.Apply(settings, SampleConnection, BusinessBootstrap.ReadRules());
        settings.App.RoutingMode = mode;
        settings.App.BypassRussianTraffic = false; // Geo routing has its own existing contracts.
        var config = ConfigGenerator.Generate(new Profile(), [], settings);
        BusinessDefaults.ApplyDns(config, settings.App.CustomRules);
        Assert.Equal(final, config.Route.Final);
        Assert.Equal(mode == "split" ? "local-dns" : "vpn-dns", config.Dns.Final);
        Assert.Equal(6, settings.App.RoutingAppsInclude.Count);
        Assert.Contains(config.Route.Rules, r => r.DomainSuffix?.Contains("mkvt24.ru") == true && r.Outbound == "direct");
        Assert.Contains(config.Dns.Rules, r => r.DomainSuffix?.Contains("mkvt24.ru") == true && r.Server == "local-dns");
        var direct = config.Route.Rules.FindIndex(r => r.DomainSuffix?.Contains("in-mag.ru") == true);
        var proxyProcess = config.Route.Rules.FindIndex(r => r.ProcessName?.Contains("Telegram.exe") == true && r.Outbound == "proxy");
        Assert.True(direct >= 0);
        if (mode == "split")
        {
            Assert.True(proxyProcess > direct);
            var quic = config.Route.Rules.FindIndex(r => r.ProcessName?.Contains("Telegram.exe") == true && r.Action == "reject");
            Assert.True(quic >= 0 && quic < proxyProcess);
        }
        else
        {
            Assert.Equal(-1, proxyProcess);
        }
        Assert.Contains(config.Route.Rules, r => r.IpCidr?.Contains("195.211.120.35/32") == true && r.Outbound == "direct");
        Assert.Contains("195.211.120.35/32", config.Inbounds[0].RouteExcludeAddress!);
        Assert.Contains(config.Dns.Rules, r => r.DomainSuffix?.Contains("uiscom.ru") == true && r.Server == "local-dns");
        Assert.Contains(config.Dns.Rules, r => r.DomainSuffix?.Contains("youtube.com") == true && r.Server == "vpn-dns");
        Assert.Contains(config.Route.Rules, r => r.DomainSuffix?.Contains("youtube.com") == true && r.Outbound == "proxy");
    }

    [Fact]
    public void Preset_LeavesUdpSiblingSelectionToTheExistingAppRoutingPath()
    {
        var settings = new AppSettings();
        BusinessDefaults.Apply(settings, SampleConnection, BusinessBootstrap.ReadRules());
        settings.App.BypassRussianTraffic = false;
        var first = settings.Vless.Servers[0];
        first.Flow = "xtls-rprx-vision";
        settings.Vless.Servers.Add(new VlessServerEntry
        {
            Name = "UDP", Server = first.Server, Port = first.Port,
            Uuid = "test-udp", Security = "tls", Flow = ""
        });
        var config = ConfigGenerator.Generate(new Profile(), [], settings);
        var firstProcessRule = config.Route.Rules.First(r => r.ProcessName?.Contains("Telegram.exe") == true);
        Assert.Equal("udp", firstProcessRule.Network);
        Assert.Equal("proxy-udp", firstProcessRule.Outbound);
        Assert.DoesNotContain(settings.App.CustomRules, r => r.Type == "process_name" && r.Action == "proxy");
    }

    [Fact]
    public void Preset_MissingConnectionFailsBeforeChangingSettings()
    {
        var settings = new AppSettings();
        Assert.Throws<InvalidDataException>(() => BusinessDefaults.Apply(settings, "", BusinessBootstrap.ReadRules()));
        Assert.Empty(settings.Vless.Servers);
    }

    [Fact]
    public void Dns_ExplicitSiteDirectionsPrecedeRussianBypassAndApps()
    {
        var config = new SingBoxConfig();
        config.Dns.Rules = [new DnsRule { RuleSet = ["vpnrouter-geosite-ru"], Server = "vpn-dns" }];
        BusinessDefaults.ApplyDns(config, BusinessBootstrap.ReadRules());
        var ru = config.Dns.Rules.FindIndex(r => r.RuleSet != null);
        Assert.Equal("local-dns", config.Dns.Rules[ru].Server);
        Assert.True(config.Dns.Rules.FindIndex(r => r.DomainSuffix?.Contains("uiscom.ru") == true) < ru);
        Assert.True(config.Dns.Rules.FindIndex(r => r.DomainSuffix?.Contains("youtube.com") == true) < ru);
        Assert.True(config.Dns.Rules.FindIndex(r => r.ProcessName?.Contains("Telegram.exe") == true) > ru);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GeographicDns_FollowsCustomPriorityAndUsesOnlyRegisteredTags(bool customFirst)
    {
        var config = new SingBoxConfig();
        config.Dns.Rules = [new DnsRule { RuleSet = ["vpnrouter-geosite-ru"], Server = "vpn-dns" }];
        List<CustomRule> rules =
        [
            new() { Action = "block", Type = "domain_suffix", Value = "sample.ru" },
            new() { Action = "proxy", Type = "geosite", Value = "corp" },
            new() { Action = "direct", Type = "geosite", Value = "known, missing" }
        ];
        ConfigGenerator.ApplyCustomRules(config, rules, (_, file) => file.Contains("missing") ? null : file);
        BusinessDefaults.ApplyDns(config, rules, customFirst);

        var geo = config.Dns.Rules.FindIndex(d => d.RuleSet?.Contains("vpnrouter-geosite-ru") == true);
        var block = config.Dns.Rules.FindIndex(d => d.Action == "reject" && d.DomainSuffix?.Contains("sample.ru") == true);
        Assert.Equal(customFirst ? 3 : 0, geo);
        Assert.Equal(customFirst ? 0 : 1, block);
        Assert.Equal("local-dns", config.Dns.Rules[geo].Server);
        var proxy = config.Dns.Rules[block + 1];
        Assert.Equal("vpn-dns", proxy.Server);
        Assert.Equal(new[] { "user-geosite-corp" }, proxy.RuleSet);
        Assert.Equal(new[] { "user-geosite-known" }, config.Dns.Rules[block + 2].RuleSet);
    }

    [Fact]
    public void Preset_DefaultsToDirectAndEnablesExistingRecovery()
    {
        var settings = new AppSettings();
        BusinessDefaults.Apply(settings, SampleConnection, BusinessBootstrap.ReadRules());
        Assert.Equal("split", settings.App.RoutingMode);
        Assert.True(settings.App.BypassRussianTraffic);
        Assert.True(settings.Monitoring.RestartOnFailure);
        Assert.False(settings.App.StrictDns);
        Assert.False(settings.App.DnsLeakLockdown);
        Assert.False(settings.Update.AutoCheck);
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Models;
using VPNRouter.Core.Platform;
using VPNRouter.Core.Platform.Linux;
using VPNRouter.Core.Platform.macOS;
using VPNRouter.Core.Platform.Windows;
using VPNRouter.Core.Services;
using VPNRouter.Core.Services.Diagnostics;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

public class SuperStrictModeTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "vpnrouter-ss-test-" + Guid.NewGuid().ToString("N"));

    public SuperStrictModeTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
    }

    private static AppSettings CreateBaselineSettings()
    {
        var settings = new AppSettings();
        settings.App.ConfigMode = "generated";
        settings.App.RoutingMode = "split";
        settings.App.RoutingAppsMode = "exclude";
        settings.App.RoutingAppsExclude = new List<string> { "EpicGamesLauncher.exe" };
        settings.App.BypassRussianTraffic = true;
        settings.App.ResolveLanViaSystemDns = true;
        settings.App.BlockAds = false;
        settings.App.ForceIpv4Only = true;
        settings.Tun.Ipv6Enabled = false;
        settings.Tun.RouteExcludeAddress = new List<string> { "10.99.0.0/16" };
        settings.Vless.Servers = new List<VlessServerEntry>
        {
            new()
            {
                Name = "NL-1",
                Protocol = "vless",
                Server = "198.51.100.42",
                Port = 443,
                Uuid = "11111111-1111-1111-1111-111111111111",
                Security = "tls",
                Tls = new VlessTlsConfig { Enabled = true, ServerName = "nl.example.test" },
            }
        };
        settings.Vless.ActiveServer = "NL-1";
        return settings;
    }

    private static Profile CreateProfile() => new()
    {
        Name = "Default",
        DnsMode = "smart",
        BlockOnVpnFail = false,
    };

    [Fact]
    public void BusinessPreset_PreservesBlocksAndSavedExceptions_WhileIgnoringDirectRoutes()
    {
        var settings = CreateBaselineSettings();
        var rules = BusinessPolicyRouting.Compose([
            new() { Type = "domain_suffix", Value = "epicgames.com", Action = "proxy", Enabled = true },
            new() { Type = "domain_suffix", Value = "store.epicgames.com", Action = "block", Enabled = true },
            new() { Type = "process_name", Value = "EpicGamesLauncher.exe", Action = "direct", Enabled = true }
        ], policy: null);
        settings.App.CustomRules = rules;
        settings.App.SuperStrictMode = true;
        var config = ConfigGenerator.Generate(CreateProfile(), [], settings);
        Assert.Equal("proxy", config.Route.Final);
        Assert.DoesNotContain(config.Route.Rules, r => r.Outbound == "direct");
        Assert.DoesNotContain(config.Route.Rules, r => r.DomainSuffix?.Contains("epicgames.com") == true);
        Assert.Contains(config.Route.Rules, r => r.Action == "reject" && r.DomainSuffix?.Contains("store.epicgames.com") == true);
        Assert.Contains(config.Dns.Rules, r => r.Action == "reject" && r.DomainSuffix?.Contains("store.epicgames.com") == true);
        Assert.Equal("exclude", settings.App.RoutingAppsMode);
        Assert.Equal("split", settings.App.RoutingMode);
        Assert.Contains(settings.App.CustomRules, r => r.Action == "direct" && r.Type == "process_name");
        Assert.All(BusinessPolicyDomains.ProtectedDirectDomains, domain =>
            Assert.Contains(settings.App.CustomRules, r => r.Action == "direct" && r.Value == domain));
    }

    [Fact]
    public void Acceptance_CategoryGamesDirect_IgnoredInSuperStrict_AndRestoredWhenDisabled()
    {
        var settings = CreateBaselineSettings();
        settings.App.RoutingMode = "full";
        settings.App.CustomRules = new List<CustomRule>
        {
            new() { Action = "direct", Type = "geosite", Value = "category-games", Enabled = true },
            new() { Action = "block", Type = "domain_suffix", Value = "tracker.example", Enabled = true },
        };

        var fakeRuleSetPath = Path.Combine(_tempDir, "user-geosite-category-games.srs");
        File.WriteAllBytes(fakeRuleSetPath, new byte[] { 1, 2, 3 });
        string? ResolveRuleSet(string url, string file) => Path.Combine(_tempDir, file);

        // Turn Super-strict ON
        settings.App.SuperStrictMode = true;
        settings.Tun.AutoRoute = false;
        var strictConfig = ConfigGenerator.Generate(
            CreateProfile(),
            new[] { "EpicGamesLauncher.exe" },
            settings,
            strictDnsOverride: false, // Even a fail-open override must be ignored
            isServerAlive: null,
            resolveRuleSet: ResolveRuleSet);

        Assert.DoesNotContain(strictConfig.Outbounds, o => o.Type == "direct");
        Assert.Equal("proxy", strictConfig.Route.Final);
        Assert.Equal("vpn-dns", strictConfig.Dns.Final);
        Assert.DoesNotContain(strictConfig.Dns.Servers, s => s.Type is "local" or "dhcp" || s.Tag is "local-dns" or "dns-system");

        // category-games -> direct must NOT appear anywhere in route or DNS rules
        Assert.DoesNotContain(strictConfig.Route.Rules, r => r.Outbound == "direct" || r.Action == "direct");
        Assert.DoesNotContain(strictConfig.Route.Rules, r => r.RuleSet?.Contains("user-geosite-category-games") == true);
        Assert.DoesNotContain(strictConfig.Route.Rules, r => r.RuleSet?.Contains(ConfigGenerator.GeoSiteRuleSetTag) == true);
        Assert.DoesNotContain(strictConfig.Route.Rules, r => r.ProcessName?.Contains("EpicGamesLauncher.exe") == true);

        // Blocking rule MUST remain active
        Assert.Contains(strictConfig.Route.Rules, r => r.Action == "reject" && r.DomainSuffix?.Contains("tracker.example") == true);
        Assert.Contains(strictConfig.Dns.Rules, r => r.Action == "reject" && r.DomainSuffix?.Contains("tracker.example") == true);

        // LAN/Private IPs rejected and excluded ONLY for loopback
        var privRule = Assert.Single(strictConfig.Route.Rules, r => r.IpIsPrivate == true);
        Assert.Equal("reject", privRule.Action);
        Assert.Null(privRule.Outbound);
        var tun = Assert.Single(strictConfig.Inbounds, i => i.Type == "tun");
        Assert.Equal(new[] { "127.0.0.0/8", "::1/128" }, tun.RouteExcludeAddress);
        Assert.True(tun.AutoRoute);
        Assert.False(settings.Tun.AutoRoute);
        if (OperatingSystem.IsLinux())
            Assert.Equal(SuperStrictPolicy.LinuxTransportMark, strictConfig.Route.DefaultMark);

        // LeakProtection validates cleanly
        var validation = LeakProtection.ValidateConfig(strictConfig, settings);
        Assert.True(validation.IsValid, string.Join("; ", validation.Errors));

        // The Linux CI namespace test feeds this synthetic policy to the pinned core.
        if (OperatingSystem.IsLinux() &&
            Environment.GetEnvironmentVariable("VPNROUTER_STRICT_FIXTURE") is { Length: > 0 } fixture)
            File.WriteAllText(fixture, ConfigGenerator.Serialize(strictConfig));

        // Turn Super-strict OFF -> saved rules and settings are preserved and restored!
        settings.App.SuperStrictMode = false;
        Assert.Contains(settings.App.CustomRules, r => r.Action == "direct" && r.Value == "category-games");
        Assert.True(settings.App.BypassRussianTraffic);
        Assert.Contains("10.99.0.0/16", settings.Tun.RouteExcludeAddress);

        var restoredConfig = ConfigGenerator.Generate(
            CreateProfile(),
            new[] { "EpicGamesLauncher.exe" },
            settings,
            strictDnsOverride: null,
            isServerAlive: null,
            resolveRuleSet: ResolveRuleSet);

        Assert.Contains(restoredConfig.Outbounds, o => o.Tag == "direct");
        Assert.Contains(restoredConfig.Route.Rules,
            r => r.Outbound == "direct" && r.RuleSet?.Contains("user-geosite-category-games") == true);
    }

    [Theory]
    [InlineData("custom_first")]
    [InlineData("toggles_first")]
    public void SuperStrict_DenyPrecedence_BlockBeatsProxyInBothOrders(string priority)
    {
        var settings = CreateBaselineSettings();
        settings.App.SuperStrictMode = true;
        settings.App.CustomRulesPriority = priority;
        settings.App.BlockAds = true;
        settings.App.CustomRules = new List<CustomRule>
        {
            // Overlapping proxy rule placed BEFORE block rule
            new() { Action = "proxy", Type = "domain_suffix", Value = "example.com", Enabled = true },
            new() { Action = "block", Type = "domain", Value = "ads.example.com", Enabled = true },
            new() { Action = "direct", Type = "domain_suffix", Value = "epicgames.com", Enabled = true },
        };

        string? ResolveRuleSet(string url, string file) => Path.Combine(_tempDir, file);
        var config = ConfigGenerator.Generate(
            CreateProfile(),
            Array.Empty<string>(),
            settings,
            strictDnsOverride: null,
            isServerAlive: null,
            resolveRuleSet: ResolveRuleSet);

        // BlockAds + custom block both present as reject, no direct or overshadowing proxy rule ahead of them
        Assert.Contains(config.Route.Rules, r => r.Action == "reject" && r.RuleSet?.Contains(ConfigGenerator.AdBlockRuleSetTag) == true);
        Assert.Contains(config.Route.Rules, r => r.Action == "reject" && r.Domain?.Contains("ads.example.com") == true);
        Assert.DoesNotContain(config.Route.Rules, r => r.DomainSuffix?.Contains("example.com") == true && r.Action == "route");
        Assert.DoesNotContain(config.Route.Rules, r => r.DomainSuffix?.Contains("epicgames.com") == true);

        // AdBlock uses tunnel-detoured IP-literal bootstrap DNS (never local-dns)
        var vpnDns = Assert.Single(config.Dns.Servers, s => s.Tag == "vpn-dns");
        Assert.Equal("proxy", vpnDns.Detour);
        Assert.Equal(ConfigGenerator.VpnDnsBootstrapTag, vpnDns.DomainResolver?.Server);
        var bootstrap = Assert.Single(config.Dns.Servers, s => s.Tag == ConfigGenerator.VpnDnsBootstrapTag);
        Assert.Equal("proxy", bootstrap.Detour);
        Assert.True(IPAddress.TryParse(bootstrap.Server, out _));
        Assert.Equal(ConfigGenerator.VpnDnsBootstrapTag, config.Route.DefaultDomainResolver);

        var validation = LeakProtection.ValidateConfig(config, settings);
        Assert.True(validation.IsValid, string.Join("; ", validation.Errors));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SuperStrict_EpicBlockPrecedesCategoryProxyAndDnsInterception(bool blockFirst)
    {
        var settings = CreateBaselineSettings();
        settings.App.SuperStrictMode = true;
        var block = new CustomRule { Action = "block", Type = "domain", Value = "store.epicgames.com", Enabled = true };
        var proxy = new CustomRule { Action = "proxy", Type = "geosite", Value = "category-games", Enabled = true };
        settings.App.CustomRules = blockFirst ? [block, proxy] : [proxy, block];
        settings.App.CustomRules.Add(new CustomRule { Action = "block", Type = "port", Value = "53", Enabled = true });
        var config = ConfigGenerator.Generate(CreateProfile(), [], settings, null, null,
            (_, _) => throw new InvalidOperationException("Redundant proxy rule must not be loaded"));
        Assert.DoesNotContain(config.Route.Rules, r => r.RuleSet?.Contains("user-geosite-category-games") == true);
        Assert.Contains(config.Dns.Rules, r => r.Action == "reject" && r.Domain?.Contains(block.Value) == true);
        var beforeHijack = config.Route.Rules.TakeWhile(r => r.Action != "hijack-dns").ToArray();
        Assert.Contains(beforeHijack, r => r.Action == "reject" && r.Domain?.Contains(block.Value) == true);
        Assert.Contains(beforeHijack, r => r.Action == "reject" && r.Port?.Contains(53) == true);
    }

    [Fact]
    public void SuperStrict_MissingAdBlockRuleSet_FailsClosed()
    {
        var settings = CreateBaselineSettings();
        settings.App.SuperStrictMode = true;
        settings.App.BlockAds = true;

        Assert.Throws<InvalidOperationException>(() =>
            ConfigGenerator.Generate(
                CreateProfile(),
                Array.Empty<string>(),
                settings,
                strictDnsOverride: null,
                isServerAlive: null,
                resolveRuleSet: (_, _) => null));
    }

    [Fact]
    public void SuperStrict_Ipv4Only_RejectsIpv6AndAaaaQueries()
    {
        var settings = CreateBaselineSettings();
        settings.App.SuperStrictMode = true;
        settings.App.ForceIpv4Only = true;
        settings.Tun.Ipv6Enabled = false;

        var config = ConfigGenerator.Generate(CreateProfile(), Array.Empty<string>(), settings);

        Assert.Equal("ipv4_only", config.Dns.Strategy);
        Assert.Contains(config.Dns.Rules, r => r.Action == "reject" && r.QueryType?.Contains("AAAA") == true);
        Assert.Contains(config.Route.Rules, r => r.Action == "reject" && r.IpVersion == 6);
    }

    [Fact]
    public void SuperStrict_CustomConfig_StripsDirectSelectorMembersAndDirectDns_AndPreservesBlocks()
    {
        var rawCustom = @"{
            ""inbounds"": [
                { ""type"": ""tun"", ""tag"": ""tun-in"", ""address"": [""172.19.0.1/30""], ""auto_route"": true, ""route_exclude_address"": [""192.168.0.0/16""], ""exclude_package"": [""com.example.bypass""] }
            ],
            ""outbounds"": [
                { ""type"": ""selector"", ""tag"": ""select"", ""outbounds"": [""nl-vless"", ""freedom""], ""default"": ""freedom"" },
                { ""type"": ""vless"", ""tag"": ""nl-vless"", ""server"": ""198.51.100.99"", ""server_port"": 443, ""uuid"": ""22222222-2222-2222-2222-222222222222"" },
                { ""type"": ""direct"", ""tag"": ""freedom"" },
                { ""type"": ""block"", ""tag"": ""drop-it"" }
            ],
            ""dns"": {
                ""servers"": [
                    { ""tag"": ""sys"", ""type"": ""local"" },
                    { ""tag"": ""remote"", ""type"": ""https"", ""server"": ""1.1.1.1"", ""path"": ""/dns-query"", ""detour"": ""select"" }
                ],
                ""rules"": [
                    { ""domain_suffix"": [""local""], ""action"": ""route"", ""server"": ""sys"" }
                ],
                ""final"": ""sys""
            },
            ""route"": {
                ""rule_set"": [
                    { ""type"": ""inline"", ""tag"": ""category-games"", ""rules"": [{ ""domain_suffix"": [""epicgames.com""] }] }
                ],
                ""rules"": [
                    { ""action"": ""sniff"" },
                    { ""protocol"": ""dns"", ""action"": ""hijack-dns"" },
                    { ""domain_suffix"": [""epicgames.com""], ""action"": ""route"", ""outbound"": ""freedom"" },
                    { ""rule_set"": [""category-games""], ""action"": ""route"", ""outbound"": ""select"" },
                    { ""domain"": [""store.epicgames.com""], ""outbound"": ""drop-it"" },
                    { ""protocol"": ""dns"", ""action"": ""reject"" },
                    { ""domain_suffix"": [""bad.test""], ""outbound"": ""drop-it"" },
                    { ""ip_is_private"": true, ""action"": ""route"", ""outbound"": ""freedom"" }
                ],
                ""final"": ""freedom""
            }
        }";

        var settings = CreateBaselineSettings();
        settings.App.ConfigMode = "custom";
        settings.App.SuperStrictMode = true;
        settings.App.CustomRules = new List<CustomRule>
        {
            new() { Action = "direct", Type = "domain_suffix", Value = "epicgames.com", Enabled = true },
            new() { Action = "block", Type = "domain", Value = "malware.test", Enabled = true },
        };

        var resultJson = CustomConfigInjector.Inject(rawCustom, Array.Empty<string>(), settings);
        var root = JsonNode.Parse(resultJson)!.AsObject();

        // No direct or block outbounds remain; selector only keeps nl-vless and fixes default
        var outbounds = root["outbounds"]!.AsArray().OfType<JsonObject>().ToList();
        Assert.DoesNotContain(outbounds, o => (string?)o["type"] == "direct");
        Assert.DoesNotContain(outbounds, o => (string?)o["type"] == "urltest");
        var selector = Assert.Single(outbounds, o => (string?)o["tag"] == "select");
        Assert.Equal(new[] { "nl-vless" }, selector["outbounds"]!.AsArray().Select(n => (string?)n!).ToArray());
        Assert.Equal("nl-vless", (string?)selector["default"]);

        // Route final is select, no freedom rules, legacy drop-it & custom block are reject ahead of any route
        var route = root["route"]!.AsObject();
        Assert.Equal("select", (string?)route["final"]);
        var rules = route["rules"]!.AsArray().OfType<JsonObject>().ToList();
        Assert.DoesNotContain(rules, r => (string?)r["outbound"] == "freedom");
        var firstRoute = rules.FindIndex(r => (string?)r["outbound"] == "select");
        var hijack = rules.FindIndex(r => (string?)r["action"] == "hijack-dns");
        Assert.True(firstRoute > hijack && hijack > 0);
        Assert.Contains(rules.Take(firstRoute), r => (string?)r["action"] == "reject" &&
            (string?)r["domain"]?[0] == "store.epicgames.com");
        Assert.Contains(rules.Take(hijack), r => (string?)r["action"] == "reject" && (string?)r["protocol"] == "dns");
        Assert.Contains(rules, r => (string?)r["action"] == "reject" && r["domain_suffix"]?.ToJsonString().Contains("bad.test") == true);
        Assert.Contains(rules, r => (string?)r["action"] == "reject" && r["domain"]?.ToJsonString().Contains("malware.test") == true);
        Assert.Contains(rules, r => (string?)r["action"] == "reject" && r["ip_is_private"]?.GetValue<bool>() == true);

        // Local DNS removed; final DNS is proxy-detoured
        var dns = root["dns"]!.AsObject();
        var dnsServers = dns["servers"]!.AsArray().OfType<JsonObject>().ToList();
        Assert.DoesNotContain(dnsServers, s => (string?)s["type"] == "local");
        Assert.Equal("remote", (string?)dns["final"]);

        // TUN excludes are loopback-only and exclude_package removed
        var tun = root["inbounds"]!.AsArray().OfType<JsonObject>().Single();
        Assert.Null(tun["exclude_package"]);
        Assert.Equal(ConfigGenerator.GetTunInterfaceName(settings.Tun), (string?)tun["interface_name"]);
        if (OperatingSystem.IsLinux())
            Assert.Equal(SuperStrictPolicy.LinuxTransportMark, (int?)route["default_mark"]);
        Assert.Equal(new[] { "127.0.0.0/8", "::1/128" },
            tun["route_exclude_address"]!.AsArray().Select(n => (string?)n!).ToArray());
    }

    [Fact]
    public void SuperStrict_AutomaticGroup_ProbesOnlyDistinctVpnExitsAndKeepsManualDefault()
    {
        const string raw = """
        {
          "inbounds": [{"type":"tun","tag":"tun-in","address":["172.19.0.1/30"]}],
          "outbounds": [
            {"type":"selector","tag":"select","outbounds":["nl","auto","nl","de"],"default":"de"},
            {"type":"socks","tag":"nl","server":"198.51.100.9","server_port":1080},
            {"type":"direct","tag":"auto"},
            {"type":"socks","tag":"de","server":"198.51.100.10","server_port":1080}
          ],
          "route":{"rules":[],"final":"select"}
        }
        """;
        var settings = CreateBaselineSettings();
        settings.App.ConfigMode = "custom";
        settings.App.SuperStrictMode = true;
        var result = JsonNode.Parse(CustomConfigInjector.Inject(raw, [], settings))!;
        var outbounds = result["outbounds"]!.AsArray().OfType<JsonObject>().ToList();
        var group = Assert.Single(outbounds, o => (string?)o["type"] == "urltest");
        Assert.Equal("auto-2", (string?)group["tag"]);
        Assert.Equal(new[] { "nl", "de" }, group["outbounds"]!.AsArray().Select(n => (string?)n).ToArray());
        var selector = Assert.Single(outbounds, o => (string?)o["tag"] == "select");
        Assert.Equal("de", (string?)selector["default"]);
        Assert.DoesNotContain(selector["outbounds"]!.AsArray(), n => (string?)n == "auto");
    }

    [Fact]
    public void SuperStrict_CustomConfig_RejectsDirectOnlySelectorAndDirectDetour()
    {
        var directOnlySelector = @"{
            ""inbounds"": [{ ""type"": ""tun"", ""tag"": ""tun-in"", ""address"": [""172.19.0.1/30""] }],
            ""outbounds"": [
                { ""type"": ""selector"", ""tag"": ""select"", ""outbounds"": [""direct""] },
                { ""type"": ""direct"", ""tag"": ""direct"" }
            ],
            ""route"": { ""rules"": [], ""final"": ""select"" }
        }";

        var settings = CreateBaselineSettings();
        settings.App.ConfigMode = "custom";
        settings.App.SuperStrictMode = true;

        Assert.Throws<InvalidOperationException>(() =>
            CustomConfigInjector.Inject(directOnlySelector, Array.Empty<string>(), settings));

        var directDetour = @"{
            ""inbounds"": [{ ""type"": ""tun"", ""tag"": ""tun-in"", ""address"": [""172.19.0.1/30""] }],
            ""outbounds"": [
                { ""type"": ""vless"", ""tag"": ""proxy"", ""server"": ""198.51.100.1"", ""server_port"": 443, ""uuid"": ""33333333-3333-3333-3333-333333333333"", ""detour"": ""direct"" },
                { ""type"": ""direct"", ""tag"": ""direct"" }
            ],
            ""route"": { ""rules"": [], ""final"": ""proxy"" }
        }";

        Assert.Throws<InvalidOperationException>(() =>
            CustomConfigInjector.Inject(directDetour, Array.Empty<string>(), settings));
    }

    [Fact]
    public void EndpointExtractor_ExtractsOnlyFirstHopEndpoints_AndPinsHostnamesWithSniAndHostPreserved()
    {
        var chainedConfig = @"{
            ""outbounds"": [
                { ""type"": ""vless"", ""tag"": ""proxy"", ""server"": ""inner-exit.example"", ""server_port"": 8443, ""detour"": ""chain-entry"" },
                {
                    ""type"": ""vless"",
                    ""tag"": ""chain-entry"",
                    ""server"": ""entry.example.test"",
                    ""server_port"": 443,
                    ""tls"": { ""enabled"": true, ""server_name"": """" },
                    ""transport"": { ""type"": ""ws"", ""path"": ""/ws"" },
                    ""domain_resolver"": ""local-dns""
                }
            ]
        }";

        var cachePath = Path.Combine(_tempDir, "endpoints-cache.json");
        var pinnedJson = FirewallEndpointExtractor.PinUnderlayHostnames(
            chainedConfig,
            resolveHost: host => host == "entry.example.test" ? new[] { "203.0.113.77" } : Array.Empty<string>(),
            cachePath: cachePath);

        var pinnedRoot = JsonNode.Parse(pinnedJson)!.AsObject();
        var entry = pinnedRoot["outbounds"]!.AsArray().OfType<JsonObject>().Single(o => (string?)o["tag"] == "chain-entry");
        Assert.Equal("203.0.113.77", (string?)entry["server"]);
        Assert.Equal("entry.example.test", (string?)entry["tls"]!["server_name"]);
        Assert.Equal("entry.example.test", (string?)entry["transport"]!["headers"]!["Host"]);
        Assert.Null(entry["domain_resolver"]);

        // Inner chained outbound must NOT be extracted as physical underlay endpoint
        var endpoints = FirewallEndpointExtractor.Extract(pinnedJson);
        var ep = Assert.Single(endpoints);
        Assert.Equal(IPAddress.Parse("203.0.113.77"), ep.Address);
        Assert.Equal(443, ep.Port);
        Assert.Equal(FirewallTransport.Tcp, ep.Transport);

        // Offline/blocked DNS falls back to persisted cache cleanly
        var cachedJson = FirewallEndpointExtractor.PinUnderlayHostnames(
            chainedConfig,
            resolveHost: _ => Array.Empty<string>(),
            cachePath: cachePath);
        Assert.Contains("203.0.113.77", cachedJson);

        Assert.Throws<SuperStrictGuardUnavailableException>(() =>
            FirewallEndpointExtractor.PinUnderlayHostnames(chainedConfig,
                resolveHost: _ => throw new SuperStrictGuardUnavailableException("restore failed"),
                cachePath: cachePath));

        // Unresolvable host with no cache fails closed
        Assert.Throws<InvalidOperationException>(() =>
            FirewallEndpointExtractor.PinUnderlayHostnames(
                chainedConfig,
                resolveHost: _ => Array.Empty<string>(),
                cachePath: Path.Combine(_tempDir, "missing-cache.json")));
    }

    [Fact]
    public void LinuxFirewall_SuperStrictRuleset_ClosesLanAndGuardsForwardAndBridge_AndPersistsAcrossStop()
    {
        var spec = new SuperStrictGuardSpec(
            TunInterfaceName: "VPNRouter-TUN",
            AllowIpv6InTun: false,
            UnderlayEndpoints: new[]
            {
                new FirewallEndpoint(IPAddress.Parse("203.0.113.10"), 443, FirewallTransport.Tcp),
                new FirewallEndpoint(IPAddress.Parse("203.0.113.11"), 20000, FirewallTransport.Udp, PortEnd: 20500),
            });

        if (!OperatingSystem.IsLinux()) return;
        var runner = new FakeProcessRunner();
        var loadedTables = new HashSet<string>(StringComparer.Ordinal);
        const string request = "apply VPNRouter-TUN 0\ntcp 203.0.113.10 443 443\nudp 203.0.113.11 20000 20500\n";
        runner.OnRun(req => req.ExecutablePath == "/usr/bin/sudo" &&
            req.Arguments.SequenceEqual(new[] { "-n", "/usr/lib/vpnrouter/super-strict" }), req =>
        {
            string output;
            switch (req.StdinInput)
            {
                case "probe\n": output = "ready"; break;
                case request:
                    loadedTables.Add("inet:vpnrouter_ss");
                    loadedTables.Add("bridge:vpnrouter_ss_br");
                    output = "applied\nverified";
                    break;
                case "verify\n" when loadedTables.Count == 2: output = "verified"; break;
                case "release\n":
                    loadedTables.Clear();
                    output = "released";
                    break;
                default: return Task.FromResult(new ProcessResult(1, "", "Invalid request", TimeSpan.Zero, false));
            }
            return Task.FromResult(new ProcessResult(0, output + "\n", "", TimeSpan.Zero, false));
        });

        var fw = new LinuxFirewallManager(
            runner: runner,
            currentConfigPath: Path.Combine(_tempDir, "c.json"),
            markerPath: Path.Combine(_tempDir, "ks.marker"),
            rulesetPath: Path.Combine(_tempDir, "ks.conf"));
        Assert.True(fw.SupportsSuperStrict());
        Assert.False(fw.ApplySuperStrict(spec with { TunInterfaceName = "tun0\nrelease" }).Applied);
        var applied = fw.ApplySuperStrict(spec);
        Assert.True(applied.Applied);
        Assert.True(applied.Verified);
        Assert.True(fw.VerifySuperStrictActive());

        // Legacy stop/cleanup must NOT drop vpnrouter_ss!
        fw.DisableBlockRules();
        fw.DeleteAllRules();
        Assert.Contains("inet:vpnrouter_ss", loadedTables);
        Assert.True(fw.VerifySuperStrictActive());

        loadedTables.Remove("bridge:vpnrouter_ss_br");
        Assert.False(fw.VerifySuperStrictActive());
        Assert.True(fw.ApplySuperStrict(spec).Verified);

        // Only explicit ReleaseSuperStrict deletes vpnrouter_ss
        Assert.True(fw.ReleaseSuperStrict());
        Assert.DoesNotContain("inet:vpnrouter_ss", loadedTables);
        Assert.DoesNotContain("bridge:vpnrouter_ss_br", loadedTables);
        Assert.False(fw.VerifySuperStrictActive());
    }

    [Fact]
    public void WindowsWfpGuard_PlanCoversHostAndIpForward_WithScopedEndpointsAndNoBroadLan()
    {
        var spec = new SuperStrictGuardSpec(
            TunInterfaceName: "VPNRouter-TUN",
            AllowIpv6InTun: false,
            UnderlayEndpoints: new[]
            {
                new FirewallEndpoint(IPAddress.Parse("198.51.100.50"), 443, FirewallTransport.Tcp),
            },
            SingBoxExecutablePath: @"C:\Program Files\VPNRouter\sing-box.exe",
            PersistAcrossBoot: true);

        var plan = WindowsSuperStrictWfpGuard.BuildFilterPlan(spec, tunInterfaceLuid: 12345UL);

        // Must block all on AleAuthConnect V4/V6, RecvAccept V4/V6, and IpForward V4/V6 (WSL2/Docker/Hyper-V)
        Assert.Contains(plan, f => f.Layer == WfpLayerKind.AleAuthConnectV4 && !f.Permit);
        Assert.Contains(plan, f => f.Layer == WfpLayerKind.AleAuthConnectV6 && !f.Permit);
        Assert.Contains(plan, f => f.Layer == WfpLayerKind.IpForwardV4 && !f.Permit);
        Assert.Contains(plan, f => f.Layer == WfpLayerKind.IpForwardV6 && !f.Permit);

        // TUN LUID permitted on IPv4 only when AllowIpv6InTun=false
        Assert.Contains(plan, f => f.Layer == WfpLayerKind.AleAuthConnectV4 && f.Permit && f.MatchLocalInterfaceLuid == 12345UL);
        Assert.Contains(plan, f => f.Layer == WfpLayerKind.IpForwardV4 && f.Permit && f.MatchNextHopInterfaceLuid == 12345UL);
        Assert.DoesNotContain(plan, f => f.Layer == WfpLayerKind.AleAuthConnectV6 && f.Permit && f.MatchLocalInterfaceLuid == 12345UL);
        Assert.DoesNotContain(plan, f => f.Layer == WfpLayerKind.IpForwardV6 && f.Permit && f.MatchNextHopInterfaceLuid == 12345UL);

        // Endpoint rule is scoped to exact IP, port, TCP, and sing-box.exe
        var epFilter = Assert.Single(plan, f => f.RemoteAddress != null);
        Assert.Equal(IPAddress.Parse("198.51.100.50"), epFilter.RemoteAddress);
        Assert.Equal((ushort)443, epFilter.RemotePort);
        Assert.Equal((byte)6, epFilter.Protocol);
        Assert.Equal(@"C:\Program Files\VPNRouter\sing-box.exe", epFilter.AppExecutablePath);

        // Guard verification with fake backend
        var fakeBackend = new FakeWfpBackend(canOpen: true);
        var guard = new WindowsSuperStrictWfpGuard(backend: fakeBackend);
        var res = guard.ApplySuperStrict(spec);
        Assert.True(res.Applied);
        Assert.True(res.Verified);
        Assert.True(guard.VerifySuperStrictActive());
        Assert.True(guard.ReleaseSuperStrict());
        Assert.False(guard.VerifySuperStrictActive());

        // Non-privileged backend fails closed
        var deniedGuard = new WindowsSuperStrictWfpGuard(backend: new FakeWfpBackend(canOpen: false));
        var denied = deniedGuard.ApplySuperStrict(spec);
        Assert.False(denied.Applied);
        Assert.False(denied.Verified);
    }

    [Fact]
    public void MacFirewall_SuperStrictRules_UsesUtun99AndScopedEndpoints_WithNoLanAllowance()
    {
        var spec = new SuperStrictGuardSpec(
            TunInterfaceName: "utun99",
            AllowIpv6InTun: false,
            UnderlayEndpoints: new[]
            {
                new FirewallEndpoint(IPAddress.Parse("198.51.100.20"), 443, FirewallTransport.Tcp),
                new FirewallEndpoint(IPAddress.Parse("198.51.100.21"), 51820, FirewallTransport.Udp),
            });

        var rules = MacFirewallManager.BuildSuperStrictRules(spec);
        Assert.Contains("block drop all", rules);
        Assert.Contains("pass quick on lo0 all", rules);
        Assert.Contains("pass out quick on utun99 inet all", rules);
        Assert.DoesNotContain("pass out quick on utun99 all", rules);
        Assert.Contains("pass out quick inet proto tcp from any to 198.51.100.20 port 443", rules);
        Assert.Contains("pass out quick inet proto udp from any to 198.51.100.21 port 51820", rules);
        Assert.DoesNotContain("10.0.0.0/8", rules);
        Assert.DoesNotContain("192.168.0.0/16", rules);
        Assert.DoesNotContain("172.16.0.0/12", rules);

        var runner = new FakeProcessRunner();
        bool ssLoaded = false;
        runner.OnRun(
            req => req.StdinInput is not null,
            req =>
            {
                using var doc = JsonDocument.Parse(req.StdinInput!);
                var op = doc.RootElement.GetProperty("op").GetString();
                if (op == "pf_ss_apply")
                {
                    ssLoaded = true;
                    return Task.FromResult(new ProcessResult(0, "", "", TimeSpan.Zero, false));
                }
                if (op == "pf_ss_status")
                {
                    return Task.FromResult(ssLoaded
                        ? new ProcessResult(0, "block drop all\npass quick on lo0 all\n", "", TimeSpan.Zero, false)
                        : new ProcessResult(0, "", "", TimeSpan.Zero, false));
                }
                if (op == "pf_ss_release")
                {
                    ssLoaded = false;
                    return Task.FromResult(new ProcessResult(0, "", "", TimeSpan.Zero, false));
                }
                return Task.FromResult(new ProcessResult(0, "", "", TimeSpan.Zero, false));
            });

        var macFw = new MacFirewallManager(
            runner: runner,
            currentConfigPath: Path.Combine(_tempDir, "mac.json"),
            rulesPath: Path.Combine(_tempDir, "mac-pf.conf"));

        var res = macFw.ApplySuperStrict(spec);
        Assert.True(res.Applied);
        Assert.True(res.Verified);
        Assert.True(macFw.VerifySuperStrictActive());
        Assert.True(macFw.ReleaseSuperStrict());
        Assert.False(macFw.VerifySuperStrictActive());
    }

    [Fact]
    public void SettingsAndDiagnostics_RoundTripSuperStrictMode_AndFingerprintChanges()
    {
        var settings = new AppSettings();
        Assert.False(settings.App.SuperStrictMode);

        var fpOff = VpnEngine.ComputeTunFingerprint(settings.Tun, superStrictMode: false);
        var fpOn = VpnEngine.ComputeTunFingerprint(settings.Tun, superStrictMode: true);
        Assert.NotEqual(fpOff, fpOn);

        settings.App.SuperStrictMode = true;
        var yamlPath = Path.Combine(_tempDir, "config.yaml");
        SettingsLoader.Save(settings, yamlPath);
        var reloaded = SettingsLoader.Load(yamlPath);
        Assert.True(reloaded.App.SuperStrictMode);

        var redacted = DiagnosticsRedactor.RedactConfigYaml(File.ReadAllText(yamlPath));
        Assert.Contains("super_strict_mode: true", redacted);
    }

    [Fact]
    public void SuperStrictStatusEvaluation_TransitionsTruthfully()
    {
        Assert.Equal(SuperStrictStatus.Off, SuperStrictPolicy.EvaluateStatus(false, false, false));
        Assert.Equal(SuperStrictStatus.Unverified, SuperStrictPolicy.EvaluateStatus(true, false, true));
        Assert.Equal(SuperStrictStatus.NetworkBlocked, SuperStrictPolicy.EvaluateStatus(true, true, false));
        Assert.Equal(SuperStrictStatus.Protected, SuperStrictPolicy.EvaluateStatus(true, true, true));
    }

    [Fact]
    public void Bootstrap_ReservesOneHttpsFlowAndRevokesItOnTimeout()
    {
        var guard = new RecordingGuard();
        var closed = new SuperStrictGuardSpec("tun0", true, []);
        Assert.Throws<TimeoutException>(() => StrictFirstHopDns.WithBootstrapPermission(
            guard, closed, 49152, () => throw new TimeoutException()));
        var temporary = Assert.Single(guard.Plans, p => p.BootstrapSourcePort != null);
        Assert.Equal(closed with { BootstrapSourcePort = 49152 }, temporary);
        Assert.Same(closed, guard.Plans.Last());
        var flow = Assert.Single(WindowsSuperStrictWfpGuard.BuildFilterPlan(temporary, null),
            f => f.RemoteAddress != null);
        Assert.Equal(IPAddress.Parse("1.1.1.1"), flow.RemoteAddress);
        Assert.True(flow.Temporary);
        Assert.Equal(Environment.ProcessPath, flow.AppExecutablePath);
        Assert.Equal((ushort)49152, flow.LocalPort);
        Assert.Equal((ushort)443, flow.RemotePort);
        Assert.Equal((byte)6, flow.Protocol);
        Assert.Contains("proto tcp from any port 49152 to 1.1.1.1 port 443",
            MacFirewallManager.BuildSuperStrictRules(temporary));
        Assert.DoesNotContain("1.1.1.1", MacFirewallManager.BuildSuperStrictRules(closed));
        Assert.DoesNotContain(WindowsSuperStrictWfpGuard.BuildFilterPlan(closed, null), f => f.RemoteAddress != null);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Bootstrap_RejectsUnverifiedPermitOrRestore(int failure)
    {
        var guard = new RecordingGuard { Failure = failure };
        var called = false;
        Assert.Throws<SuperStrictGuardUnavailableException>(() => StrictFirstHopDns.WithBootstrapPermission(
            guard, new SuperStrictGuardSpec("tun0", true, []), 49152, () => { called = true; return []; }));
        Assert.Equal(failure == 2, called);
        Assert.Null(guard.Plans.Last().BootstrapSourcePort);
    }

    [Fact]
    public void Bootstrap_AcceptsOnlySuccessfulResponsesAndRequestedAddressFamily()
    {
        const string json = """
            {"Status":0,"Answer":[{"type":5,"data":"alias.test"},{"type":1,"data":"203.0.113.3"},
                {"type":28,"data":"2001:db8::4"},{"type":1,"data":"2001:db8::5"}]}
            """;
        Assert.Equal("203.0.113.3", Assert.Single(StrictFirstHopDns.ReadAnswers(json, 1)));
        Assert.Equal("2001:db8::4", Assert.Single(StrictFirstHopDns.ReadAnswers(json, 28)));
        Assert.Empty(StrictFirstHopDns.ReadAnswers(json.Replace("Status\":0", "Status\":3"), 1));
    }

    private sealed class RecordingGuard : ISuperStrictFirewall
    {
        public int Failure { get; init; }
        public List<SuperStrictGuardSpec> Plans { get; } = [];
        public bool SupportsSuperStrict() => true;
        public bool IsSuperStrictActive() => true;
        public bool VerifySuperStrictActive() => true;
        public bool ReleaseSuperStrict() => throw new InvalidOperationException();
        public SuperStrictGuardResult ApplySuperStrict(SuperStrictGuardSpec spec)
        {
            Plans.Add(spec);
            return new(true, Plans.Count != Failure);
        }
    }

    private sealed class FakeWfpBackend : IWfpGuardBackend
    {
        private readonly bool _canOpen;
        private bool _active;

        public FakeWfpBackend(bool canOpen) => _canOpen = canOpen;

        public bool CanOpenEngine() => _canOpen;
        public ulong? ResolveInterfaceLuid(string interfaceAlias) => 12345UL;
        public SuperStrictGuardResult ApplyPlan(IReadOnlyList<WfpPlannedFilter> filters, bool persistent)
        {
            if (!_canOpen) return new SuperStrictGuardResult(false, false, "denied");
            _active = filters.Count > 0;
            return new SuperStrictGuardResult(true, _active);
        }
        public bool VerifyActive() => _active;
        public bool Release() { _active = false; return true; }
    }
}

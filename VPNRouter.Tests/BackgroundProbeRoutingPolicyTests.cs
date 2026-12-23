using System.Text.Json.Nodes;
using VPNRouter.App.ViewModels;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class BackgroundProbeRoutingPolicyTests
{
    private static AppSettings BuildSplitIncludeSettings(
        string configMode = "generated",
        string localDns = "local",
        bool bypassRu = false,
        bool blockAds = false,
        bool resolveLanViaSystemDns = true,
        bool strictDns = false,
        bool superStrict = false,
        bool dnsLeakLockdown = false,
        List<string>? include = null)
    {
        var primary = BackgroundProbeTargetTests.DirectReality("1.2.3.4");
        primary.Flow = "xtls-rprx-vision";
        return new AppSettings
        {
            App = new AppConfig
            {
                LogLevel = "info",
                ConfigMode = configMode,
                RoutingMode = "split",
                RoutingAppsMode = "include",
                RoutingAppsInclude = include ?? new List<string> { "Discord.exe", "chrome.exe" },
                RoutingAppsIncludeInitialized = true,
                BypassRussianTraffic = bypassRu,
                BlockAds = blockAds,
                ResolveLanViaSystemDns = resolveLanViaSystemDns,
                StrictDns = strictDns,
                SuperStrictMode = superStrict,
                DnsLeakLockdown = dnsLeakLockdown,
                BlockQuicOnTcpProxy = true,
            },
            Tun = new TunSettings(),
            Dns = new DnsSettings
            {
                VpnDns = "https://1.1.1.1/dns-query",
                LocalDns = localDns,
            },
            SingBox = new SingBoxSettings(),
            Vless = new VlessConfig { Servers = [primary] },
        };
    }

    private static Profile CreateProfile(string dnsMode = "vpn_only") => new()
    {
        Name = "TestProfile",
        DnsMode = dnsMode,
        Processes = new List<ProcessRule>(),
    };

    private static AcceptedTunnelInfo GenerateTunnel(
        AppSettings settings,
        Profile? profile = null,
        IEnumerable<string>? resolvedProcesses = null,
        bool? strictDnsOverride = null,
        Func<string, string, string?>? resolveRuleSet = null,
        Func<string, CancellationToken, Task<bool>>? checkGeoContents = null)
    {
        var config = ConfigGenerator.Generate(
            profile ?? CreateProfile(),
            resolvedProcesses ?? Array.Empty<string>(),
            settings,
            strictDnsOverride,
            isServerAlive: null,
            resolveRuleSet: resolveRuleSet,
            checkGeoContents: checkGeoContents);
        return new AcceptedTunnelInfo(
            settings,
            ConfigGenerator.Serialize(config),
            "1.2.3.4",
            null,
            new Dictionary<string, VlessServerEntry>());
    }

    private static string GenerateSplitIncludeJson(AppSettings settings)
    {
        var config = ConfigGenerator.Generate(CreateProfile(), Array.Empty<string>(), settings);
        return ConfigGenerator.Serialize(config);
    }

    private static AcceptedTunnelInfo MutateGeneratedJson(Action<JsonObject> mutate)
    {
        var settings = BuildSplitIncludeSettings();
        var root = JsonNode.Parse(GenerateSplitIncludeJson(settings))!.AsObject();
        mutate(root);
        return new AcceptedTunnelInfo(
            settings,
            root.ToJsonString(),
            "1.2.3.4",
            null,
            new Dictionary<string, VlessServerEntry>());
    }

    [Theory]
    [InlineData("generated", "local", "vpn_only")]
    [InlineData("subscribe", "local", "vpn_only")]
    [InlineData("generated", "local", "smart")]
    [InlineData("generated", "system", "vpn_only")]
    [InlineData("generated", "os", "vpn_only")]
    [InlineData("generated", "https://1.1.1.1/dns-query", "vpn_only")]
    [InlineData("generated", "https://dns.quad9.net/dns-query", "vpn_only")]
    [InlineData("generated", "tls://9.9.9.9", "vpn_only")]
    [InlineData("generated", "192.168.1.1", "vpn_only")]
    public void GeneratedSplitIncludeWithLocalDnsAllowsDirectBackgroundProbes(
        string configMode, string localDns, string profileDnsMode)
    {
        var settings = BuildSplitIncludeSettings(configMode: configMode, localDns: localDns);
        Assert.True(AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(settings));

        var tunnel = GenerateTunnel(settings, CreateProfile(profileDnsMode));
        Assert.True(tunnel.AllowsDirectBackgroundProbes);
    }

    [Fact]
    public void GeneratedSplitIncludeWithGeoBypassAdBlockUdpProxyDualStackAndDirectCustomRuleAllowsProbes()
    {
        var previousDataDir = AppPaths.DataDir;
        var tempDataDir = Path.Combine(Path.GetTempPath(), $"vpnrouter-bgprobe-policy-{Guid.NewGuid():N}");
        try
        {
            AppPaths.OverrideDataDir(tempDataDir);
            Directory.CreateDirectory(AppPaths.GeoDir);
            File.WriteAllBytes(AppPaths.GeoIpRuPath, RuleSetSamples.GeoIpRule());
            File.WriteAllBytes(AppPaths.GeoSiteRuPath, RuleSetSamples.UpstreamGeositeTldRu());
            var adblockPath = Path.Combine(tempDataDir, "adblock_reject.srs");
            File.WriteAllBytes(adblockPath, RuleSetSamples.UpstreamGeositeTldRu());

            var settings = BuildSplitIncludeSettings(bypassRu: true, blockAds: true, resolveLanViaSystemDns: true);
            settings.Tun.Ipv6Enabled = true;
            settings.App.ForceIpv4Only = false;
            settings.App.CustomRules.Add(new CustomRule
            {
                Enabled = true,
                Action = "direct",
                Type = "domain_suffix",
                Value = "example.org",
            });
            settings.App.CustomRules.Add(new CustomRule
            {
                Enabled = true,
                Action = "proxy",
                Type = "process_name",
                Value = "Telegram.exe",
            });
            settings.App.CustomRules.Add(new CustomRule
            {
                Enabled = false,
                Action = "proxy",
                Type = "domain_suffix",
                Value = "gstatic.com",
            });
            settings.Vless.Servers.Add(BackgroundProbeTargetTests.DirectReality("1.2.3.4", 8443));

            Assert.True(AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(settings));
            var tunnel = GenerateTunnel(
                settings,
                resolveRuleSet: (_, _) => adblockPath,
                checkGeoContents: RuleSetSamples.CheckFixtureContentsAsync);
            Assert.True(tunnel.AllowsDirectBackgroundProbes);
        }
        finally
        {
            AppPaths.OverrideDataDir(previousDataDir);
            try { Directory.Delete(tempDataDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void GeneratedSplitIncludeWithEmptyProcessListAllowsProbes()
    {
        var settings = BuildSplitIncludeSettings(include: new List<string>());
        Assert.True(AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(settings));

        var tunnel = GenerateTunnel(settings);
        Assert.True(tunnel.AllowsDirectBackgroundProbes);
    }

    [Theory]
    [InlineData("full", "include", "generated", false, false, false)]
    [InlineData("split", "exclude", "generated", false, false, false)]
    [InlineData("split", "include", "custom", false, false, false)]
    [InlineData("split", "include", "unknown", false, false, false)]
    [InlineData("split", "include", "", false, false, false)]
    [InlineData("unknown", "include", "generated", false, false, false)]
    [InlineData("", "include", "generated", false, false, false)]
    [InlineData("split", "unknown", "generated", false, false, false)]
    [InlineData("split", "", "generated", false, false, false)]
    [InlineData("split", "include", "generated", true, false, false)]
    [InlineData("split", "include", "generated", false, true, false)]
    [InlineData("split", "include", "generated", false, false, true)]
    public void UnsafeOrAmbiguousSettingsAndGeneratedTunnelsFailClosed(
        string routingMode,
        string routingAppsMode,
        string configMode,
        bool strictDns,
        bool superStrict,
        bool dnsLeakLockdown)
    {
        var settings = BuildSplitIncludeSettings(
            configMode: configMode,
            strictDns: strictDns,
            superStrict: superStrict,
            dnsLeakLockdown: dnsLeakLockdown);
        settings.App.RoutingMode = routingMode;
        settings.App.RoutingAppsMode = routingAppsMode;

        Assert.False(AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(settings));

        if (string.Equals(configMode, "custom", StringComparison.OrdinalIgnoreCase))
        {
            var validSplitJson = GenerateSplitIncludeJson(BuildSplitIncludeSettings());
            var customTunnel = new AcceptedTunnelInfo(
                settings, validSplitJson, "1.2.3.4", null, new Dictionary<string, VlessServerEntry>());
            Assert.False(customTunnel.AllowsDirectBackgroundProbes);
            return;
        }

        var tunnel = GenerateTunnel(settings);
        Assert.False(tunnel.AllowsDirectBackgroundProbes);
    }

    [Fact]
    public void StrictDnsSettingsStayBlockedEvenWhenRuntimeFailedOverToLocalDns()
    {
        var settings = BuildSplitIncludeSettings(strictDns: true);
        Assert.False(AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(settings));

        var tunnel = GenerateTunnel(settings, strictDnsOverride: false);
        Assert.False(tunnel.AllowsDirectBackgroundProbes);
    }

    [Fact]
    public void RuntimeStrictDnsOverrideBlocksTunnelEvenWhenSettingsStrictDnsIsFalse()
    {
        var settings = BuildSplitIncludeSettings(strictDns: false);
        Assert.True(AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(settings));

        var tunnel = GenerateTunnel(settings, strictDnsOverride: true);
        Assert.False(tunnel.AllowsDirectBackgroundProbes);
    }

    [Fact]
    public void NullAndStrictRouteSettingsFailClosed()
    {
        Assert.False(AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(null));

        var missingApp = new AppSettings { App = null! };
        Assert.False(AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(missingApp));

        var missingTun = BuildSplitIncludeSettings();
        missingTun.Tun = null!;
        Assert.False(AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(missingTun));

        var strictRoute = BuildSplitIncludeSettings();
        strictRoute.Tun.StrictRoute = true;
        Assert.False(AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(strictRoute));
    }

    [Theory]
    [InlineData("svchost.exe")]
    [InlineData("SVCHOST.EXE")]
    [InlineData("VPNRouter.App.exe")]
    [InlineData("vpnrouter.exe")]
    [InlineData("sing-box.exe")]
    [InlineData("sing-box-lx.exe")]
    [InlineData("System")]
    public void SensitiveProbeOrSystemDnsProcessInIncludeListFailsClosed(string processName)
    {
        var settings = BuildSplitIncludeSettings(include: new List<string> { "Discord.exe", processName });
        Assert.False(AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(settings));

        var tunnel = GenerateTunnel(settings);
        Assert.False(tunnel.AllowsDirectBackgroundProbes);
    }

    [Theory]
    [InlineData("proxy", "domain", "www.gstatic.com")]
    [InlineData("proxy", "domain_suffix", "gstatic.com")]
    [InlineData("proxy", "domain_keyword", "ninitux")]
    [InlineData("proxy", "geosite", "google")]
    [InlineData("proxy", "ip_cidr", "8.8.8.8/32")]
    [InlineData("proxy", "port", "443")]
    [InlineData("proxy", "network", "tcp")]
    [InlineData("proxy", "process_name", "Discord.exe, svchost.exe")]
    [InlineData("block", "domain_suffix", "gstatic.com")]
    [InlineData("block", "port", "443")]
    [InlineData("unknown", "domain", "example.com")]
    public void DisallowedEnabledCustomRulesFailClosed(string action, string type, string value)
    {
        var settings = BuildSplitIncludeSettings();
        settings.App.CustomRules.Add(new CustomRule
        {
            Enabled = true,
            Action = action,
            Type = type,
            Value = value,
        });

        Assert.False(AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(settings));
    }

    [Fact]
    public void MinimalOrIncompleteConfigJsonFailsClosed()
    {
        var settings = BuildSplitIncludeSettings();
        var emptyTunnel = new AcceptedTunnelInfo(
            settings, "{}", "1.2.3.4", null, new Dictionary<string, VlessServerEntry>());
        Assert.False(emptyTunnel.AllowsDirectBackgroundProbes);

        var routeOnly = new AcceptedTunnelInfo(
            settings,
            """{"route":{"final":"direct","rules":[]}}""",
            "1.2.3.4",
            null,
            new Dictionary<string, VlessServerEntry>());
        Assert.False(routeOnly.AllowsDirectBackgroundProbes);
    }

    [Fact]
    public void AnUnexpectedSecondBootstrapResolverPausesProbes()
    {
        var tunnel = MutateGeneratedJson(root =>
        {
            var servers = root["dns"]!["servers"]!.AsArray();
            var local = servers.Single(s => s!["tag"]!.GetValue<string>() == "local-dns")!;
            local["domain_resolver"] = "first";
            servers.Add(new JsonObject
            {
                ["type"] = "https", ["tag"] = "first", ["server"] = "dns.example.test",
                ["detour"] = "dns-direct", ["domain_resolver"] = "second",
            });
            servers.Add(new JsonObject { ["type"] = "local", ["tag"] = "second" });
        });
        Assert.False(tunnel.AllowsDirectBackgroundProbes);
    }

    [Fact]
    public void MutatedRouteOrDnsConfigJsonFailsClosed()
    {
        // Baseline generated config is accepted.
        Assert.True(MutateGeneratedJson(_ => { }).AllowsDirectBackgroundProbes);

        // route.final = proxy or missing
        Assert.False(MutateGeneratedJson(r => r["route"]!["final"] = "proxy").AllowsDirectBackgroundProbes);
        Assert.False(MutateGeneratedJson(r => r["route"]!.AsObject().Remove("final")).AllowsDirectBackgroundProbes);

        // dns.final = vpn-dns or missing
        Assert.False(MutateGeneratedJson(r => r["dns"]!["final"] = "vpn-dns").AllowsDirectBackgroundProbes);
        Assert.False(MutateGeneratedJson(r => r["dns"]!.AsObject().Remove("final")).AllowsDirectBackgroundProbes);

        // local-dns detoured through proxy or missing detour
        Assert.False(MutateGeneratedJson(r =>
        {
            var localDns = r["dns"]!["servers"]!.AsArray()
                .Single(s => s!["tag"]!.GetValue<string>() == "local-dns")!.AsObject();
            localDns["detour"] = "proxy";
        }).AllowsDirectBackgroundProbes);
        Assert.False(MutateGeneratedJson(r =>
        {
            var localDns = r["dns"]!["servers"]!.AsArray()
                .Single(s => s!["tag"]!.GetValue<string>() == "local-dns")!.AsObject();
            localDns.Remove("detour");
        }).AllowsDirectBackgroundProbes);

        // dns-direct outbound hijacked to non-direct or detoured
        Assert.False(MutateGeneratedJson(r =>
        {
            var dnsDirect = r["outbounds"]!.AsArray()
                .Single(o => o!["tag"]!.GetValue<string>() == "dns-direct")!.AsObject();
            dnsDirect["type"] = "vless";
        }).AllowsDirectBackgroundProbes);
        Assert.False(MutateGeneratedJson(r =>
        {
            var dnsDirect = r["outbounds"]!.AsArray()
                .Single(o => o!["tag"]!.GetValue<string>() == "dns-direct")!.AsObject();
            dnsDirect["detour"] = "proxy";
        }).AllowsDirectBackgroundProbes);

        // local-dns domain_resolver pointed at vpn-dns (string and object forms) or self-cyclic hostname
        Assert.False(MutateGeneratedJson(r =>
        {
            var localDns = r["dns"]!["servers"]!.AsArray()
                .Single(s => s!["tag"]!.GetValue<string>() == "local-dns")!.AsObject();
            localDns["domain_resolver"] = "vpn-dns";
        }).AllowsDirectBackgroundProbes);
        Assert.False(MutateGeneratedJson(r =>
        {
            var localDns = r["dns"]!["servers"]!.AsArray()
                .Single(s => s!["tag"]!.GetValue<string>() == "local-dns")!.AsObject();
            localDns["domain_resolver"] = new JsonObject { ["server"] = "vpn-dns" };
        }).AllowsDirectBackgroundProbes);
        Assert.False(MutateGeneratedJson(r =>
        {
            var localDns = r["dns"]!["servers"]!.AsArray()
                .Single(s => s!["tag"]!.GetValue<string>() == "local-dns")!.AsObject();
            localDns["server"] = "dns.example.test";
            localDns.Remove("domain_resolver");
        }).AllowsDirectBackgroundProbes);

        // route.default_domain_resolver missing or pointed at vpn-dns
        Assert.False(MutateGeneratedJson(r => r["route"]!["default_domain_resolver"] = "vpn-dns").AllowsDirectBackgroundProbes);
        Assert.False(MutateGeneratedJson(r => r["route"]!.AsObject().Remove("default_domain_resolver")).AllowsDirectBackgroundProbes);

        // route auto_detect_interface / default_interface / default_mark
        Assert.False(MutateGeneratedJson(r => r["route"]!["auto_detect_interface"] = false).AllowsDirectBackgroundProbes);
        Assert.False(MutateGeneratedJson(r => r["route"]!["default_interface"] = "VPNRouter-TUN").AllowsDirectBackgroundProbes);
        Assert.False(MutateGeneratedJson(r => r["route"]!["default_mark"] = 1234).AllowsDirectBackgroundProbes);

        // inbound strict_route or non-TUN inbound
        Assert.False(MutateGeneratedJson(r => r["inbounds"]![0]!["strict_route"] = true).AllowsDirectBackgroundProbes);
        Assert.False(MutateGeneratedJson(r => r["inbounds"]![0]!["type"] = "mixed").AllowsDirectBackgroundProbes);

        // ipv6_only DNS strategy or fakeip
        Assert.False(MutateGeneratedJson(r => r["dns"]!["strategy"] = "ipv6_only").AllowsDirectBackgroundProbes);
        Assert.False(MutateGeneratedJson(r => r["dns"]!["fakeip"] = new JsonObject { ["enabled"] = true }).AllowsDirectBackgroundProbes);
    }

    [Fact]
    public void MutatedDnsAndRouteRulesThatCouldCaptureProbeTrafficFailClosed()
    {
        // Unscoped vpn-dns rule
        Assert.False(MutateGeneratedJson(r =>
            r["dns"]!["rules"]!.AsArray().Add(new JsonObject
            {
                ["action"] = "route",
                ["server"] = "vpn-dns",
            })).AllowsDirectBackgroundProbes);

        // Domain-scoped vpn-dns rule
        Assert.False(MutateGeneratedJson(r =>
            r["dns"]!["rules"]!.AsArray().Add(new JsonObject
            {
                ["domain_suffix"] = new JsonArray("gstatic.com"),
                ["action"] = "route",
                ["server"] = "vpn-dns",
            })).AllowsDirectBackgroundProbes);

        // Inverted process rule on vpn-dns
        Assert.False(MutateGeneratedJson(r =>
            r["dns"]!["rules"]!.AsArray().Add(new JsonObject
            {
                ["process_name"] = new JsonArray("Steam.exe"),
                ["invert"] = true,
                ["action"] = "route",
                ["server"] = "vpn-dns",
            })).AllowsDirectBackgroundProbes);

        // svchost.exe routed to vpn-dns inside configJson
        Assert.False(MutateGeneratedJson(r =>
            r["dns"]!["rules"]!.AsArray().Add(new JsonObject
            {
                ["process_name"] = new JsonArray("svchost.exe"),
                ["action"] = "route",
                ["server"] = "vpn-dns",
            })).AllowsDirectBackgroundProbes);

        // A-record DNS reject
        Assert.False(MutateGeneratedJson(r =>
            r["dns"]!["rules"]!.AsArray().Add(new JsonObject
            {
                ["query_type"] = new JsonArray("A"),
                ["action"] = "reject",
            })).AllowsDirectBackgroundProbes);

        // Unscoped proxy route rule
        Assert.False(MutateGeneratedJson(r =>
            r["route"]!["rules"]!.AsArray().Add(new JsonObject
            {
                ["action"] = "route",
                ["outbound"] = "proxy",
            })).AllowsDirectBackgroundProbes);

        // Unscoped UDP proxy rule (as in exclude/full mode with UDP sibling)
        Assert.False(MutateGeneratedJson(r =>
            r["route"]!["rules"]!.AsArray().Add(new JsonObject
            {
                ["network"] = "udp",
                ["action"] = "route",
                ["outbound"] = "proxy-udp",
            })).AllowsDirectBackgroundProbes);

        // Inverted process proxy rule
        Assert.False(MutateGeneratedJson(r =>
            r["route"]!["rules"]!.AsArray().Add(new JsonObject
            {
                ["process_name"] = new JsonArray("Steam.exe"),
                ["invert"] = true,
                ["action"] = "route",
                ["outbound"] = "proxy",
            })).AllowsDirectBackgroundProbes);

        // VPNRouter.App.exe routed to proxy inside configJson
        Assert.False(MutateGeneratedJson(r =>
            r["route"]!["rules"]!.AsArray().Add(new JsonObject
            {
                ["process_name"] = new JsonArray("VPNRouter.App.exe"),
                ["action"] = "route",
                ["outbound"] = "proxy",
            })).AllowsDirectBackgroundProbes);

        // Global QUIC reject without process_name
        Assert.False(MutateGeneratedJson(r =>
            r["route"]!["rules"]!.AsArray().Add(new JsonObject
            {
                ["network"] = "udp",
                ["port"] = new JsonArray(443),
                ["action"] = "reject",
            })).AllowsDirectBackgroundProbes);

        // Broad hijack-dns without protocol=dns
        Assert.False(MutateGeneratedJson(r =>
            r["route"]!["rules"]!.AsArray().Add(new JsonObject
            {
                ["action"] = "hijack-dns",
            })).AllowsDirectBackgroundProbes);
    }

    [Fact]
    public void SettingsChangesAfterAcceptedTunnelInfoCreationKeepLiveSnapshotAndGateViaLatestSettings()
    {
        // Case 1: Tunnel started in valid split/include, then user edits settings before Apply.
        var settings = BuildSplitIncludeSettings();
        var splitTunnel = GenerateTunnel(settings);
        Assert.True(splitTunnel.AllowsDirectBackgroundProbes);
        Assert.True(AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(settings));
        Assert.True(MainWindowViewModel.ProbeRoutePermitted(
            transitioning: false,
            externalTunnel: false,
            tunnelActive: true,
            settingsAllowDirect: AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(settings),
            activeMode: "split",
            tunnelAllowsDirect: splitTunnel.AllowsDirectBackgroundProbes));

        settings.App.StrictDns = true;
        Assert.True(splitTunnel.AllowsDirectBackgroundProbes);
        Assert.False(AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(settings));
        Assert.False(MainWindowViewModel.ProbeRoutePermitted(
            transitioning: false,
            externalTunnel: false,
            tunnelActive: true,
            settingsAllowDirect: AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(settings),
            activeMode: "split",
            tunnelAllowsDirect: splitTunnel.AllowsDirectBackgroundProbes));

        settings.App.StrictDns = false;
        settings.App.RoutingAppsMode = "exclude";
        Assert.True(splitTunnel.AllowsDirectBackgroundProbes);
        Assert.False(AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(settings));

        settings.App.RoutingAppsMode = "include";
        settings.App.DnsLeakLockdown = true;
        Assert.True(splitTunnel.AllowsDirectBackgroundProbes);
        Assert.False(AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(settings));

        settings.App.DnsLeakLockdown = false;
        settings.App.ConfigMode = "custom";
        Assert.True(splitTunnel.AllowsDirectBackgroundProbes);
        Assert.False(AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(settings));

        // Case 2: Tunnel started in exclude or StrictDns, then user switches settings to split/include before Apply.
        var excludeSettings = BuildSplitIncludeSettings();
        excludeSettings.App.RoutingAppsMode = "exclude";
        var excludeTunnel = GenerateTunnel(excludeSettings);
        Assert.False(excludeTunnel.AllowsDirectBackgroundProbes);

        excludeSettings.App.RoutingAppsMode = "include";
        Assert.True(AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(excludeSettings));
        Assert.False(excludeTunnel.AllowsDirectBackgroundProbes);
        Assert.False(MainWindowViewModel.ProbeRoutePermitted(
            transitioning: false,
            externalTunnel: false,
            tunnelActive: true,
            settingsAllowDirect: AcceptedTunnelInfo.SettingsAllowDirectBackgroundProbes(excludeSettings),
            activeMode: "split",
            tunnelAllowsDirect: excludeTunnel.AllowsDirectBackgroundProbes));
    }
}

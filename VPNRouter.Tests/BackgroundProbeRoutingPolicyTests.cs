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
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class ConfigGeneratorRemoteRuleSetGuardTests
{
    private static AppSettings BuildSettings(bool blockAds, bool bypassRu, List<CustomRule>? customRules = null)
    {
        var s = new AppSettings();
        s.App.RoutingMode = "full";
        s.App.BlockAds = blockAds;
        s.App.BypassRussianTraffic = bypassRu;
        s.App.CustomRules = customRules ?? new List<CustomRule>();
        var server = new VlessServerEntry
        {
            Server = "test.example.com", Port = 443,
            Uuid = "00000000-0000-0000-0000-000000000001",
            Flow = "xtls-rprx-vision", Security = "reality",
        };
        server.Reality.Enabled = true;
        server.Reality.ServerName = "google.com";
        server.Reality.PublicKey = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
        server.Reality.ShortId = "deadbeef";
        server.Reality.Fingerprint = "chrome";
        s.Vless.Servers = new List<VlessServerEntry> { server };
        return s;
    }

    private static Profile BuildProfile() =>
        new() { Name = "TestProfile", Processes = new List<ProcessRule>() };

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Generate_ToggleMatrix_NoRemoteRuleSets(bool blockAds, bool bypassRu)
    {
        var settings = BuildSettings(blockAds, bypassRu);
        RuleSetSamples.WithBuiltInGeoFiles(() =>
        {
            var path = Path.Combine(AppPaths.CacheDir, "adblock_reject.srs");
            Directory.CreateDirectory(AppPaths.CacheDir);
            File.WriteAllBytes(path, RuleSetSamples.KeywordRule());
            var stale = DateTime.UtcNow.AddDays(-30);
            File.SetLastWriteTimeUtc(path, stale);
            File.SetLastWriteTimeUtc(AppPaths.GeoIpRuPath, stale);
            File.SetLastWriteTimeUtc(AppPaths.GeoSiteRuPath, stale);

            string Resolve(string _, string filename)
            {
                Assert.Equal("adblock_reject.srs", filename);
                return path;
            }

            var config = ConfigGenerator.Generate(BuildProfile(), ["Discord.exe"], settings, null, null, Resolve,
                onMissingRuleSet: ConfigGenerator.RejectMissingRuleSet, checkGeoContents: RuleSetSamples.CheckFixtureContentsAsync);
            var entries = config.Route.RuleSet ?? [];
            Assert.All(entries, entry => Assert.Equal("local", entry.Type));
            const string adTag = "vpnrouter-adblock";
            Assert.Equal(blockAds, entries.Any(entry => entry.Tag == adTag && entry.Path == path));
            Assert.Equal(blockAds, config.Route.Rules.Any(r => r.Action == "reject" && r.RuleSet?.Contains(adTag) == true));
            Assert.Equal(blockAds, config.Dns.Rules.Any(r => r.Action == "reject" && r.RuleSet?.Contains(adTag) == true));
            Assert.Equal(bypassRu, entries.Any(entry => entry.Tag == "vpnrouter-geoip-ru"));
            Assert.Equal(bypassRu, entries.Any(entry => entry.Tag == "vpnrouter-geosite-ru"));
        });
    }

    [Theory]
    [InlineData("geosite", "block", true)]
    [InlineData("geosite", "block", false)]
    [InlineData("geoip", "block", true)]
    [InlineData("geoip", "block", false)]
    [InlineData("geosite", "proxy", true)]
    [InlineData("geosite", "proxy", false)]
    [InlineData("geoip", "proxy", true)]
    [InlineData("geoip", "proxy", false)]
    public void Generate_RequiresEveryProtectiveSet(string type, string action, bool firstAvailable)
    {
        var settings = BuildSettings(false, false,
            [new CustomRule { Type = type, Action = action, Value = "first, second" }]);
        string? Resolve(string url, string file) => firstAvailable && file == $"user-{type}-first.srs" ? file : null;

        var error = Assert.Throws<InvalidOperationException>(() =>
            ConfigGenerator.Generate(BuildProfile(), [], settings, null, null, Resolve));

        Assert.Contains(firstAvailable ? $"user-{type}-second" : $"user-{type}-first", error.Message);
    }
}

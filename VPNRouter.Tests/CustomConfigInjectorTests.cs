using System.Text.Json;
using System.Text.Json.Nodes;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public class CustomConfigInjectorTests
{
    private static AppSettings CreateSettings() => new()
    {
        App = new AppConfig { BypassRussianTraffic = false },
        SingBox = new SingBoxSettings { ClashApi = "127.0.0.1:9090" }
    };

    private const string LegacyConfig = """
    {
      "dns": {
        "servers": [
          {"tag": "remote", "address": "tls://1.1.1.1", "detour": "proxy"},
          {"tag": "local",  "address": "223.5.5.5",     "detour": "direct"}
        ],
        "rules": [
          {"outbound": "any", "server": "local"}
        ],
        "final": "remote"
      },
      "outbounds": [
        {"type": "selector", "tag": "proxy", "outbounds": ["vless-reality","tuic-v5"]},
        {"type": "vless",    "tag": "vless-reality", "server": "1.2.3.4", "server_port": 443, "uuid": "test"},
        {"type": "tuic",     "tag": "tuic-v5",       "server": "1.2.3.4", "server_port": 8443, "uuid": "test"},
        {"type": "direct",   "tag": "direct"},
        {"type": "block",    "tag": "block"},
        {"type": "dns",      "tag": "dns-out"}
      ],
      "route": {
        "rules": [
          {"protocol": "dns", "outbound": "dns-out"},
          {"ip_is_private": true, "outbound": "direct"},
          {"clash_mode": "direct", "outbound": "direct"},
          {"clash_mode": "global", "outbound": "proxy"}
        ],
        "final": "proxy"
      }
    }
    """;

    private const string ActionConfig = """
    {
      "dns": {
        "servers": [
          {"tag": "vpn-dns", "type": "https", "server": "1.1.1.1", "detour": "proxy"},
          {"tag": "local-dns", "type": "local"}
        ],
        "rules": []
      },
      "outbounds": [
        {"type": "vless", "tag": "proxy", "server": "1.2.3.4", "server_port": 443, "uuid": "test"},
        {"type": "direct", "tag": "direct"}
      ],
      "route": {
        "rules": [
          {"action": "sniff", "timeout": "300ms"},
          {"protocol": "dns", "action": "hijack-dns"},
          {"ip_is_private": true, "action": "route", "outbound": "direct"}
        ],
        "final": "direct"
      }
    }
    """;

    [Fact]
    public void Validate_InvalidJson_Fails()
    {
        var (isValid, errors) = CustomConfigInjector.Validate("{bad json");
        Assert.False(isValid);
        Assert.Contains(errors, e => e.Contains("Invalid JSON"));
    }

    private const string CheckableConfig = """
    {
      "dns": {
        "servers": [
          {"tag": "remote", "address": "tls://1.1.1.1", "detour": "proxy"},
          {"tag": "local", "address": "223.5.5.5", "detour": "direct"}
        ],
        "rules": [],
        "final": "remote",
        "strategy": "prefer_ipv4"
      },
      "inbounds": [{
        "type": "tun", "auto_route": true, "strict_route": true,
        "address": ["172.19.0.1/30"]
      }],
      "outbounds": [
        {"tag": "proxy", "type": "selector", "outbounds": ["vless-reality", "tuic-v5"]},
        {"tag": "vless-reality", "type": "vless", "server": "1.2.3.4", "server_port": 443,
         "uuid": "c947ffd3-d5eb-4888-a54e-ba8fa05ff667", "flow": "xtls-rprx-vision",
         "tls": {"enabled": true, "server_name": "yahoo.com", "utls": {"enabled": true, "fingerprint": "chrome"},
                 "reality": {"enabled": true, "public_key": "hAk-08Tup5L1rQXLL7JwMCGYAM3tytE4S_3iOWD4lmE", "short_id": "0123456789abcdef"}}},
        {"tag": "tuic-v5", "type": "tuic", "server": "1.2.3.4", "server_port": 443,
         "uuid": "c947ffd3-d5eb-4888-a54e-ba8fa05ff667", "password": "testpass",
         "tls": {"enabled": true, "server_name": "yahoo.com"}},
        {"tag": "direct", "type": "direct"},
        {"tag": "dns-out", "type": "dns"}
      ],
      "route": {
        "rules": [
          {"protocol": "dns", "outbound": "dns-out"},
          {"ip_is_private": true, "outbound": "direct"}
        ],
        "final": "proxy",
        "auto_detect_interface": true
      }
    }
    """;

    private static AppSettings CreateSettings(bool forceIpv4Only, bool ipv6Enabled)
    {
        var s = CreateSettings();
        s.App.ForceIpv4Only = forceIpv4Only;
        s.Tun.Ipv6Enabled = ipv6Enabled;
        return s;
    }

    [Fact]
    public void Inject_ExcludeMode_Split_ListedAppDirect_FinalProxy()
    {
        var settings = CreateSettings();
        settings.App.RoutingAppsMode = "exclude";
        settings.App.RoutingAppsExclude = new List<string> { "Steam.exe" };

        var result = CustomConfigInjector.Inject(ActionConfig, new[] { "Discord.exe" }, settings);
        var json = (JsonNode.Parse(result) as JsonObject)!;
        var rules = StjNodeHelpers.SelectToken(json, "route.rules") as JsonArray;

        var procRule = rules!.FirstOrDefault(r => r!["process_name"] != null) as JsonObject;
        Assert.NotNull(procRule);
        Assert.Equal("direct", procRule!["outbound"]?.ToString());
        var names = (procRule["process_name"] as JsonArray)!.Select(t => t!.ToString()).ToList();
        Assert.Contains("Steam.exe", names);
        Assert.DoesNotContain("Discord.exe", names);

        Assert.Equal("proxy", StjNodeHelpers.SelectToken(json, "route.final")?.ToString());

        var dnsRule = (StjNodeHelpers.SelectToken(json, "dns.rules") as JsonArray)!
            .FirstOrDefault(r => r!["process_name"] != null) as JsonObject;
        Assert.NotNull(dnsRule);
        Assert.Equal("local-dns", dnsRule!["server"]?.ToString());

        Assert.Equal("vpn-dns", StjNodeHelpers.SelectToken(json, "dns.final")?.ToString());
    }

    private const string NoProxyDnsConfig = """
    {
      "dns": {
        "servers": [ {"tag": "local", "address": "223.5.5.5", "detour": "direct"} ],
        "rules": []
      },
      "outbounds": [
        {"type": "vless", "tag": "proxy", "server": "1.2.3.4", "server_port": 443, "uuid": "test"},
        {"type": "direct", "tag": "direct"}
      ],
      "route": { "rules": [], "final": "direct" }
    }
    """;

    [Fact]
    public void Inject_IncludeSplit_NoProxyDns_PerAppDnsRuleResolvesThroughProxy()
    {
        var settings = CreateSettings();
        settings.App.RoutingMode = "split";
        settings.App.RoutingAppsMode = "include";
        settings.App.RoutingAppsInclude = new List<string> { "Discord.exe" };

        var result = CustomConfigInjector.Inject(NoProxyDnsConfig, new[] { "Discord.exe" }, settings);
        var json = (JsonNode.Parse(result) as JsonObject)!;

        var rules = StjNodeHelpers.SelectToken(json, "dns.rules") as JsonArray;
        Assert.NotNull(rules);
        var appRule = rules!.OfType<JsonObject>().FirstOrDefault(r => r["process_name"] != null);
        Assert.NotNull(appRule);
        var ruleServerTag = appRule!["server"]?.ToString();
        Assert.False(string.IsNullOrEmpty(ruleServerTag));

        var servers = StjNodeHelpers.SelectToken(json, "dns.servers") as JsonArray;
        var ruleServer = servers!.OfType<JsonObject>().FirstOrDefault(s => s["tag"]?.ToString() == ruleServerTag);
        Assert.NotNull(ruleServer);
        Assert.Equal("proxy", ruleServer!["detour"]?.ToString());
    }

    private const string ReservedTagLocalDetourConfig = """
    {
      "dns": {
        "servers": [ {"tag": "vpnrouter-vpn-dns", "detour": "direct"} ],
        "rules": []
      },
      "outbounds": [
        {"type": "vless", "tag": "proxy", "server": "1.2.3.4", "server_port": 443, "uuid": "test"},
        {"type": "direct", "tag": "direct"}
      ],
      "route": { "rules": [], "final": "direct" }
    }
    """;

    [Fact]
    public void Inject_ReservedDnsTag_LocalDetour_FullTunnel_CoercedToProxy_NoLeak()
    {
        var settings = CreateSettings();
        settings.App.RoutingMode = "full";

        var result = CustomConfigInjector.Inject(ReservedTagLocalDetourConfig, Array.Empty<string>(), settings);
        var json = (JsonNode.Parse(result) as JsonObject)!;

        Assert.Equal("proxy", StjNodeHelpers.SelectToken(json, "route.final")?.ToString());

        var dnsFinal = StjNodeHelpers.SelectToken(json, "dns.final")?.ToString();
        Assert.False(string.IsNullOrEmpty(dnsFinal));
        var servers = StjNodeHelpers.SelectToken(json, "dns.servers") as JsonArray;
        var finalServer = servers!.OfType<JsonObject>()
            .FirstOrDefault(s => s["tag"]?.ToString() == dnsFinal);
        Assert.NotNull(finalServer);
        Assert.Equal("proxy", finalServer!["detour"]?.ToString());

        var reserved = servers!.OfType<JsonObject>()
            .FirstOrDefault(s => s["tag"]?.ToString() == "vpnrouter-vpn-dns");
        Assert.NotNull(reserved);
        Assert.Equal("proxy", reserved!["detour"]?.ToString());
        Assert.Equal("https", reserved["type"]?.ToString());

        var singBoxPath = @"C:\ProgramData\VPNRouter\bin\sing-box.exe";
        if (!File.Exists(singBoxPath)) return;
        var tempPath = Path.Combine(Path.GetTempPath(), $"vpnrouter-h1-reserved-{Guid.NewGuid()}.json");
        try
        {
            File.WriteAllText(tempPath, result);
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = singBoxPath, Arguments = $"check -c \"{tempPath}\"",
                RedirectStandardOutput = true, RedirectStandardError = true,
                UseShellExecute = false, CreateNoWindow = true
            };
            using var proc = System.Diagnostics.Process.Start(psi)!;
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(10000);
            Assert.True(proc.ExitCode == 0,
                $"sing-box check failed for coerced reserved-tag DNS (exit {proc.ExitCode}):\n{stderr}\n\nConfig:\n{result}");
        }
        finally { if (File.Exists(tempPath)) File.Delete(tempPath); }
    }

    private const string NoDnsSectionConfig = """
    {
      "outbounds": [
        {"type": "vless", "tag": "proxy", "server": "1.2.3.4", "server_port": 443, "uuid": "test"},
        {"type": "direct", "tag": "direct"}
      ],
      "route": { "rules": [], "final": "direct" }
    }
    """;

    [Theory]
    [InlineData("full", "include")]
    [InlineData("split", "exclude")]
    public void Inject_NoDnsSection_FullOrExclude_SynthesizesRemoteDns_NoLeak(string routingMode, string appsMode)
    {
        var settings = CreateSettings();
        settings.App.RoutingMode = routingMode;
        settings.App.RoutingAppsMode = appsMode;
        if (appsMode == "exclude")
            settings.App.RoutingAppsExclude = new List<string> { "Steam.exe" };

        var result = CustomConfigInjector.Inject(NoDnsSectionConfig, new[] { "Discord.exe" }, settings);
        var json = (JsonNode.Parse(result) as JsonObject)!;

        Assert.Equal("proxy", StjNodeHelpers.SelectToken(json, "route.final")?.ToString());

        var servers = StjNodeHelpers.SelectToken(json, "dns.servers") as JsonArray;
        Assert.NotNull(servers);
        Assert.NotEmpty(servers!);

        var dnsFinal = StjNodeHelpers.SelectToken(json, "dns.final")?.ToString();
        Assert.False(string.IsNullOrEmpty(dnsFinal));
        var finalServer = servers!.OfType<JsonObject>()
            .FirstOrDefault(s => s["tag"]?.ToString() == dnsFinal);
        Assert.NotNull(finalServer);
        Assert.Equal("proxy", finalServer!["detour"]?.ToString());

        var singBoxPath = @"C:\ProgramData\VPNRouter\bin\sing-box.exe";
        if (!File.Exists(singBoxPath)) return;
        var tempPath = Path.Combine(Path.GetTempPath(), $"vpnrouter-nodns-{routingMode}-{appsMode}-{Guid.NewGuid()}.json");
        try
        {
            File.WriteAllText(tempPath, result);
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = singBoxPath, Arguments = $"check -c \"{tempPath}\"",
                RedirectStandardOutput = true, RedirectStandardError = true,
                UseShellExecute = false, CreateNoWindow = true
            };
            using var proc = System.Diagnostics.Process.Start(psi)!;
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(10000);
            Assert.True(proc.ExitCode == 0,
                $"sing-box check failed for synthesized DNS ({routingMode}/{appsMode}, exit {proc.ExitCode}):\n{stderr}\n\nConfig:\n{result}");
        }
        finally { if (File.Exists(tempPath)) File.Delete(tempPath); }
    }

    private const string CustomNamedDirectDnsConfig = """
    {
      "dns": {
        "servers": [ {"tag": "mydns", "address": "9.9.9.9", "detour": "myedge"} ],
        "rules": []
      },
      "outbounds": [
        {"type": "vless", "tag": "proxy", "server": "1.2.3.4", "server_port": 443, "uuid": "test"},
        {"type": "direct", "tag": "myedge"},
        {"type": "direct", "tag": "direct"}
      ],
      "route": { "rules": [], "final": "direct" }
    }
    """;

    [Theory]
    [InlineData("full", "include")]
    [InlineData("split", "exclude")]
    public void Inject_CustomNamedDirectDnsDetour_FullOrExclude_NoLeak(string routingMode, string appsMode)
    {
        var settings = CreateSettings();
        settings.App.RoutingMode = routingMode;
        settings.App.RoutingAppsMode = appsMode;
        if (appsMode == "exclude")
            settings.App.RoutingAppsExclude = new List<string> { "Steam.exe" };

        var result = CustomConfigInjector.Inject(CustomNamedDirectDnsConfig, new[] { "Discord.exe" }, settings);
        var json = (JsonNode.Parse(result) as JsonObject)!;

        Assert.Equal("proxy", StjNodeHelpers.SelectToken(json, "route.final")?.ToString());

        var dnsFinal = StjNodeHelpers.SelectToken(json, "dns.final")?.ToString();
        Assert.False(string.IsNullOrEmpty(dnsFinal));
        var servers = StjNodeHelpers.SelectToken(json, "dns.servers") as JsonArray;
        var finalServer = servers!.OfType<JsonObject>().FirstOrDefault(s => s["tag"]?.ToString() == dnsFinal);
        Assert.NotNull(finalServer);
        Assert.Equal("proxy", finalServer!["detour"]?.ToString());

        AssertSingBoxCheckPasses(result, $"customdirect-{routingMode}-{appsMode}");
    }

    private static void AssertSingBoxCheckPasses(string configJson, string label)
    {
        var singBoxPath = @"C:\ProgramData\VPNRouter\bin\sing-box.exe";
        if (!File.Exists(singBoxPath)) return;
        var tempPath = Path.Combine(Path.GetTempPath(), $"vpnrouter-{label}-{Guid.NewGuid()}.json");
        try
        {
            File.WriteAllText(tempPath, configJson);
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = singBoxPath, Arguments = $"check -c \"{tempPath}\"",
                RedirectStandardOutput = true, RedirectStandardError = true,
                UseShellExecute = false, CreateNoWindow = true
            };
            using var proc = System.Diagnostics.Process.Start(psi)!;
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(10000);
            Assert.True(proc.ExitCode == 0,
                $"sing-box check failed ({label}, exit {proc.ExitCode}):\n{stderr}\n\nConfig:\n{configJson}");
        }
        finally { if (File.Exists(tempPath)) File.Delete(tempPath); }
    }

    [Fact]
    public void Inject_FullTunnel_OverridesUserFinalDirect_Selector()
    {
        var leaky = LegacyConfig.Replace("\"final\": \"proxy\"", "\"final\": \"direct\"");
        var settings = CreateSettings();
        settings.App.RoutingMode = "full";

        var result = CustomConfigInjector.Inject(leaky, Array.Empty<string>(), settings);
        var json = (JsonNode.Parse(result) as JsonObject)!;

        Assert.Equal("proxy", StjNodeHelpers.SelectToken(json, "route.final")?.ToString());
    }

    [Theory]
    [InlineData("exclude", "split")]
    [InlineData("include", "split")]
    [InlineData("include", "full")]
    public void Inject_ModePolicies_PassSingBoxCheck(string appsMode, string routingMode)
    {
        var singBoxPath = @"C:\ProgramData\VPNRouter\bin\sing-box.exe";
        if (!File.Exists(singBoxPath))
            return;

        var settings = CreateSettings();
        settings.App.RoutingAppsMode = appsMode;
        settings.App.RoutingMode = routingMode;
        if (appsMode == "exclude")
            settings.App.RoutingAppsExclude = new List<string> { "Steam.exe" };
        else
            settings.App.RoutingAppsInclude = new List<string> { "Firefox.exe" };

        var result = CustomConfigInjector.Inject(CheckableConfig, new[] { "chrome.exe" }, settings);

        var tempPath = Path.Combine(Path.GetTempPath(), $"vpnrouter-mode-{appsMode}-{routingMode}-{Guid.NewGuid()}.json");
        try
        {
            File.WriteAllText(tempPath, result);
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = singBoxPath,
                Arguments = $"check -c \"{tempPath}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = System.Diagnostics.Process.Start(psi)!;
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(10000);
            Assert.True(proc.ExitCode == 0,
                $"sing-box check failed for {appsMode}/{routingMode} (exit {proc.ExitCode}):\n{stderr}\n\nConfig:\n{result}");
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    [Fact]
    public void Inject_MissingDnsHijackRule_InjectsHijackDnsAfterSniff()
    {
        var configJson = """
        {
          "outbounds": [
            { "type": "vless", "tag": "proxy" }
          ],
          "route": {
            "rules": [
              { "action": "sniff" },
              { "ip_is_private": true, "outbound": "direct" }
            ]
          }
        }
        """;

        var settings = CreateSettings();
        var result = CustomConfigInjector.Inject(configJson, Array.Empty<string>(), settings);
        var doc = JsonDocument.Parse(result);
        var rules = doc.RootElement.GetProperty("route").GetProperty("rules").EnumerateArray().ToList();

        var hijackRule = rules.FirstOrDefault(r =>
            r.TryGetProperty("action", out var a) && a.GetString() == "hijack-dns");

        Assert.True(hijackRule.ValueKind != JsonValueKind.Undefined, "hijack-dns rule must be injected");
        Assert.Equal("dns", hijackRule.GetProperty("protocol").GetString());

        var sniffIdx = rules.FindIndex(r => r.TryGetProperty("action", out var a) && a.GetString() == "sniff");
        var hijackIdx = rules.FindIndex(r => r.TryGetProperty("action", out var a) && a.GetString() == "hijack-dns");
        Assert.True(hijackIdx > sniffIdx, "hijack-dns must be placed after sniff");
    }

    [Fact]
    public void Inject_FullTunnel_SanitizesUserDirectRules_PreventingBypass()
    {
        var configJson = """
        {
          "outbounds": [
            { "type": "vless", "tag": "proxy" },
            { "type": "direct", "tag": "direct" }
          ],
          "route": {
            "rules": [
              { "action": "sniff" },
              { "ip_is_private": true, "outbound": "direct" },
              { "domain_suffix": ["leaked.com"], "outbound": "direct" }
            ],
            "final": "direct"
          }
        }
        """;

        var settings = CreateSettings();
        settings.App.RoutingMode = "full";

        var result = CustomConfigInjector.Inject(configJson, Array.Empty<string>(), settings);
        var doc = JsonDocument.Parse(result);
        var route = doc.RootElement.GetProperty("route");

        Assert.Equal("proxy", route.GetProperty("final").GetString());

        var rules = route.GetProperty("rules").EnumerateArray().ToList();

        Assert.Contains(rules, r => r.TryGetProperty("ip_is_private", out var p) && p.GetBoolean());

        var leakedRule = rules.FirstOrDefault(r =>
            r.TryGetProperty("domain_suffix", out var d) && d.EnumerateArray().Any(s => s.GetString() == "leaked.com"));
        Assert.True(leakedRule.ValueKind == JsonValueKind.Undefined, "User direct rule must be sanitized in full tunnel");
    }
}

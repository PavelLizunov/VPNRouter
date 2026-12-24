#nullable enable

using System.Text.Json;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Xunit;
using CoreStrings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Tests;

public class ConfigGeneratorAutoSelectHealthFilterTests : IDisposable
{
    private readonly string _prevDataDir;
    private readonly string _tempDir;

    public ConfigGeneratorAutoSelectHealthFilterTests()
    {
        _prevDataDir = AppPaths.DataDir;
        _tempDir = Path.Combine(Path.GetTempPath(), $"vpnrouter-asf-{Guid.NewGuid():N}");
        AppPaths.OverrideDataDir(_tempDir);
        ServerHealthStore.ResetForTests();
    }

    public void Dispose()
    {
        ServerHealthStore.ResetForTests();
        AppPaths.OverrideDataDir(_prevDataDir);
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private static VlessServerEntry Vless(string name, string server) => new()
    {
        Name = name,
        Server = server,
        Port = 443,
        Uuid = "11111111-2222-3333-4444-555555555555",
        Flow = "xtls-rprx-vision",
        Security = "reality",
        Reality = new VlessRealityConfig
        {
            Enabled = true,
            ServerName = "www.cloudflare.com",
            Fingerprint = "chrome",
            PublicKey = "gDawCMB0X6iGXZkG8nZIFW5TaaW29x0DMzWijN-gc2A",
            ShortId = "d86e92a0c6dd2271",
        },
    };

    private static AppSettings Settings(bool autoSelect, params VlessServerEntry[] servers) => new()
    {
        App = new AppConfig { LogLevel = "info", ConfigMode = "generated", RoutingMode = "full" },
        Tun = new TunSettings(),
        Dns = new DnsSettings { VpnDns = "https://1.1.1.1/dns-query" },
        SingBox = new SingBoxSettings(),
        Vless = new VlessConfig
        {
            ActiveServer = servers.Length > 0 ? servers[0].Name : "",
            AutoSelectBestServer = autoSelect,
            Servers = new List<VlessServerEntry>(servers),
        },
    };

    private static Profile FullProfile() => new()
    {
        Name = "FullTunnel",
        DnsMode = "vpn_only",
        Processes = new(),
    };

    private static List<string>? UrltestMembers(SingBoxConfig config)
    {
        var json = JsonSerializer.Serialize(config, VPNRouter.Core.Json.AppJsonContext.Default.SingBoxConfig);
        using var doc = JsonDocument.Parse(json);
        foreach (var ob in doc.RootElement.GetProperty("outbounds").EnumerateArray())
        {
            if (ob.GetProperty("type").GetString() == "urltest")
            {
                var list = new List<string>();
                foreach (var m in ob.GetProperty("outbounds").EnumerateArray())
                    list.Add(m.GetString() ?? "");
                return list;
            }
        }
        return null;
    }

    [Fact]
    public void ManualSelection_IsNeverOverriddenByVerdict()
    {
        var a = Vless("srv-a", "10.0.0.1");
        ServerHealthStore.Record(a, ServerHealthVerdict.ProtocolHandshakeBlockedLikely);

        var config = ConfigGenerator.Generate(FullProfile(), new[] { "x.exe" }, Settings(autoSelect: false, a));
        var json = JsonSerializer.Serialize(config, VPNRouter.Core.Json.AppJsonContext.Default.SingBoxConfig);

        Assert.Contains("\"10.0.0.1\"", json);
        Assert.Null(UrltestMembers(config));
    }
}

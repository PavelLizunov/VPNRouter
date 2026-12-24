using System.IO;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public class SettingsValidatorTests
{
    [Fact]
    public void HappyPath_FreshDefaults_ValidatesOk()
    {
        var s = NewValid();

        var result = SettingsValidator.Validate(s);

        Assert.True(result.IsValid, "fresh defaults should validate");
        Assert.Empty(result.Reasons);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Load_RoutesInvalidConfig_ToBackupAndDefaults_AndPopulatesNotice()
    {
        SettingsLoader.ConsumeRecoveryNotice();

        var dir = Path.Combine(Path.GetTempPath(), "vpnrouter-validator-pin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var configPath = Path.Combine(dir, "config.yaml");

        try
        {
            File.WriteAllText(configPath,
                "schema_version: 2\n" +
                "app:\n" +
                "  config_mode: nonsense\n" +
                "vless: {}\n" +
                "tun:\n" +
                "  mtu: 9000\n" +
                "monitoring:\n" +
                "  health_check_interval: 30\n" +
                "  process_scan_interval: 60\n");

            var loaded = SettingsLoader.Load(configPath);

            Assert.Equal("generated", loaded.App.ConfigMode);

            var siblings = Directory.GetFiles(dir, "config.yaml.invalid-*");
            Assert.Single(siblings);

            Assert.NotNull(SettingsLoader.LastRecoveryNotice);
            var consumed = SettingsLoader.ConsumeRecoveryNotice();
            Assert.NotNull(consumed);
            Assert.Contains("config_mode", consumed!);
            Assert.Null(SettingsLoader.LastRecoveryNotice);

            var reloaded = SettingsLoader.Load(configPath);
            Assert.Equal("generated", reloaded.App.ConfigMode);
            SettingsLoader.ConsumeRecoveryNotice();
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    private static AppSettings NewValid()
    {
        return new AppSettings
        {
            App = new AppConfig
            {
                ConfigMode = "generated",
                RoutingMode = "split",
                Theme = "light",
                TgProxyPort = 1443,
                LogLevel = "info",
            },
            Vless = new VlessConfig
            {
                Port = 443,
                Servers = new List<VlessServerEntry>(),
            },
            Tun = new TunSettings
            {
                Mtu = TunSettings.DefaultMtu,
                InterfaceName = "VPNRouter-TUN",
                Ipv4Address = "172.19.0.1/30",
            },
            Dns = new DnsSettings
            {
                Strategy = "ipv4_only",
            },
            SingBox = new SingBoxSettings(),
            Monitoring = new MonitoringSettings
            {
                HealthCheckInterval = 30,
                ProcessScanInterval = 60,
                MaxRestartAttempts = 5,
            },
            Update = new UpdateSettings
            {
                Channel = "stable",
            },
            ProfileSources = new List<ProfileSource>(),
        };
    }
}

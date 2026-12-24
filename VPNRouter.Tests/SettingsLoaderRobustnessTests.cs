using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public class SettingsLoaderRobustnessTests : IDisposable
{
    private readonly string _tempDir;

    public SettingsLoaderRobustnessTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(),
            "VPNRouter.SR4." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private string PathFor(string filename) => Path.Combine(_tempDir, filename);

    private static void AssertSane(AppSettings s)
    {
        Assert.NotNull(s);
        Assert.NotNull(s.App);
        Assert.NotNull(s.Vless);
        Assert.NotNull(s.Tun);
        Assert.NotNull(s.Dns);
        Assert.NotNull(s.SingBox);
        Assert.NotNull(s.Monitoring);
        Assert.NotNull(s.Update);
        Assert.NotNull(s.ProfileSources);
        Assert.NotNull(s.CustomApps);
        Assert.NotNull(s.CustomGroupApps);
        Assert.NotNull(s.CustomCategories);
        Assert.NotNull(s.ExcludedApps);
        Assert.NotNull(s.Vless.Reality);
        Assert.NotNull(s.Vless.Tls);
        Assert.NotNull(s.Vless.Transport);
        Assert.NotNull(s.Vless.Servers);
        Assert.NotNull(s.Vless.Transport.Headers);
        Assert.NotNull(s.Tun.RouteExcludeAddress);
        Assert.NotNull(s.App.CustomConfigs);
        Assert.NotNull(s.App.SubscriptionServers);
        Assert.NotNull(s.App.Subscriptions);
        Assert.NotNull(s.App.CustomDirectRules);
        Assert.NotNull(s.App.CustomRules);
        Assert.NotNull(s.App.UserFreeSources);
    }

    [Fact]
    public void Store_LoadAndRecover_KeepPrivateDetailsOutOfDiagnostics()
    {
        const string marker = "private-settings-fixture";
        var path = PathFor(marker + ".yaml");
        var store = RealSettingsStore.Instance;
        var settings = new AppSettings();
        settings.App.ConfigMode = "custom";
        settings.App.CustomConfigs.Add(new CustomConfigEntry { Name = marker, Path = PathFor(marker + ".json") });
        settings.App.Subscriptions.Add(new SubscriptionEntry { Name = marker, Url = $"https://{marker}.invalid/feed" });
        settings.App.ActiveSubscriptionServer = marker + "-subscription";
        settings.Vless.ActiveServer = marker + "-manual";
        settings.Vless.Servers.Add(new VlessServerEntry { Name = settings.Vless.ActiveServer, Server = marker + ".invalid" });

        var sink = new CapturingSink();
        using var logger = sink.CreateLogger();
        using var errors = new StringWriter();
        var oldLogger = Serilog.Log.Logger;
        var oldError = Console.Error;
        try
        {
            Serilog.Log.Logger = logger;
            Console.SetError(errors);
            store.Save(settings, path);
            var loaded = store.Load(path);

            Assert.Equal(settings.App.ActiveSubscriptionServer, loaded.App.ActiveSubscriptionServer);
            Assert.Equal(settings.Vless.ActiveServer, loaded.Vless.ActiveServer);
            Assert.Contains("config_mode=custom", errors.ToString());
            Assert.Contains("Warnings:", errors.ToString());

            settings.App.ConfigMode = marker + "-invalid";
            store.Save(settings, path);
            store.Load(path);
            Assert.Contains(path + ".invalid-", store.ConsumeRecoveryNotice());

            File.WriteAllText(path, "app: [" + marker);
            store.Load(path);
            Assert.Contains(path + ".unloadable-", store.ConsumeRecoveryNotice());

            Assert.Contains("Settings rejected", errors.ToString());
            Assert.Contains("Settings parse failed", errors.ToString());
            Assert.DoesNotContain(marker, errors.ToString());
            sink.AssertExcludes(marker);
        }
        finally
        {
            Console.SetError(oldError);
            Serilog.Log.Logger = oldLogger;
            store.ConsumeRecoveryNotice();
        }
    }

    [Fact]
    public void Load_MalformedYaml_ReturnsDefaults_BackupsCorruptFile()
    {
        var path = PathFor("malformed.yaml");
        File.WriteAllText(path,
            "app:\n" +
            "  routing_mode: split\n" +
            "    bad: indentation\n" +
            "vless:\n" +
            "  servers: [unterminated\n");

        var s = SettingsLoader.Load(path);

        AssertSane(s);
        Assert.False(File.Exists(path),
            "Unloadable file should be renamed to .unloadable-{ts}");
        var backups = Directory.GetFiles(_tempDir, "malformed.yaml.unloadable-*");
        Assert.Single(backups);
    }

    [Fact]
    public void Load_FileLocked_ReturnsDefaults_OriginalUntouched()
    {
        var path = PathFor("locked.yaml");
        File.WriteAllText(path, "app:\n  theme: dark\n");

        using (var holder = new FileStream(path, FileMode.Open,
                   FileAccess.Read, FileShare.None))
        {
            var s = SettingsLoader.Load(path);

            AssertSane(s);
            Assert.True(File.Exists(path));
            var backups = Directory.GetFiles(_tempDir, "locked.yaml.unloadable-*");
            Assert.Empty(backups);
            Assert.Equal("system", s.App.Theme);
            GC.KeepAlive(holder);
        }
    }

    [Fact]
    public void Load_UnknownFutureFields_AreIgnored_KnownFieldsPreserved()
    {
        var path = PathFor("future.yaml");
        File.WriteAllText(path,
            "schema_version: 2\n" +
            "future_field_we_have_not_invented_yet: 42\n" +
            "app:\n" +
            "  theme: dark\n" +
            "  some_field_from_v2_99: enabled\n");

        var s = SettingsLoader.Load(path);

        AssertSane(s);
        Assert.Equal("dark", s.App.Theme);
        Assert.True(File.Exists(path));
        var backups = Directory.GetFiles(_tempDir, "future.yaml.unloadable-*");
        Assert.Empty(backups);
    }

    [Fact]
    public void Load_TriggersSchemaMigration_FromV1ToCurrent()
    {
        var path = PathFor("legacy.yaml");
        File.WriteAllText(path,
            "schema_version: 1\n" +
            "app:\n" +
            "  custom_direct_rules:\n" +
            "    - type: ip_cidr\n" +
            "      value: 10.0.0.0/8\n" +
            "      comment: LAN\n" +
            "      enabled: true\n");

        var s = SettingsLoader.Load(path);

        AssertSane(s);
        Assert.Equal(AppSettings.CurrentSchemaVersion, s.SchemaVersion);
        Assert.Single(s.App.CustomRules);
        Assert.Equal("direct", s.App.CustomRules[0].Action);
        Assert.Equal("ip_cidr", s.App.CustomRules[0].Type);
        Assert.Equal("LAN", s.App.CustomRules[0].Comment);
    }
}

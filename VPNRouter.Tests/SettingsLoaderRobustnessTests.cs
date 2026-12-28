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
    public void StartupRead_RejectsStaleTextAndNeverRepairsTheFile()
    {
        var path = PathFor("startup.yaml");
        var settings = new AppSettings();
        settings.App.Language = "en";
        SettingsLoader.Save(settings, path);
        var original = File.ReadAllText(path);
        var timestamp = File.GetLastWriteTimeUtc(path);
        var startup = SettingsLoader.ReadForStartup(path);
        Assert.NotNull(startup);
        Assert.Equal(original, File.ReadAllText(path));

        var replacement = original.Replace("language: en", "language: ru");
        Assert.NotEqual(original, replacement);
        File.WriteAllText(path, replacement);
        File.SetLastWriteTimeUtc(path, timestamp);
        Assert.Equal("ru", SettingsLoader.Load(path, startup).App.Language);

        const string invalid = "app: [";
        File.WriteAllText(path, invalid);
        Assert.Null(SettingsLoader.ReadForStartup(path));
        Assert.Equal(invalid, File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(_tempDir, "*.unloadable-*"));
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        var path = PathFor("missing.yaml");
        Assert.False(File.Exists(path));

        var s = SettingsLoader.Load(path);

        AssertSane(s);
        Assert.Equal(AppSettings.CurrentSchemaVersion, s.SchemaVersion);
        Assert.True(File.Exists(path),
            "Load() with missing file should write an example config side-effect.");
    }

    [Fact]
    public void Load_EmptyFile_ReturnsDefaults_NoBackup()
    {
        var path = PathFor("empty.yaml");
        File.WriteAllText(path, string.Empty);

        var s = SettingsLoader.Load(path);

        AssertSane(s);
        var unloadable = Directory.GetFiles(_tempDir, "*.unloadable-*");
        Assert.Empty(unloadable);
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
    public void Load_MissingTopLevelSection_FillsInDefaults()
    {
        var path = PathFor("partial.yaml");
        File.WriteAllText(path,
            "vless:\n" +
            "  server: example.com\n" +
            "  port: 443\n" +
            "  uuid: aaaa-bbbb-cccc-dddd\n");

        var s = SettingsLoader.Load(path);

        AssertSane(s);
        Assert.Equal("example.com", s.Vless.Server);
        Assert.Equal(443, s.Vless.Port);
        Assert.Equal("aaaa-bbbb-cccc-dddd", s.Vless.Uuid);
        Assert.Equal("split", s.App.RoutingMode);
        Assert.Equal("system", s.App.Theme);
    }

    [Fact]
    public void Load_PartialSubSection_PreservesOtherFields_FillsMissing()
    {
        var path = PathFor("partial-vless.yaml");
        File.WriteAllText(path,
            "vless:\n" +
            "  server: real.example.com\n" +
            "  reality: ~\n" +
            "  tls: ~\n" +
            "  transport: ~\n" +
            "  servers: ~\n");

        var s = SettingsLoader.Load(path);

        AssertSane(s);
        Assert.Equal("real.example.com", s.Vless.Server);
        Assert.NotNull(s.Vless.Reality);
        Assert.NotNull(s.Vless.Tls);
        Assert.NotNull(s.Vless.Transport);
        Assert.NotNull(s.Vless.Servers);
        Assert.Empty(s.Vless.Servers);
    }

    [Fact]
    public void Load_TypeCoercionFailure_ReturnsDefaults_BackupsFile()
    {
        var path = PathFor("typemismatch.yaml");
        File.WriteAllText(path,
            "app:\n" +
            "  tg_proxy_port: \"not-a-number\"\n" +
            "  tg_proxy_enabled: true\n");

        var s = SettingsLoader.Load(path);

        AssertSane(s);
        Assert.False(File.Exists(path));
        var backups = Directory.GetFiles(_tempDir, "typemismatch.yaml.unloadable-*");
        Assert.Single(backups);
        Assert.Equal(1443, s.App.TgProxyPort);
        Assert.False(s.App.TgProxyEnabled);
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
    public void Load_FileWithUtf8Bom_LoadsSuccessfully()
    {
        var path = PathFor("bom.yaml");
        var bytes = new List<byte> { 0xEF, 0xBB, 0xBF };
        bytes.AddRange(Encoding.UTF8.GetBytes(
            "app:\n  theme: dark\n  language: ru\n"));
        File.WriteAllBytes(path, bytes.ToArray());

        var s = SettingsLoader.Load(path);

        AssertSane(s);
        Assert.Equal("dark", s.App.Theme);
        Assert.Equal("ru", s.App.Language);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Load_NonMappingRoot_ReturnsDefaults_BackupsFile()
    {
        var path = PathFor("scalar-root.yaml");
        File.WriteAllText(path, "this is just a string");

        var s = SettingsLoader.Load(path);

        AssertSane(s);
        Assert.False(File.Exists(path));
        var backups = Directory.GetFiles(_tempDir, "scalar-root.yaml.unloadable-*");
        Assert.Single(backups);
    }

    [Fact]
    public void Load_NoRecognizedKeys_ReturnsDefaults_BackupsFile()
    {
        var path = PathFor("alien.yaml");
        File.WriteAllText(path,
            "completely:\n  unrelated:\n    config: file\n");

        var s = SettingsLoader.Load(path);

        AssertSane(s);
        Assert.False(File.Exists(path));
        var backups = Directory.GetFiles(_tempDir, "alien.yaml.unloadable-*");
        Assert.Single(backups);
    }

    [Fact]
    public void EnsureSane_IsIdempotent()
    {
        var s = new AppSettings();
        s.Vless.Servers.Add(new VlessServerEntry { Server = "a.example.com" });
        s.App.Subscriptions.Add(new SubscriptionEntry
        {
            Url = "https://example.com/sub",
            Servers = { new VlessServerEntry { Server = "b.example.com" } }
        });
        s.CustomGroupApps["Discord"] = new List<string> { "Discord.exe" };

        var firstPass = s.EnsureSane();
        var firstServersCount = firstPass.Vless.Servers.Count;
        var firstSubCount = firstPass.App.Subscriptions.Count;

        var secondPass = firstPass.EnsureSane();

        Assert.Same(firstPass, secondPass);
        Assert.Equal(firstServersCount, secondPass.Vless.Servers.Count);
        Assert.Equal(firstSubCount, secondPass.App.Subscriptions.Count);
        Assert.Equal("a.example.com", secondPass.Vless.Servers[0].Server);
        Assert.Equal("b.example.com",
            secondPass.App.Subscriptions[0].Servers[0].Server);
    }

    [Fact]
    public void EnsureSane_OnNullReceiver_ReturnsFreshDefaults()
    {
        AppSettings? nothing = null;
        var s = nothing.EnsureSane();
        AssertSane(s);
        Assert.Equal(AppSettings.CurrentSchemaVersion, s.SchemaVersion);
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

    [Fact]
    public void Load_PreV9IConfigWithoutExcludedApps_DefaultsToEmptyList()
    {
        var path = PathFor("legacy-no-excluded.yaml");
        File.WriteAllText(path,
            "schema_version: 2\n" +
            "app:\n" +
            "  routing_mode: split\n" +
            "  theme: dark\n");

        var s = SettingsLoader.Load(path);

        AssertSane(s);
        Assert.NotNull(s.ExcludedApps);
        Assert.Empty(s.ExcludedApps);
    }
}

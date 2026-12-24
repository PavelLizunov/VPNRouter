using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public class BratYamlReproTests : IDisposable
{
    private readonly string _tempDir;

    public BratYamlReproTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(),
            "VPNRouter.BratRepro." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private string TempYamlPath() => Path.Combine(_tempDir, "config.yaml");

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Iter2_AllSchemaVersions_BR4Fix_PreservesActiveServer(int schemaVersion)
    {
        var yaml = BratV232YamlFixture.Replace("schema_version: 4", $"schema_version: {schemaVersion}");

        var path = TempYamlPath();
        File.WriteAllText(path, yaml);

        var loaded = SettingsLoader.Load(path);

        Assert.Single(loaded.Vless.Servers);
        Assert.Equal("main-brat-manual", loaded.Vless.Servers[0].Name);
        Assert.Equal("main-brat-manual", loaded.Vless.ActiveServer);
    }

    private const string BratV232YamlFixture = @"schema_version: 4
app:
  config_mode: subscribe
  routing_mode: split
  routing_apps_mode: include
  routing_apps_include:
  - Discord.exe
  - chrome.exe
  subscriptions:
  - id: ninitux-id
    name: ninitux
    url: https://example.invalid/redacted-test-subscription
    enabled: true
    last_refreshed_at: '2026-05-19T20:42:23+03:00'
    last_server_count: 7
    servers:
    - name: de-01 443 main-brat
      server: 1.2.3.4
      port: 443
      uuid: aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee
      flow: xtls-rprx-vision
      security: reality
      reality:
        enabled: true
        public_key: pk1
        short_id: sid1
        server_name: yahoo.com
        fingerprint: chrome
    - name: is-01 443 main-brat
      server: 5.6.7.8
      port: 443
      uuid: ffffffff-1111-2222-3333-444444444444
      flow: xtls-rprx-vision
      security: reality
      reality:
        enabled: true
        public_key: pk2
        short_id: sid2
        server_name: yahoo.com
        fingerprint: chrome
  active_subscription_server: de-01 443 main-brat
  language: ru
  ui_mode: advanced
  theme: light
vless:
  server: ''
  port: 443
  uuid: ''
  flow: ''
  servers:
  - name: main-brat-manual
    server: 9.10.11.12
    port: 443
    uuid: 99999999-8888-7777-6666-555555555555
    flow: xtls-rprx-vision
    security: reality
    reality:
      enabled: true
      public_key: pk-manual
      short_id: sid-manual
      server_name: yahoo.com
      fingerprint: chrome
  active_server: main-brat-manual
";
}

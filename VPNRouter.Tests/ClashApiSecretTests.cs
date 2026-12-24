using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public sealed class ClashApiSecretTests
{
    [Fact]
    public void EnsureSane_generates_secret_when_empty_and_preserves_existing()
    {
        var fresh = new AppSettings().EnsureSane();
        Assert.False(string.IsNullOrEmpty(fresh.SingBox.ClashApiSecret));
        Assert.Equal(32, fresh.SingBox.ClashApiSecret.Length);
        Assert.True(fresh.SingBox.ClashApiSecret.All(Uri.IsHexDigit));

        var pinned = new AppSettings();
        pinned.SingBox.ClashApiSecret = "my-existing-secret";
        Assert.Equal("my-existing-secret", pinned.EnsureSane().SingBox.ClashApiSecret);
    }

    private static AppSettings SubscribeSettings(string secret)
    {
        var s = new AppSettings().EnsureSane();
        s.App.ConfigMode = "subscribe";
        s.App.RoutingMode = "full";
        s.SingBox.ClashApi = "127.0.0.1:9091";
        s.SingBox.ClashApiSecret = secret;
        s.Vless.Servers = new()
        {
            new VlessServerEntry { Name = "srv", Server = "1.2.3.4", Port = 443, Uuid = "u" },
        };
        s.Vless.ActiveServer = "srv";
        return s;
    }

    private static string GenerateJson(AppSettings settings)
    {
        var config = ConfigGenerator.Generate(new Profile { Name = "p" }, new[] { "Discord.exe" }, settings);
        return JsonSerializer.Serialize(config, VPNRouter.Core.Json.AppJsonContext.Default.SingBoxConfig);
    }

    [Fact]
    public void Generate_emits_secret_and_settings_controller()
    {
        var settings = SubscribeSettings("cafebabe00112233445566778899aabb");
        var json = GenerateJson(settings);

        using var doc = JsonDocument.Parse(json);
        var clash = doc.RootElement.GetProperty("experimental").GetProperty("clash_api");
        Assert.Equal("127.0.0.1:9091", clash.GetProperty("external_controller").GetString());
        Assert.Equal("cafebabe00112233445566778899aabb", clash.GetProperty("secret").GetString());
    }
}

using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public class ConfigShareDocumentTests
{
    private static ConfigShareDocument BuildSampleDocument()
    {
        return new ConfigShareDocument
        {
            ExportedAt = new DateTimeOffset(2026, 5, 7, 18, 30, 0, TimeSpan.Zero),
            ExportedFrom = new ExportedFromInfo
            {
                Platform = "android",
                AppVersion = "2.32.0-r2",
                DeviceLabel = "KYOCERA A101BM",
            },
            ConfigMode = "subscribe",
            Subscriptions = new List<SubscriptionEntry>
            {
                new()
                {
                    Id = "abc123",
                    Name = "Default",
                    Url = "https://example.com/vless.txt",
                    Enabled = true,
                    LastServerCount = 2,
                    Servers = new List<VlessServerEntry>
                    {
                        new()
                        {
                            Name = "de-01",
                            Server = "1.2.3.4",
                            Port = 443,
                            Uuid = "uuid-1",
                            Flow = "xtls-rprx-vision",
                        },
                        new()
                        {
                            Name = "us-01",
                            Server = "5.6.7.8",
                            Port = 443,
                            Uuid = "uuid-2",
                            Flow = "xtls-rprx-vision",
                        },
                    },
                },
            },
        };
    }

    [Fact]
    public void Roundtrip_Subscribe_PreservesFields()
    {
        var doc = BuildSampleDocument();
        var json = ConfigShareDocument.Serialize(doc);

        var result = ConfigShareDocument.TryParse(json);
        Assert.True(result.Ok, $"parse failed: {result.Error}");
        var parsed = result.Document!;

        Assert.Equal(ConfigShareDocument.SchemaMarker, parsed.Schema);
        Assert.Equal(ConfigShareDocument.CurrentVersion, parsed.Version);
        Assert.Equal("subscribe", parsed.ConfigMode);
        Assert.Single(parsed.Subscriptions);
        Assert.Equal("Default", parsed.Subscriptions[0].Name);
        Assert.Equal(2, parsed.Subscriptions[0].Servers.Count);
        Assert.Equal("de-01", parsed.Subscriptions[0].Servers[0].Name);
        Assert.Equal("android", parsed.ExportedFrom.Platform);
        Assert.Null(parsed.ManualVlessUri);
        Assert.Null(parsed.CustomConfig);
        Assert.Null(parsed.Settings);
        Assert.Null(parsed.PerAppFilter);
    }
}

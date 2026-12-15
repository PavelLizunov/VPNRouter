using System.Text.Json;
using VPNRouter.Android;
using VPNRouter.Core.Models;

namespace VPNRouter.Tests;

public sealed class AndroidProfileSummaryTests
{
    [Fact]
    public void CountsRegistrationsAndCachedServersWithoutExportingNamesOrSecrets()
    {
        var row = new VlessServerEntry { Name = "private-label", Server = "private.invalid" };
        var feeds = new SubscriptionEntry?[]
        {
            new() { Name = "private-feed", Url = "private-address", Servers = [row, null!, row] },
            null,
            new() { Name = "Manual", Url = "other-private-address", Enabled = false, Servers = [row] },
            new() { Name = "Manual", Url = "", Servers = [row, null!, row] },
        };
        var summary = AndroidProfileSummary.Read("[{}]", JsonSerializer.Serialize(feeds), true, JsonSerializerOptions.Default);

        Assert.Equal(new AndroidProfileSummary(3, 2, 3), summary);
        Assert.Equal("Standalone servers: 3\nSubscriptions: 2\nCached subscription servers: 3", summary.Describe());
    }

    [Theory]
    [InlineData(null, null, false, 0, 0, 0)]
    [InlineData("[{}]", null, true, 0, 1, 1)]
    [InlineData("[{}]", "[]", true, 1, 0, 0)]
    [InlineData("[{}]", "{", true, 1, null, null)]
    [InlineData("[", null, false, null, 0, 0)]
    [InlineData("[", null, true, 0, 1, null)]
    [InlineData(null, "null", false, 0, null, null)]
    public void SeparatesMissingLegacyAndUnreadableData(string? rows, string? feeds, bool hasLegacy,
        int? standalone, int? subscriptions, int? cached)
    {
        var summary = AndroidProfileSummary.Read(rows, feeds, hasLegacy, JsonSerializerOptions.Default);
        Assert.Equal(new AndroidProfileSummary(standalone, subscriptions, cached), summary);
        if (standalone == null || subscriptions == null || cached == null)
            Assert.Contains("unavailable", summary.Describe());
    }
}

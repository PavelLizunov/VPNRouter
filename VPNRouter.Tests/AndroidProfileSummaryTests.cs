using System.Text.Json;
using VPNRouter.Android;
using VPNRouter.Core.Models;

namespace VPNRouter.Tests;

[Trait("Category", "Unit")]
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

        Assert.Equal(new AndroidProfileSummary(3, 2, 3, 1), summary);
        Assert.Equal("Standalone servers: 3\nSubscriptions: 2\nEnabled subscriptions: 1\nCached subscription servers: 3", summary.Describe());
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
        Assert.Equal(new AndroidProfileSummary(standalone, subscriptions, cached, subscriptions), summary);
        if (standalone == null || subscriptions == null || cached == null)
            Assert.Contains("unavailable", summary.Describe());
    }

    [Fact]
    public void OnlyDescribesAppCountsAndKnownChannelAndFilterValues()
    {
        var packages = JsonSerializer.Serialize(new[] { "private.name", "private.name", "another.name" });
        var summary = AndroidPreferenceSummary.Read("Experimental", "INCLUDE", packages, JsonSerializerOptions.Default);
        Assert.Equal("Update channel: experimental\nSaved app filter: include\nSelected apps: 2", summary.Describe(false));
        Assert.Equal("Update channel: Google Play\nSaved app filter: include\nSelected apps: 2", summary.Describe(true));
        Assert.Equal(new AndroidPreferenceSummary("stable", "off", 0),
            AndroidPreferenceSummary.Read(null, null, null, JsonSerializerOptions.Default));
        Assert.Equal(new AndroidPreferenceSummary("stable", "exclude", 0),
            AndroidPreferenceSummary.Read("stable", "exclude", "[]", JsonSerializerOptions.Default));
    }

    [Theory]
    [InlineData("[")]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("[\"\"]")]
    public void CorruptPreferencesDoNotLookLikeDefaultsOrExposeRawValues(string packages)
    {
        var summary = AndroidPreferenceSummary.Read("private", "private", packages, JsonSerializerOptions.Default);
        Assert.Equal("Update channel: unavailable\nSaved app filter: unavailable\nSelected apps: unavailable", summary.Describe(false));
    }
}

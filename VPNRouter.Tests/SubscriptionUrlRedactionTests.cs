using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Serilog;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SubscriptionFetcherCollection.Name)]
public sealed class SubscriptionUrlRedactionTests
{
    private const string SubUrl = "https://provider.example/api/sub?token=secret123";

    private const string CleanVless =
        "vless://uuid1@server1.example:443?security=tls&type=tcp&flow=xtls-rprx-vision#one";

    private const string PlaceholderPubkey =
        "DnT9hIvt5QEx07unHUeXbWxN4Qo1gnecN4p0s62nckU";

    private static string PlaceholderVless =>
        "vless://uuid-bad-1@bad1.example:443?security=reality&sni=yahoo.com&fp=firefox" +
        $"&pbk={PlaceholderPubkey}&sid=78ca7952&spx=/&type=tcp&flow=xtls-rprx-vision&encryption=none#bad1";

    [Fact]
    public async Task FetchAsync_LogsDoNotContainToken()
    {
        var (logger, sink) = BuildCapturingLogger();
        var fake = new FakeHttpClient().Setup("provider.example", $"{CleanVless}\n");
        var previous = SubscriptionFetcher.Http;
        SubscriptionFetcher.Http = fake;
        try
        {
            var servers = await SubscriptionFetcher.FetchAsync(SubUrl, logger, TestContext.Current.CancellationToken);

            Assert.Single(servers);
            var all = AllRenderedText(sink);

            Assert.DoesNotContain("secret123", all);
            Assert.DoesNotContain("/api/sub", all);
            Assert.DoesNotContain(SubUrl, all);
            Assert.Contains("[Subscription] Fetched 1 servers", all);
            sink.AssertExcludes("provider.example", "server1.example", "secret123", "/api/sub");
        }
        finally
        {
            SubscriptionFetcher.Http = previous;
        }
    }

    [Fact]
    public async Task RefreshEntryAsync_LogsDoNotContainToken()
    {
        var (logger, sink) = BuildCapturingLogger();
        var fake = new FakeHttpClient().Setup("provider.example", $"{PlaceholderVless}\n");
        var previous = SubscriptionFetcher.Http;
        SubscriptionFetcher.Http = fake;
        try
        {
            var entry = new SubscriptionEntry { Url = SubUrl };
            var count = await SubscriptionFetcher.RefreshEntryAsync(entry, logger, TestContext.Current.CancellationToken);

            Assert.Equal(0, count);
            var all = AllRenderedText(sink);

            Assert.DoesNotContain("secret123", all);
            Assert.DoesNotContain("/api/sub", all);
            Assert.DoesNotContain(SubUrl, all);
            Assert.Contains("keeping 0 cached server(s)", all);
            sink.AssertExcludes("provider.example", "bad1.example", "secret123", "/api/sub");
        }
        finally
        {
            SubscriptionFetcher.Http = previous;
        }
    }

    private static (ILogger logger, CapturingSink sink) BuildCapturingLogger()
    {
        var sink = new CapturingSink();
        return (sink.CreateLogger(), sink);
    }

    [Theory]
    [InlineData("file:///etc/passwd")]
    [InlineData("ftp://example.com/sub")]
    [InlineData("javascript:alert(1)")]
    [InlineData("not-a-url")]
    public async Task FetchAsync_NonHttpScheme_IsRefusedAndDoesNotFetch(string invalidUrl)
    {
        var (logger, sink) = BuildCapturingLogger();
        var fake = new FakeHttpClient();
        var previous = SubscriptionFetcher.Http;
        SubscriptionFetcher.Http = fake;
        try
        {
            var servers = await SubscriptionFetcher.FetchAsync(invalidUrl, logger, TestContext.Current.CancellationToken);
            Assert.Empty(servers);

            var rendered = AllRenderedText(sink);
            Assert.Contains("Refusing non-http(s) subscription URL", rendered);
            Assert.Empty(fake.SentRequests);
            Assert.Empty(Assert.Single(sink.Events).Properties);
            sink.AssertExcludes(invalidUrl);
        }
        finally
        {
            SubscriptionFetcher.Http = previous;
        }
    }

    private static string AllRenderedText(CapturingSink sink) =>
        string.Join("\n", sink.Events.Select(e => e.RenderMessage()));

}

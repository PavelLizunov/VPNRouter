#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using VPNRouter.App.ViewModels;
using VPNRouter.App.ViewModels.Internals;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SubscriptionFetcherCollection.Name)]
public sealed class DnsttGeneratedRefreshTests : IDisposable
{
    private const string Feed = "https://feed.invalid/dnstt";
    private const string OldDomain = "old.example.test";
    private const string NewDomain = "new.example.test";
    private const string OtherDomain = "other.example.test";

    private readonly IHttpClient _previousHttp = SubscriptionFetcher.Http;
    private readonly bool? _previousDnstt = SingBoxFeatures.OverrideDnstt;

    public DnsttGeneratedRefreshTests()
    {
        SubscriptionFetcher.Http = new FakeHttpClient();
        SingBoxFeatures.OverrideDnstt = true;
    }

    public void Dispose()
    {
        SubscriptionFetcher.Http = _previousHttp;
        SingBoxFeatures.OverrideDnstt = _previousDnstt;
    }

    private static string Link(
        string domain, char noise, string id = "senko", string name = "senko DNSTT") =>
        $"dnstt://{Payload(domain, noise, id)}#{Uri.EscapeDataString(name)}";

    // Synthetic, disposable Ed25519 fixtures accepted by the native SSH parser.
    private const string FixturePublic = "AAAAC3NzaC1lZDI1NTE5AAAAINU/+FJlDgzz2zyObeOpgwHpVphkf9n/TFbWGDSi2xFF";
    private const string FixturePrivateBlob =
        "b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAAMwAAAAtzc2gtZWQyNTUxOQAAACDVP/hSZQ4M89s8jm3jqYMB6VaYZH/Z/0xW1hg0otsRRQAAAJg0xLT4NMS0+AAAAAtzc2gtZWQyNTUxOQAAACDVP/hSZQ4M89s8jm3jqYMB6VaYZH/Z/0xW1hg0otsRRQAAAECO5nXpiNySwNAh00detEjmri8plv0cJ+YYAD0Ynj2opNU/+FJlDgzz2zyObeOpgwHpVphkf9n/TFbWGDSi2xFFAAAAFHZwbnJvdXRlci1kbnN0dC10ZXN0AQ==";

    private static string Payload(string domain, char noise, string id)
    {
        var encoded = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new
        {
            id,
            resolver = "192.0.2.53",
            port = 53,
            domain,
            noise_key = new string(noise, 64),
            ssh_host_key = "ssh-ed25519 " + FixturePublic,
            ssh_private_key = new string(PemEncoding.Write(
                "OPENSSH PRIVATE KEY", Convert.FromBase64String(FixturePrivateBlob))),
        })).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return encoded;
    }

    private static AppSettings GeneratedSettings(VlessServerEntry active, params SubscriptionEntry[] feeds)
    {
        var settings = new AppSettings();
        settings.App.ConfigMode = "generated";
        settings.Vless.Servers = [active];
        settings.Vless.ActiveServer = active.Name;
        settings.App.Subscriptions = feeds.ToList();
        return settings;
    }

    private static SubscriptionEntry FeedEntry(string url = Feed, params VlessServerEntry[] rows) => new()
    {
        Name = "registered",
        Url = url,
        Enabled = true,
        Servers = rows.ToList(),
    };

    private static AppSettings Recovery(InMemorySettingsStore store) =>
        SettingsLoader.Copy(store.Load(AppPaths.ConfigYamlPath));

    private static VlessServerEntry Active(AppSettings settings) =>
        Assert.Single(settings.Vless.GetActiveServers());

    private static List<AppSettings> CaptureStarts(MainWindowViewModel vm)
    {
        var starts = new List<AppSettings>();
        vm.SimpleTunnelStart = (submission, _, _) =>
        {
            starts.Add(submission);
            return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
        };
        return starts;
    }

    [AvaloniaFact]
    public async Task RemovedGrantKeepsTheCacheAndBlocksTheManualConnect()
    {
        var active = ServerUriParser.Parse(Link(OldDomain, 'a'));
        var store = new InMemorySettingsStore();
        store.Save(GeneratedSettings(active,
            FeedEntry(Feed, ServerUriParser.Parse(Link(OldDomain, 'a')))), AppPaths.ConfigYamlPath);
        var http = new FakeHttpClient().Setup(Feed, Link(OtherDomain, 'c', "other", "Other DNSTT"));
        SubscriptionFetcher.Http = http;
        using var vm = new MainWindowViewModel(store);
        var source = Assert.Single(vm.Subscriptions);
        var starts = CaptureStarts(vm);

        await vm.SmpToggleConnectCommand.ExecuteAsync(null);

        Assert.Empty(starts);
        Assert.False(vm.IsConnected);
        Assert.False(vm.IsConnecting);
        Assert.False(string.IsNullOrWhiteSpace(vm.SmpErrorText));
        Assert.True(source.LastRefreshFailed);
        var saved = Recovery(store);
        Assert.Equal(OldDomain, Active(saved).Dnstt!.Domain);
        Assert.Equal(OldDomain,
            saved.App.Subscriptions.Single().Servers.Single().Dnstt!.Domain);
    }

    [AvaloniaFact]
    public async Task FirstManualGeneratedConnectRefreshesOnceBeforeStart()
    {
        var store = new InMemorySettingsStore();
        store.Save(GeneratedSettings(
            ServerUriParser.Parse(Link(OldDomain, 'a')),
            FeedEntry(Feed, ServerUriParser.Parse(Link(OldDomain, 'a')))),
            AppPaths.ConfigYamlPath);
        var http = new FakeHttpClient().Setup(Feed, Link(NewDomain, 'b'));
        SubscriptionFetcher.Http = http;
        using var vm = new MainWindowViewModel(store);
        AppSettings? started = null;
        vm.SimpleTunnelStart = (submission, _, _) =>
        {
            started = submission;
            return Task.FromResult((Task.CompletedTask, TwoPhaseStartOutcome.Connected));
        };

        await vm.SmpToggleConnectCommand.ExecuteAsync(null);

        Assert.Single(http.SentRequests);
        Assert.NotNull(started);
        Assert.Equal(NewDomain, Active(started).Dnstt!.Domain);
        Assert.Equal("senko DNSTT", started.Vless.ActiveServer);
        Assert.Equal(NewDomain, Active(Recovery(store)).Dnstt!.Domain);
        using var reopened = new MainWindowViewModel(store);
        Assert.Equal(NewDomain, reopened.SelectedServer!.SourceEntry.Dnstt!.Domain);

        // Only the first manual connect fetches; later connects use the saved rotated row.
        vm.IsConnected = false;
        await vm.SmpToggleConnectCommand.ExecuteAsync(null);
        Assert.Single(http.SentRequests);
        Assert.Equal(NewDomain, Active(started).Dnstt!.Domain);
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SubscriptionFetcherCollection.Name)]
public sealed class DnsttSubscriptionTests
{
    // A synthetic, disposable Ed25519 fixture accepted by the native SSH implementation.
    private const string FixturePublic = "AAAAC3NzaC1lZDI1NTE5AAAAINU/+FJlDgzz2zyObeOpgwHpVphkf9n/TFbWGDSi2xFF";
    private const string FixturePrivateBlob =
        "b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAAMwAAAAtzc2gtZWQyNTUxOQAAACDVP/hSZQ4M89s8jm3jqYMB6VaYZH/Z/0xW1hg0otsRRQAAAJg0xLT4NMS0+AAAAAtzc2gtZWQyNTUxOQAAACDVP/hSZQ4M89s8jm3jqYMB6VaYZH/Z/0xW1hg0otsRRQAAAECO5nXpiNySwNAh00detEjmri8plv0cJ+YYAD0Ynj2opNU/+FJlDgzz2zyObeOpgwHpVphkf9n/TFbWGDSi2xFFAAAAFHZwbnJvdXRlci1kbnN0dC10ZXN0AQ==";

    private static string Link(string id, string resolver = "8.8.8.8", string domain = "t.example.test")
    {
        var encoded = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new
        {
            id, resolver, port = 53, domain, noise_key = new string('a', 64),
            ssh_host_key = "ssh-ed25519 " + FixturePublic,
            ssh_private_key = new string(PemEncoding.Write("OPENSSH PRIVATE KEY", Convert.FromBase64String(FixturePrivateBlob)))
        })).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"dnstt://{encoded}#{id}%20DNSTT";
    }

    [Fact]
    public async Task Native_DnsttImport_ManagedProfile()
    {
        var runtime = Environment.GetEnvironmentVariable("VPNCTL_TEST_CORE")
            ?? Environment.GetEnvironmentVariable("VPNROUTER_TEST_VERIFIER_RUNTIME");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(runtime), "Requires the pinned sing-box runtime");
        Assert.True(File.Exists(runtime), "Supplied sing-box runtime was not found");
        var previous = SingBoxFeatures.OverrideDnstt;
        SingBoxFeatures.OverrideDnstt = true;
        try
        {
            var entry = ServerUriParser.Parse(Link("native"));
            var settings = new AppSettings { Vless = new VlessConfig { Servers = [entry], ActiveServer = entry.Name } };
            settings.App.RoutingMode = "full";
            var config = ConfigGenerator.Serialize(
                ConfigGenerator.Generate(new Profile { Name = "DNSTT", DnsMode = "vpn_only" }, [], settings));
            var request = new ProcessRequest(runtime!, ["check", "-c", "stdin"],
                StdinInput: config, Timeout: TimeSpan.FromSeconds(15));
            var result = await new ProcessRunner().RunAsync(request, TestContext.Current.CancellationToken);
            Assert.False(result.TimedOut);
            Assert.True(result.ExitCode == 0, "Native core rejected the generated DNSTT config.");
        }
        finally { SingBoxFeatures.OverrideDnstt = previous; }
    }

}

#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using VPNRouter.Core.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SubscriptionFetcherCollection.Name)]
public sealed class VmessSubscriptionTests
{
    private const string UuidA = "00000000-0000-4000-8000-000000000101";

    private static Dictionary<string, object?> StandardPayload(
        string add = "198.51.100.7",
        string port = "443",
        string id = UuidA,
        string aid = "0",
        string scy = "aes-128-gcm",
        string net = "ws",
        string type = "none",
        string host = "cdn.example.com",
        string path = "/vm",
        string tls = "tls",
        string sni = "cdn.example.com",
        string alpn = "http/1.1",
        string? outbound = null,
        string? detour = null,
        string ps = "VMess Node")
    {
        var payload = new Dictionary<string, object?>
        {
            ["v"] = "2",
            ["ps"] = ps,
            ["add"] = add,
            ["port"] = port,
            ["id"] = id,
            ["aid"] = aid,
            ["scy"] = scy,
            ["net"] = net,
            ["type"] = type,
            ["host"] = host,
            ["path"] = path,
            ["tls"] = tls,
            ["sni"] = sni,
            ["alpn"] = alpn,
        };
        if (outbound is not null) payload["outbound"] = outbound;
        if (detour is not null) payload["detour"] = detour;
        return payload;
    }

    private static string VmessUri(object payload, string? fragment = null)
    {
        var encoded = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(payload));
        return "vmess://" + encoded + (fragment is null ? string.Empty : "#" + Uri.EscapeDataString(fragment));
    }

    [Fact]
    public void Parse_StandardPayload_PreservesTlsHostAndAeadFields()
    {
        var entry = ServerUriParser.Parse(VmessUri(StandardPayload()));

        Assert.Equal("vmess", entry.Protocol);
        Assert.Equal("VMess Node", entry.Name);
        Assert.Equal("198.51.100.7", entry.Server);
        Assert.Equal(443, entry.Port);
        Assert.Equal(UuidA, entry.Uuid);
        Assert.Equal("aes-128-gcm", entry.VmessSecurity ?? string.Empty);
        Assert.Equal(0, entry.AlterId);
        Assert.Equal("tls", entry.Security);
        Assert.True(entry.Tls.Enabled);
        Assert.Equal("cdn.example.com", entry.Tls.ServerName);
        Assert.Equal("http/1.1", entry.Tls.Alpn);
        Assert.Equal("ws", entry.Transport.Type);
        Assert.Equal("/vm", entry.Transport.Path);
        Assert.Equal("cdn.example.com", entry.Transport.Headers["Host"]);
    }

    [Theory]
    [InlineData("1", "aes-128-gcm")]
    [InlineData("invalid", "aes-128-gcm")]
    [InlineData("0", "none")]
    [InlineData("0", "zero")]
    [InlineData("0", "aes-128-ctr")]
    public void Parse_RejectsLegacyAlterIdAndNonAeadCiphers(string aid, string scy)
    {
        var uri = VmessUri(StandardPayload(aid: aid, scy: scy));

        Assert.Throws<FormatException>(() => ServerUriParser.Parse(uri));
    }
}

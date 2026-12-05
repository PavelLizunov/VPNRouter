using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public class VlessUriParserTests
{
    private const string WsUri = "vless://00000000-0000-4000-8000-000000000001@edge.example:443?type=ws";

    private const string RealityUri =
        "vless://2d54442d-158f-49e2-b225-67ba1a5b77f4@194.87.222.111:443" +
        "?security=reality&sni=yahoo.com&fp=firefox" +
        "&pbk=vJgL2dRZSp_DOaXEm9wYwK0pH-c5fJqr1L3y7zT8xK4&sid=deadbeef" +
        "&spx=/&type=tcp&flow=xtls-rprx-vision&encryption=none#bratik";

    [Fact]
    public void Parse_RealityUri_ExtractsAllFields()
    {
        var entry = VlessUriParser.Parse(RealityUri);

        Assert.Equal("2d54442d-158f-49e2-b225-67ba1a5b77f4", entry.Uuid);
        Assert.Equal("194.87.222.111", entry.Server);
        Assert.Equal(443, entry.Port);
        Assert.Equal("xtls-rprx-vision", entry.Flow);
        Assert.Equal("reality", entry.Security);
        Assert.Equal("bratik", entry.Name);
    }

    [Fact]
    public void Parse_RealityUri_ExtractsRealityConfig()
    {
        var entry = VlessUriParser.Parse(RealityUri);

        Assert.Equal("yahoo.com", entry.Reality.ServerName);
        Assert.Equal("firefox", entry.Reality.Fingerprint);
        Assert.Equal("vJgL2dRZSp_DOaXEm9wYwK0pH-c5fJqr1L3y7zT8xK4", entry.Reality.PublicKey);
        Assert.Equal("deadbeef", entry.Reality.ShortId);
    }

    [Fact]
    public void Parse_RealityUri_ExtractsTransport()
    {
        var entry = VlessUriParser.Parse(RealityUri);

        Assert.Equal("tcp", entry.Transport.Type);
        Assert.Equal("/", entry.Transport.Path);
    }

    [Theory]
    [InlineData("", 0u, null)]
    [InlineData("&ed=0&eh=Sec-WebSocket-Protocol", 0u, null)]
    [InlineData("&ed=2048", 2048u, null)]
    [InlineData("&ed=2048&eh=X-Early-Data", 2048u, "X-Early-Data")]
    public void Parse_WsEarlyDataOptions(string query, uint limit, string? header)
    {
        var transport = VlessUriParser.Parse(WsUri + query).Transport;

        Assert.Equal("/", transport.Path);
        Assert.Equal(limit, transport.MaxEarlyData);
        Assert.Equal(header, transport.EarlyDataHeaderName);
    }

    [Theory]
    [InlineData("", "Sec-WebSocket-Protocol")]
    [InlineData("&ed=2048&eh=X-Early-Data", "X-Early-Data")]
    [InlineData("&eh=", null)]
    public void Parse_WsPathEarlyDataKeepsOtherQueryBytes(string options, string? header)
    {
        var path = Uri.EscapeDataString("/ws?first=%2f+%20&ed=2048&first=%2F&raw");
        var transport = VlessUriParser.Parse($"{WsUri}&spx=%2Freality&path={path}{options}").Transport;

        Assert.Equal("/ws?first=%2f+%20&first=%2F&raw", transport.Path);
        Assert.Equal(2048u, transport.MaxEarlyData);
        Assert.Equal(header, transport.EarlyDataHeaderName);
    }

    [Theory]
    [InlineData("&ed=")]
    [InlineData("&ed")]
    [InlineData("&eh")]
    [InlineData("&ed=-1")]
    [InlineData("&ed=4294967296")]
    [InlineData("&ed=1&ed=1")]
    [InlineData("&eh=X-Data&eh=X-Data")]
    [InlineData("&ed=1&eh=Bad%3AHeader")]
    [InlineData("&ed=1&eh=X-Data%0D%0AInjected")]
    [InlineData("&path=%2F%3Fed%3D2048%26ed%3D2048")]
    [InlineData("&path=%2F%3Fed%3D2048&ed=1024")]
    public void Parse_InvalidWsEarlyDataRejectsProfile(string options) =>
        Assert.Throws<FormatException>(() => VlessUriParser.Parse(WsUri + options));

    [Fact]
    public void Parse_HttpUpgradeKeepsItsOwnPathAndHostWithoutWsEarlyData()
    {
        const string uri = "vless://00000000-0000-4000-8000-000000000001@edge.example:443" +
            "?type=httpupgrade&host=cdn.example&spx=%2Freality&path=%2Fup%3Fed%3D2048";
        var transport = VlessUriParser.Parse(uri).Transport;

        Assert.Equal("httpupgrade", transport.Type);
        Assert.Equal("/up?ed=2048", transport.Path);
        Assert.Empty(transport.Host);
        Assert.Equal("cdn.example", transport.Headers["Host"]);
        Assert.Equal(0u, transport.MaxEarlyData);
        Assert.Throws<FormatException>(() => VlessUriParser.Parse(uri + "&ed=2048"));
    }

    [Fact]
    public void Parse_HttpUpgradeWithHostKeepsLegacyStoredRowKey()
    {
        var cached = VlessUriParser.Parse("vless://00000000-0000-4000-8000-000000000001@edge.example:443" +
            "?type=ws&host=cdn.example&path=%2Fup#legacy");
        cached.Transport.Type = "httpupgrade";
        var refreshed = VlessUriParser.Parse("vless://00000000-0000-4000-8000-000000000001@edge.example:443" +
            "?type=httpupgrade&host=cdn.example&path=%2Fup#legacy");

        Assert.Equal(SubscriptionEntry.RowKey(cached), SubscriptionEntry.RowKey(refreshed));
    }

    [Fact]
    public void Parse_NonDefaultPort()
    {
        var uri = "vless://uuid@server.com:8443?security=tls&type=tcp#test";
        var entry = VlessUriParser.Parse(uri);

        Assert.Equal("server.com", entry.Server);
        Assert.Equal(8443, entry.Port);
    }

    [Fact]
    public void Parse_TlsSecurity_SetsTlsConfig()
    {
        var uri = "vless://uuid@server.com:443?security=tls&sni=example.com&type=tcp#test";
        var entry = VlessUriParser.Parse(uri);

        Assert.Equal("tls", entry.Security);
        Assert.True(entry.Tls.Enabled);
        Assert.Equal("example.com", entry.Tls.ServerName);
    }

    [Fact]
    public void Parse_FragmentName_UrlDecoded()
    {
        var uri = "vless://uuid@server.com:443?security=tls&type=tcp#bratik-nout";
        var entry = VlessUriParser.Parse(uri);

        Assert.Equal("bratik-nout", entry.Name);
    }

    [Fact]
    public void Parse_InvalidScheme_Throws()
    {
        Assert.Throws<FormatException>(() =>
            VlessUriParser.Parse("https://server.com"));
    }

    [Fact]
    public void Parse_MissingUuid_Throws()
    {
        Assert.Throws<FormatException>(() =>
            VlessUriParser.Parse("vless://server.com:443?security=tls"));
    }

    [Fact]
    public void ParseMultiple_MultipleLines()
    {
        var text = @"
vless://uuid1@server1.com:443?security=reality&sni=yahoo.com&fp=firefox&pbk=key1&sid=aa&type=tcp&flow=xtls-rprx-vision#main
vless://uuid2@server2.com:443?security=reality&sni=yahoo.com&fp=chrome&pbk=key2&sid=bb&type=tcp&flow=xtls-rprx-vision#backup
";
        var entries = VlessUriParser.ParseMultiple(text);

        Assert.Equal(2, entries.Count);
        Assert.Equal("server1.com", entries[0].Server);
        Assert.Equal("uuid1", entries[0].Uuid);
        Assert.Equal("main", entries[0].Name);
        Assert.Equal("server2.com", entries[1].Server);
        Assert.Equal("uuid2", entries[1].Uuid);
        Assert.Equal("backup", entries[1].Name);
    }

    [Fact]
    public void ParseMultiple_SkipsEmptyAndNonVlessLines()
    {
        var text = @"
some random text
vless://uuid@server.com:443?security=tls&type=tcp#test

another line
";
        var entries = VlessUriParser.ParseMultiple(text);

        Assert.Single(entries);
        Assert.Equal("server.com", entries[0].Server);
    }

    [Fact]
    public void TryParse_InvalidUri_ReturnsNull()
    {
        var result = VlessUriParser.TryParse("not a uri");
        Assert.Null(result);
    }

    [Fact]
    public void TryParse_ValidUri_ReturnsEntry()
    {
        var result = VlessUriParser.TryParse(RealityUri);
        Assert.NotNull(result);
        Assert.Equal("194.87.222.111", result.Server);
    }

    [Fact]
    public void Parse_WebSocketTransport()
    {
        var uri = "vless://uuid@server.com:443?security=tls&sni=example.com&type=ws&path=%2Fws&host=cdn.example.com#ws-server";
        var entry = VlessUriParser.Parse(uri);

        Assert.Equal("ws", entry.Transport.Type);
        Assert.Equal("/ws", entry.Transport.Path);
        Assert.NotNull(entry.Transport.Headers);
        Assert.Equal("cdn.example.com", entry.Transport.Headers["Host"]);
    }
}

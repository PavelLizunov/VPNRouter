using System.Text.Json;
using System.Text.Json.Nodes;
using VPNRouter.Core.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public sealed class VlessPacketEncodingTests
{
    private const string UriPrefix = "vless://00000000-0000-4000-8000-000000000001@edge.example:443?security=tls";

    [Theory]
    [InlineData("", null)]
    [InlineData(",\"packet_encoding\":null", null)]
    [InlineData(",\"packet_encoding\":\"xudp\"", null)]
    [InlineData(",\"packet_encoding\":\"\"", "")]
    [InlineData(",\"packet_encoding\":\"packetaddr\"", "packetaddr")]
    public void NativeJsonPreservesUdpModeInStoredRowsAndBothOutbounds(string field, string? expected)
    {
        var original = Assert.Single(SubscriptionFetcher.ParseBody(JsonConfig(field)));
        var desktop = SettingsLoader.Copy(new AppSettings { Vless = new VlessConfig { Servers = [original] } }).Vless.Servers.Single();
        var android = JsonSerializer.Deserialize(JsonSerializer.Serialize(original, AppJsonContext.Default.VlessServerEntry),
            AppJsonContext.Default.VlessServerEntry)!;

        foreach (var row in new[] { desktop, android })
        {
            Assert.Equal(expected, row.PacketEncoding);
            var live = JsonSerializer.SerializeToNode(ConfigGenerator.BuildVlessOutboundCore(row, "proxy"),
                AppJsonContext.Default.SingBoxOutbound)!.AsObject();
            var probe = JsonNode.Parse(VlessDeepVerifier.BuildSingleOutboundConfig(row, new VerificationProxy(10808)))!
                ["outbounds"]![0]!.AsObject();
            Assert.Equal(expected, live["packet_encoding"]?.GetValue<string>());
            Assert.Equal(expected, probe["packet_encoding"]?.GetValue<string>());
            Assert.Equal(expected != null, live.ContainsKey("packet_encoding"));
            Assert.Equal("fixture/service", live["transport"]!["service_name"]!.GetValue<string>());
            Assert.Equal("fixture/service", probe["transport"]!["service_name"]!.GetValue<string>());
        }
    }

    [Fact]
    public void DedupUsesEffectiveUdpModeAndGrpcServiceName()
    {
        var body = string.Join('\n', new[] { "", "&packetEncoding=", "&packetEncoding=xudp", "&packet_encoding=",
            "&packetEncoding=packetaddr", "&serviceName=other" }.Select(option => UriPrefix + "&type=grpc" + option + "#node"));
        var rows = SubscriptionFetcher.ParseBody(body);

        Assert.Equal(4, rows.Count);
        Assert.Equal(new string?[] { null, "", "packetaddr", null }, rows.Select(row => row.PacketEncoding));
        Assert.Equal("other", rows[^1].Transport.Path);
    }

    [Theory]
    [InlineData("&packetEncoding=fixture-private", "VLESS packet_encoding")]
    [InlineData("&packetEncoding=", null)]
    [InlineData("&packetEncoding", "VLESS packet_encoding")]
    [InlineData("&packet_encoding=&packetEncoding=xudp", "VLESS packet_encoding")]
    [InlineData("&authority=fixture-private", "VLESS gRPC authority")]
    public void ShareUriRejectsMeaningfulUnsupportedOptionsWithoutEchoingValues(string option, string? expectedError)
    {
        var input = UriPrefix + "&type=grpc&serviceName=fixture" + option + "#node";
        if (expectedError == null)
        {
            Assert.Null(ServerUriParser.Parse(input).PacketEncoding);
            return;
        }
        var error = Assert.Throws<UnsupportedServerOptionException>(() => ServerUriParser.Parse(input));
        Assert.Equal(expectedError, error.Option);
        Assert.DoesNotContain("fixture-private", error.Message);
    }

    [Theory]
    [InlineData(",\"packet_encoding\":false", "")]
    [InlineData(",\"packet_encoding\":\"fixture\"", "")]
    [InlineData(",\"packet_encoding\":null,\"packet_encoding\":\"packetaddr\"", "")]
    [InlineData("", ",\"authority\":\"fixture.invalid\"")]
    public void NativeJsonDoesNotImportAnUnmappableOutbound(string field, string transportOption) =>
        Assert.Empty(SubscriptionFetcher.ParseBody(JsonConfig(field, transportOption)));

    [Theory]
    [InlineData("packet-encoding: packet", "packetaddr")]
    [InlineData("packet-addr: true", "packetaddr")]
    [InlineData("packet-encoding: ''", null)]
    [InlineData("packet-encoding: xudp", null)]
    public void ClashPreservesGrpcAndPacketEncodingOnAChainedExit(string field, string? expected)
    {
        var rows = SubscriptionFetcher.ParseBody($$"""
            proxies:
              - name: upstream
                type: vless
                server: upstream.example
                port: 443
                uuid: aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee
                tls: true
              - name: exit
                type: vless
                server: exit.example
                port: 443
                uuid: aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeef
                network: grpc
                tls: true
                dialer-proxy: upstream
                {{field}}
                grpc-opts:
                  grpc-service-name: fixture/service
            """);
        var exit = Assert.Single(rows, row => row.Name == "exit");
        Assert.Equal(Assert.Single(rows, row => row.Name == "upstream").OutboundId, exit.DetourVia);
        Assert.NotEmpty(exit.DetourVia);
        Assert.Equal("fixture/service", exit.Transport.Path);
        Assert.Equal(expected, exit.PacketEncoding);
    }

    private static string JsonConfig(string field, string transportOption = "") => $$"""
        {"outbounds":[{"type":"vless","tag":"fixture","server":"edge.example","server_port":443,
        "uuid":"00000000-0000-4000-8000-000000000001","tls":{"enabled":true},
        "transport":{"type":"grpc","service_name":"fixture/service"{{transportOption}}}{{field}}}]}
        """;
}

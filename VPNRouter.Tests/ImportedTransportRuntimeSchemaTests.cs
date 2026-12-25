using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class ImportedTransportRuntimeSchemaTests
{
    private const string VlessWebSocket = """
        {"outbounds":[{"type":"vless","tag":"fixture","server":"edge.example.test","server_port":443,
          "uuid":"00000000-0000-4000-8000-000000000001","tls":{"enabled":true},
          "transport":{"type":"ws","path":"/socket","headers":{"Host":"edge.example.test"},"max_early_data":2048,
            "early_data_header_name":"Sec-WebSocket-Protocol"}}]}
        """;

    private const string VlessHttpUpgrade = """
        {"outbounds":[{"type":"vless","tag":"fixture","server":"edge.example.test","server_port":443,
          "uuid":"00000000-0000-4000-8000-000000000001","tls":{"enabled":true,"server_name":"tls.example.test"},
          "transport":{"type":"httpupgrade","path":"/up?mode=fixture","host":"edge.example.test"}}]}
        """;

    private const string ClashHttpUpgrade = """
        proxies:
          - name: fixture
            type: vless
            server: edge.example.test
            port: 443
            uuid: 00000000-0000-4000-8000-000000000001
            network: ws
            tls: true
            servername: tls.example.test
            ws-opts: {path: /up, headers: {Host: edge.example.test}, v2ray-http-upgrade: true}
        """;

    private const string HysteriaPortRanges = """
        {"outbounds":[{"type":"hysteria2","tag":"fixture","server":"edge.example.test",
          "server_ports":["8443:8443","20000:20002"],"password":"fixture","tls":{"enabled":true}}]}
        """;

    [Theory]
    [InlineData("vless-ws", VlessWebSocket, "ws")]
    [InlineData("vless-httpupgrade-json", VlessHttpUpgrade, "httpupgrade")]
    [InlineData("vless-httpupgrade-clash", ClashHttpUpgrade, "httpupgrade")]
    [InlineData("hysteria2-ports", HysteriaPortRanges, null)]
    public async Task PinnedRuntimeAcceptsImportedTunnelAndProbeConfigs(string fixture, string body, string? transport)
    {
        var runtime = Environment.GetEnvironmentVariable("VPNROUTER_TEST_VERIFIER_RUNTIME");
        if (OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
            Assert.False(string.IsNullOrWhiteSpace(runtime), "Linux CI must supply the pinned sing-box runtime.");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(runtime), "Requires the pinned sing-box runtime.");
        Assert.True(File.Exists(runtime), "The configured sing-box runtime is missing.");

        var row = Assert.Single(SubscriptionFetcher.ParseBody(body));
        if (transport is not null)
            Assert.Equal(transport, row.Transport.Type);
        else
            Assert.Equal("8443:8443,20000:20002", row.HysteriaPortRanges);

        var settings = new AppSettings { Vless = new VlessConfig { Servers = [row], ActiveServer = row.Name } };
        settings.App.RoutingMode = "full";
        settings.App.BypassRussianTraffic = false;
        var live = ConfigGenerator.Generate(new Profile { Name = "Fixture", DnsMode = "vpn_only" }, [], settings);
        var proxy = new VerificationProxy(10808);
        await CheckAsync("tunnel", ConfigGenerator.Serialize(live));
        await CheckAsync("desktop probe", VlessDeepVerifier.BuildSingleOutboundConfig(row, proxy));
        await CheckAsync("embedded probe", VlessDeepVerifier.BuildSingleOutboundConfig(row, proxy, embedded: true));

        async Task CheckAsync(string variant, string json)
        {
            var result = await new ProcessRunner().RunAsync(new ProcessRequest(runtime!, ["check", "-c", "stdin"],
                StdinInput: json, Timeout: TimeSpan.FromSeconds(15)), TestContext.Current.CancellationToken);
            Assert.False(result.TimedOut, $"sing-box check timed out: {fixture}, {variant}.");
            Assert.True(result.ExitCode == 0, $"sing-box rejected {fixture}, {variant}: {result.Stderr}");
        }
    }
}

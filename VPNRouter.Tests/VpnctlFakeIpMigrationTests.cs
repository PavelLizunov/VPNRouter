#nullable enable

using System.Diagnostics;
using System.Text.Json.Nodes;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public class VpnctlFakeIpMigrationTests
{
    private const string LocalDns = """{ "tag": "local-dns", "type": "udp", "server": "8.8.8.8" }""";
    private const string LegacyFakeIp = """{ "tag": "fakeip-dns", "address": "fakeip" }""";
    private const string DefaultOutbounds = """[{ "type": "vless", "tag": "proxy", "server": "1.2.3.4", "server_port": 443, "uuid": "test" }, { "type": "direct", "tag": "direct" }]""";
    private const string SocksOutbounds = """[{ "type": "socks", "tag": "proxy", "server": "127.0.0.1", "server_port": 9 }, { "type": "direct", "tag": "direct" }]""";

    private static AppSettings CreateSettings(string? routingMode = null)
    {
        var s = new AppSettings { SingBox = new SingBoxSettings { ClashApi = "127.0.0.1:9090" } };
        if (routingMode != null) s.App.RoutingMode = routingMode;
        return s;
    }

    private static string Cfg(string dnsBody, string outbounds = DefaultOutbounds) =>
        $$"""{ "dns": { {{dnsBody}} }, "outbounds": {{outbounds}} }""";

    private static JsonObject Inject(string rawJson, AppSettings? settings = null) =>
        JsonNode.Parse(CustomConfigInjector.Inject(rawJson, [], settings ?? CreateSettings()))!.AsObject();

    private static JsonObject FindServer(JsonObject root, string tag) =>
        Assert.Single(root["dns"]!["servers"]!.AsArray().OfType<JsonObject>(), s => (string?)s["tag"] == tag);

    [Theory]
    [InlineData(""" "fakeip": { "enabled": false } """)]
    [InlineData(""" "fakeip": {} """)]
    [InlineData(""" "fakeip": null """)]
    [InlineData("")]
    public void Inject_DisabledEmptyNullOrAbsentFakeIp_WithoutLegacyServer_RemovesOrOmitsFakeIp(string fakeipProp)
    {
        var dns = string.IsNullOrWhiteSpace(fakeipProp)
            ? $$""" "servers": [{{LocalDns}}] """
            : $$""" "servers": [{{LocalDns}}], {{fakeipProp}} """;
        var root = Inject(Cfg(dns));
        Assert.False(root["dns"]!.AsObject().ContainsKey("fakeip"));
        Assert.DoesNotContain(root["dns"]!["servers"]!.AsArray().OfType<JsonObject>(), s => (string?)s["type"] == "fakeip");
    }

    [Theory]
    [InlineData($$""" "servers": [{{LegacyFakeIp}}, {{LocalDns}}], "fakeip": { "enabled": false } """, "legacy fakeip")]
    [InlineData($$""" "servers": [{{LegacyFakeIp}}, {{LocalDns}}], "fakeip": {} """, "false")]
    [InlineData($$""" "servers": [{{LegacyFakeIp}}, {{LocalDns}}], "fakeip": null """, "null")]
    [InlineData($$""" "servers": [{{LegacyFakeIp}}, {{LocalDns}}], "fakeip": { "enabled": true } """, "requires at least one of 'inet4_range' or 'inet6_range'")]
    [InlineData($$""" "servers": [{{LegacyFakeIp}}, {{LocalDns}}] """, "absent")]
    [InlineData($$""" "servers": [{{LocalDns}}], "fakeip": { "enabled": true } """, "no fakeip DNS server")]
    [InlineData($$""" "servers": [{{LegacyFakeIp}}, { "tag": "fakeip-typed", "type": "fakeip", "inet4_range": "198.18.0.0/15", "inet6_range": "fc00::/18" }], "fakeip": { "enabled": true } """, "mixed")]
    [InlineData($$""" "servers": [{ "tag": "fakeip-dns", "type": "fakeip", "inet4_range": "198.18.0.0/16", "inet6_range": "fc00::/18" }, {{LocalDns}}], "fakeip": { "enabled": true, "inet4_range": "198.18.0.0/15", "inet6_range": "fc00::/18" } """, "Conflicting")]
    [InlineData($$""" "servers": [{ "tag": "fakeip-dns", "type": "fakeip", "inet4_range": 123 }, {{LocalDns}}], "fakeip": { "enabled": true, "inet4_range": "198.18.0.0/15" } """, "must be a valid IPv4 CIDR")]
    [InlineData(""" "fakeip": "invalid" """, "expected a JSON object")]
    [InlineData($$""" "servers": [{{LegacyFakeIp}}], "fakeip": { "enabled": "true" } """, "must be a boolean")]
    [InlineData($$""" "servers": [{{LegacyFakeIp}}], "fakeip": { "enabled": null } """, "must be a boolean")]
    [InlineData($$""" "servers": [{{LegacyFakeIp}}], "fakeip": { "enabled": true, "inet4_range": 123 } """, "must be a valid IPv4 CIDR")]
    [InlineData($$""" "servers": [{{LegacyFakeIp}}], "fakeip": { "enabled": true, "inet6_range": true } """, "must be a valid IPv6 CIDR")]
    [InlineData($$""" "servers": [{{LegacyFakeIp}}], "fakeip": { "enabled": true, "inet4_range": "not-a-cidr" } """, "must be a valid IPv4 CIDR")]
    public void Inject_InvalidOrConflictingFakeIp_ThrowsActionableException(string dnsBody, string expectedSubstring)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Inject(Cfg(dnsBody)));
        Assert.Contains(expectedSubstring, ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Inject_FakeIpEnabled_PreservesTagRangesRulesAndIsIdempotent()
    {
        var raw = Cfg($$"""
            "servers": [{ "tag": "my-fakeip-tag", "address": "fakeip" }, {{LocalDns}}],
            "rules": [{ "domain_suffix": ["example.com"], "server": "my-fakeip-tag" }],
            "fakeip": { "enabled": true, "inet4_range": "198.18.1.0/24", "inet6_range": "fc00:1::/32" }
            """);

        var first = CustomConfigInjector.Inject(raw, [], CreateSettings());
        var firstRoot = JsonNode.Parse(first)!.AsObject();
        Assert.Null(firstRoot["dns"]?["fakeip"]);
        Assert.Equal("fakeip", (string?)FindServer(firstRoot, "my-fakeip-tag")["type"]);

        var second = CustomConfigInjector.Inject(first, [], CreateSettings());
        var root = JsonNode.Parse(second)!.AsObject();

        Assert.Null(root["dns"]?["fakeip"]);
        var srv = FindServer(root, "my-fakeip-tag");
        Assert.Equal("fakeip", (string?)srv["type"]);
        Assert.Null(srv["address"]);
        Assert.Equal("198.18.1.0/24", (string?)srv["inet4_range"]);
        Assert.Equal("fc00:1::/32", (string?)srv["inet6_range"]);
        Assert.Null(srv["detour"]);

        var rule = Assert.Single(root["dns"]!["rules"]!.AsArray().OfType<JsonObject>(), r => (string?)r["server"] == "my-fakeip-tag");
        Assert.Equal("example.com", (string?)rule["domain_suffix"]!.AsArray()[0]);
    }

    [Theory]
    [InlineData($$""" "servers": [{{LegacyFakeIp}}, {{LocalDns}}], "fakeip": { "enabled": true, "inet4_range": "198.18.0.0/15" } """, "198.18.0.0/15", null)]
    [InlineData($$""" "servers": [{ "tag": "fakeip-dns", "type": "fakeip", "inet4_range": "198.18.0.0/15", "inet6_range": "fc00::/18" }, {{LocalDns}}], "fakeip": { "enabled": true, "inet4_range": "198.18.0.0/15", "inet6_range": "fc00::/18" } """, "198.18.0.0/15", "fc00::/18")]
    [InlineData($$""" "servers": [{ "tag": "fakeip-dns", "type": "fakeip" }, {{LocalDns}}], "fakeip": { "enabled": true, "inet4_range": "198.18.5.0/24" } """, "198.18.5.0/24", null)]
    [InlineData($$""" "servers": [{ "tag": "fakeip-dns", "type": "fakeip" }, {{LocalDns}}], "fakeip": { "enabled": true, "inet4_range": "198.18.0.0/15", "inet6_range": "fc00::/18" } """, "198.18.0.0/15", "fc00::/18")]
    public void Inject_MigratesAndFillsRangesWithoutSynthesizingOmittedOnes(string dnsBody, string expectedV4, string? expectedV6)
    {
        var root = Inject(Cfg(dnsBody));
        Assert.Null(root["dns"]?["fakeip"]);
        var srv = FindServer(root, "fakeip-dns");
        Assert.Equal("fakeip", (string?)srv["type"]);
        Assert.Equal(expectedV4, (string?)srv["inet4_range"]);
        Assert.Equal(expectedV6, (string?)srv["inet6_range"]);
        Assert.Null(srv["detour"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("legacy")]
    public void Inject_LegacyFakeIp_TypeVariants_AllMigrate(string? typeValue)
    {
        var typeField = typeValue == null ? "\"type\": null" : $"\"type\": \"{typeValue}\"";
        var root = Inject(Cfg($$""" "servers": [{ "tag": "fakeip-dns", "address": "fakeip", {{typeField}} }, {{LocalDns}}], "fakeip": { "enabled": true, "inet4_range": "198.18.0.0/15" } """));
        var srv = FindServer(root, "fakeip-dns");
        Assert.Equal("fakeip", (string?)srv["type"]);
        Assert.Null(srv["address"]);
        Assert.Equal("198.18.0.0/15", (string?)srv["inet4_range"]);
    }

    [Theory]
    [InlineData("strategy", "\"strategy\": \"prefer_ipv4\"")]
    [InlineData("address_resolver", "\"address_resolver\": \"local-dns\"")]
    [InlineData("address_strategy", "\"address_strategy\": \"prefer_ipv4\"")]
    [InlineData("client_subnet", "\"client_subnet\": \"1.2.3.4/24\"")]
    public void Inject_LegacyFakeIp_UnsupportedOptions_ThrowAndExplicitNullsMigrateCleanly(string fieldName, string optionField)
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            Inject(Cfg($$""" "servers": [{ "tag": "fakeip-dns", "address": "fakeip", {{optionField}} }, {{LocalDns}}], "fakeip": { "enabled": true, "inet4_range": "198.18.0.0/15" } """)));
        Assert.Contains("Legacy FakeIP DNS server uses options requiring manual migration:", ex.Message);
        Assert.Contains(fieldName, ex.Message);

        var root = Inject(Cfg($$""" "servers": [{ "tag": "fakeip-dns", "address": "fakeip", "{{fieldName}}": null }, {{LocalDns}}], "fakeip": { "enabled": true, "inet4_range": "198.18.0.0/15" } """));
        var srv = FindServer(root, "fakeip-dns");
        Assert.Equal("fakeip", (string?)srv["type"]);
        Assert.False(srv.ContainsKey(fieldName));
    }

    [Fact]
    public void Inject_LegacyFakeIp_AllExplicitNullOptions_RemovesAllLegacyKeys()
    {
        var root = Inject(Cfg($$"""
            "servers": [{ "tag": "fakeip-dns", "address": "fakeip", "strategy": null, "address_resolver": null, "address_strategy": null, "client_subnet": null }, {{LocalDns}}],
            "fakeip": { "enabled": true, "inet4_range": "198.18.0.0/15" }
            """));
        Assert.Null(root["dns"]?["fakeip"]);
        var srv = FindServer(root, "fakeip-dns");
        Assert.Equal("fakeip", (string?)srv["type"]);
        foreach (var key in new[] { "strategy", "address_resolver", "address_strategy", "client_subnet" })
            Assert.False(srv.ContainsKey(key));
    }

    [Fact]
    public void Inject_TypedFakeIp_FullModeNotFinalAndReservedTagCollisionsHandled()
    {
        var fullRoot = Inject(
            Cfg($$""" "servers": [{ "tag": "fakeip-dns", "type": "fakeip", "inet4_range": "198.18.0.0/15", "inet6_range": "fc00::/18" }, {{LocalDns}}] """),
            CreateSettings("full"));
        Assert.Null(FindServer(fullRoot, "fakeip-dns")["detour"]);
        Assert.NotEqual("fakeip-dns", (string?)fullRoot["dns"]?["final"]);

        var vpnEx = Assert.Throws<InvalidOperationException>(() =>
            Inject(Cfg($$""" "servers": [{ "tag": "vpnrouter-vpn-dns", "type": "fakeip", "inet4_range": "198.18.0.0/15" }, {{LocalDns}}] """), CreateSettings("full")));
        Assert.Contains("vpnrouter-vpn-dns", vpnEx.Message, StringComparison.OrdinalIgnoreCase);

        const string domainOutbounds = """[{ "type": "vless", "tag": "proxy", "server": "example.com", "server_port": 443, "uuid": "test" }, { "type": "direct", "tag": "direct" }]""";
        var directEx = Assert.Throws<InvalidOperationException>(() =>
            Inject(Cfg(""" "servers": [{ "tag": "vpnrouter-dns-direct", "type": "fakeip", "inet4_range": "198.18.0.0/15" }] """, domainOutbounds)));
        Assert.Contains("vpnrouter-dns-direct", directEx.Message, StringComparison.OrdinalIgnoreCase);

        var okRoot = Inject(Cfg($$""" "servers": [{ "tag": "vpnrouter-dns-direct", "type": "fakeip", "inet4_range": "198.18.0.0/15" }, {{LocalDns}}] """, domainOutbounds));
        Assert.Equal("fakeip", (string?)FindServer(okRoot, "vpnrouter-dns-direct")["type"]);
    }

    public static IEnumerable<object[]> Native_MigratedFakeIp_Cases =>
    [
        ["Native_MigratedFakeIp_DisabledFalse_OldDnsObject", Cfg($$""" "servers": [{{LocalDns}}], "fakeip": { "enabled": false } """, SocksOutbounds)],
        ["Native_MigratedFakeIp_EnabledV4_Legacy", Cfg($$""" "servers": [{{LegacyFakeIp}}, {{LocalDns}}], "fakeip": { "enabled": true, "inet4_range": "198.18.0.0/15" } """, SocksOutbounds)],
        ["Native_MigratedFakeIp_EnabledBoth_Legacy", Cfg($$""" "servers": [{{LegacyFakeIp}}, {{LocalDns}}], "fakeip": { "enabled": true, "inet4_range": "198.18.0.0/15", "inet6_range": "fc00::/18" } """, SocksOutbounds)],
        ["Native_MigratedFakeIp_TypedAlready", Cfg($$""" "servers": [{ "tag": "fakeip-dns", "type": "fakeip", "inet4_range": "198.18.0.0/15", "inet6_range": "fc00::/18" }, {{LocalDns}}] """, SocksOutbounds)],
    ];

    [Theory]
    [MemberData(nameof(Native_MigratedFakeIp_Cases))]
    public async Task Native_MigratedFakeIp_Check(string caseName, string rawJson)
    {
        _ = caseName;
        var coreExe = Environment.GetEnvironmentVariable("VPNCTL_TEST_CORE");
        Assert.SkipWhen(string.IsNullOrEmpty(coreExe), "VPNCTL_TEST_CORE environment variable not provided");
        Assert.True(File.Exists(coreExe), $"VPNCTL_TEST_CORE executable does not exist at {coreExe}");

        var injectedJson = CustomConfigInjector.Inject(rawJson, [], CreateSettings());
        var tempConfig = Path.Combine(Path.GetTempPath(), $"vpnrouter-native-fakeip-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(tempConfig, injectedJson, TestContext.Current.CancellationToken);
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = coreExe,
                Arguments = $"check -c \"{tempConfig}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            Assert.NotNull(proc);
            var stdoutTask = proc!.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            var stderrTask = proc.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try { await proc.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                throw new TimeoutException($"sing-box check timed out after 15s for: {coreExe}");
            }
            Assert.True(proc.ExitCode == 0, $"sing-box check failed ({proc.ExitCode}):\n{await stdoutTask}\n{await stderrTask}");
        }
        finally
        {
            if (File.Exists(tempConfig)) { try { File.Delete(tempConfig); } catch { } }
        }
    }
}

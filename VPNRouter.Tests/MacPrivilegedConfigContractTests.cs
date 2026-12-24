using System.Text.Json.Nodes;
using VPNRouter.Core.Platform.macOS;
using Xunit;

namespace VPNRouter.Tests;

public class MacPrivilegedConfigContractTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "vpnrouter-mac-contract-" + Guid.NewGuid().ToString("N"));
    private readonly string _geo;
    private readonly string _cache;

    public MacPrivilegedConfigContractTests()
    {
        _geo = Path.Combine(_root, "geo");
        _cache = Path.Combine(_root, "cache");
        Directory.CreateDirectory(_geo);
        Directory.CreateDirectory(_cache);
        File.WriteAllBytes(Path.Combine(_geo, "geo.srs"), new byte[] { (byte)'S', (byte)'R', (byte)'S', 5, 1, 2, 3, 4 });
        File.WriteAllBytes(Path.Combine(_cache, "ad.srs"), new byte[] { (byte)'S', (byte)'R', (byte)'S', 5, 1, 2, 3, 4 });
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private string BuildConfig(string? ruleSetPath = null, string controller = "127.0.0.1:9090")
    {
        var ruleSet = ruleSetPath is null
            ? string.Empty
            : $",\"rule_set\":[{{\"type\":\"local\",\"format\":\"binary\",\"tag\":\"geo\",\"path\":{System.Text.Json.JsonSerializer.Serialize(ruleSetPath)}}}]";
        return
            "{" +
            "\"log\":{\"level\":\"info\",\"output\":\"/Users/alice/Library/Logs/singbox.log\"}," +
            "\"experimental\":{" +
            "\"cache_file\":\"/Users/alice/cache.db\"," +
            "\"services\":[]," +
            "\"clash_api\":{\"external_controller\":\"" + controller + "\",\"secret\":\"0123456789abcdef0123456789abcdef\",\"external_ui\":\"/Users/alice/ui\"}}," +
            "\"inbounds\":[{\"type\":\"tun\",\"tag\":\"tun-in\"}]," +
            "\"route\":{\"final\":\"direct\"" + ruleSet + "}," +
            "\"outbounds\":[{\"type\":\"direct\",\"tag\":\"direct\"}]" +
            "}";
    }

    [Fact]
    public void Prepare_strips_root_write_paths_and_moves_rule_sets_to_root_assets()
    {
        var source = Path.Combine(_geo, "geo.srs");
        var prepared = MacPrivilegedConfigContract.Prepare(BuildConfig(source), 501, _geo, _cache);
        var root = JsonNode.Parse(prepared)!.AsObject();

        Assert.Equal(string.Empty, root["log"]!.AsObject()["output"]!.GetValue<string>());
        var experimental = root["experimental"]!.AsObject();
        Assert.Null(experimental["cache_file"]);
        Assert.Null(experimental["external_ui"]);
        Assert.Null(experimental["services"]);
        Assert.Equal("127.0.0.1:9090",
            experimental["clash_api"]!.AsObject()["external_controller"]!.GetValue<string>());
        var secret = experimental["clash_api"]!.AsObject()["secret"]!.GetValue<string>();
        Assert.True(secret.Length >= 32);
        Assert.Equal(secret,
            JsonNode.Parse(MacPrivilegedConfigContract.EnsureControllerSecret(prepared))!
                ["experimental"]!["clash_api"]!["secret"]!.GetValue<string>());

        var path = root["route"]!.AsObject()["rule_set"]!.AsArray()[0]!.AsObject()["path"]!.GetValue<string>();
        Assert.Equal(MacPrivilegePaths.UserAssetPath(501, "geo.srs"), path);
        Assert.True(MacPrivilegePaths.IsRootAssetPath(path, 501));
    }

    [Theory]
    [InlineData("0.0.0.0:9090")]
    [InlineData("192.168.1.2:9090")]
    [InlineData("example.com:9090")]
    public void Prepare_rejects_non_loopback_controller(string controller)
    {
        Assert.Throws<InvalidOperationException>(() =>
            MacPrivilegedConfigContract.Prepare(BuildConfig(controller: controller), 501, _geo, _cache));
    }

    [Fact]
    public void Prepare_rejects_certificate_paths()
    {
        var json = BuildConfig().Replace(
            "\"outbounds\":[{\"type\":\"direct\",\"tag\":\"direct\"}]",
            "\"outbounds\":[{\"type\":\"direct\",\"tag\":\"direct\",\"tls\":{\"certificate_path\":\"/Users/alice/cert.pem\"}}]",
            StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() =>
            MacPrivilegedConfigContract.Prepare(json, 501, _geo, _cache));
    }

    [Fact]
    public void Prepare_rejects_output_outside_log()
    {
        var json = BuildConfig().Replace(
            "\"outbounds\":[{\"type\":\"direct\",\"tag\":\"direct\"}]",
            "\"outbounds\":[{\"type\":\"direct\",\"tag\":\"direct\",\"output\":\"/tmp/x\"}]",
            StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() =>
            MacPrivilegedConfigContract.Prepare(json, 501, _geo, _cache));
    }

    [Fact]
    public void Prepare_accepts_generated_runtime_components()
    {
        const string json = """
            {
              "inbounds": [{"type":"tun"}],
              "outbounds": [
                {"type":"turnrelay"},{"type":"dnstt"},{"type":"ssh"},{"type":"direct"},{"type":"urltest"},
                {"type":"vless"},{"type":"vmess"},{"type":"hysteria2"},{"type":"tuic"},
                {"type":"shadowsocks"},{"type":"trusttunnel"},{"type":"mieru"},{"type":"selector"}
              ],
              "endpoints": [{"type":"wireguard"}],
              "dns": {"servers":[{"type":"https"},{"type":"local"}]}
            }
            """;

        Assert.NotEmpty(MacPrivilegedConfigContract.Prepare(json, 501, _geo, _cache));
    }

    [Fact]
    public void Prepare_rejects_duplicate_object_keys()
    {
        var json = BuildConfig().Replace(
            "\"external_controller\":\"127.0.0.1:9090\"",
            "\"external_controller\":\"127.0.0.1:9090\"," +
            "\"external_controller\":\"127.0.0.1:9090\"",
            StringComparison.Ordinal);

        var error = Assert.Throws<InvalidOperationException>(() =>
            MacPrivilegedConfigContract.Prepare(json, 501, _geo, _cache));
        Assert.Contains("duplicate", error.Message, StringComparison.Ordinal);
    }
}

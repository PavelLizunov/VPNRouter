using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Platform.macOS;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

public class MacFirewallManagerTests : IDisposable
{
    private const string Anchor = "com.vpnrouter/killswitch";

    private readonly string _cfg =
        Path.Combine(Path.GetTempPath(), "vpnrouter-fw-cfg-" + Guid.NewGuid().ToString("N") + ".json");
    private readonly string _pfconf =
        Path.Combine(Path.GetTempPath(), "vpnrouter-fw-pfconf-" + Guid.NewGuid().ToString("N") + ".conf");
    private readonly string _rules =
        Path.Combine(Path.GetTempPath(), "vpnrouter-fw-rules-" + Guid.NewGuid().ToString("N") + ".conf");
    private readonly string _mainConf =
        Path.Combine(Path.GetTempPath(), "vpnrouter-fw-main-" + Guid.NewGuid().ToString("N") + ".conf");

    private const string StockPfConf =
        "scrub-anchor \"com.apple/*\"\n" +
        "nat-anchor \"com.apple/*\"\n" +
        "rdr-anchor \"com.apple/*\"\n" +
        "dummynet-anchor \"com.apple/*\"\n" +
        "anchor \"com.apple/*\"\n" +
        "load anchor \"com.apple\" from \"/etc/pf.anchors/com.apple\"\n";

    public MacFirewallManagerTests() => File.WriteAllText(_pfconf, StockPfConf);

    public void Dispose()
    {
        try { if (File.Exists(_cfg)) File.Delete(_cfg); } catch { }
        try { if (File.Exists(_pfconf)) File.Delete(_pfconf); } catch { }
        try { if (File.Exists(_rules)) File.Delete(_rules); } catch { }
        try { if (File.Exists(_mainConf)) File.Delete(_mainConf); } catch { }
    }

    private static ProcessResult Ok(string stdout = "", string stderr = "") =>
        new ProcessResult(0, stdout, stderr, TimeSpan.Zero, false);
    private static ProcessResult Fail(string stderr = "privileged helper denied") =>
        new ProcessResult(1, "", stderr, TimeSpan.Zero, false);

    private static string? Op(ProcessRequest call)
    {
        if (call.StdinInput is null) return null;
        using var document = JsonDocument.Parse(call.StdinInput);
        return document.RootElement.GetProperty("op").GetString();
    }

    private static string? Mode(ProcessRequest call)
    {
        if (call.StdinInput is null) return null;
        using var document = JsonDocument.Parse(call.StdinInput);
        return document.RootElement.TryGetProperty("mode", out var mode) ? mode.GetString() : null;
    }

    private static bool IsHelper(ProcessRequest call, string op) =>
        call.ExecutablePath == MacPrivilegePaths.SudoPath
        && call.Arguments.SequenceEqual(new[] { "-n", MacPrivilegePaths.HelperPath })
        && Op(call) == op;

    private static bool IsPfApply(ProcessRequest call, string mode) =>
        IsHelper(call, "pf_apply") && Mode(call) == mode;

    private static bool IsRelease(ProcessRequest call) => IsHelper(call, "pf_release");

    private void WriteConfig(string serverIp) =>
        File.WriteAllText(_cfg, $@"{{ ""outbounds"": [
            {{ ""type"": ""vless"", ""tag"": ""proxy"", ""server"": ""{serverIp}"" }},
            {{ ""type"": ""direct"", ""tag"": ""direct"" }} ] }}");

    private static FakeProcessRunner OkRunner(bool carrierPresent = false)
    {
        var f = new FakeProcessRunner();
        f.OnRun(c => IsHelper(c, "pf_status"),
            Ok(stdout: carrierPresent
                ? "anchor \"com.apple/*\" all\nanchor \"" + Anchor + "\" all\n"
                : "scrub-anchor \"com.apple/*\" all fragment reassemble\nanchor \"com.apple/*\" all\n"));
        f.OnRun(c => IsHelper(c, "pf_enable"), Ok());
        f.OnRun(c => IsHelper(c, "pf_apply"), Ok());
        f.OnRun(IsRelease, Ok());
        return f;
    }

    private MacFirewallManager Sut(FakeProcessRunner fake, string? pfconf = null, string? rulesPath = null, string? mainConfPath = null, Func<string, IReadOnlyList<string>>? hostResolver = null) =>
        new MacFirewallManager(null, fake, _cfg, hostResolver: hostResolver, pfConfPath: pfconf ?? _pfconf, rulesPath: rulesPath ?? _rules, mainConfPath: mainConfPath ?? _mainConf);

    private static void Bind(MacFirewallManager manager, FakeProcessRunner runner)
    {
        runner.OnRun(c => IsHelper(c, "pf_session"), Ok(stdout: """{"pid":391,"start_time":3000}"""));
        manager.TrackRuntimeLaunch(() => "0123456789abcdef0123456789abcdef");
    }

    [Fact]
    public void SplitTunnel_disarms_and_Enable_is_noop()
    {
        WriteConfig("9.9.9.9");
        var fake = OkRunner();
        var sut = Sut(fake);

        sut.CreateBlockRules(new[] { "Discord", "chrome" }, isFullTunnel: false);
        sut.EnableBlockRules();

        Assert.Empty(fake.RunCalls);
    }

    [Fact]
    public void Disable_after_load_requests_typed_release()
    {
        WriteConfig("9.9.9.9");
        var fake = OkRunner(carrierPresent: true);
        var sut = Sut(fake);
        Bind(sut, fake);
        sut.CreateBlockRules(Array.Empty<string>());
        sut.EnableBlockRules();

        sut.DisableBlockRules();

        Assert.Single(fake.RunCalls.Where(IsRelease));
        Assert.DoesNotContain(fake.RunCalls, c => IsPfApply(c, "main"));
    }

    [Fact]
    public void Enable_when_anchor_body_load_fails_releases_and_does_not_claim_block()
    {
        WriteConfig("9.9.9.9");
        var fake = new FakeProcessRunner();
        fake.OnRun(c => IsHelper(c, "pf_enable"), Ok());
        fake.OnRun(c => IsHelper(c, "pf_status"), Ok(stdout: "anchor \"com.apple/*\" all\n"));
        fake.OnRun(c => IsPfApply(c, "anchor"), Fail());
        fake.OnRun(IsRelease, Ok());
        var sut = Sut(fake);

        Bind(sut, fake);
        sut.CreateBlockRules(Array.Empty<string>());
        sut.EnableBlockRules();

        Assert.Single(fake.RunCalls.Where(IsRelease));
        Assert.False(sut.IsLoaded);
    }

    [Fact]
    public void BuildRules_blocks_all_then_passes_loopback_lan_and_servers()
    {
        var rules = MacFirewallManager.BuildRules(new List<string> { "1.2.3.4" });
        Assert.Contains("block drop out all", rules);
        Assert.Contains("pass out quick on lo0", rules);
        Assert.Contains("10.0.0.0/8", rules);
        Assert.Contains("172.16.0.0/12", rules);
        Assert.Contains("192.168.0.0/16", rules);
        Assert.Contains("169.254.0.0/16", rules);
        Assert.Contains("pass out quick inet from any to 100.64.0.0/10", rules);
        Assert.Contains("pass out quick inet6 from any to fe80::/10", rules);
        Assert.Contains("pass out quick inet6 from any to fc00::/7", rules);
        Assert.Contains("pass out quick inet from any to 1.2.3.4", rules);
        Assert.DoesNotContain("set block-policy", rules);
    }

    [Theory]
    [InlineData("disable")]
    [InlineData("delete")]
    [InlineData("dispose")]
    public void Release_failure_remains_retryable(string action)
    {
        var fake = new FakeProcessRunner();
        var fails = true;
        fake.OnRun(IsRelease, _ => Task.FromResult(fails ? Fail() : Ok()));
        fake.OnRun(c => IsHelper(c, "pf_status"), Ok(stdout: $"anchor \"{Anchor}\" all\n"));
        fake.OnRun(c => IsHelper(c, "pf_enable") || IsHelper(c, "pf_apply"), Ok());
        var sut = Sut(fake);
        Bind(sut, fake);
        sut.CreateBlockRules(Array.Empty<string>());
        sut.EnableBlockRules();
        Assert.True(sut.IsLoaded);

        Action release = action switch
        {
            "disable" => sut.DisableBlockRules,
            "delete" => sut.DeleteAllRules,
            _ => sut.Dispose
        };
        release();
        Assert.True(sut.IsLoaded);
        fails = false;
        release();
        release();

        Assert.Equal(2, fake.RunCalls.Count(IsRelease));
        Assert.DoesNotContain(fake.RunCalls, c => IsPfApply(c, "main"));
    }
}

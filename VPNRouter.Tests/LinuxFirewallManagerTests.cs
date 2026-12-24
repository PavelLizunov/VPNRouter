using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Platform.Linux;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

public class LinuxFirewallManagerTests : IDisposable
{
    private readonly string _testDir =
        Path.Combine(Path.GetTempPath(), "vpnrouter-lfw-test-" + Guid.NewGuid().ToString("N"));
    private readonly string _cfg;
    private readonly string _marker;
    private readonly string _ruleset;

    public LinuxFirewallManagerTests()
    {
        Directory.CreateDirectory(_testDir);
        _cfg = Path.Combine(_testDir, "current.json");
        _marker = Path.Combine(_testDir, "engaged.marker");
        _ruleset = Path.Combine(_testDir, "ruleset.conf");
    }

    public void Dispose()
    {
        try { if (File.Exists(_cfg)) File.Delete(_cfg); } catch { }
        try { if (File.Exists(_marker)) File.Delete(_marker); } catch { }
        try { if (File.Exists(_ruleset)) File.Delete(_ruleset); } catch { }
        try { if (Directory.Exists(_testDir)) Directory.Delete(_testDir, true); } catch { }
    }

    private static ProcessResult Ok(string stdout = "", string stderr = "") =>
        new ProcessResult(0, stdout, stderr, TimeSpan.Zero, false);
    private static ProcessResult Fail(string stderr = "sudo: a password is required") =>
        new ProcessResult(1, "", stderr, TimeSpan.Zero, false);

    private void WriteConfig(string serverIp) =>
        File.WriteAllText(_cfg, $@"{{ ""outbounds"": [
            {{ ""type"": ""vless"", ""tag"": ""proxy"", ""server"": ""{serverIp}"" }},
            {{ ""type"": ""direct"", ""tag"": ""direct"" }} ] }}");

    private static FakeProcessRunner OkRunner()
    {
        var f = new FakeProcessRunner();
        f.OnRun(r => r.ExecutablePath == "/usr/bin/sudo", Ok());
        return f;
    }

    private LinuxFirewallManager CreateSut(
        FakeProcessRunner runner,
        Func<string, IReadOnlyList<string>>? hostResolver = null,
        string? rulesetPath = null) =>
        new(null, runner, _cfg, _marker, hostResolver, rulesetPath ?? _ruleset);

    [Fact]
    public void SplitTunnel_disarms_and_Enable_is_noop()
    {
        WriteConfig("9.9.9.9");
        var fake = OkRunner();
        var sut = CreateSut(fake);

        sut.CreateBlockRules(new[] { "Discord", "chrome" }, isFullTunnel: false);
        sut.EnableBlockRules();

        Assert.Empty(fake.RunCalls);
    }

    [Fact]
    public void Disable_after_load_deletes_table()
    {
        WriteConfig("9.9.9.9");
        var fake = OkRunner();
        var sut = CreateSut(fake);
        sut.CreateBlockRules(Array.Empty<string>());
        sut.EnableBlockRules();

        sut.DisableBlockRules();

        Assert.Contains(fake.RunCalls, c =>
            c.Arguments.Contains("delete") && c.Arguments.Contains("table") && c.Arguments.Contains("vpnrouter_ks"));
    }

    [Fact]
    public void Dispose_after_load_deletes_table_antibrick()
    {
        WriteConfig("9.9.9.9");
        var fake = OkRunner();
        var sut = CreateSut(fake);
        sut.CreateBlockRules(Array.Empty<string>());
        sut.EnableBlockRules();

        sut.Dispose();

        Assert.Contains(fake.RunCalls, c =>
            c.Arguments.Contains("delete") && c.Arguments.Contains("table") && c.Arguments.Contains("vpnrouter_ks"));
    }

    [Fact]
    public void BuildRuleset_drops_then_passes_loopback_lan_and_servers()
    {
        var rules = LinuxFirewallManager.BuildRuleset(new List<string> { "1.2.3.4" });
        Assert.Contains("add table inet vpnrouter_ks", rules);
        Assert.Contains("flush table inet vpnrouter_ks", rules);
        Assert.Contains("policy drop", rules);
        Assert.Contains("oif \"lo\" accept", rules);
        Assert.Contains("10.0.0.0/8", rules);
        Assert.Contains("192.168.0.0/16", rules);
        Assert.Contains("1.2.3.4", rules);
    }

    [Fact]
    public void CleanupOrphanedRules_with_marker_deletes_table_and_clears_marker()
    {
        File.WriteAllText(_marker, "engaged");
        var fake = OkRunner();
        var sut = CreateSut(fake);

        sut.CleanupOrphanedRules(null);

        Assert.Contains(fake.RunCalls, c =>
            c.Arguments.Contains("delete") && c.Arguments.Contains("table") && c.Arguments.Contains("vpnrouter_ks"));
        Assert.False(File.Exists(_marker));
    }

    [Fact]
    public void Successful_engage_failed_Disable_keeps_marker_and_allows_retry()
    {
        WriteConfig("9.9.9.9");
        var fake = new FakeProcessRunner();
        var allowDelete = false;
        fake.OnRun(r => r.ExecutablePath == "/usr/bin/sudo" && r.Arguments.Contains("-f"), Ok());
        fake.OnRun(r => r.ExecutablePath == "/usr/bin/sudo" && r.Arguments.Contains("delete"),
            _ => Task.FromResult(allowDelete ? Ok() : Fail("sudoers denied")));
        fake.OnRun(r => r.ExecutablePath == "/usr/bin/sudo" && r.Arguments.Contains("list"), Fail("sudoers denied"));
        var sut = CreateSut(fake);

        sut.CreateBlockRules(Array.Empty<string>());
        sut.EnableBlockRules();
        Assert.True(File.Exists(_marker));

        sut.DisableBlockRules();
        Assert.True(File.Exists(_marker));

        allowDelete = true;
        sut.DisableBlockRules();
        Assert.False(File.Exists(_marker));
        Assert.Equal(2, fake.RunCalls.Count(c => c.Arguments.Contains("delete")));
    }

    [Fact]
    public void UpdateCommittedConfig_MalformedJson_RetainsPriorList()
    {
        WriteConfig("198.51.100.1");
        var fake = OkRunner();
        var sut = CreateSut(fake);

        sut.CreateBlockRules(Array.Empty<string>(), isFullTunnel: true);
        Assert.Equal(new[] { "198.51.100.1" }, sut.ServerIps);

        sut.UpdateCommittedConfig("{ invalid json content", enabledForFullTunnel: true);

        Assert.Equal(new[] { "198.51.100.1" }, sut.ServerIps);
    }
}

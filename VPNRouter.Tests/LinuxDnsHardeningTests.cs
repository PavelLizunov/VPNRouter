using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VPNRouter.Core.Platform.Linux;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

public class LinuxDnsHardeningTests : IDisposable
{
    private readonly string _statePath =
        Path.Combine(Path.GetTempPath(), "vpnrouter-linux-dns-state-" + Guid.NewGuid().ToString("N") + ".json");

    public void Dispose()
    {
        try { if (File.Exists(_statePath)) File.Delete(_statePath); } catch { }
    }

    private static ProcessResult Ok(string stdout = "") => new ProcessResult(0, stdout, "", TimeSpan.Zero, false);

    private const string RouteGetOut =
        "172.19.0.1 dev VPNRouter-TUN src 172.19.0.2 uid 1000 \n    cache \n";

    private FakeProcessRunner BuildFake()
    {
        var fake = new FakeProcessRunner();
        fake.OnRun(r => r.ExecutablePath == "resolvectl" && r.Arguments[0] == "--version", Ok("systemd 255"));
        fake.OnRun(r => r.ExecutablePath == "ip" && r.Arguments.Contains("route"), Ok(RouteGetOut));
        fake.OnRun(r => r.ExecutablePath == "ip" && r.Arguments.Contains("link"), Ok("[{\"linkinfo\":{\"info_kind\":\"tun\"}}]"));
        fake.OnRun(r => r.ExecutablePath == "resolvectl", Ok());
        return fake;
    }

    [Fact]
    public void Apply_pins_tun_link_dns_via_resolvectl()
    {
        var fake = BuildFake();
        var sut = new LinuxDnsHardening(fake, _statePath);

        sut.Apply("172.19.0.1", null);

        var dns = fake.RunCalls.FirstOrDefault(c =>
            c.ExecutablePath == "resolvectl" && c.Arguments.Contains("dns"));
        Assert.NotNull(dns);
        Assert.Equal(new[] { "--no-ask-password", "dns", "VPNRouter-TUN", "172.19.0.1" }, dns!.Arguments.ToArray());
    }

    [Fact]
    public void Apply_never_pins_dns_to_a_physical_link_when_tun_does_not_arrive()
    {
        var fake = new FakeProcessRunner();
        fake.OnRun(r => r.ExecutablePath == "resolvectl", Ok());
        fake.OnRun(r => r.ExecutablePath == "ip" && r.Arguments.Contains("route"), Ok("172.19.0.2 via 192.168.0.1 dev ens18"));
        fake.OnRun(r => r.ExecutablePath == "ip" && r.Arguments.Contains("link"), Ok("[{\"linkinfo\":{\"info_kind\":\"ether\"}}]"));

        new LinuxDnsHardening(fake, _statePath).Apply("172.19.0.2", null);

        Assert.Equal(20, fake.RunCalls.Count(c => c.ExecutablePath == "ip" && c.Arguments.Contains("route")));
        Assert.DoesNotContain(fake.RunCalls, c => c.Arguments.Contains("dns") || c.Arguments.Contains("domain"));
        Assert.False(File.Exists(_statePath));
    }

    [Fact]
    public void RestoreStrandedIfAny_reverts_when_sentinel_present()
    {
        File.WriteAllText(_statePath, "{\"Interface\":\"VPNRouter-TUN\"}");
        var fake = BuildFake();
        var sut = new LinuxDnsHardening(fake, _statePath);

        sut.RestoreStrandedIfAny(null);

        Assert.Contains(fake.RunCalls, c =>
            c.ExecutablePath == "resolvectl" && c.Arguments.Contains("revert"));
        Assert.False(File.Exists(_statePath));
    }
}

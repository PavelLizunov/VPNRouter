using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public class FirewallManagerProcessRunnerWireShapeTests
{
    private static async Task WithFakeRunnerAsync(
        FakeProcessRunner fake,
        Func<Task> body)
    {
        var previous = FirewallManager.Runner;
        FirewallManager.Runner = fake;
        try { await body(); }
        finally { FirewallManager.Runner = previous; }
    }

    [Fact]
    public async Task EnableDnsLockdownAsync_BlockRulesUseComplementRemoteIp()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "EnableDnsLockdownAsync is Windows-only (netsh)");

        var fake = new FakeProcessRunner();
        fake.OnRun(_ => true,
            new ProcessResult(0, "", "", TimeSpan.FromMilliseconds(10), false));

        await WithFakeRunnerAsync(fake, async () =>
        {
            await FirewallManager.EnableDnsLockdownAsync(
                logger: null, tunCidr: "172.19.0.1/30");
        });

        Assert.Equal(7, fake.RunCalls.Count);

        var expectedRange = "remoteip=0.0.0.0-172.18.255.255,172.19.0.4-255.255.255.255";
        var ipv4BlockCalls = fake.RunCalls.Skip(1).Take(3).ToList();
        foreach (var call in ipv4BlockCalls)
        {
            Assert.Equal("netsh.exe", call.ExecutablePath);
            Assert.Contains("action=block", call.Arguments);
            Assert.Contains(expectedRange, call.Arguments);
        }

        Assert.Contains(ipv4BlockCalls, c =>
            c.Arguments.Contains("protocol=UDP") && c.Arguments.Contains("remoteport=53"));
        Assert.Contains(ipv4BlockCalls, c =>
            c.Arguments.Contains("protocol=TCP") && c.Arguments.Contains("remoteport=53"));
        Assert.Contains(ipv4BlockCalls, c =>
            c.Arguments.Contains("protocol=TCP") && c.Arguments.Contains("remoteport=853"));

        var ipv6BlockCalls = fake.RunCalls.Skip(4).Take(3).ToList();
        foreach (var call in ipv6BlockCalls)
        {
            Assert.Equal("netsh.exe", call.ExecutablePath);
            Assert.Contains("action=block", call.Arguments);
            Assert.Contains("remoteip=2000::/3", call.Arguments);
        }
        Assert.Contains(ipv6BlockCalls, c =>
            c.Arguments.Contains("protocol=UDP") && c.Arguments.Contains("remoteport=53"));
        Assert.Contains(ipv6BlockCalls, c =>
            c.Arguments.Contains("protocol=TCP") && c.Arguments.Contains("remoteport=53"));
        Assert.Contains(ipv6BlockCalls, c =>
            c.Arguments.Contains("protocol=TCP") && c.Arguments.Contains("remoteport=853"));
    }

    [Fact]
    public async Task DisableDnsLockdownAsync_DeletesAllNineRuleNames()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "DisableDnsLockdownAsync is Windows-only (netsh)");

        var fake = new FakeProcessRunner();
        fake.OnRun(_ => true,
            new ProcessResult(0, "Ok.", "", TimeSpan.FromMilliseconds(5), false));

        await WithFakeRunnerAsync(fake, async () =>
        {
            await FirewallManager.DisableDnsLockdownAsync(logger: null);
        });

        Assert.Equal(9, fake.RunCalls.Count);
        foreach (var call in fake.RunCalls)
        {
            Assert.Equal("netsh.exe", call.ExecutablePath);
            Assert.Contains("delete", call.Arguments);
            Assert.Contains("rule", call.Arguments);
            Assert.Contains(call.Arguments,
                arg => arg.StartsWith("name=", StringComparison.OrdinalIgnoreCase));
        }

        var allArgs = fake.RunCalls.SelectMany(c => c.Arguments).ToList();
        Assert.Contains("name=VPNRouter-DnsLockdown-UDP53-v6", allArgs);
        Assert.Contains("name=VPNRouter-DnsLockdown-TCP53-v6", allArgs);
        Assert.Contains("name=VPNRouter-DnsLockdown-TCP853-v6", allArgs);
    }
}

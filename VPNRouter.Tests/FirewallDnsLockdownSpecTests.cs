using System;
using System.IO;
using System.Linq;
using System.Security.Principal;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public sealed class FirewallDnsLockdownSpecTests
{
    private const string Range = "0.0.0.0-172.18.255.255,172.19.0.4-255.255.255.255";

    [Fact]
    public void Specs_AreTheSevenRulesOfTheLockdown_WithTheirPortsProtocolsAndActions()
    {
        var specs = FirewallManager.BuildDnsLockdownSpecs(Range);

        Assert.Equal(7, specs.Count);
        var allow = Assert.Single(specs, s => s.Allow);
        Assert.Equal(("UDP", "53", "127.0.0.1"), (allow.Protocol, allow.RemotePorts, allow.RemoteAddresses));

        var blocks = specs.Where(s => !s.Allow).ToList();
        Assert.Equal(6, blocks.Count);
        Assert.Contains(blocks, s => s.Protocol == "UDP" && s.RemotePorts == "53" && s.RemoteAddresses == Range);
        Assert.Contains(blocks, s => s.Protocol == "TCP" && s.RemotePorts == "53" && s.RemoteAddresses == Range);
        Assert.Contains(blocks, s => s.Protocol == "TCP" && s.RemotePorts == "853" && s.RemoteAddresses == Range);
        Assert.Contains(blocks, s => s.Protocol == "UDP" && s.RemotePorts == "53" && s.RemoteAddresses == "2000::/3");
        Assert.Contains(blocks, s => s.Protocol == "TCP" && s.RemotePorts == "53" && s.RemoteAddresses == "2000::/3");
        Assert.Contains(blocks, s => s.Protocol == "TCP" && s.RemotePorts == "853" && s.RemoteAddresses == "2000::/3");
    }

    [Fact]
    public void Teardown_NamesCoverEverySpecAndTheLegacyTunRules()
    {
        var specNames = FirewallManager.BuildDnsLockdownSpecs(Range).Select(s => s.Name).ToList();

        Assert.Equal(9, FirewallManager.DnsLockdownRuleNames.Length);
        Assert.All(specNames, n => Assert.Contains(n, FirewallManager.DnsLockdownRuleNames));
    }
}

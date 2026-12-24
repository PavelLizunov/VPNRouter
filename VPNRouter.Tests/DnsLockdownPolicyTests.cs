#nullable enable

using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public class DnsLockdownPolicyTests
{
    [Theory]
    [InlineData(false, false, false, DnsLockdownAction.None)]
    [InlineData(false, true,  false, DnsLockdownAction.None)]
    [InlineData(false, false, true,  DnsLockdownAction.Disable)]
    [InlineData(false, true,  true,  DnsLockdownAction.Disable)]
    [InlineData(true,  false, false, DnsLockdownAction.None)]
    [InlineData(true,  true,  false, DnsLockdownAction.Enable)]
    [InlineData(true,  false, true,  DnsLockdownAction.Disable)]
    [InlineData(true,  true,  true,  DnsLockdownAction.None)]
    public void Decide_FullTruthTable(bool settingEnabled, bool tunnelServing, bool effective, DnsLockdownAction expected)
    {
        Assert.Equal(expected, DnsLockdownPolicy.Decide(settingEnabled, tunnelServing, effective));
    }
}

using VPNRouter.Core.Platform.macOS;
using Xunit;

namespace VPNRouter.Tests;

public class MacPrivilegePolicyTests
{
    [Fact]
    public void Render_has_one_exact_helper_rule_and_no_wildcards()
    {
        var policy = MacPrivilegePolicy.Render("alice");

        Assert.Contains(MacPrivilegePaths.PolicyHeader, policy);
        Assert.Contains(
            "alice ALL=(root) NOPASSWD: /Library/PrivilegedHelperTools/com.vpnrouter.privileged",
            policy);
        Assert.DoesNotContain("*", policy);
        Assert.DoesNotContain("/Users/", policy);
        Assert.DoesNotContain("sing-box", policy);
        Assert.DoesNotContain("pfctl", policy);
        Assert.DoesNotContain("/bin/kill", policy);
        Assert.Single(policy.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(line => !line.StartsWith('#')));
        Assert.True(MacPrivilegePolicy.IsManagedPolicy(policy));
    }

    [Theory]
    [InlineData("")]
    [InlineData("alice bob")]
    [InlineData("alice\n")]
    [InlineData("alice\nroot ALL=(root) NOPASSWD: ALL")]
    [InlineData("alice:root")]
    [InlineData("alice,root")]
    [InlineData("alice*")]
    public void Render_rejects_unsafe_principals(string user)
    {
        Assert.Throws<ArgumentException>(() => MacPrivilegePolicy.Render(user));
    }
}

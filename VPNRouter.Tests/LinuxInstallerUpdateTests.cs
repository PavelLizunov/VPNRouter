using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

[Trait("Category", "Unit")]
[Trait("Layer", "Core")]
public sealed class LinuxInstallerUpdateTests
{
    [Fact]
    public void LinuxUpdate_RejectsDpkgOwnershipWithAptInstructions()
    {
        var error = Assert.Throws<InvalidOperationException>(() => UpdateChecker.EnsureDpkgAllowsSelfUpdate(0));
        Assert.Equal(VPNRouter.Core.Localization.Strings.DpkgManualUpdate, error.Message);
        Assert.Contains("dpkg", error.Message);
        Assert.Contains("sudo apt install --only-upgrade vpnrouter", error.Message);
    }

    [Fact]
    public void LinuxUpdate_AllowsAnUnownedPayload()
    {
        UpdateChecker.EnsureDpkgAllowsSelfUpdate(1);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public void LinuxUpdate_RejectsAnUnverifiedOwnershipCheck(int exitCode)
    {
        Assert.Throws<InvalidOperationException>(() => UpdateChecker.EnsureDpkgAllowsSelfUpdate(exitCode));
    }

    [Fact]
    public void DpkgOwnershipIsCheckedBeforeRawPublication()
    {
        var updater = Read("VPNRouter.Core/Services/UpdateChecker.Apply.cs");
        AssertBefore(updater, "EnsureDpkgAllowsSelfUpdate(exit)", "ProcessOwnership.FindOwnedSingBox");
        AssertBefore(updater, "EnsureDpkgAllowsSelfUpdate(exit)", "RunLegacyPrivilegedSteps(");
        var helper = Read("packaging/linux/vpnrouter-update-helper");
        AssertBefore(helper, "dpkg-query --search -- \"${DST%/}/VPNRouter.App\"", "--vpnrouter-internal-signal-owned-v1");
        AssertBefore(helper, "Update it through APT.\" >&2; exit 7", "cp -rfT");
    }

    [Theory]
    [InlineData("postinst", "$SINGBOX", 1)]
    [InlineData("vpnrouter-update-helper", "$DST/sing-box", 8)]
    public void CapabilitiesMustBeAppliedAndVerifiedBeforeSuccess(string file, string binary, int failureExit)
    {
        var script = Read("packaging/linux/" + file);
        Assert.Contains("capabilities=cap_net_admin,cap_net_bind_service=+eip", script, StringComparison.Ordinal);
        Assert.Contains($"! setcap \"$capabilities\" \"{binary}\" || ! setcap -v \"$capabilities\" \"{binary}\"", script,
            StringComparison.Ordinal);
        AssertBefore(script, $"exit {failureExit}", "exit 0");
        Assert.DoesNotMatch(@"setcap[^\n]*\|\|\s*true", script);
    }

    private static void AssertBefore(string script, string first, string second)
    {
        var firstIndex = script.IndexOf(first, StringComparison.Ordinal);
        Assert.True(firstIndex >= 0 && firstIndex < script.IndexOf(second, StringComparison.Ordinal),
            $"Expected {first} before {second}.");
    }

    private static string Read(string relativePath)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "VPNRouter.sln")))
                return File.ReadAllText(Path.Combine(directory.FullName, relativePath));
        }
        throw new InvalidOperationException("Repository root not found.");
    }
}

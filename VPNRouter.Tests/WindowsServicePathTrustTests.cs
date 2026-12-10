using System.Security.AccessControl;
using System.Security.Principal;
using VPNRouter.Core;
using Xunit;

namespace VPNRouter.Tests;

public sealed class WindowsServicePathTrustTests
{
    [Theory]
    [InlineData("O:SYD:P(A;;FA;;;SY)(A;;FA;;;BA)", true)]
    [InlineData("O:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FRFX;;;BU)", true)]
    [InlineData("O:BUD:P(A;;FA;;;SY)(A;;FA;;;BA)", false)]
    [InlineData("O:SYD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FW;;;BU)", false)]
    [InlineData("O:SYD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;GW;;;AU)", false)]
    [InlineData("O:SYD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;0x40;;;WD)", false)]
    public void HasSafePermissions_RequiresTrustedOwnerAndRejectsNonAdminWrites(string sddl, bool accepted)
    {
        if (!OperatingSystem.IsWindows()) return;

        Assert.Equal(accepted,
            WindowsServicePathTrust.HasSafePermissions(new RawSecurityDescriptor(sddl), restrictWrites: true));
    }

    [Fact]
    public void HasSafePermissions_RejectsNullDaclAndAncestorsThatAllowReplacement()
    {
        if (!OperatingSystem.IsWindows()) return;

        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var noDacl = new RawSecurityDescriptor(ControlFlags.None, system, null, null, null);
        var replaceable = new RawSecurityDescriptor("O:SYD:P(A;;FA;;;SY)(A;;0x40;;;BU)");
        var allowsSiblingCreation = new RawSecurityDescriptor("O:SYD:P(A;;FA;;;SY)(A;;0x4;;;BU)");

        Assert.False(WindowsServicePathTrust.HasSafePermissions(noDacl, restrictWrites: true));
        Assert.False(WindowsServicePathTrust.HasSafePermissions(replaceable, restrictWrites: false));
        Assert.True(WindowsServicePathTrust.HasSafePermissions(allowsSiblingCreation, restrictWrites: false));
        Assert.False(WindowsServicePathTrust.HasSafePermissions(allowsSiblingCreation, restrictWrites: true));
    }

    [Fact]
    public void HasSafePermissions_AllowsWindowsServicingOnlyForSystemManagedPaths()
    {
        if (!OperatingSystem.IsWindows()) return;

        const string servicing = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";
        var descriptor = new RawSecurityDescriptor($"O:SYD:P(A;;FA;;;SY)(A;;FA;;;{servicing})");

        Assert.True(WindowsServicePathTrust.HasSafePermissions(descriptor, restrictWrites: true,
            trustServicingAccount: true));
        Assert.False(WindowsServicePathTrust.HasSafePermissions(descriptor, restrictWrites: true));
    }

    [Theory]
    [InlineData(@"bin\sing-box.exe")]
    [InlineData(@"\\example.invalid\share\sing-box.exe")]
    [InlineData(@"C:\ProgramData\VPNRouter\bin\sing-box.exe:alternate")]
    public void Verify_RejectsRelativeRemoteAndAlternateStreamPaths(string path)
    {
        if (!OperatingSystem.IsWindows()) return;

        Assert.Throws<UnauthorizedAccessException>(() => WindowsServicePathTrust.Verify(path, directory: false));
    }
}

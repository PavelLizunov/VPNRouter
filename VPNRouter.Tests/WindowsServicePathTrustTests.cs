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
}

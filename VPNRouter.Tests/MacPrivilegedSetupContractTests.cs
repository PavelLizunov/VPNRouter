using VPNRouter.Core.Platform.macOS;
using Xunit;

namespace VPNRouter.Tests;

public class MacPrivilegedSetupContractTests
{
    [Fact]
    public void Installer_command_rejects_unsafe_user_name()
    {
        Assert.Throws<ArgumentException>(() => MacPrivilegedSetup.BuildInstallerCommand(
            "#!/bin/bash\n", MacPrivilegePolicy.Render("alice"), "/a/helper", "/a/sing-box",
            new string('a', 64), new string('b', 64), "2.50.6", "alice bob"));
    }
}

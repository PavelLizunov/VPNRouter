using VPNRouter.Core.Platform.macOS;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public class MacPrivilegedSourceContractTests
{
    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "VPNRouter.sln")))
                return dir.FullName;
        }
        throw new InvalidOperationException("Could not locate the repository root.");
    }

    private static string Read(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray()));

    [Fact]
    public void Embedded_installer_matches_the_source_and_is_frozen_in_the_command()
    {
        var script = MacPrivilegedSetup.ReadInstallerScript();
        Assert.Equal(
            Read("packaging", "macos", "install-privileged.sh").Replace("\r\n", "\n", StringComparison.Ordinal),
            script.Replace("\r\n", "\n", StringComparison.Ordinal));

        var command = MacPrivilegedSetup.BuildInstallerCommand(script, MacPrivilegePolicy.Render("alice"),
            "/Applications/fixture/helper", "/Applications/fixture/sing-box",
            new string('a', 64), new string('b', 64), "2.51.0-r1", "alice");
        var payload = command.Split('\'')[1];
        Assert.Equal(script, System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
    }
}

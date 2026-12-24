using System.Xml.Linq;
using YamlDotNet.RepresentationModel;

namespace VPNRouter.Tests;

public sealed class ReleaseToolingContractTests
{
    [Fact]
    public void WindowsInstaller_IsValidWindowsPowerShell()
    {
        if (!OperatingSystem.IsWindows()) return;

        var shell = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            "WindowsPowerShell", "v1.0", "powershell.exe");
        var startInfo = new System.Diagnostics.ProcessStartInfo(shell)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-Command");
        startInfo.ArgumentList.Add("$t=$null;$e=$null;[Management.Automation.Language.Parser]::ParseFile($env:VPNROUTER_INSTALLER_PARSE_PATH,[ref]$t,[ref]$e)|Out-Null;if($e.Count){$e|ForEach-Object{$_.Message}|Write-Error;exit 1}");
        startInfo.Environment["VPNROUTER_INSTALLER_PARSE_PATH"] =
            Path.Combine(FindRoot(), "packaging", "windows", "install.ps1");

        using var process = System.Diagnostics.Process.Start(startInfo);
        Assert.NotNull(process);
        Assert.True(process!.WaitForExit(30_000), "PowerShell parser timed out.");
        var stderr = process.StandardError.ReadToEnd();
        Assert.True(process.ExitCode == 0, stderr);
    }

    [Theory]
    [InlineData("Test-InstallerPrepare.ps1")]
    [InlineData("Test-RepairEnvironment.ps1")]
    [InlineData("Test-InstallerRepair.ps1")]
    [InlineData("Test-WindowsUpdatePublisher.ps1")]
    [InlineData("Test-RollbackRelaunch.ps1")]
    [InlineData("Test-DeferredRollback.ps1")]
    public async Task WindowsMaintenanceFixtureCompletes(string fixture)
    {
        if (!OperatingSystem.IsWindows()) return;
        var info = new System.Diagnostics.ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            RedirectStandardError = true,
        };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File",
                     Path.Combine(FindRoot(), "VPNRouter.Tests", "Windows", fixture) })
            info.ArgumentList.Add(arg);
        using var process = System.Diagnostics.Process.Start(info)!;
        var stderr = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        if (!process.WaitForExit(fixture == "Test-DeferredRollback.ps1" ? 90_000 : 30_000))
        {
            process.Kill();
            Assert.Fail($"{fixture} timed out.");
        }
        Assert.True(process.ExitCode == 0, await stderr);
    }

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "VPNRouter.sln")))
                return dir.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate the repository root.");
    }
}

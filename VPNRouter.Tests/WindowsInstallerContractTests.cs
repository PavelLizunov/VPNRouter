#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace VPNRouter.Tests;

/// <summary>
/// Text contract of the Windows installer (packaging/windows/vpnrouter.iss, tools/build-installer.ps1,
/// packaging/windows/installer/stop-vpnrouter.ps1). The installer itself is compiled with Inno Setup on a Windows worker;
/// these checks keep the promises of the owner-approved proposal from drifting: machine-wide install, every system-level
/// task off by default, the zip layout and the in-app updater left working, cleanup on uninstall, data kept by default.
/// </summary>
[Trait("Category", "Unit")]
[Trait("Layer", "Core")]
public sealed class WindowsInstallerContractTests
{
    private static string Root { get; } = FindRepoRoot();

    private static string Iss => File.ReadAllText(Path.Combine(Root, "packaging", "windows", "vpnrouter.iss"));

    private static string StopScript => File.ReadAllText(Path.Combine(Root, "packaging", "windows", "installer", "stop-vpnrouter.ps1"));

    private static string Section(string name)
    {
        var text = Iss;
        var start = text.IndexOf($"[{name}]", StringComparison.Ordinal);
        Assert.True(start >= 0, $"[{name}] section is missing");
        var next = text.IndexOf("\n[", start + 1, StringComparison.Ordinal);
        return next < 0 ? text[start..] : text[start..next];
    }

    [Fact]
    public void Uninstall_RemovesTheUpdaterArtifactsButNeverTheData()
    {
        var delete = Section("UninstallDelete");
        foreach (var entry in new[] { @"{app}\app", @"{app}\app.bak", @"{app}\app.bak.tmp", @"{app}\app.bak.id", @"{app}\.update-backup.lock" })
            Assert.Contains($"Name: \"{entry}\"", delete);
        Assert.DoesNotContain("{commonappdata}", delete);

        var code = Section("Code");
        Assert.Contains("SwitchPresent('DELETEDATA')", code);
        Assert.Contains("MB_DEFBUTTON2", code);
    }

    [Fact]
    public void StopScript_NeverStopsAnythingByNameAlone()
    {
        var script = StopScript;
        Assert.Contains("ExecutablePath", script);
        Assert.DoesNotMatch(new Regex(@"taskkill|Get-Process\s+-Name|Stop-Process\s+-Name", RegexOptions.IgnoreCase), script);
        Assert.Contains("unins", script);
        Assert.Contains("exit 10", script);
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "VPNRouter.sln")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        return directory!.FullName;
    }
}

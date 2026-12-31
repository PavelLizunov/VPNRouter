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

    private static string BuildScript => File.ReadAllText(Path.Combine(Root, "tools", "build-installer.ps1"));

    private static string Section(string name)
    {
        var text = Iss;
        var start = text.IndexOf($"[{name}]", StringComparison.Ordinal);
        Assert.True(start >= 0, $"[{name}] section is missing");
        var next = text.IndexOf("\n[", start + 1, StringComparison.Ordinal);
        return next < 0 ? text[start..] : text[start..next];
    }

    [Fact]
    public void Setup_IsMachineWideWithAFixedAppId()
    {
        var setup = Section("Setup");
        Assert.Contains("AppId={{BAAAEA6C-F1D8-4D34-B00D-91EC746D8527}", setup);
        Assert.Contains("PrivilegesRequired=admin", setup);
        Assert.Contains(@"DefaultDirName={autopf}\VPNRouter", setup);
        Assert.Contains("ArchitecturesInstallIn64BitMode=x64compatible", setup);
        Assert.Contains("OutputBaseFilename=VPNRouter-Setup-v{#AppVersion}", setup);
    }

    [Fact]
    public void Tasks_EverythingThatChangesTheSystemIsOffByDefault()
    {
        var tasks = Section("Tasks").Split('\n').Where(l => l.TrimStart().StartsWith("Name:", StringComparison.Ordinal)).ToList();
        foreach (var name in new[] { "desktopicon", "autostart", "service", "defender" })
        {
            var line = Assert.Single(tasks, l => l.Contains($"Name: \"{name}\"", StringComparison.Ordinal));
            Assert.Contains("Flags: unchecked", line);
        }
    }

    [Fact]
    public void Payload_KeepsTheZipLayoutAndTheShortcutTargetTheAppSelfHealsTo()
    {
        Assert.Contains("Source: \"{#PayloadDir}\\*\"; DestDir: \"{app}\"; Flags: recursesubdirs createallsubdirs ignoreversion", Section("Files"));
        var icons = Section("Icons");
        Assert.Contains("Name: \"{commonprograms}\\VPNRouter\"; Filename: \"{app}\\app\\VPNRouter.GUI.exe\"", icons);
        Assert.Contains("WorkingDir: \"{app}\\app\"", icons);
        // A staging or scratch install must not overwrite the shared Start Menu shortcut of a real install.
        Assert.Matches(new Regex(@"\{commonprograms\}\\VPNRouter[^\r\n]*Check: SystemChangesAllowed"), icons);
        foreach (var section in new[] { "Registry", "Run" })
            Assert.Contains("Tasks: defender; Check: SystemChangesAllowed", Section(section));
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
    public void Uninstall_RunsTheCleanupCommandUnlessSkipped()
    {
        var code = Section("Code");
        Assert.Contains("'cleanup '", code);
        Assert.Contains("SwitchPresent('NOCLEANUP')", code);
        Assert.Contains("CLEANUPARGS", code);
    }

    [Fact]
    public void SystemLevelSteps_AreSkippedWhenNoSystemChangesIsGiven()
    {
        var code = Section("Code");
        Assert.Contains("not SwitchPresent('NOSYSTEMCHANGES')", code);
        Assert.Matches(new Regex(@"ssPostInstall\)\s+and\s+SystemChangesAllowed.*?MigrateOldScriptInstall;.*?RestrictDataDirectoryAcl;", RegexOptions.Singleline), code);
        Assert.Contains("if SystemChangesAllowed then", code);
        Assert.Contains("-DataDir", code);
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

    [Fact]
    public void Languages_EnglishAndRussianHaveTheSameCustomMessages()
    {
        var iss = Iss;
        Assert.Contains("Name: \"english\"", iss);
        Assert.Contains("Name: \"russian\"", iss);
        var english = Regex.Matches(iss, @"^english\.(\w+)=", RegexOptions.Multiline).Select(m => m.Groups[1].Value).OrderBy(s => s).ToList();
        var russian = Regex.Matches(iss, @"^russian\.(\w+)=", RegexOptions.Multiline).Select(m => m.Groups[1].Value).OrderBy(s => s).ToList();
        Assert.NotEmpty(english);
        Assert.Equal(english, russian);
    }

    [Fact]
    public void BuildScript_TakesTheSameVersionShapeAsInstallPs1AndUploadsNothing()
    {
        var script = BuildScript;
        Assert.Contains(@"[ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+(?:-r[1-9][0-9]*)?$')]", script);
        Assert.DoesNotMatch(new Regex(@"gh\s+release|Invoke-RestMethod|Invoke-WebRequest|\-Upload", RegexOptions.IgnoreCase), script);
        Assert.Contains("VPNRouter-Setup-v$Version.exe", script);
        Assert.Contains(".sha256", script);
    }

    [Fact]
    public void ZapretUpgradeChecksOwnershipBeforeStoppingAndMigratesWithoutLaunchingTheGui()
    {
        var prepare = Iss[Iss.IndexOf("function PrepareToInstall", StringComparison.Ordinal)..];
        int guard = prepare.IndexOf("PrepareZapretUpgrade('VPNRouter')", StringComparison.Ordinal);
        int desktopStop = prepare.IndexOf("WizardDirValue, False, True", StringComparison.Ordinal);
        int serviceStop = prepare.IndexOf("WizardDirValue, False, False", StringComparison.Ordinal);
        Assert.True(desktopStop >= 0 && desktopStop < guard && guard < serviceStop);
        Assert.Contains("if SystemChangesAllowed then", prepare);
        Assert.Contains("Code = 11 then Result := CustomMessage('QuitForZapret')", prepare);
        Assert.DoesNotContain("Tasks: service", Section("Run"));
        Assert.Matches(@"(?s)WizardIsTaskSelected\('service'\).*?-InstallService.*?else if ServiceWasRunning.*?-RestartService.*?else\s+Exit;", prepare);
        Assert.Matches(@"(?s)ssPostInstall\) and SystemChangesAllowed.*?FinishZapretUpgrade;\s+StartVpnrouterService;", prepare);
        Assert.Matches(@"(?s)ewWaitUntilTerminated, Code\)\) or \(Code <> 0\).*?ServiceStartFailed := True;", prepare);
        Assert.Contains("if ServiceStartFailed then Result := 20", prepare);
        if (!OperatingSystem.IsWindows()) return;
        var ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var info = new System.Diagnostics.ProcessStartInfo(ps) { UseShellExecute = false };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File",
                     Path.Combine(Root, "VPNRouter.Tests", "Windows", "Test-ZapretMaintenance.ps1") })
            info.ArgumentList.Add(arg);
        using var process = System.Diagnostics.Process.Start(info)!;
        Assert.True(process.WaitForExit(30_000));
        Assert.Equal(0, process.ExitCode);
    }

    [Fact]
    public void GitIgnore_ReIncludesTheBuildScript()
    {
        var ignore = File.ReadAllText(Path.Combine(Root, ".gitignore"));
        Assert.Contains("!tools/build-installer.ps1", ignore);
    }

    [Fact]
    public void Upgrade_StopsTheSplitTunnelDriverThatLocksItsFile()
    {
        // The owner saw "DeleteFile: code 5" on app\driver\mullvad-split-tunnel.sys: a loaded kernel driver locks its file.
        Assert.Contains("mullvad-split-tunnel", StopScript);
        Assert.Contains("Stop-Service -Name 'mullvad-split-tunnel'", StopScript);
        Assert.Contains("Test-ProcessImage", StopScript);
        Assert.Matches(@"(?s)\$i -lt 20.*?\$driverStopped = \$true.*?if \(!\$driverStopped\) \{ throw", StopScript);
        Assert.Contains("restartreplace", File.ReadAllText(Path.Combine(Root, "packaging", "windows", "vpnrouter.iss")));
        var updater = File.ReadAllText(Path.Combine(Root, "packaging", "windows", "installer", "publish-windows-update.ps1"));
        Assert.Contains("stop-vpnrouter.ps1", updater);
        Assert.DoesNotContain("taskkill /IM", updater, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WebUninstaller_PreservesTheRetryEntryWhenPayloadDeletionFails()
    {
        var script = File.ReadAllText(Path.Combine(Root, "packaging", "windows", "uninstall.ps1"));
        var purge = script.IndexOf("Warn \"Retained files for $operation", StringComparison.Ordinal);
        var removeFiles = script.IndexOf("Remove-Item -LiteralPath $InstallRoot", StringComparison.Ordinal);
        var guard = script.IndexOf("if ($incomplete) {", StringComparison.Ordinal);
        var shortcut = script.IndexOf("Remove-Item -LiteralPath $lnkPath", StringComparison.Ordinal);
        var registration = script.IndexOf("Remove-Item -LiteralPath $UninstallKey", StringComparison.Ordinal);
        Assert.True(purge >= 0 && purge < removeFiles && removeFiles < guard && guard < shortcut && shortcut < registration);
        Assert.Contains("$incomplete = $true", script[purge..removeFiles]);
        Assert.Contains("$incomplete = $true", script[removeFiles..guard]);
        Assert.Contains("exit 1", script[guard..shortcut]);
    }

    [Fact]
    public void Diagnose_UsesAuthenticatedLoopbackRequestsAndRedactsReportText()
    {
        var script = File.ReadAllText(Path.Combine(Root, "packaging", "windows", "diagnose.ps1"));
        Assert.Contains(@"\A(?:127\.0\.0\.1|\[::1\]|localhost):([1-9][0-9]{0,4})\z", script);
        Assert.Contains("$controller -replace '^localhost:', '127.0.0.1:'", script);
        Assert.Contains("if (!$clashBase) { return", script);
        Assert.Contains("$request.Proxy = $null", script);
        Assert.Contains("$request.AllowAutoRedirect = $false", script);
        Assert.Contains("$request.Headers['Authorization'] = \"Bearer $clashSecret\"", script);
        Assert.Contains("$clashSecret = $controller.secret", script);
        Assert.Contains("$text.Replace($clashSecret, '[redacted]')", script);
        Assert.Contains("$s = Protect-ReportText $s; Write-Host $s", script);
        Assert.Contains("$detail = Protect-ReportText $detail", script);
        Assert.DoesNotContain("$_.Exception.Message", script);
        Assert.Contains("Invoke-ClashProbe '/version'", script);
        Assert.Contains("Invoke-ClashProbe \"/proxies/proxy/delay?", script);
        Assert.Contains("Invoke-ClashProbe '/connections'", script);
        Assert.Contains("$delayProbe.Status -in @(401, 403)", script);
        Assert.Contains("if ($clashAuthFailed)", script);
        Assert.Contains("} elseif ($delayFailed) {", script);
    }

    [Fact]
    public void FinishPage_LaunchesTheAppAsTheElevatedInstallerUser()
    {
        // A postinstall entry runs as the original, non-elevated user by default; the app then has to elevate itself with a UAC prompt of its
        // own, which the owner never saw: the app did not start after the install. The installer is already elevated, so launch it as that user.
        var launch = Section("Run").Split('\n').Single(l => l.Contains("VPNRouter.GUI.exe", StringComparison.Ordinal));
        Assert.Contains("postinstall", launch);
        Assert.Contains("runascurrentuser", launch);
        Assert.DoesNotContain("runasoriginaluser", launch);
    }

    [Fact]
    public void ReleaseTooling_ShipsTheInstallerWithItsSidecar()
    {
        var buildPs1 = File.ReadAllText(Path.Combine(Root, "build.ps1"));
        Assert.Contains("tools\\build-installer.ps1", buildPs1);
        Assert.Contains("[switch]$Installer", buildPs1);
        Assert.Contains("$releaseAssets += @($InstallerPath, $InstallerShaPath)", buildPs1);
        var integrity = File.ReadAllText(Path.Combine(Root, ".github", "workflows", "verify-release-integrity.yml"));
        Assert.Contains("VPNRouter-Setup-v${EXPECTED_VERSION}.exe\"", integrity);
        Assert.Contains("VPNRouter-Setup-v${EXPECTED_VERSION}.exe.sha256\"", integrity);
        Assert.Contains("VersionInfoTextVersion={#AppVersion}", File.ReadAllText(Path.Combine(Root, "packaging", "windows", "vpnrouter.iss")));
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

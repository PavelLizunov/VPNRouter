namespace VPNRouter.Tests;

using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Xunit;

public sealed class VpnctlPackagingCharacterizationTests
{
    private const string SplitTunnelBundlingMarker = "Write-Host \"[6b/9] Bundling split-tunnel driver";

    [Fact]
    [Trait("Category", "PackagingCharacterization")]
    [Trait("Baseline", "LegacyDefectGuards")]
    public void Behavioral_CorruptedArchive_ExistingExe_Rejects()
    {
        var (temp, distDir, pwsh, script) = SetupBehavioral();
        try
        {
            var cacheDir = Path.Combine(temp, "tools", "singbox-cache");
            Directory.CreateDirectory(cacheDir);
            File.WriteAllBytes(Path.Combine(cacheDir, "sing-box-1.14.2-vpnctl.2-windows-amd64.zip"), new byte[] { 0x50, 0x4B, 0x05, 0x06, 0, 0, 0, 0 });

            var extractDir = Path.Combine(cacheDir, "sing-box-1.14.2-vpnctl.2-windows-amd64");
            Directory.CreateDirectory(extractDir);
            File.WriteAllText(Path.Combine(extractDir, "sing-box.exe"), "EXISTING_EXE");

            var (exitCode, stdout, stderr) = RunPwsh(pwsh, script,
                "-Root", temp, "-DistDir", distDir, "-SingBoxVersion", "1.14.2-vpnctl.2",
                "-SingBoxSha256", "96cc8c5c586bbff482986572ff25e7a360a842492352df76b7113cc053be34ce");

            Assert.NotEqual(0, exitCode);
            Assert.Contains("SHA256 mismatch", stdout + stderr);
        }
        finally { Cleanup(temp); }
    }

    private static (string tempDir, string distDir, string pwsh, string script) SetupBehavioral()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows pwsh required (observed unexecuted until CI).");
        var pwsh = ResolvePwsh();
        Assert.NotNull(pwsh);
        var tempDir = Directory.CreateTempSubdirectory("vpnrouter-pkg-").FullName;
        var distDir = Path.Combine(tempDir, "dist");
        Directory.CreateDirectory(distDir);
        var script = Path.Combine(tempDir, "fixture.ps1");
        File.WriteAllText(script, ExtractHarnessScript(Read("build.ps1")));
        return (tempDir, distDir, pwsh, script);
    }

    private static void Cleanup(string path) { try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { } }

    private static string ExtractHarnessScript(string buildPs1)
    {
        var idx1 = buildPs1.IndexOf("if ($Upload -and $SingBoxPath) {", StringComparison.Ordinal);
        var sec1 = "";
        if (idx1 >= 0)
        {
            var idx1End = buildPs1.IndexOf("$DistDir = Join-Path", idx1, StringComparison.Ordinal);
            Assert.True(idx1End > idx1, "Could not locate early validation section in build.ps1.");
            sec1 = buildPs1.Substring(idx1, idx1End - idx1);
        }

        var idx2 = buildPs1.IndexOf("Write-Host \"[6/9] Bundling sing-box.exe...\"", StringComparison.Ordinal);
        var idx2End = buildPs1.IndexOf(SplitTunnelBundlingMarker, StringComparison.Ordinal);
        Assert.True(idx2 >= 0 && idx2End > idx2, "Could not locate sing-box bundling section in build.ps1.");
        var sec2 = buildPs1.Substring(idx2, idx2End - idx2);

        return "param(\n" +
            "    [string]$Root,\n    [string]$DistDir,\n    [string]$SingBoxVersion = \"1.14.2-vpnctl.2\",\n" +
            "    [string]$SingBoxSha256 = \"\",\n    [string]$SingBoxPath = \"\",\n    [switch]$Upload\n)\n" +
            "$ErrorActionPreference = 'Stop'\nfunction Invoke-WebRequest { throw 'Network download prohibited in test' }\n\n" +
            sec1 + "\n" + sec2;
    }

    private static string? ResolvePwsh()
    {
        if (!OperatingSystem.IsWindows()) return null;
        var pathDirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        foreach (var name in new[] { "pwsh.exe", "powershell.exe" })
            foreach (var dir in pathDirs)
            {
                var p = Path.Combine(dir, name);
                if (File.Exists(p)) return p;
            }
        return null;
    }

    private static (int ExitCode, string Stdout, string Stderr) RunPwsh(string pwsh, string scriptPath, params string[] args)
    {
        var psi = new ProcessStartInfo(pwsh)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        psi.ArgumentList.Add("-File");
        psi.ArgumentList.Add(scriptPath);
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start pwsh.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30_000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            process.WaitForExit(5_000);
            throw new TimeoutException($"PowerShell execution timed out after 30 seconds: {scriptPath}");
        }
        var stdout = stdoutTask.GetAwaiter().GetResult();
        var stderr = stderrTask.GetAwaiter().GetResult();
        return (process.ExitCode, stdout, stderr);
    }

    private static string Read(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { FindRoot() }.Concat(parts).ToArray()));

    private static string FindRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "VPNRouter.sln"))) return d.FullName;
        for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "VPNRouter.sln"))) return d.FullName;
        throw new DirectoryNotFoundException("Could not locate repository root.");
    }
}

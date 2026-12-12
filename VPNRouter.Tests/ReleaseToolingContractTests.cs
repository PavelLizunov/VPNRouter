using System.Xml.Linq;
using YamlDotNet.RepresentationModel;

namespace VPNRouter.Tests;

public sealed class ReleaseToolingContractTests
{
    [Fact]
    public void Repair_VerifiesReleaseSidecarBeforeExtracting()
    {
        var cmd = Read("packaging", "windows", "repair.cmd");

        var installer = Read("packaging", "windows", "install.ps1");
        Assert.Contains("https://vpn.ninitux.com/install.ps1", cmd);
        Assert.Contains("-Repair", cmd);
        Assert.DoesNotContain("%TEMP%", cmd, StringComparison.OrdinalIgnoreCase);
        AssertOrder(installer, "$actualSha -ne $expectedSha", "Expand-Archive", "$repairLock = Open-InstallerLock",
            "Save-OverwrittenPayload $publication $source $destination", "Copy-Item -Destination $destination",
            "Assert-PayloadCopy $source $destination", "--migrate-zapret", "if ($Repair) {",
            "'VPNRouter.CLI.exe') doctor", "Add-MpPreference");
    }

    [Fact]
    public void StableCutGate_FiltersUncheckedEntriesToP0AndP1()
    {
        var script = Read("tools", "check-open-p0.ps1");

        Assert.Contains(@"\*\*P[01]\b[^*]*\*\*", script);
        Assert.Contains(@"(?i)^##\s+Open\b", script);
        Assert.Contains("$Waive", script);
    }

    [Fact]
    public void ReleaseIntegrity_ExpectsBothMacSidecars()
    {
        var workflow = Read(".github", "workflows", "verify-release-integrity.yml");

        Assert.Contains("VPNRouter-v${EXPECTED_VERSION}-mac.dmg.sha256", workflow);
        Assert.Contains("VPNRouter-v${EXPECTED_VERSION}-mac.zip.sha256", workflow);
        Assert.Contains("All 18 expected assets present", workflow);
        Assert.DoesNotContain("All 14 expected assets present", workflow);
    }

    [Fact]
    public void WindowsUpdateCache_TracksBuildSingBoxVersion()
    {
        var build = Read("build.ps1");
        var workflow = Read(".github", "workflows", "test-windows-update.yml");
        var version = System.Text.RegularExpressions.Regex.Match(
            build, @"\$SingBoxVersion\s*=\s*""([^""]+)""").Groups[1].Value;

        Assert.False(string.IsNullOrEmpty(version), "Could not read SingBoxVersion from build.ps1.");
        Assert.Contains($"key: singbox-{version}-${{{{ runner.os }}}}", workflow);
    }

    [Fact]
    public void ReleaseUpload_AlwaysBundlesTrueSplitDriver()
    {
        var build = Read("build.ps1");

        Assert.Contains("$bundleSplitDriver = $BundleSplitDriver -or $Upload", build);
        Assert.Contains("if ($bundleSplitDriver)", build);
    }

    [Fact]
    public void ReleaseUpload_StagesOnlyExactSourceDraftWithoutPublishing()
    {
        var build = Read("build.ps1");

        Assert.Contains("throw \"gh CLI not found.", build);
        Assert.Contains("$releaseUploadExitCode = $LASTEXITCODE", build);
        Assert.Contains("if ($releaseUploadExitCode -ne 0)", build);
        Assert.Contains("throw \"GitHub draft upload failed", build);
        Assert.Contains("Existing remote release tag must match HEAD", build);
        Assert.Contains("Remote release tag changed during build", build);
        Assert.Contains("isDraft,isPrerelease", build);
        Assert.Contains("use Sign Windows, never unsigned fallback", build);
        Assert.DoesNotContain("gh release create", build);
        Assert.DoesNotContain("--latest", build);
        Assert.DoesNotContain("--clobber", build);
        Assert.DoesNotContain("$staleRootZips", build);
    }

    [Fact]
    public void LocalLinuxBuild_PublishesAppOnly()
    {
        var script = Read("build-linux.ps1");

        Assert.Contains("VPNRouter.App\\VPNRouter.App.csproj", script);
        Assert.DoesNotContain("VPNRouter.CLI\\VPNRouter.CLI.csproj", script);
        Assert.DoesNotContain("VPNRouter.Service\\VPNRouter.Service.csproj", script);
    }

    [Fact]
    public void LegacyBuilds_RejectLocalReleaseUploadsBeforeBuildSideEffects()
    {
        var windows = Read("build.ps1");
        AssertOrder(windows, "if ($Upload -and $AndroidAlso)", "prepare_release.py", "build-android.yml", "$Root = $PSScriptRoot");
        Assert.DoesNotContain("$releaseAssets += @($ApkPath, $ApkShaPath)", windows);

        var linux = Read("build-linux.ps1");
        AssertOrder(linux, "if ($Upload)", "prepare_release.py", "build-linux.yml", "$Root = $PSScriptRoot");
        Assert.DoesNotContain("gh release upload", linux);
    }

    [Fact]
    public void AndroidReleaseBuild_SelectsAndroidArm64Rid()
    {
        var workflow = Read(".github", "workflows", "build-android.yml");

        Assert.Contains("-p:RuntimeIdentifier=android-arm64", workflow);
        Assert.DoesNotContain("-p:RuntimeIdentifiers=android-arm64", workflow);
        Assert.DoesNotMatch(
            @"(?m)^    if: github\.event_name == 'workflow_dispatch'\s*$",
            workflow);
        Assert.Contains("android-arm64.apk", workflow);
    }

    [Fact]
    public void AndroidProject_HonoursSingleRidAndWorkflowsGuardTheApk()
    {
        var project = XDocument.Parse(Read("VPNRouter.Android", "VPNRouter.Android.csproj"));

        var distribution = Assert.Single(project.Descendants("VpnRouterDistribution"));
        Assert.Equal("'$(VpnRouterDistribution)' == ''", (string?)distribution.Attribute("Condition"));
        Assert.Equal("GitHub", distribution.Value);

        var githubRids = Assert.Single(project.Descendants("RuntimeIdentifiers"));
        Assert.True(distribution.IsBefore(githubRids));
        Assert.Equal("'$(VpnRouterDistribution)' == 'GitHub' and '$(RuntimeIdentifier)' == ''",
            (string?)githubRids.Attribute("Condition"));
        Assert.Equal("android-arm64;android-arm;android-x64;android-x86", githubRids.Value);

        var playRid = Assert.Single(project.Descendants("RuntimeIdentifier"));
        Assert.Equal("'$(VpnRouterDistribution)' == 'Play' and '$(RuntimeIdentifier)' == '' and '$(RuntimeIdentifiers)' == ''",
            (string?)playRid.Attribute("Condition"));
        Assert.Equal("android-arm64", playRid.Value);

        foreach (var name in new[] { "build-android.yml", "android-compile.yml" })
        {
            var workflow = Read(".github", "workflows", name);
            Assert.Contains("must carry arm64-v8a native libraries only", workflow);
            Assert.Contains("for NEED in with_awg with_xhttp with_turnrelay", workflow);
        }
    }

    [Theory]
    [InlineData("android-compile.yml", "compile", "Retain the verified APK for device testing",
        "${{ steps.distribution.outputs.apk }}")]
    [InlineData("build-android.yml", "build", "Upload as workflow artifacts",
        "${{ steps.apk.outputs.apk }}\n${{ steps.apk.outputs.apk }}.sha256")]
    public void AndroidWorkflowArtifacts_UploadOnlyExactPaths(string file, string job, string uploadStep, string expectedPath)
    {
        static YamlNode Child(YamlNode node, string key) => ((YamlMappingNode)node).Children[new YamlScalarNode(key)];

        var yaml = new YamlStream();
        using var reader = new StringReader(Read(".github", "workflows", file));
        yaml.Load(reader);
        var steps = (YamlSequenceNode)Child(Child(Child(yaml.Documents[0].RootNode, "jobs"), job), "steps");
        var upload = steps.Children.Cast<YamlMappingNode>().Single(step =>
            step.Children.TryGetValue(new YamlScalarNode("name"), out var name) && name.ToString() == uploadStep);
        var inputs = Child(upload, "with");
        Assert.Equal(expectedPath, ((YamlScalarNode)Child(inputs, "path")).Value?.TrimEnd('\n'));
        Assert.Equal("error", ((YamlScalarNode)Child(inputs, "if-no-files-found")).Value);
    }

    [Fact]
    public void AndroidDownloadPageAndReadmes_SelectCanonicalArm64Asset()
    {
        var page = Read("packaging", "android-page", "index.html");
        var readme = Read("README.md");
        var readmeRu = Read("README.ru.md");

        Assert.Contains("VPNRouter-v.*-android-arm64\\.apk$", page);
        Assert.Contains("VPNRouter-v{version}-android-arm64.apk", readme);
        Assert.Contains("VPNRouter-v{version}-android-arm64.apk", readmeRu);
        Assert.DoesNotContain("arm64/arm/x64/x86 universal", readme);
        Assert.DoesNotContain("arm64/arm/x64/x86 универсальный", readmeRu);
    }

    [Fact]
    public void WindowsSigner_FailsFastUnlessAllSignPathSecretsExist()
    {
        var workflow = Read(".github", "workflows", "sign-windows.yml");

        Assert.Contains("[ -z \"$TOKEN\" ]", workflow);
        Assert.Contains("[ -z \"$ORGANIZATION_ID\" ]", workflow);
        Assert.Contains("[ -z \"$PROJECT_SLUG\" ]", workflow);
        Assert.Contains("[ -z \"$POLICY_SLUG\" ]", workflow);
        Assert.Contains("[ -z \"$ARTIFACT_CONFIG_SLUG\" ]", workflow);
        Assert.Contains("All five SignPath secrets are required", workflow);
        Assert.Contains("SIGNPATH_EXPECTED_SUBJECT", workflow);
        Assert.Contains("ref: ${{ github.sha }}", workflow);
        Assert.Contains("Dispatch signing using --ref vVERSION", workflow);
        Assert.Contains("Remote signing tag changed", workflow);
        Assert.DoesNotContain("--clobber", workflow);
        Assert.Contains("Stamp the verified release version", workflow);
        Assert.Contains("stamp_release_version.py", workflow);
        var stamp = Read(".github", "scripts", "stamp_release_version.py");
        Assert.Contains("GITHUB_REF", stamp);
        Assert.Contains("GITHUB_SHA", stamp);
        Assert.Contains("head != sha or commit != sha", stamp);
        Assert.Contains("steps.upload-unsigned.outputs.artifact-id", workflow);
        Assert.DoesNotContain("gh release download", workflow);
        Assert.Contains("actions: read", workflow);
        Assert.Contains("contents: read", workflow);
        Assert.Contains("contents: write", workflow);
        Assert.Contains("persist-credentials: false", workflow);
        Assert.Contains("stage-draft-assets:", workflow);
        Assert.Contains("needs: build-sign-and-verify", workflow);
        Assert.Contains("vpnrouter-windows-verified-signed", workflow);
        Assert.DoesNotContain("needs.build.outputs.artifact-id", workflow);
        Assert.Contains("Get-AuthenticodeSignature", workflow);
        Assert.Contains("SignatureStatus]::Valid", workflow);
        Assert.Contains("Unexpected signer", workflow);
        Assert.Contains("is no longer a draft; refusing any mutation", workflow);
        foreach (var assembly in new[]
        {
            "VPNRouter.App.dll",
            "VPNRouter.CLI.dll",
            "VPNRouter.Service.dll"
        })
        {
            Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(workflow, assembly).Count);
        }
        Assert.True(
            workflow.IndexOf("Get-AuthenticodeSignature", StringComparison.Ordinal) <
            workflow.IndexOf("stage-draft-assets:", StringComparison.Ordinal) &&
            workflow.IndexOf("stage-draft-assets:", StringComparison.Ordinal) <
            workflow.IndexOf("gh release upload", StringComparison.Ordinal),
            "Authenticode verification must complete before the draft release is mutated.");
    }

    [Fact]
    public void WindowsSigner_IsValidYaml()
    {
        var yaml = new YamlDotNet.RepresentationModel.YamlStream();
        using var reader = new StringReader(Read(".github", "workflows", "sign-windows.yml"));

        yaml.Load(reader);

        Assert.Single(yaml.Documents);
    }

    [Fact]
    public void PrePushHook_AllowsTaskBranchesButStillGatesMain()
    {
        var hook = Read(".githooks", "pre-push");

        Assert.Contains("refs/heads/main", hook);
        Assert.Contains("Non-main branch push detected", hook);
        Assert.Contains("verify-last-commit-ci.ps1", hook);
    }

    [Fact]
    public void PreCommitHook_EnablesPipefailBeforeGate1Build()
    {
        var hook = Read(".githooks", "pre-commit");

        const string pipefail = "set -o pipefail";
        const string gate1Build = "if ! dotnet build";

        Assert.Contains(pipefail, hook);
        Assert.Contains(gate1Build, hook);

        var pipefailIndex = hook.IndexOf(pipefail, StringComparison.Ordinal);
        var gate1BuildIndex = hook.IndexOf(gate1Build, StringComparison.Ordinal);
        Assert.True(
            pipefailIndex >= 0 && gate1BuildIndex >= 0 && pipefailIndex < gate1BuildIndex,
            "set -o pipefail must appear before Gate 1's actual 'if ! dotnet build' command.");
    }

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

    [Fact]
    public void WindowsInstaller_ValidatesVersionBeforeElevation()
    {
        var script = Read("packaging", "windows", "install.ps1");
        var patternMatch = System.Text.RegularExpressions.Regex.Match(
            script,
            "(?s)\\[ValidatePattern\\('([^']+)'\\)\\]\\s*\\[string\\]\\$Version\\s*=\\s*\"\"");

        Assert.True(patternMatch.Success, "The Version parameter must own the validation grammar.");
        var pattern = patternMatch.Groups[1].Value;
        foreach (var accepted in new[] { "", "2.49.0", "2.49.0-r1", "10.20.300-r42" })
            Assert.Matches(pattern, accepted);
        foreach (var rejected in new[] { "v2.49.0", "2.49", "2.49.0-r0", "2.49.0; Start-Process calc", "2.49.0 r1" })
            Assert.DoesNotMatch(pattern, rejected);
    }

    [Fact]
    public void WindowsInstaller_KeepsCallerValuesOutOfElevatedSource()
    {
        var script = Read("packaging", "windows", "install.ps1");
        var elevation = script[..script.IndexOf("Say \"VPNRouter installer running as Administrator\"", StringComparison.Ordinal)];
        const string launch = "Start-Process -FilePath $WindowsPowerShell -Verb RunAs -ArgumentList \"-NoProfile -ExecutionPolicy Bypass -EncodedCommand $encodedBootstrap\"";

        Assert.Single(System.Text.RegularExpressions.Regex.Matches(elevation, System.Text.RegularExpressions.Regex.Escape(launch)));
        Assert.Contains("$WindowsPowerShell = Join-Path $SystemDirectory", elevation);
        Assert.DoesNotContain("Start-Process powershell.exe", elevation);
        AssertFailClosedBranch(elevation, "-not [IO.File]::Exists($WindowsPowerShell)");
        Assert.Contains("$encodedVersion = [Convert]::ToBase64String", elevation);
        Assert.Contains("$forwardFlags = $forwardFlags -bor 1", elevation);
        Assert.Contains("$forwardFlags = $forwardFlags -bor 2", elevation);
        Assert.Contains("$forwardFlags = $forwardFlags -bor 4", elevation);
        Assert.Contains("$bootstrapTemplate = @'", elevation);
        Assert.Contains("FromBase64String('__FORWARDED_VERSION__')", elevation);
        Assert.Contains("$installParams = @{ Elevated = $true }", elevation);
        Assert.Contains("$installParams.Version = $version", elevation);
        Assert.Contains("@installParams", elevation);
        Assert.Contains("Replace('__FORWARDED_FLAGS__', [string]$forwardFlags)", elevation);
        Assert.Contains("$response = Invoke-WebRequest", elevation);
        Assert.Contains("if ($content -is [byte[]])", elevation);
        Assert.Contains("[ScriptBlock]::Create([string]$content)", elevation);
        Assert.DoesNotContain("$flagsString", elevation);
        Assert.DoesNotContain("$env:VPNROUTER_INSTALL_", elevation);
    }

    [Fact]
    public void WindowsInstaller_BootstrapBindsNamedParameters()
    {
        if (!OperatingSystem.IsWindows()) return;

        var installer = Read("packaging", "windows", "install.ps1");
        var templateMatch = System.Text.RegularExpressions.Regex.Match(
            installer,
            @"(?ms)^\s*\$bootstrapTemplate = @'\r?\n(?<body>.*?)\r?\n'@");
        Assert.True(templateMatch.Success, "Could not extract the elevation bootstrap template.");
        var template = System.Text.RegularExpressions.Regex.Replace(
            templateMatch.Groups["body"].Value,
            @"(?m)^pause\r?$",
            string.Empty);
        const string fakeDownload =
            "function Invoke-WebRequest {\n" +
            "param($Uri, [switch]$UseBasicParsing, $ErrorAction)\n" +
            "[pscustomobject]@{ Content = @'\n" +
            "[CmdletBinding()]\n" +
            "param([string]$Version = \"\", [switch]$Prerelease, [switch]$Service, [switch]$NoLaunch, [switch]$Repair, [switch]$Elevated, [string]$RepairApplicationDir)\n" +
            "[ordered]@{ Version=$Version; Prerelease=[bool]$Prerelease; Service=[bool]$Service; NoLaunch=[bool]$NoLaunch; Repair=[bool]$Repair; Elevated=[bool]$Elevated; Directory=$RepairApplicationDir } | ConvertTo-Json -Compress\n" +
            "'@ }\n" +
            "}\n";

        foreach (var testCase in new[]
        {
            (Version: "", Flags: 0),
            (Version: "2.49.0", Flags: 0),
            (Version: "", Flags: 1),
            (Version: "", Flags: 2),
            (Version: "", Flags: 4),
            (Version: "2.49.0-r7", Flags: 7),
            (Version: "", Flags: 8),
        })
        {
            var encodedVersion = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(testCase.Version));
            var directory = (testCase.Flags & 8) == 0 ? "" : @"D:\Owner's VPN & Router\app";
            var bootstrap = template
                .Replace("__REPAIR_DIRECTORY__", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(directory)), StringComparison.Ordinal)
                .Replace("__FORWARDED_VERSION__", encodedVersion, StringComparison.Ordinal)
                .Replace("__FORWARDED_FLAGS__", testCase.Flags.ToString(), StringComparison.Ordinal);
            var encodedCommand = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(fakeDownload + bootstrap));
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
            startInfo.ArgumentList.Add("-EncodedCommand");
            startInfo.ArgumentList.Add(encodedCommand);

            using var process = System.Diagnostics.Process.Start(startInfo);
            Assert.NotNull(process);
            Assert.True(process!.WaitForExit(30_000), "Bootstrap binding probe timed out.");
            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            Assert.True(process.ExitCode == 0, stderr);
            var json = stdout.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Last();
            using var document = System.Text.Json.JsonDocument.Parse(json);
            var result = document.RootElement;
            Assert.Equal(directory, result.GetProperty("Directory").GetString());
            Assert.Equal(testCase.Version, result.GetProperty("Version").GetString());
            Assert.Equal((testCase.Flags & 1) != 0, result.GetProperty("Prerelease").GetBoolean());
            Assert.Equal((testCase.Flags & 2) != 0, result.GetProperty("Service").GetBoolean());
            Assert.Equal((testCase.Flags & 4) != 0, result.GetProperty("NoLaunch").GetBoolean());
            Assert.Equal((testCase.Flags & 8) != 0, result.GetProperty("Repair").GetBoolean());
            Assert.True(result.GetProperty("Elevated").GetBoolean());
        }
    }

    [Fact]
    public void WindowsInstaller_BindsAndVerifiesSecuredReleaseAssetBeforeExtracting()
    {
        var script = Read("packaging", "windows", "install.ps1");
        var assetStart = script.IndexOf("$expectedZipName =", StringComparison.Ordinal);
        var extractEnd = script.IndexOf("Expand-Archive", StringComparison.Ordinal);

        Assert.True(assetStart >= 0 && extractEnd > assetStart);
        var verification = script[assetStart..extractEnd];
        AssertOrder(
            verification,
            "$expectedZipName = \"VPNRouter-v$resolvedVersion-win.zip\"",
            "$zipAssets.Count -ne 1",
            "$shaAssets.Count -ne 1",
            "$stagingDir = Join-Path $ProgramFilesRoot",
            "$acl.SetSecurityDescriptorSddlForm(",
            "$stage.Create($acl)",
            "Invoke-WebRequest -Uri $zipAsset.browser_download_url",
            "Invoke-WebRequest -Uri $shaAsset.browser_download_url",
            "^[0-9a-f]{64}$",
            "Get-FileHash -Algorithm SHA256 $zipPath",
            "$actualSha -ne $expectedSha");
        Assert.Contains("$ProgramFilesRoot = [Environment]::GetFolderPath", script);
        Assert.Contains("$ProgramDataRoot  = [Environment]::GetFolderPath", script);
        Assert.Contains("$SystemDirectory  = [Environment]::SystemDirectory", script);
        Assert.Contains("O:BAG:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;RC;;;OW)", verification);
        Assert.Contains("[IO.FileSystemAclExtensions]::Create($stage, $acl)", verification);
        var cleanupStart = script.LastIndexOf("} finally {", StringComparison.Ordinal);
        Assert.True(cleanupStart > extractEnd);
        AssertOrder(script[cleanupStart..],
            "Close-PayloadPublication $publication",
            "$repairLock.Dispose()",
            "Remove-Item -LiteralPath $stagingDir -Recurse -Force");
        Assert.DoesNotContain("$env:TEMP", verification);
        Assert.DoesNotContain("$env:ProgramFiles", script);
        Assert.DoesNotContain("$env:ProgramData", script);
        Assert.DoesNotContain("$env:SystemRoot", script);
        Assert.DoesNotContain("skipping hash verification", script, StringComparison.OrdinalIgnoreCase);
        AssertFailClosedBranch(script, "$zipAssets.Count -ne 1");
        AssertFailClosedBranch(script, "$shaAssets.Count -ne 1");
        Assert.Contains("if ($stage.Exists -or [IO.File]::Exists($stagingDir)) { throw", verification);
        AssertFailClosedBranch(script, "$expectedSha -notmatch '^[0-9a-f]{64}$'");
        AssertFailClosedBranch(script, "$actualSha -ne $expectedSha");
    }

    [Fact]
    public void WindowsInstaller_StopsTheDriverBeforeBackingUpAndVerifyingTheReplacement()
    {
        // The web installer is also what SelfRepair and the launcher stub run to repair a broken install. It used to wipe the
        // install folder first and extract afterwards; the loaded split-tunnel driver kept its .sys file locked, the extraction
        // failed, and the folder was left half deleted (the Start Menu shortcut then pointed at nothing).
        var script = Read("packaging", "windows", "install.ps1");
        AssertOrder(
            script,
            "Expand-Archive -Path $zipPath -DestinationPath $payloadDir",
            "app\\VPNRouter.App.exe\"))) {",
            "-File $prepare -Edition VPNRouter -Operation Prepare",
            "if ($LASTEXITCODE -ne 0) { throw",
            "Get-CimInstance Win32_SystemDriver -Filter \"Name='mullvad-split-tunnel'\"",
            "Stop-Service -Name 'mullvad-split-tunnel' -ErrorAction Stop",
            "if (!$driverStopped) { throw",
            "Save-PayloadPath $publication $entry.FullName",
            "Save-OverwrittenPayload $publication $source $destination",
            "Copy-Item -Destination $destination -Recurse -Force -ErrorAction Stop",
            "Assert-PayloadCopy $source $destination",
            "-ArgumentList '--migrate-zapret'");
        Assert.DoesNotContain("-DestinationPath $InstallRoot", script, StringComparison.Ordinal);
        Assert.Contains("Join-Path $AppDir 'driver\\mullvad-split-tunnel.sys'", script, StringComparison.Ordinal);
        AssertOrder(script, "if (!$payloadCommitted)", "Restore-PayloadPublication $publication",
            "if ($svcWasRunning) { Start-OwnService }", "Close-PayloadPublication $publication");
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

    private static void AssertFailClosedBranch(string text, string condition)
    {
        var start = text.IndexOf($"if ({condition})", StringComparison.Ordinal);
        var end = start < 0 ? -1 : text.IndexOf("\n}", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, $"Could not locate guarded branch: {condition}");
        Assert.Contains("exit 1", text[start..end]);
    }

    private static void AssertOrder(string text, params string[] tokens)
    {
        var previous = -1;
        foreach (var token in tokens)
        {
            var current = text.IndexOf(token, previous + 1, StringComparison.Ordinal);
            Assert.True(current > previous, $"Expected '{token}' after the previous trust-boundary operation.");
            previous = current;
        }
    }

    [Fact]
    public void LinuxUpdatePolicy_RequiresAdminAuthentication()
    {
        var policy = Read("packaging", "linux", "com.vpnrouter.update.policy");

        Assert.Contains("<allow_active>auth_admin</allow_active>", policy);
        Assert.DoesNotContain("<allow_active>yes</allow_active>", policy);
        Assert.Contains("<annotate key=\"org.freedesktop.policykit.exec.path\">/usr/libexec/vpnrouter-update-helper</annotate>", policy);
    }

    [Fact]
    public void LinuxPostrm_ScopesProcessTermination_NoBarePkill()
    {
        var postrm = Read("packaging", "linux", "postrm");

        Assert.Contains("pkill -f /opt/vpnrouter/sing-box", postrm);
        Assert.Contains("pkill -f /opt/vpnrouter/VPNRouter.App", postrm);
        Assert.Contains("pkill -f /usr/local/vpnrouter/sing-box", postrm);
        Assert.Contains("pkill -f /usr/local/vpnrouter/VPNRouter.App", postrm);

        var strippedApp = postrm
            .Replace("/opt/vpnrouter/VPNRouter.App", "")
            .Replace("/usr/local/vpnrouter/VPNRouter.App", "");
        Assert.DoesNotContain("pkill -f VPNRouter.App", strippedApp);

        var strippedSb = postrm
            .Replace("/opt/vpnrouter/sing-box", "")
            .Replace("/usr/local/vpnrouter/sing-box", "");
        Assert.DoesNotContain("pkill -f sing-box", strippedSb);
    }

    private static string Read(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { FindRoot() }.Concat(parts).ToArray()));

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

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace VPNRouter.Core.Services;

public partial class UpdateChecker
{
    private sealed record WindowsStage(
        string Archive,
        string Sha256,
        string Version,
        bool LocalFixture = false,
        long ExpectedSize = 0);
    private readonly ConcurrentDictionary<string, WindowsStage> _windowsStages = new(StringComparer.OrdinalIgnoreCase);

    internal static bool IsOfficialWindowsRelease(Uri uri, string version, bool checksum = false)
    {
        var prefix = $"https://github.com/PavelLizunov/VPNRouter/releases/download/v{version}/VPNRouter-";
        var extension = checksum ? ".zip.sha256" : ".zip";
        var current = $"v{version}-win{extension}";
        return uri.AbsoluteUri.Equals(prefix + current, StringComparison.OrdinalIgnoreCase) ||
               uri.AbsoluteUri.Equals(prefix + "update-" + current, StringComparison.OrdinalIgnoreCase) ||
               uri.AbsoluteUri.Equals(prefix + $"install-v{version}{extension}", StringComparison.OrdinalIgnoreCase);
    }

    private void PrepareStagingDirectory()
    {
        if (OperatingSystem.IsWindows() && ZapretRuntimeDirectory.TestRoot is null)
        {
            if (!Path.IsPathFullyQualified(_stagingDir) || _stagingDir.StartsWith(@"\\", StringComparison.Ordinal))
                throw new IOException("Cannot locate protected Windows update staging.");
            ZapretRuntimeDirectory.CheckWindowsParents(_stagingDir);
            ZapretRuntimeDirectory.PrepareWindowsRoot(_stagingDir);
        }
        else Directory.CreateDirectory(_stagingDir);
    }

    private WindowsStage RequireWindowsStage(
        string directory,
        string? version = null,
        string? sha256 = null,
        long? expectedSize = null)
    {
        if (!_windowsStages.TryGetValue(Path.GetFullPath(directory), out var stage) ||
            (version != null && (stage.Version != version ||
                !string.Equals(stage.Sha256, sha256, StringComparison.OrdinalIgnoreCase))))
            throw new InvalidOperationException("The update must be verified in this application session.");
        var expected = expectedSize ?? stage.ExpectedSize;
        if (expected > 0 && new FileInfo(stage.Archive).Length != expected)
            throw new InvalidOperationException("The verified update archive size changed before publication.");
        return stage;
    }

    [SupportedOSPlatform("windows")]
    internal string StageWindowsCiArchive(string archive, string version, string sha256)
    {
        var scratch = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "VPNRouter Update Test", "app");
        if (Environment.GetEnvironmentVariable("VPNROUTER_CI") != "1" ||
            !Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory).Equals(scratch, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Local update fixtures require the dedicated CI test installation.");
        PrepareStagingDirectory();
        var attempt = Directory.CreateDirectory(Path.Combine(_stagingDir, Guid.NewGuid().ToString("N")));
        var verified = Path.Combine(attempt.FullName, "release.zip");
        using (var source = File.OpenRead(Path.GetFullPath(archive)))
        using (var destination = new FileStream(verified, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            source.CopyTo(destination);
        var directory = Path.Combine(attempt.FullName, "extracted");
        using var input = File.OpenRead(verified);
        VerifyWindowsArchive(input, sha256);
        PrepareWindowsPreview(input, directory);
        _windowsStages[directory] = new(verified, sha256, version, LocalFixture: true);
        return directory;
    }

    // Only the launcher and the executable checked by signed recovery need to
    // exist on disk before the desktop stops the tunnel.
    internal static void PrepareWindowsPreview(Stream archive, string directory, CancellationToken ct = default,
        Func<long>? availableSpace = null)
    {
        archive.Position = 0;
        using var zip = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true);
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasLauncher = false;
        long extractionBytes = 0;
        long launcherBytes = 0;
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var name = entry.FullName.Replace('\\', '/');
            var folder = name.EndsWith('/');
            var relative = folder ? name[..^1] : name;
            if (relative.Split('/').Any(InvalidWindowsPathPart))
                throw new InvalidDataException("Invalid Windows update path.");
            // Implicit directories also conflict with files, in either entry order.
            for (int i = relative.IndexOf('/'); i >= 0; i = relative.IndexOf('/', i + 1))
            {
                var parent = relative[..i];
                if (files.Contains(parent)) throw new InvalidDataException("Windows update path conflict.");
                folders.Add(parent);
            }
            if (folder)
            {
                if (entry.Length != 0 || files.Contains(relative))
                    throw new InvalidDataException("Invalid Windows update directory.");
                folders.Add(relative);
                continue;
            }
            if (folders.Contains(relative) || !files.Add(relative))
                throw new InvalidDataException("Duplicate or conflicting Windows update file.");
            extractionBytes = checked(extractionBytes + entry.Length + 4096);

            var launcher = name.Equals("VPNRouter.GUI.exe", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("VPNRouter.GUI.dll", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("app/VPNRouter.GUI.exe", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("app/VPNRouter.GUI.dll", StringComparison.OrdinalIgnoreCase);
            if (launcher || name.Equals("_bootstrap/VPNRouter.App.exe", StringComparison.OrdinalIgnoreCase))
            {
                var path = Path.Combine(directory, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                entry.ExtractToFile(path);
                hasLauncher |= launcher;
                if (launcher) launcherBytes = Math.Max(launcherBytes, entry.Length);
            }
            else
            {
                // Still reject unreadable compressed data before restart, without
                // writing a second complete installation to the staging drive.
                using var content = entry.Open();
                content.CopyTo(Stream.Null);
            }
        }
        ct.ThrowIfCancellationRequested();
        if (!hasLauncher) throw new InvalidDataException("Windows update has no GUI launcher.");

        // Check after the preview has taken its space, before ReserveRestart stops
        // a live tunnel. Include the optional bootstrap copy and file allocation.
        if (folders.Contains("_bootstrap") || folders.Contains("app/_bootstrap"))
            extractionBytes = checked(extractionBytes + launcherBytes);
        var free = availableSpace?.Invoke() ?? new DriveInfo(Path.GetPathRoot(Path.GetFullPath(directory))!).AvailableFreeSpace;
        if (free < extractionBytes) throw new IOException(Localization.Strings.UpdateSpaceRequired);
    }

    private static bool InvalidWindowsPathPart(string part)
    {
        if (part.Length is 0 or > 255 || part.EndsWith('.') || part.EndsWith(' ') ||
            part.Any(c => c < ' ' || "<>:\"|?*".Contains(c))) return true;
        var stem = part.Split('.', 2)[0].TrimEnd(' ').ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
               (stem.Length == 4 && (stem[..3] is "COM" or "LPT") && "123456789¹²³".Contains(stem[3]));
    }

    private static void VerifyWindowsArchive(Stream archive, string sha256)
    {
        if (!Convert.ToHexString(SHA256.HashData(archive)).Equals(sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Windows update archive checksum mismatch.");
    }

    internal static string ExtractVerifiedWindowsArchive(string archivePath, string sha256, string directory)
    {
        using var archive = File.OpenRead(archivePath);
        VerifyWindowsArchive(archive, sha256);
        archive.Position = 0;
        using var zip = new ZipArchive(archive, ZipArchiveMode.Read);
        zip.ExtractToDirectory(directory);
        static bool ContainsLauncher(string dir) => File.Exists(Path.Combine(dir, "VPNRouter.GUI.exe")) ||
            File.Exists(Path.Combine(dir, "VPNRouter.GUI.dll"));
        var subdirectory = Path.Combine(directory, "app");
        var payload = ContainsLauncher(subdirectory) ? subdirectory : directory;
        if (!ContainsLauncher(payload)) throw new InvalidDataException("Windows update has no GUI launcher.");
        var gui = Path.Combine(payload, "VPNRouter.GUI.exe");
        var bootstrap = Path.Combine(payload, "_bootstrap");
        if (!Directory.Exists(bootstrap) || !File.Exists(gui)) return payload;
        File.Copy(gui, Path.Combine(bootstrap, "VPNRouter.GUI.exe"), overwrite: true);
        return bootstrap;
    }

    private void ApplyUpdateWindows(string extractedDir, bool writeInstallReceipt)
    {
        if (!OperatingSystem.IsWindows() || ZapretRuntimeDirectory.TestRoot is not null)
            throw new PlatformNotSupportedException("Windows update publication requires a protected Windows installation.");
        var stage = RequireWindowsStage(extractedDir);
        PrepareStagingDirectory();
        var app = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        var install = new DirectoryInfo(WindowsInstallDir);
        ZapretRuntimeDirectory.CheckWindowsParents(install.FullName);
        ZapretRuntimeDirectory.CheckWindowsTree(install, allowCreatorOwnerTemplate: true);

        // Re-extract the digest-bound archive while holding the same stream. Never publish the preview tree.
        var work = Path.Combine(_stagingDir, Guid.NewGuid().ToString("N"));
        ZapretRuntimeDirectory.PrepareWindowsRoot(work);
        var payload = ExtractVerifiedWindowsArchive(stage.Archive, stage.Sha256, Path.Combine(work, "release"));
        foreach (var name in new[] { "publish-windows-update.ps1", "repair-environment.ps1", "zapret-maintenance.ps1", "stop-vpnrouter.ps1" })
        {
            using var resource = typeof(UpdateChecker).Assembly.GetManifestResourceStream("VPNRouter.Update." + name)
                ?? throw new InvalidOperationException("Missing packaged Windows update helper: " + name);
            using var output = new FileStream(Path.Combine(work, name), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            resource.CopyTo(output);
        }

        if (!install.FullName.Equals(app, StringComparison.OrdinalIgnoreCase))
        {
            var snap = UpdateBackup.CreateSnapshot(install.FullName);
            StatusChanged?.Invoke(snap.Success
                ? "Backup created — update will be reversible if it fails."
                : $"Backup creation skipped: {snap.Diagnostic}");
        }
        var system = Environment.SystemDirectory;
        var shell = ZapretRuntimeDirectory.SystemFile(@"WindowsPowerShell\v1.0\powershell.exe");
        var start = new ProcessStartInfo(shell)
        {
            UseShellExecute = false,
            WorkingDirectory = system,
            CreateNoWindow = true,
        };
        var windows = Directory.GetParent(system)!.FullName;
        start.Environment.Clear();
        start.Environment["SystemRoot"] = start.Environment["WINDIR"] = windows;
        start.Environment["SystemDrive"] = Path.GetPathRoot(system)!.TrimEnd('\\');
        start.Environment["TEMP"] = start.Environment["TMP"] = work;
        start.Environment["ComSpec"] = Path.Combine(system, "cmd.exe");
        start.Environment["PATHEXT"] = ".COM;.EXE;.BAT;.CMD";
        start.Environment["USERPROFILE"] = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        start.Environment["APPDATA"] = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        start.Environment["LOCALAPPDATA"] = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        start.Environment["ProgramData"] = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        start.Environment["ProgramFiles"] = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        start.Environment["PATH"] = string.Join(';', system, windows, Path.Combine(system, "Wbem"), Path.GetDirectoryName(shell));
        start.Environment["PSModulePath"] = Path.Combine(Path.GetDirectoryName(shell)!, "Modules");
        using var parent = Process.GetCurrentProcess();
        foreach (var value in new[] {
            "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
            "-File", Path.Combine(work, "publish-windows-update.ps1"), "-Source", payload, "-InstallDir", install.FullName,
            "-ApplicationDir", app, "-DataDir", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "VPNRouter"), "-ParentId", parent.Id.ToString(CultureInfo.InvariantCulture),
            "-ParentStarted", parent.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture),
        }) start.ArgumentList.Add(value);
        start.ArgumentList.Add("-RequireHandoff");
        if (stage.LocalFixture) start.ArgumentList.Add("-Fixture");
        if (stage.LocalFixture || Environment.GetEnvironmentVariable("VPNROUTER_CI") == "1")
            start.ArgumentList.Add("-SkipRelaunch");
        using var helper = Process.Start(start) ?? throw new IOException("Cannot start the Windows update publisher.");
        StatusChanged?.Invoke($"Windows update publisher started (PID {helper.Id}) for '{install.FullName}'.");
        // The directory belongs to this attempt only. A slow PowerShell startup
        // or a concurrent publisher must never make the desktop exit on a timer.
        var ready = Path.Combine(work, "publisher.ready");
        var elapsed = Stopwatch.StartNew();
        while (!File.Exists(ready))
        {
            if (helper.WaitForExit(50))
                throw new IOException(helper.ExitCode == 12
                    ? "Could not lock the installation. Check for another update or rollback and retry."
                    : $"The Windows update publisher exited before handoff (exit {helper.ExitCode}).");
            if (elapsed.Elapsed >= TimeSpan.FromSeconds(15))
                throw new TimeoutException("The Windows update publisher did not confirm startup. The update was cancelled.");
        }
        if (helper.HasExited) throw new IOException("The Windows update publisher stopped during handoff.");
        if (writeInstallReceipt) TryWriteInstallReceipt();
        File.WriteAllText(Path.Combine(work, "publisher.accepted"), "");

        // The helper uses its own verified tree. Never delete a path supplied by
        // the caller or a sibling update, and leave failures to the stale sweep.
        DiscardWindowsStage(Path.GetFullPath(extractedDir));
    }

    internal void DiscardWindowsStage(string? extractedDir)
    {
        if (extractedDir != null && _windowsStages.TryRemove(extractedDir, out var accepted))
            TryDeleteWindowsAttempt(_stagingDir, Path.GetDirectoryName(accepted.Archive)!);
    }

    internal static void TryDeleteWindowsAttempt(string stagingRoot, string attemptPath)
    {
        try
        {
            var attempt = new DirectoryInfo(attemptPath);
            if (attempt.Parent is { } root && root.FullName.Equals(stagingRoot,
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) &&
                Guid.TryParseExact(attempt.Name, "N", out _) &&
                !root.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                !attempt.Attributes.HasFlag(FileAttributes.ReparsePoint))
                attempt.Delete(recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

using System;
using System.IO;
using System.Linq;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class UpdateBackupTests : IDisposable
{
    // RestoreSnapshot checks the active configuration even for a synthetic installation.
    private readonly string _previousData = Core.AppPaths.DataDir;
    private readonly string _data = Directory.CreateTempSubdirectory("vpnrouter-restore-").FullName;

    public UpdateBackupTests() => Core.AppPaths.OverrideDataDir(_data);

    public void Dispose()
    {
        Core.AppPaths.OverrideDataDir(_previousData);
        CleanUp(_data);
    }

    private static string CreateFakeInstall(int fileCount = 8)
    {
        var root = Path.Combine(Path.GetTempPath(),
            "vpnrouter-update-backup-tests-" + Guid.NewGuid().ToString("N"));
        var app = Path.Combine(root, "app");
        Directory.CreateDirectory(app);

        for (int i = 0; i < fileCount / 2; i++)
            File.WriteAllText(Path.Combine(app, $"VPNRouter.{i}.dll"), $"dll-content-{i}");

        var sub = Path.Combine(app, "runtimes", "win-x64", "native");
        Directory.CreateDirectory(sub);
        for (int i = 0; i < fileCount / 2; i++)
            File.WriteAllText(Path.Combine(sub, $"native{i}.dll"), $"native-{i}");

        return root;
    }

    private static void CleanUp(string root)
    {
        try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch { }
    }

    internal static readonly string PinnedConfig = $"""
        schema_version: 8
        app:
          subscriptions:
            - enabled: false
              servers:
                - protocol: hysteria2
                  server: edge.invalid
                  port: 443
                  hysteria_spki_sha256: "{new string('b', 64)}"
        """;

    private static string WriteStampedSnapshot(string root, string version)
    {
        var backup = Directory.CreateDirectory(Path.Combine(root, "app.bak")).FullName;
        foreach (var file in new[] { "App.exe", "CLI.exe", "Service.exe", "App.dll", "Core.dll", "CLI.dll", "Service.dll" })
            File.WriteAllText(Path.Combine(backup, "VPNRouter." + file), version + "+" + new string('a', 40));
        return backup;
    }

    [Theory]
    [InlineData("2.53.2", "pinned", false)]
    [InlineData("2.53.3-r1", "pinned", false)]
    [InlineData("2.53.3-r2", "pinned", true)]
    [InlineData("2.54.0", "pinned", true)]
    [InlineData("unknown", "pinned", false)]
    [InlineData(null, "pinned", false)]
    [InlineData(null, "broken", false)]
    [InlineData("2.53.2", "unreadable", false)]
    [InlineData("2.53.2", "clean", true)]
    [InlineData(null, "absent", true)]
    public void EmergencyRollbackChecksTheBackupAgainstSavedSettings(string? version, string profile, bool allowed)
    {
        var root = CreateFakeInstall();
        try
        {
            var backup = WriteStampedSnapshot(root, version ?? "unknown");
            var config = Path.Combine(root, "config.yaml");
            if (profile == "unreadable") Directory.CreateDirectory(config);
            else if (profile != "absent")
                File.WriteAllText(config, profile switch
                {
                    "pinned" => PinnedConfig,
                    "broken" => "vless: [invalid",
                    _ => "schema_version: 8"
                });

            if (profile == "pinned")
                Assert.True(RollbackConfigCompatibility.HasSavedHysteriaPins(SettingsLoader.ParseLiveCandidate(PinnedConfig)!));
            var refusal = UpdateBackup.CheckSnapshotCompatibility(backup, config, out var guardConfig,
                version == null ? null : File.ReadAllText);
            if (profile is "clean" or "absent") Assert.True(guardConfig);
            Assert.Equal(allowed, refusal == null);
            if (!allowed) Assert.True(refusal!.NeedsCompatibleRepair);
        }
        finally { CleanUp(root); }
    }

    [Theory]
    [InlineData("mixed")]
    [InlineData("missing")]
    [InlineData("empty")]
    [InlineData("malformed")]
    [InlineData("bootstrap")]
    public void EmergencySnapshotRequiresUniformRelease(string damage)
    {
        var root = CreateFakeInstall();
        try
        {
            var backup = WriteStampedSnapshot(root, "2.54.0-r5");
            var config = Path.Combine(root, "config.yaml");
            File.WriteAllText(config, PinnedConfig);
            var host = Path.Combine(backup, "VPNRouter.Service.exe");
            switch (damage)
            {
                case "mixed": File.WriteAllText(host, "2.54.0-r5+" + new string('b', 40)); break;
                case "missing": File.Delete(host); break;
                case "empty": File.WriteAllText(host, ""); break;
                case "malformed":
                    foreach (var file in Directory.GetFiles(backup))
                        File.WriteAllText(file, "2.54.0-r5+" + new string('x', 40));
                    break;
                case "bootstrap": Directory.CreateDirectory(Path.Combine(backup, "_bootstrap")); break;
            }
            var refusal = UpdateBackup.CheckSnapshotCompatibility(backup, config, out _, File.ReadAllText);
            Assert.True(refusal?.NeedsCompatibleRepair);
        }
        finally { CleanUp(root); }
    }

    [Fact]
    public void CreateSnapshot_CopiesAppDirToBak()
    {
        var root = CreateFakeInstall();
        try
        {
            var result = UpdateBackup.CreateSnapshot(root);
            Assert.True(result.Success, $"CreateSnapshot failed: {result.Diagnostic}");
            Assert.Equal(Path.Combine(root, "app.bak"), result.SnapshotPath);
            Assert.True(Directory.Exists(Path.Combine(root, "app.bak")),
                "app.bak/ should exist after CreateSnapshot");

            var srcFiles = Directory.GetFiles(Path.Combine(root, "app"), "*", SearchOption.AllDirectories);
            var bakFiles = Directory.GetFiles(Path.Combine(root, "app.bak"), "*", SearchOption.AllDirectories);
            Assert.Equal(srcFiles.Length, bakFiles.Length);

            foreach (var src in srcFiles)
            {
                var rel = Path.GetRelativePath(Path.Combine(root, "app"), src);
                var dst = Path.Combine(root, "app.bak", rel);
                Assert.True(File.Exists(dst), $"missing in snapshot: {rel}");
                Assert.Equal(File.ReadAllText(src), File.ReadAllText(dst));
            }

            Assert.False(Directory.Exists(Path.Combine(root, "app.bak.tmp")),
                "app.bak.tmp/ leaked after successful CreateSnapshot");
        }
        finally { CleanUp(root); }
    }

    [Fact]
    public void SnapshotLeavesPrivateRepairScratchInPlace()
    {
        var root = CreateFakeInstall();
        try
        {
            var scratch = Directory.CreateDirectory(Path.Combine(root, "app", ".repair-temp")).FullName;
            File.WriteAllText(Path.Combine(scratch, "transient.txt"), "fixture");
            var result = UpdateBackup.CreateSnapshot(root);
            Assert.True(result.Success, result.Diagnostic);
            Assert.False(Directory.Exists(Path.Combine(result.SnapshotPath, ".repair-temp")));
            Assert.True(File.Exists(Path.Combine(scratch, "transient.txt")));
        }
        finally { CleanUp(root); }
    }

    [Fact]
    public void DeleteSnapshot_StaleGenerationCannotDeleteReplacement()
    {
        var root = CreateFakeInstall();
        try
        {
            var first = UpdateBackup.CreateSnapshot(root);
            Assert.True(first.Success, first.Diagnostic);
            var firstGeneration = UpdateBackup.GetSnapshotGeneration(root);
            Assert.NotNull(firstGeneration);

            File.WriteAllText(Path.Combine(root, "app", "new-generation.dll"), "new");
            var second = UpdateBackup.CreateSnapshot(root);
            Assert.True(second.Success, second.Diagnostic);
            var secondGeneration = UpdateBackup.GetSnapshotGeneration(root);
            Assert.NotNull(secondGeneration);
            Assert.NotEqual(firstGeneration, secondGeneration);

            Assert.False(UpdateBackup.DeleteSnapshot(root, firstGeneration!));
            Assert.True(File.Exists(Path.Combine(root, "app.bak", "new-generation.dll")));
            Assert.Equal(secondGeneration, UpdateBackup.GetSnapshotGeneration(root));

            Assert.True(UpdateBackup.DeleteSnapshot(root, secondGeneration!));
            Assert.False(Directory.Exists(Path.Combine(root, "app.bak")));
            Assert.Null(UpdateBackup.GetSnapshotGeneration(root));
        }
        finally { CleanUp(root); }
    }

    [Fact]
    public void SnapshotOperations_RefuseWhileInstallLockIsHeld()
    {
        var root = CreateFakeInstall();
        try
        {
            var snapshot = UpdateBackup.CreateSnapshot(root);
            Assert.True(snapshot.Success, snapshot.Diagnostic);

            using var heldLock = new FileStream(
                Path.Combine(root, UpdateBackup.OperationLockName),
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None);

            var create = UpdateBackup.CreateSnapshot(root);
            var restore = UpdateBackup.RestoreSnapshot(root, Directory.Move);
            var delete = UpdateBackup.DeleteSnapshot(root);

            Assert.False(create.Success);
            Assert.Contains("in progress", create.Diagnostic);
            Assert.False(restore.Restored);
            Assert.True(restore.OperationInProgress);
            Assert.Contains("in progress", restore.Reason);
            Assert.False(delete);
            Assert.True(Directory.Exists(Path.Combine(root, "app")));
            Assert.True(Directory.Exists(Path.Combine(root, "app.bak")));
            Assert.False(Directory.Exists(Path.Combine(root, "app.bak.tmp")));
        }
        finally { CleanUp(root); }
    }

    [Fact]
    public void RestoreSnapshot_ReplacesCorruptedAppWithBackup()
    {
        var root = CreateFakeInstall();
        try
        {
            UpdateBackup.CreateSnapshot(root);

            var firstFile = Directory.GetFiles(Path.Combine(root, "app"))
                .First(f => f.EndsWith(".dll"));
            File.WriteAllText(firstFile, "CORRUPTED");
            File.Delete(Directory.GetFiles(Path.Combine(root, "app", "runtimes", "win-x64", "native"))
                .First());

            var r = UpdateBackup.RestoreSnapshot(root, Directory.Move);
            Assert.True(r.Restored, $"RestoreSnapshot failed: {r.Reason}");

            Assert.Contains("dll-content", File.ReadAllText(firstFile));

            Assert.False(Directory.Exists(Path.Combine(root, "app.bak")));
            var second = UpdateBackup.RestoreSnapshot(root, Directory.Move);
            Assert.False(second.Restored);
        }
        finally { CleanUp(root); }
    }

    [Fact]
    public void RestoreSnapshot_CompensationFailure_PreservesStagedApp()
    {
        var root = CreateFakeInstall();
        try
        {
            UpdateBackup.CreateSnapshot(root);
            File.WriteAllText(Path.Combine(root, "app", "current-tree.txt"), "recoverable");
            var moveAttempt = 0;

            var result = UpdateBackup.RestoreSnapshot(root, (source, destination) =>
            {
                moveAttempt++;
                if (moveAttempt >= 2)
                    throw new IOException($"injected move failure {moveAttempt}");
                Directory.Move(source, destination);
            });

            var stage = Assert.Single(Directory.GetDirectories(root, "app.displaced-*"));
            Assert.False(result.Restored);
            Assert.Contains("restore failed", result.Reason);
            Assert.Contains("compensation failed", result.Reason);
            Assert.Contains(stage, result.Reason);
            Assert.False(Directory.Exists(Path.Combine(root, "app")));
            Assert.True(Directory.Exists(Path.Combine(root, "app.bak")));
            Assert.Equal("recoverable", File.ReadAllText(Path.Combine(stage, "current-tree.txt")));
            Assert.Equal(3, moveAttempt);
            Assert.False(UpdateBackup.DeleteSnapshot(root));
            Assert.True(Directory.Exists(Path.Combine(root, "app.bak")));
            Assert.True(Directory.Exists(stage));

            var retryMove = 0;
            var retry = UpdateBackup.RestoreSnapshot(root, (source, destination) =>
            {
                retryMove++;
                if (retryMove == 1)
                    throw new IOException("injected retry snapshot move failure");
                Directory.Move(source, destination);
            });

            Assert.False(retry.Restored);
            Assert.Equal(1, retryMove);
            Assert.False(Directory.Exists(Path.Combine(root, "app")));
            Assert.Equal("recoverable", File.ReadAllText(Path.Combine(stage, "current-tree.txt")));
            Assert.True(UpdateBackup.RestoreSnapshot(root, Directory.Move).Restored);
            Assert.True(Directory.Exists(stage)); // An earlier transaction's tree remains available for recovery.
        }
        finally { CleanUp(root); }
    }

    [Fact]
    public void AmbiguousLegacyStageIsNeverPromotedOrDeleted()
    {
        var root = CreateFakeInstall();
        try
        {
            var stage = Directory.CreateDirectory(Path.Combine(root, "app.bak.tmp")).FullName;
            var evidence = Path.Combine(stage, "partial.txt");
            File.WriteAllText(evidence, "ambiguous");
            Assert.True(UpdateBackup.CreateSnapshot(root).Success);
            var app = Path.Combine(root, "app");
            Directory.Delete(app, true);
            var result = UpdateBackup.RestoreSnapshot(root, Directory.Move, relaunch: () => throw new IOException("fixture"));
            Assert.True(result.RelaunchRejected);
            Assert.False(Directory.Exists(app));
            Assert.True(Directory.Exists(Path.Combine(root, "app.bak")));
            Assert.True(UpdateBackup.RestoreSnapshot(root, Directory.Move).Restored);
            Assert.True(UpdateBackup.DeleteSnapshot(root));
            Assert.Equal("ambiguous", File.ReadAllText(evidence));
        }
        finally { CleanUp(root); }
    }

    [Fact]
    public void FlatInstallReadsOnlyItsOwnMarkerAndLock()
    {
        var root = CreateFakeInstall();
        try
        {
            var app = Path.Combine(root, "app");
            var flat = Directory.CreateDirectory(Path.Combine(root, "relocated-flat")).FullName;
            File.WriteAllText(Path.Combine(app, UpdateBackup.FailureMarkerName), "sibling");
            Assert.Equal(root, UpdateBackup.SnapshotInstallDirectory(app + Path.DirectorySeparatorChar));
            Assert.Null(UpdateBackup.SnapshotInstallDirectory(flat + Path.DirectorySeparatorChar));
            Assert.False(UpdateBackup.HasApplicationFailureMarker(flat));
            File.WriteAllText(Path.Combine(flat, UpdateBackup.FailureMarkerName), "flat");
            Assert.Equal("flat", UpdateBackup.ReadApplicationFailureMarker(flat));
            Assert.False(UpdateBackup.CheckFlatInstall(flat).Restored);
            using var held = File.Open(Path.Combine(flat, UpdateBackup.OperationLockName), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.True(UpdateBackup.CheckFlatInstall(flat).OperationInProgress);
            Assert.Equal("sibling", UpdateBackup.ReadApplicationFailureMarker(app));
        }
        finally { CleanUp(root); }
    }

    [Fact]
    public void CompensationRevalidatesThisTransactionsDisplacedTreeUnderLock()
    {
        var root = CreateFakeInstall();
        try
        {
            Assert.True(UpdateBackup.CreateSnapshot(root).Success);
            var app = Path.Combine(root, "app");
            File.WriteAllText(Path.Combine(app, "live.txt"), "retained");
            var verified = new List<string>();
            void Verify(string path)
            {
                Assert.True(UpdateBackup.RestoreSnapshot(root, Directory.Move).OperationInProgress);
                verified.Add(path);
                if (path != app) throw new UnauthorizedAccessException("Fixture ACL no longer trusted.");
            }
            var result = UpdateBackup.RestoreSnapshot(root, Directory.Move,
                relaunch: () => throw new IOException("fixture"), validateDisplaced: Verify);
            var stage = Assert.Single(Directory.GetDirectories(root, "app.displaced-*"));
            Assert.True(result.RelaunchRejected);
            Assert.Equal(new[] { app, stage }, verified);
            Assert.False(Directory.Exists(app));
            Assert.True(Directory.Exists(Path.Combine(root, "app.bak")));
            Assert.Equal("retained", File.ReadAllText(Path.Combine(stage, "live.txt")));
        }
        finally { CleanUp(root); }
    }
}

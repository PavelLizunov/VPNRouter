using System;
using System.IO;
using System.Linq;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class UpdateBackupTests
{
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
}

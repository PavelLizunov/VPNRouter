using System.IO.Compression;
using System.Security.Cryptography;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public class WindowsStandardUpdateTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExtractVerifiedWindowsArchive_PublishesMatchingReleaseLayout(bool bootstrap)
    {
        var work = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(work.FullName, "release.zip");
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
            {
                using (var gui = new StreamWriter(zip.CreateEntry(bootstrap ? "VPNRouter.GUI.exe" : "app/VPNRouter.GUI.exe").Open()))
                    gui.Write("launcher");
                using (var library = new StreamWriter(zip.CreateEntry((bootstrap ? "_bootstrap/" : "app/") + "library.dll").Open()))
                    library.Write("payload");
                using var app = new StreamWriter(zip.CreateEntry((bootstrap ? "_bootstrap/" : "app/") + "VPNRouter.App.exe").Open());
                app.Write("release");
            }
            var digest = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
            var preview = Path.Combine(work.FullName, "preview");
            using (var input = File.OpenRead(file))
                UpdateChecker.PrepareWindowsPreview(input, preview, TestContext.Current.CancellationToken);
            Assert.Empty(Directory.GetFiles(preview, "library.dll", SearchOption.AllDirectories));
            if (bootstrap)
                Assert.Equal("release", File.ReadAllText(RollbackArtifactPolicy.CanonicalRecoveryAppPath(preview)!));
            File.WriteAllText(Directory.GetFiles(preview, "VPNRouter.GUI.exe", SearchOption.AllDirectories).Single(), "modified");

            var output = Path.Combine(work.FullName, "publish");
            Assert.Throws<InvalidDataException>(() => UpdateChecker.ExtractVerifiedWindowsArchive(file, new string('0', 64), output));
            Assert.False(Directory.Exists(output));
            var payload = UpdateChecker.ExtractVerifiedWindowsArchive(file, digest, output);
            Assert.Equal("release", File.ReadAllText(Path.Combine(payload, "VPNRouter.App.exe")));
            Assert.Equal("launcher", File.ReadAllText(Path.Combine(payload, "VPNRouter.GUI.exe")));
            Assert.Equal("payload", File.ReadAllText(Path.Combine(payload, "library.dll")));
            File.AppendAllText(file, "changed after preview");
            Assert.Throws<InvalidDataException>(() => UpdateChecker.ExtractVerifiedWindowsArchive(file, digest, output));
        }
        finally { work.Delete(recursive: true); }
    }

    [Theory]
    [InlineData("../other-attempt/file.dll")]
    [InlineData(@"app\..\outside.dll")]
    [InlineData("APP/vpnrouter.gui.EXE")]
    [InlineData("app/data.dll:stream")]
    [InlineData("app/NUL.dll")]
    [InlineData("app/trailing./file")]
    [InlineData("APP")]
    [InlineData("app/VPNRouter.GUI.exe/file")]
    public void PreviewRefusesInvalidPathsBeforeRestart(string path)
    {
        var work = Directory.CreateTempSubdirectory();
        try
        {
            using var input = new MemoryStream();
            using (var zip = new ZipArchive(input, ZipArchiveMode.Create, leaveOpen: true))
            {
                zip.CreateEntry("app/VPNRouter.GUI.exe");
                zip.CreateEntry(path);
            }
            Assert.Throws<InvalidDataException>(() =>
                UpdateChecker.PrepareWindowsPreview(input, Path.Combine(work.FullName, "preview"),
                    TestContext.Current.CancellationToken));
            Assert.False(Directory.Exists(Path.Combine(work.FullName, "other-attempt")));
        }
        finally { work.Delete(recursive: true); }
    }

    [Fact]
    public void Preview_RefusesWhenOnlyTheSmallPreviewFits()
    {
        var work = Directory.CreateTempSubdirectory();
        try
        {
            using var input = new MemoryStream();
            using (var zip = new ZipArchive(input, ZipArchiveMode.Create, leaveOpen: true))
            {
                zip.CreateEntry("app/VPNRouter.GUI.exe");
                using var payload = zip.CreateEntry("app/library.dll").Open();
                payload.Write(new byte[32768]);
            }
            var error = Assert.Throws<IOException>(() => UpdateChecker.PrepareWindowsPreview(
                input, work.FullName, TestContext.Current.CancellationToken, availableSpace: () => 16384));
            Assert.Equal(Core.Localization.Strings.UpdateSpaceRequired, error.Message);
        }
        finally { work.Delete(recursive: true); }
    }

    [Fact]
    public void AttemptCleanup_LeavesSiblingAndUnrelatedDirectoriesAlone()
    {
        var work = Directory.CreateTempSubdirectory();
        try
        {
            var root = work.CreateSubdirectory("staging");
            var mine = root.CreateSubdirectory(Guid.NewGuid().ToString("N"));
            var sibling = root.CreateSubdirectory(Guid.NewGuid().ToString("N"));
            var outside = work.CreateSubdirectory(Guid.NewGuid().ToString("N"));
            var other = root.CreateSubdirectory("app.bak");
            File.WriteAllText(Path.Combine(mine.FullName, "partial.zip"), "partial");

            foreach (var directory in new[] { other, outside, mine })
                UpdateChecker.TryDeleteWindowsAttempt(root.FullName, directory.FullName);

            Assert.False(Directory.Exists(mine.FullName));
            foreach (var directory in new[] { sibling, other, outside })
                Assert.True(Directory.Exists(directory.FullName));
        }
        finally { work.Delete(recursive: true); }
    }

    [Theory]
    [InlineData("https://github.com/PavelLizunov/VPNRouter/releases/download/v1.2.3/VPNRouter-v1.2.3-win.zip", true)]
    [InlineData("https://github.com/PavelLizunov/VPNRouter/releases/download/v1.2.3/VPNRouter-update-v1.2.3-win.zip", true)]
    [InlineData("https://example.test/releases/download/v1.2.3/VPNRouter-v1.2.3-win.zip", false)]
    [InlineData("https://github.com/PavelLizunov/VPNRouter/releases/download/v1.2.2/VPNRouter-v1.2.3-win.zip", false)]
    [InlineData("https://github.com/PavelLizunov/VPNRouter/releases/download/v1.2.3/VPNRouter-install-v1.2.3.zip", true)]
    [InlineData("https://github.com/PavelLizunov/VPNRouter/releases/download/v1.2.3/VPNRouter-install-v1.2.2.zip", false)]
    public void OnlyRequestedOfficialReleaseIsEligible(string url, bool expected)
    {
        Assert.Equal(expected, UpdateChecker.IsOfficialWindowsRelease(new Uri(url), "1.2.3"));
        Assert.Equal(expected, UpdateChecker.IsOfficialWindowsRelease(new Uri(url + ".sha256"), "1.2.3", checksum: true));
        Assert.False(UpdateChecker.IsOfficialWindowsRelease(new Uri(url), "1.2.3", checksum: true));
    }
}

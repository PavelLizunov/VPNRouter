using VPNRouter.Android;

namespace VPNRouter.Tests;

[Trait("Category", "Unit")]
public sealed class AndroidUpdatePackageTests
{
    private const string PackageName = "com.ninitux.vpnrouter";

    [Theory]
    [InlineData("v2.52.0-r2", "2.52.0-r2", 2_052_002L, 2_052_003L, true)]
    [InlineData("2.52.0", "2.52.0", 2_052_099L, 2_052_100L, true)]
    [InlineData("v2.52.0-r2", "2.52.0-r1", 2_052_002L, 2_052_003L, false)]
    [InlineData("v2.52.0", "2.52.1", 2_052_000L, 2_052_200L, false)]
    [InlineData("v2.52.0", "2.52.0+testhook", 2_052_000L, 2_052_100L, false)]
    [InlineData("v2.52.0", "2.52.0", 2_052_100L, 2_052_100L, false)]
    [InlineData("v2.52.0", "2.52.0", 2_052_101L, 2_052_100L, false)]
    [InlineData("v2.52.0", null, 2_052_000L, 2_052_100L, false)]
    [InlineData("v", "", 1L, 2L, false)]
    [InlineData("v2.52.0", "2.52.0", 4_294_967_296L, 4_294_967_297L, true)]
    public void IsOfferedUpgrade_RequiresTheExactOfferedVersionAndAHigherCode(string offer, string? archive,
        long installedCode, long archiveCode, bool expected)
    {
        Assert.Equal(expected, AndroidUpdatePackage.IsOfferedUpgrade(offer, archive, installedCode, archiveCode));
    }

    [Fact]
    public void CreateDownloadFile_SecondAttemptPreservesFirstFileForInstaller()
    {
        var cache = Directory.CreateTempSubdirectory("vpnrouter-update-");
        try
        {
            string firstPath;
            using (var first = AndroidUpdatePackage.CreateDownloadFile(cache.FullName))
            {
                firstPath = first.Name;
                first.WriteByte(31);
            }

            string secondPath;
            using (var second = AndroidUpdatePackage.CreateDownloadFile(cache.FullName))
            {
                secondPath = second.Name;
                second.WriteByte(42);
            }

            Assert.NotEqual(firstPath, secondPath);
            Assert.Equal(new byte[] { 31 }, File.ReadAllBytes(firstPath));
            Assert.Equal(new byte[] { 42 }, File.ReadAllBytes(secondPath));
            AndroidUpdatePackage.DeleteDownloadFile(secondPath);
            Assert.False(File.Exists(secondPath));
            Assert.Equal(new byte[] { 31 }, File.ReadAllBytes(firstPath));
        }
        finally
        {
            cache.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(new[] { "release" }, new[] { "release" }, null)]
    [InlineData(new[] { "first", "second" }, new[] { "second", "first" }, null)]
    [InlineData(new[] { "release" }, new[] { "rotated" }, new[] { "release", "rotated" })]
    public void Evaluate_MatchingSignersOrForwardRotation_IsEligible(
        string[] installed, string[] archive, string[]? history)
    {
        Assert.Equal(AndroidUpdatePackageStatus.Eligible,
            AndroidUpdatePackage.Evaluate(PackageName, PackageName, installed, archive, history));
    }

    [Theory]
    [InlineData(new[] { "debug" }, new[] { "release" }, new[] { "release" })]
    [InlineData(new[] { "debug" }, new[] { "release" }, null)]
    [InlineData(new[] { "rotated" }, new[] { "release" }, new[] { "release" })]
    [InlineData(new[] { "first", "second" }, new[] { "first" }, null)]
    [InlineData(new[] { "first" }, new[] { "first", "second" }, null)]
    [InlineData(new[] { "first" }, new[] { "second" }, new[] { "first", "unrelated" })]
    public void Evaluate_UnrelatedOrPartialSigners_RejectsUpdate(
        string[] installed, string[] archive, string[]? history)
    {
        Assert.Equal(AndroidUpdatePackageStatus.SignerMismatch,
            AndroidUpdatePackage.Evaluate(PackageName, PackageName, installed, archive, history));
    }

    [Theory]
    [InlineData("com.example.other", new[] { "release" }, new[] { "release" })]
    [InlineData(null, new[] { "release" }, new[] { "release" })]
    [InlineData(PackageName, new[] { "release" }, null)]
    [InlineData(PackageName, null, new[] { "release" })]
    [InlineData(PackageName, new[] { "release" }, new string[] { })]
    [InlineData(PackageName, new[] { "release" }, new[] { "" })]
    public void Evaluate_WrongPackageOrMissingIdentity_RejectsPackage(
        string? archivePackageName, string[]? installed, string[]? archive)
    {
        Assert.Equal(AndroidUpdatePackageStatus.InvalidPackage,
            AndroidUpdatePackage.Evaluate(PackageName, archivePackageName, installed, archive));
    }
}

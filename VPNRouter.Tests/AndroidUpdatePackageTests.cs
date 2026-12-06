using VPNRouter.Android;

namespace VPNRouter.Tests;

public sealed class AndroidUpdatePackageTests
{
    private const string PackageName = "com.ninitux.vpnrouter";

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

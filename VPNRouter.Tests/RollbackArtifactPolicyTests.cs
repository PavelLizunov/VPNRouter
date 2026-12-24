#nullable enable

using System;
using System.IO;
using System.Runtime.InteropServices;
using VPNRouter.Core.Services;
using VPNRouter.Core.Services.UpdateSources;
using Xunit;

namespace VPNRouter.Tests;

public sealed class RollbackArtifactPolicyTests
{
    private const string CurrentVersion = "2.51.1-r1";
    private const string TargetVersion = "2.50.5";
    private const string Commit = "097393a79641848e84cb76aa324b8bc873da3ed6";

    private static UpdateSourceInfo Listed(string version = TargetVersion, bool prerelease = false) => new(
        Version: version,
        ReleaseUrl: $"https://github.com/PavelLizunov/VPNRouter/releases/tag/v{version}",
        AssetName: $"VPNRouter-v{version}-win.zip",
        DownloadUrl: $"https://github.com/PavelLizunov/VPNRouter/releases/download/v{version}/VPNRouter-v{version}-win.zip",
        AssetSize: 72_127_549,
        AssetSha256: new string('a', 64),
        IsPrerelease: prerelease,
        ReleaseNotes: string.Empty);

    private static RollbackArtifactVerdict Evaluate(
        UpdateSourceInfo? listed,
        string current = CurrentVersion,
        bool includePrereleases = false,
        bool isWindows = true,
        Architecture architecture = Architecture.X64,
        bool isStandardBuild = true,
        string[]? revoked = null) =>
        RollbackArtifactPolicy.CreateSignedRecoveryArtifact(
            current,
            includePrereleases,
            listed,
            revoked,
            isWindows,
            architecture,
            isStandardBuild);

    [Fact]
    public void EmbeddedRecoveryManifest_VerifiesWithPublisherKey()
    {
        var verification = SignedRecoveryManifestTrust.Verification;

        Assert.True(verification.IsValid, verification.ReasonCode);
        Assert.NotNull(verification.Manifest);
        Assert.Equal(TargetVersion, verification.Manifest!.Version);
        Assert.Equal("stable", verification.Manifest.Channel);
        Assert.Equal("windows", verification.Manifest.Platform);
        Assert.Equal("x64", verification.Manifest.Arch);
        Assert.Equal("standard", verification.Manifest.Edition);
        Assert.Equal($"VPNRouter-update-v{TargetVersion}-win.zip", verification.Manifest.Asset);
        Assert.Equal(72_127_549, verification.Manifest.Size);
        Assert.Equal("d9053ea06a8abc0ef7bee09b52f83d035b662e3e838818a254f7077aae6068c2",
            verification.Manifest.Sha256);
        Assert.Equal("097393a79641848e84cb76aa324b8bc873da3ed6", verification.Manifest.Commit);
    }

    [Fact]
    public void SignedRecoveryArtifact_AcceptedOnlyFromOfficialHistory()
    {
        var verdict = Evaluate(Listed());

        Assert.True(verdict.Eligible, verdict.DetailCode);
        Assert.Equal(RollbackArtifactProvenance.SignedRecoveryManifest, verdict.Provenance);
        Assert.NotNull(verdict.Artifact);
        Assert.Equal(TargetVersion, verdict.Artifact!.Version);
        Assert.Equal($"VPNRouter-update-v{TargetVersion}-win.zip", verdict.Artifact.AssetName);
        Assert.Equal(72_127_549, verdict.Artifact.AssetSize);
        Assert.Equal("d9053ea06a8abc0ef7bee09b52f83d035b662e3e838818a254f7077aae6068c2",
            verdict.Artifact.AssetSha256);
        Assert.True(verdict.Artifact.RequireExactSize);
        Assert.Equal("https://github.com/PavelLizunov/VPNRouter/releases/download/v2.50.5/" +
                     "VPNRouter-update-v2.50.5-win.zip", verdict.Artifact.DownloadUrl);
    }

    [Fact]
    public void VersionMismatchOrPrerelease_IsRefused()
    {
        Assert.False(Evaluate(Listed("2.50.4")).Eligible);
        Assert.False(Evaluate(Listed(prerelease: true)).Eligible);
    }

    [Fact]
    public void RevokedVersion_IsRefused()
    {
        Assert.Equal("revoked", Evaluate(Listed(), revoked: new[] { TargetVersion }).ReasonCode);
    }
}

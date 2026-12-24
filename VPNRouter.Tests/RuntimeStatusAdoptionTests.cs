using System;
using System.IO;
using System.Linq;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public sealed class RuntimeStatusAdoptionTests
{
    [Fact]
    public void LegacyV1_LiveRecordedChild_IsCompatibleButUnrelatedVerifierCannotSatisfyIt()
    {
        var path = @"C:\ProgramData\VPNRouter\bin\sing-box-lx.exe";
        var currentConfig = @"C:\ProgramData\VPNRouter\config\current.json";
        var record = new RuntimeOwnerRecordRead(
            RuntimeOwnerRecordKind.LegacyV1,
            new RuntimeOwnerRecord(1, path, 0, 0, 5001, 0));
        var recordedChild = new OwnedProcessIdentity(5001, 10, path);
        var verifier = new OwnedProcessIdentity(5002, 20, path);

        var found = ProcessOwnership.FindOwnedSingBox(
            record,
            new[] { verifier, recordedChild },
            pid => pid == recordedChild.Pid
                ? $"\"{path}\" run -c \"{currentConfig}\""
                : $"\"{path}\" check -c verifier.json",
            @"C:\ProgramData\VPNRouter\bin",
            currentConfig);
        Assert.NotNull(found);
        Assert.Equal(recordedChild, found.Value);

        var verifierOnly = ProcessOwnership.FindOwnedSingBox(
            record,
            new[] { verifier },
            _ => $"\"{path}\" run -c verifier.json",
            @"C:\ProgramData\VPNRouter\bin",
            currentConfig);
        Assert.Null(verifierOnly);
    }

    [Fact]
    public void ReusedPid_WithDifferentStartIdentity_DoesNotRetainCliDetails()
    {
        const int reusedPid = 9101;
        var recorded = new OwnedProcessIdentity(reusedPid, 1000, @"D:\runtime\sing-box-lx.exe");
        var reused = recorded with { StartedAtUtcTicks = 1001 };
        var owner = new OwnedProcessIdentity(9100, 900, @"D:\runtime\VPNRouter.CLI.exe");

        Assert.False(ProcessOwnership.PersistedCliStateMatches(
            reusedPid,
            new DateTime(2000, DateTimeKind.Utc),
            identityReader: pid => pid == owner.Pid ? owner : reused,
            ownerOverride: CurrentOwner(recorded, owner)));
    }

    private static RuntimeOwnerRecordRead CurrentOwner(
        OwnedProcessIdentity child,
        OwnedProcessIdentity? owner = null)
    {
        var ownerIdentity = owner ?? child;
        return new(
            RuntimeOwnerRecordKind.CurrentV2,
            new RuntimeOwnerRecord(
                2,
                child.ExecutablePath,
                ownerIdentity.Pid,
                ownerIdentity.StartedAtUtcTicks,
                child.Pid,
                child.StartedAtUtcTicks));
    }
}

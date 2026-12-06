using System;
using System.Linq;

namespace VPNRouter.Android;

internal enum AndroidUpdatePackageStatus
{
    Eligible,
    InvalidPackage,
    SignerMismatch,
}

internal static class AndroidUpdatePackage
{
    internal static AndroidUpdatePackageStatus Evaluate(
        string installedPackageName,
        string? archivePackageName,
        string?[]? installedSigners,
        string?[]? archiveSigners,
        string?[]? archiveSignerHistory = null)
    {
        if (!string.Equals(installedPackageName, archivePackageName, StringComparison.Ordinal) ||
            installedSigners is not { Length: > 0 } || installedSigners.Any(string.IsNullOrEmpty) ||
            archiveSigners is not { Length: > 0 } || archiveSigners.Any(string.IsNullOrEmpty))
            return AndroidUpdatePackageStatus.InvalidPackage;

        if (installedSigners.ToHashSet(StringComparer.Ordinal).SetEquals(archiveSigners))
            return AndroidUpdatePackageStatus.Eligible;

        // Android validates the capabilities of a forward signing lineage during installation.
        if (installedSigners.Length == 1 && archiveSigners.Length == 1 &&
            archiveSignerHistory is { Length: > 1 } &&
            string.Equals(archiveSignerHistory[^1], archiveSigners[0], StringComparison.Ordinal) &&
            archiveSignerHistory.Contains(installedSigners[0], StringComparer.Ordinal))
            return AndroidUpdatePackageStatus.Eligible;

        return AndroidUpdatePackageStatus.SignerMismatch;
    }
}

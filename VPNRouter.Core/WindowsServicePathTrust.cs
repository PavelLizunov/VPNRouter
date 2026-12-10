using System.Runtime.Versioning;
using System.Security.AccessControl;

namespace VPNRouter.Core;

[SupportedOSPlatform("windows")]
internal static class WindowsServicePathTrust
{
    private const string TrustedInstallerSid = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";
    private const int GenericWrite = 0x40000000;
    private const int GenericAll = 0x10000000;

    internal static string Verify(string path, bool directory, bool allowMissing = false,
        bool trustServicingAccount = false)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
            throw new UnauthorizedAccessException("LocalSystem requires a fully qualified local path.");

        var fullPath = Path.GetFullPath(path);
        var root = Path.GetPathRoot(fullPath)!;
        if (root.Length != 3 || root[1] != ':' || fullPath.AsSpan(root.Length).Contains(':')
            || new DriveInfo(root).DriveType != DriveType.Fixed)
            throw new UnauthorizedAccessException("LocalSystem requires a path on a local fixed drive.");

        FileSystemInfo target = directory ? new DirectoryInfo(fullPath) : new FileInfo(fullPath);
        var parents = new Stack<DirectoryInfo>();
        var parent = Directory.GetParent(fullPath);
        for (var ancestor = parent; ancestor != null; ancestor = ancestor.Parent)
            parents.Push(ancestor);
        while (parents.TryPop(out var candidate))
            VerifyEntry(candidate, restrictWrites: ReferenceEquals(candidate, parent), allowMissing: false,
                trustServicingAccount);
        VerifyEntry(target, restrictWrites: true, allowMissing, trustServicingAccount);
        return fullPath;
    }

    private static void VerifyEntry(FileSystemInfo entry, bool restrictWrites, bool allowMissing,
        bool trustServicingAccount)
    {
        FileAttributes attributes;
        try { attributes = File.GetAttributes(entry.FullName); }
        catch (IOException ex) when (allowMissing && ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return;
        }

        if ((attributes & FileAttributes.ReparsePoint) != 0 ||
            ((attributes & FileAttributes.Directory) != 0) != (entry is DirectoryInfo))
            throw new UnauthorizedAccessException($"LocalSystem refused a redirected or unexpected path: {entry.FullName}");

        const AccessControlSections sections = AccessControlSections.Owner | AccessControlSections.Access;
        FileSystemSecurity acl = entry is DirectoryInfo directory
            ? directory.GetAccessControl(sections)
            : ((FileInfo)entry).GetAccessControl(sections);
        var descriptor = new RawSecurityDescriptor(acl.GetSecurityDescriptorBinaryForm(), 0);
        if (!HasSafePermissions(descriptor, restrictWrites, trustServicingAccount))
            throw new UnauthorizedAccessException(
                $"LocalSystem refused unsafe ownership or write permissions on {entry.FullName}. " +
                "Use a path owned and writable only by SYSTEM or Administrators.");
    }

    internal static bool HasSafePermissions(RawSecurityDescriptor descriptor, bool restrictWrites,
        bool trustServicingAccount = false)
    {
        // Ancestors may allow users to create siblings, but must prevent removal or replacement.
        const FileSystemRights replace = FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
            | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
        var unsafeMask = (int)(restrictWrites ? replace | FileSystemRights.Write : replace)
            | GenericAll | GenericWrite;
        bool IsTrusted(string? sid) => sid is "S-1-5-18" or "S-1-5-32-544"
            || ((trustServicingAccount || !restrictWrites) && sid == TrustedInstallerSid);

        if (!IsTrusted(descriptor.Owner?.Value) || descriptor.DiscretionaryAcl is not { } dacl)
            return false;

        foreach (GenericAce ace in dacl)
        {
            if ((ace.AceFlags & AceFlags.InheritOnly) != 0) continue;
            if (ace is not QualifiedAce rule) return false;
            if (rule.AceQualifier == AceQualifier.AccessAllowed && !IsTrusted(rule.SecurityIdentifier.Value)
                && (rule.AccessMask & unsafeMask) != 0)
                return false;
        }
        return true;
    }
}

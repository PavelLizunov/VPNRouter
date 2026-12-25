using System;
using System.IO;

namespace VPNRouter.Headless.Storage;

internal static class StorageGuards
{
    internal const UnixFileMode PrivateDirectoryMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    internal const UnixFileMode PrivateFileMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite;

    internal const UnixFileMode ForbiddenUnixModeMask =
        UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
        UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    internal static FileStreamOptions CreatePrivateFileOptions()
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None
        };
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            options.UnixCreateMode = PrivateFileMode;
        }
        return options;
    }

    internal static void AssertNoSymlinksInPath(string path, string storageName)
    {
        var fullPath = Path.GetFullPath(path);
        var current = fullPath;
        while (!string.IsNullOrEmpty(current))
        {
            if (IsSymlinkOrReparsePoint(current))
            {
                throw new RouterException("storage_error", $"Symlinks are not permitted for {storageName}: {Path.GetFileName(current)}");
            }

            var parent = Directory.GetParent(current);
            if (parent == null || string.Equals(parent.FullName, current, StringComparison.Ordinal))
                break;

            current = parent.FullName;
        }
    }

    private static bool IsSymlinkOrReparsePoint(string path)
    {
        try
        {
            var fileInfo = new FileInfo(path);
            if (fileInfo.LinkTarget != null)
                return true;

            if (fileInfo.Exists && fileInfo.Attributes.HasFlag(FileAttributes.ReparsePoint))
                return true;

            var dirInfo = new DirectoryInfo(path);
            if (dirInfo.LinkTarget != null)
                return true;

            if (dirInfo.Exists && dirInfo.Attributes.HasFlag(FileAttributes.ReparsePoint))
                return true;

            try
            {
                if (File.ResolveLinkTarget(path, returnFinalTarget: false) != null)
                    return true;
            }
            catch { }

            try
            {
                if (Directory.ResolveLinkTarget(path, returnFinalTarget: false) != null)
                    return true;
            }
            catch { }

            return false;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
        catch
        {
            return true; // Fail closed
        }
    }
}

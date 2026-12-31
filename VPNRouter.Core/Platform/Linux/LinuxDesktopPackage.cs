using VPNRouter.Core.Services;

namespace VPNRouter.Core.Platform.Linux;

internal static class LinuxDesktopPackage
{
    internal const string InstallRoot = "/opt/vpnrouter";
    internal const string Runtime = InstallRoot + "/sing-box";

    // AppContext supplies the absolute installation directory. Never follow a
    // user-selected path or a symlink to opt in to a file-capability runtime.
    internal static bool IsPackageDirectory(string path) =>
        OperatingSystem.IsLinux() && Path.TrimEndingDirectorySeparator(path) == InstallRoot;

    internal static bool IsProtectedDirectory(string directory) =>
        HasProtectedDirectoryChain(directory, static path => IsProtectedPath(path, directory: true));

    internal static bool HasProtectedDirectoryChain(string directory, Func<string, bool> trusted)
    {
        if (!OperatingSystem.IsLinux() || !Path.IsPathFullyQualified(directory)) return false;
        for (string? path = Path.TrimEndingDirectorySeparator(directory); !string.IsNullOrEmpty(path);
             path = Path.GetDirectoryName(path))
            if (!trusted(path)) return false;
        return true;
    }

    internal static bool IsProtectedPath(string path, bool directory)
    {
        if (!OperatingSystem.IsLinux() || !Path.IsPathFullyQualified(path)) return false;
        try
        {
            const int atFdcwd = -100, noFollow = 0x100;
            const uint basicStats = 0x7ff;
            return LinuxStatx.Read(atFdcwd, path, noFollow, basicStats, out var stat) == 0 &&
                HasProtectedMetadata(stat.stx_mask, stat.stx_uid, stat.stx_mode, stat.stx_nlink, directory);
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { return false; }
    }

    // The desktop DEB uses 0755, unlike the restricted Arch Headless runtime.
    internal static bool HasProtectedMetadata(uint mask, uint uid, uint mode, uint links, bool directory)
    {
        const uint type = 1, permissions = 2, linkCount = 4, owner = 8;
        var required = type | permissions | owner | (directory ? 0u : linkCount);
        if ((mask & required) != required || uid != 0) return false;
        return directory
            ? (mode & 0xf000) == 0x4000 && (mode & 0x12) == 0
            : mode == (0x8000 | 0x1ed) && links == 1;
    }

    internal static bool IsRuntimeTrusted(string path) =>
        path == Runtime && IsProtectedDirectory(InstallRoot) && IsProtectedPath(Runtime, directory: false);
}

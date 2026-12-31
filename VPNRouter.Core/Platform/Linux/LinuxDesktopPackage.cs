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

    internal static bool IsKnownRuntime(string path) =>
        path is Runtime or SingBoxRuntimePolicy.PackagedExecutablePath ||
        path == Path.Combine(AppPaths.BinDir, "sing-box");

    internal static bool IsLaunchedTunnel(string? command, string executable, string config) =>
        IsKnownRuntime(executable) && Path.IsPathFullyQualified(config) &&
        command?.Split('\0') is [var image, "run", "-c", var path, ""] &&
        image == executable && path == config;

    // The executable is shared by all users and by short-lived verification
    // processes. Only a tunnel using this user's exact config may be adopted.
    internal static bool IsTunnelCommand(string? command, string currentConfig, Func<string, bool>? callerOwnsConfig = null)
    {
        if (command?.Split('\0') is not [Runtime, "run", "-c", var config, ""]) return false;
        if (!Path.IsPathFullyQualified(config) || !config.EndsWith("/vpnrouter/config/current.json", StringComparison.Ordinal))
            return false;
        // An elevated helper's own profile belongs to the administrator.
        // Only the invoking user's directory can authorize that path.
        return callerOwnsConfig is null ? config == currentConfig : callerOwnsConfig(config);
    }

    // For an elevated stop the verified process image must be either the
    // installed runtime or the caller's own binary next to its private config.
    internal static bool IsCallerTunnel(string? command, string image, Func<string, bool> callerOwns)
    {
        if (image == Runtime) return IsTunnelCommand(command, AppPaths.CurrentConfigPath, callerOwns);
        if (command?.Split('\0') is not [var exe, "run", "-c", var config, ""] ||
            exe != image || !Path.IsPathFullyQualified(config) || Path.GetFullPath(config) != config ||
            !config.EndsWith("/vpnrouter/config/current.json", StringComparison.Ordinal)) return false;
        var dataDir = Path.GetDirectoryName(Path.GetDirectoryName(config))!;
        return image == Path.Combine(dataDir, "bin", "sing-box") && callerOwns(config) && callerOwns(image);
    }

    // The signal helper runs with a different HOME. Check the original user's
    // private config directory, never the path of a verifier or a shared file.
    internal static bool CallerOwnsConfig(string config)
    {
        var caller = Environment.GetEnvironmentVariable("PKEXEC_UID") ?? Environment.GetEnvironmentVariable("SUDO_UID");
        if (!OperatingSystem.IsLinux() || !uint.TryParse(caller, out var uid) || uid == 0) return false;
        try
        {
            const int atFdcwd = -100, noFollow = 0x100;
            const uint required = 1 | 2 | 8;
            return LinuxStatx.Read(atFdcwd, Path.GetDirectoryName(config)!, noFollow, required, out var stat) == 0 &&
                (stat.stx_mask & required) == required && stat.stx_mode == (0x4000 | 0x1c0) && stat.stx_uid == uid;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { return false; }
    }
}

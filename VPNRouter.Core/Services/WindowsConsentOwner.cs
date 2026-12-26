#if !PLATFORM_ANDROID
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace VPNRouter.Core.Services;

// Elevated LocalApplicationData belongs to the process account, which may
// differ from the user who started the VPN in this particular desktop session.
internal static class WindowsConsentOwner
{
    private const int CurrentSession = -1;
    private const int UserName = 5;
    private const int DomainName = 7;

    internal static string? DirectoryForSession()
    {
        if (!OperatingSystem.IsWindows() || AppPaths.IsWindowsLocalSystem) return null;
        using var impersonation = WindowsIdentity.GetCurrent(ifImpersonating: true);
        if (impersonation != null) return null;
        using var identity = WindowsIdentity.GetCurrent();
        return ResolveDirectory(identity.Name, Query(DomainName), Query(UserName),
            () => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    }

    internal static string? ResolveDirectory(string? account, string? domain, string? user, Func<string> localAppData)
    {
        if (string.IsNullOrWhiteSpace(domain) || string.IsNullOrWhiteSpace(user) ||
            domain.Contains('\\') || user.Contains('\\') ||
            !string.Equals(account, domain + "\\" + user, StringComparison.OrdinalIgnoreCase)) return null;
        var local = localAppData();
        return Path.IsPathFullyQualified(local) ? Path.Combine(local, "VPNRouter") : null;
    }

    private static string? Query(int field)
    {
        if (!WTSQuerySessionInformationW(IntPtr.Zero, CurrentSession, field, out var buffer, out var bytes))
            return null;
        try
        {
            if (buffer == IntPtr.Zero || bytes < 2 || (bytes & 1) != 0) return null;
            var value = Marshal.PtrToStringUni(buffer, bytes / 2);
            if (value == null) return null;
            if (value.EndsWith('\0')) value = value[..^1];
            return value.Contains('\0') ? null : value;
        }
        finally { WTSFreeMemory(buffer); }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wtsapi32.dll", ExactSpelling = true)]
    private static extern bool WTSQuerySessionInformationW(IntPtr server, int session, int field,
        out IntPtr buffer, out int bytes);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wtsapi32.dll", ExactSpelling = true)]
    private static extern void WTSFreeMemory(IntPtr buffer);
}
#endif

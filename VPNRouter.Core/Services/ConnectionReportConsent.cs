#if !PLATFORM_ANDROID
namespace VPNRouter.Core.Services;

// This marker belongs to the signed-in desktop user. Never include it in
// AppSettings, profile exports or the shared Windows ProgramData directory.
internal sealed class ConnectionReportConsent(Func<string?> resolveDirectory)
    : DesktopConsentMarker(resolveDirectory, "connection-reports.v1")
{
    internal ConnectionReportConsent(string? directory) : this(() => directory) { }

    protected override ReadOnlySpan<byte> EnabledMarker => "opt-in-v1"u8;

    internal static ConnectionReportConsent ForCurrentUser() => new(CurrentUserDirectory);

    internal static bool ClearForCurrentUser()
    {
        try { return ForCurrentUser().Write(false); }
        catch { return false; }
    }
}
#endif

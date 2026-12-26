#if !PLATFORM_ANDROID
namespace VPNRouter.Core.Services;

// Separate per-user device-local consent marker for desktop "Help the project"
// background probes. Strictly independent of connection-reports.v1 (#832) and
// never stored in AppSettings, profile exports, or Windows ProgramData.
internal sealed class BackgroundProbeConsent(Func<string?> resolveDirectory)
    : DesktopConsentMarker(resolveDirectory, "background-probes.v1")
{
    internal BackgroundProbeConsent(string? directory) : this(() => directory) { }

    protected override ReadOnlySpan<byte> EnabledMarker => "opt-in-probes-v1"u8;

    internal static BackgroundProbeConsent ForCurrentUser() => new(CurrentUserDirectory);

    internal static bool ClearForCurrentUser()
    {
        try { return ForCurrentUser().Write(false); }
        catch { return false; }
    }
}
#endif

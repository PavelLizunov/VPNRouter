using VPNRouter.Core.Services;

namespace VPNRouter.App.ViewModels.Internals;

internal static class ZapretEditionSwitch
{
    internal static void RestoreIfFailed(Action? restore, bool verified, ZapretManager? replacement,
        Func<bool> stopReplacement)
    {
        if (restore == null || (verified && replacement?.IsRunning == true)) return;

        // The previous edition can only restart after the replacement has released its process.
        if (stopReplacement()) restore();
    }
}

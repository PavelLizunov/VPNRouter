using System.IO;
using VPNRouter.Core.Services;

namespace VPNRouter.Android;

// Activity callbacks run on the main thread. Back can destroy MainActivity
// while Avalonia, the main view and the VPN service stay in this process.
internal sealed class AndroidLaunchRecovery
{
    internal enum Action { None, ClearCaches, SuggestDiagnostics }

    private string? _counterPath;
    private bool _resumed;

    internal int PreviousUnfinishedStarts { get; private set; }
    internal Action Recovery { get; private set; }

    internal Action Begin(string filesDirectory)
    {
        if (_counterPath != null) return Action.None;

        _counterPath = Path.Combine(filesDirectory, "launch-counter.json");
        var recommendation = LaunchFailureCounter.RecommendAction(_counterPath);
        PreviousUnfinishedStarts = LaunchFailureCounter.IncrementOnStartup(path: _counterPath) - 1;
        // A counter inherited from a previous version is not evidence of bad settings.
        Recovery = recommendation switch
        {
            "self-repair" or "config-reset" => Action.ClearCaches,
            "safe-mode-prompt" => Action.SuggestDiagnostics,
            _ => Action.None,
        };
        return Recovery;
    }

    internal void MarkResumed()
    {
        if (_resumed || _counterPath == null) return;
        LaunchFailureCounter.MarkStable(_counterPath);
        _resumed = true;
    }
}

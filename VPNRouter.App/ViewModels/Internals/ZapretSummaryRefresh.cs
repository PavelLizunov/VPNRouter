using System.Collections.ObjectModel;
using VPNRouter.Core.Services;

namespace VPNRouter.App.ViewModels.Internals;

internal static class ZapretSummaryRefresh
{
    internal static void Refresh(Action refreshResults, Action<string> onPropertyChanged)
    {
        refreshResults();
        Notify(onPropertyChanged);
    }

    internal static void Notify(Action<string> onPropertyChanged)
    {
        onPropertyChanged(nameof(MainWindowViewModel.IsZapretSummaryVisible));
        onPropertyChanged(nameof(MainWindowViewModel.IsZapretCacheStale));
        onPropertyChanged(nameof(MainWindowViewModel.LblZapretSummaryHeader));
        onPropertyChanged(nameof(MainWindowViewModel.LblZapretSummarySubtext));
        onPropertyChanged(nameof(MainWindowViewModel.LblZapretCacheStatus));
    }

    internal static ObservableCollection<ZapretStrategyDisplayItem> BuildDisplay(
        IEnumerable<string> strategies, ZapretProbeCacheEntry? cached)
    {
        var newDisplay = new ObservableCollection<ZapretStrategyDisplayItem>();
        foreach (var name in strategies)
        {
            if (cached == null)
            {
                newDisplay.Add(FormatStrategyScore(name, 0, 0));
            }
            else if (name == cached.Strategy && cached.LastAttempt == ZapretProbeAttempt.Verified)
            {
                newDisplay.Add(cached.IsStale()
                    ? new ZapretStrategyDisplayItem { NameText = name, Glyph = "⏱", Kind = ZapretStrategyDisplayKind.Stale }
                    : FormatStrategyScore(name, cached.TargetsPassed, cached.TargetsTotal));
            }
            else if ((name != cached.Strategy || cached.LastAttempt == ZapretProbeAttempt.SweepWithoutWinner)
                && cached.PerStrategyResults.TryGetValue(name, out var result))
            {
                newDisplay.Add(FormatStrategyScore(name, result.Passed, result.Total));
            }
            else
            {
                newDisplay.Add(FormatStrategyScore(name, 0, 0));
            }
        }
        return newDisplay;
    }

    private static ZapretStrategyDisplayItem FormatStrategyScore(string name, int passed, int total)
    {
        var (glyph, kind) = (passed, total) switch
        {
            (_, <= 0) => ("◌", ZapretStrategyDisplayKind.Muted),
            (0, _) => ($"✗ 0/{total}", ZapretStrategyDisplayKind.Danger),
            _ when passed == total => ($"✓ {passed}/{total}", ZapretStrategyDisplayKind.Success),
            _ => ($"⚠ {passed}/{total}", ZapretStrategyDisplayKind.Warning),
        };
        return new ZapretStrategyDisplayItem { NameText = name, Glyph = glyph, Kind = kind };
    }
}

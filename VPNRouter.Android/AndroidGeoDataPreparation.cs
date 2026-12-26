using VPNRouter.Core.Services;

namespace VPNRouter.Android;

// A download can fail while a previous copy is still valid. Only the
// generator knows which rules are actually missing from this configuration.
internal sealed class AndroidGeoDataPreparation
{
    internal bool ColdStartOnly { get; private set; }
    internal bool MissingGeo { get; private set; }

    internal void OnMissingRuleSet(string reason)
    {
        ColdStartOnly = true;
        MissingGeo |= reason == GeoDataDownloader.MissingRuleSet;
    }

    internal static async Task PrepareAsync(bool bypassRussianTraffic, bool superStrictMode,
        Func<CancellationToken, Task<bool>> ensureGeoFiles, TimeSpan? budget = null)
    {
        if (!bypassRussianTraffic || superStrictMode) return;

        using var timeout = new CancellationTokenSource(budget ?? TimeSpan.FromSeconds(10));
        try { await ensureGeoFiles(timeout.Token).ConfigureAwait(false); }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            // The generator revalidates the installed pair, including on timeout.
        }
    }
}

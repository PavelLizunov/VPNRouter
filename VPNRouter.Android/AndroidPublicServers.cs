using VPNRouter.Core.Services.FreeConfigs;

namespace VPNRouter.Android;

internal static class AndroidPublicServers
{
    internal static bool CanConnect(FreeConfigEntry? entry) =>
        entry is { Status: FreeConfigStatus.Verified, RequiresSavedRecheck: false } &&
        !FreeConfigFreshness.HasFailedLastCheck(entry) && !string.IsNullOrWhiteSpace(entry.RawUri);

    // Search results stay usable in this session if storage fails. Only expose
    // them as saved once both additions and replacements are durable.
    internal static bool TryKeep(List<FreeConfigEntry> current, IReadOnlyList<FreeConfigEntry> found,
        Func<List<FreeConfigEntry>, bool> save)
    {
        if (found.Count == 0) return true;
        var next = new List<FreeConfigEntry>(current);
        foreach (var row in found)
        {
            if (string.IsNullOrWhiteSpace(row.Id) || !CanConnect(row)) return false;
            int index = next.FindIndex(c => string.Equals(c.Id, row.Id, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) next[index] = row;
            else next.Add(row);
        }
        if (!save(next)) return false;
        current.Clear();
        current.AddRange(next);
        return true;
    }

    // The list can be refreshed while Android is showing a confirmation dialog. Check the
    // actual row instances, not just pool IDs which are reused on a later download.
    internal static bool TryRemove(List<FreeConfigEntry> current, IReadOnlyList<FreeConfigEntry> expected,
        FreeConfigEntry? one, Func<List<FreeConfigEntry>, bool> save)
    {
        if (current.Count == 0 || current.Count != expected.Count) return false;
        var next = new List<FreeConfigEntry>(current.Count);
        for (int i = 0; i < current.Count; i++)
        {
            if (!ReferenceEquals(current[i], expected[i])) return false;
            if (one != null && !ReferenceEquals(one, current[i])) next.Add(current[i]);
        }
        if (one != null && next.Count != current.Count - 1) return false;
        if (!save(next)) return false;
        current.Clear();
        current.AddRange(next);
        return true;
    }
}

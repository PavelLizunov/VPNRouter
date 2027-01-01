using VPNRouter.Core.Models;

namespace VPNRouter.Android;

// Category membership is a filter, not an instruction to reroute an app.
internal static class AndroidPickerCategories
{
    internal static bool Same(IReadOnlyList<CustomCategory>? current, IReadOnlyList<CustomCategory> expected)
    {
        if (current == null || current.Count != expected.Count) return false;
        for (int i = 0; i < current.Count; i++)
        {
            var a = current[i];
            var b = expected[i];
            if (a == null || b == null || a.Name != b.Name || a.Enabled != b.Enabled ||
                !(a.Apps ?? []).SequenceEqual(b.Apps ?? [], StringComparer.Ordinal)) return false;
        }
        return true;
    }

    internal static List<CustomCategory>? Add(IReadOnlyList<CustomCategory> saved, string name)
    {
        name = name.Trim();
        if (name.Length == 0 || AndroidCategoryDefaults.Find(name) != null ||
            saved.Any(c => string.Equals(c.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase))) return null;
        return [.. saved, new CustomCategory { Name = name, Enabled = true }];
    }

    internal static List<CustomCategory>? Change(IReadOnlyList<CustomCategory> saved,
        CustomCategory target, string? package = null, bool include = false)
    {
        if (AndroidCategoryDefaults.Find(target.Name) != null || !saved.Contains(target) ||
            saved.Count(c => string.Equals(c.Name, target.Name, StringComparison.OrdinalIgnoreCase)) != 1)
            return null;
        var next = saved.ToList();
        if (package == null) next.Remove(target);
        else
        {
            var members = (target.Apps ?? []).Where(p => !string.Equals(p, package, StringComparison.OrdinalIgnoreCase)).ToList();
            if (include) members.Add(package);
            next[next.IndexOf(target)] = new CustomCategory { Name = target.Name, Apps = members, Enabled = target.Enabled };
        }
        return next;
    }
}

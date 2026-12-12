using System;
using System.Collections.Generic;

namespace VPNRouter.Core.Models;

/// <summary>The app filter Android established and the picker settings used to start that session.</summary>
public sealed record AndroidPerAppPolicy(string ActiveMode, string[] ActivePackages, string RequestedMode, string[] RequestedPackages)
{
    public string[] SharedUidPackages { get; init; } = [];

    public bool HasSavedChanges(string mode, IEnumerable<string> packages)
    {
        if (!string.Equals(RequestedMode, mode, StringComparison.OrdinalIgnoreCase)) return true;
        // Off remembers the list for a future split session without applying it to this connection.
        return PerAppFilterMode.IsSplit(mode)
            && !new HashSet<string>(RequestedPackages, StringComparer.Ordinal).SetEquals(packages);
    }

    internal static string[] FindSharedUidPackages(string mode, IEnumerable<string> packages, string ownPackage,
        Func<string, int?> packageUid, Func<int, IEnumerable<string>?> uidPackages)
    {
        var selected = new HashSet<string>(StringComparer.Ordinal);
        if (PerAppFilterMode.IsSplit(mode)) selected.UnionWith(packages);
        if (mode != "include") selected.Add(ownPackage);

        return selected.Select(packageUid)
            .Where(uid => uid.HasValue)
            .Select(uid => uid.GetValueOrDefault())
            .Distinct()
            .SelectMany(uid => uidPackages(uid) ?? [])
            .Except(selected, StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }
}

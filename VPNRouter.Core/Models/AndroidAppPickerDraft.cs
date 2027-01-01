using System;
using System.Collections.Generic;

namespace VPNRouter.Core.Models;

// A pending draft may survive a tab change only while its saved policy is still current.
internal sealed class AndroidAppPickerDraft(string savedMode, string lastMode, IEnumerable<string> packages,
    string? importRevision = null)
{
    private string _savedMode = savedMode;
    private HashSet<string> _savedPackages = new(packages, StringComparer.OrdinalIgnoreCase);
    internal string Mode { get; private set; } = PerAppFilterMode.IsSplit(savedMode) ? savedMode : lastMode;
    internal HashSet<string> Packages { get; } = new(packages, StringComparer.OrdinalIgnoreCase);
    internal bool NeedsConfirmation { get; private set; } = !PerAppFilterMode.IsSplit(savedMode);
    internal bool SaveFailed { get; private set; }
    internal bool HasEdits { get; private set; }
    internal bool MatchesSaved(string mode, IEnumerable<string> saved, string? revision) =>
        importRevision == revision && mode == _savedMode && _savedPackages.SetEquals(saved);
    internal int Scan { get; private set; }
    internal bool Ready { get; private set; }

    internal int BeginScan()
    {
        Ready = false;
        return ++Scan;
    }

    internal bool CompleteScan(int scan)
    {
        if (scan != Scan) return false;
        Ready = true;
        return true;
    }

    internal void SelectMode(string mode)
    {
        if (mode == Mode) return;
        Mode = mode;
        HasEdits = true;
        // Returning to the original mode must not publish edits made in the other mode.
        NeedsConfirmation = true;
    }

    internal void SetChecked(string package, bool selected, Func<string, IEnumerable<string>, bool> save)
    {
        if (!Ready) return;
        if (!(selected ? Packages.Add(package) : Packages.Remove(package))) return;
        HasEdits = true;
        if (!NeedsConfirmation) Confirm(save);
    }

    internal void Confirm(Func<string, IEnumerable<string>, bool> save)
    {
        if (!Ready) return;
        SaveFailed = !save(Mode, Packages);
        NeedsConfirmation = SaveFailed;
        if (SaveFailed) return;
        _savedMode = Mode;
        _savedPackages = new HashSet<string>(Packages, StringComparer.OrdinalIgnoreCase);
        HasEdits = false;
    }
}

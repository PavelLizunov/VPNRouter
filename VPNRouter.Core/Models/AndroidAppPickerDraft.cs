using System;
using System.Collections.Generic;

namespace VPNRouter.Core.Models;

// A new tab visit owns a new draft. Earlier scans and their row handlers cannot edit it.
internal sealed class AndroidAppPickerDraft(string savedMode, string lastMode, IEnumerable<string> packages)
{
    internal string Mode { get; private set; } = PerAppFilterMode.IsSplit(savedMode) ? savedMode : lastMode;
    internal HashSet<string> Packages { get; } = new(packages, StringComparer.OrdinalIgnoreCase);
    internal bool NeedsConfirmation { get; private set; } = !PerAppFilterMode.IsSplit(savedMode);
    internal bool SaveFailed { get; private set; }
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
        // Returning to the original mode must not publish edits made in the other mode.
        NeedsConfirmation = true;
    }

    internal void SetChecked(string package, bool selected, Func<string, IEnumerable<string>, bool> save)
    {
        if (!Ready) return;
        if (selected) Packages.Add(package);
        else Packages.Remove(package);
        if (!NeedsConfirmation) Confirm(save);
    }

    internal void Confirm(Func<string, IEnumerable<string>, bool> save)
    {
        if (!Ready) return;
        SaveFailed = !save(Mode, Packages);
        NeedsConfirmation = SaveFailed;
    }
}

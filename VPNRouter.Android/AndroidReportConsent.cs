using System;

namespace VPNRouter.Android;

internal sealed class AndroidReportConsent(Func<string, bool, bool> read, Func<string, bool, bool> commit)
{
    internal const string Key = "quality_reports_opt_in";

    internal bool Read()
    {
        try { return read(Key, false); }
        catch { return false; }
    }

    internal bool Write(bool enabled)
    {
        try
        {
            if (commit(Key, enabled)) return true;
        }
        catch { }

        // SharedPreferences updates memory before the disk write. Otherwise
        // a later unrelated save could persist an enable that we rejected.
        if (enabled)
        {
            try { commit(Key, false); }
            catch { }
        }
        return false;
    }
}

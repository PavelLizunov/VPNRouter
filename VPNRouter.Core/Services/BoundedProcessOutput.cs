#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace VPNRouter.Core.Services;

internal static class BoundedProcessOutput
{
    internal static bool TryWaitAndRead(Process proc, int timeoutMs, out string stdout, out string stderr)
    {
        Task<string>? stdoutTask = proc.StartInfo.RedirectStandardOutput
            ? Task.Run(() => ReadStreamSafe(proc.StandardOutput))
            : null;
        Task<string>? stderrTask = proc.StartInfo.RedirectStandardError
            ? Task.Run(() => ReadStreamSafe(proc.StandardError))
            : null;

        if (!proc.WaitForExit(timeoutMs))
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            try { proc.WaitForExit(1000); } catch { }
            stdout = string.Empty;
            stderr = string.Empty;
            return false;
        }

        stdout = WaitResultSafe(stdoutTask);
        stderr = WaitResultSafe(stderrTask);
        return true;
    }

    private static string ReadStreamSafe(StreamReader reader)
    {
        try { return reader.ReadToEnd(); }
        catch { return string.Empty; }
    }

    private static string WaitResultSafe(Task<string>? task)
    {
        if (task == null) return string.Empty;
        try { return task.Wait(1000) ? task.Result : string.Empty; }
        catch { return string.Empty; }
    }
}

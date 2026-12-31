using System.Globalization;
using System.Runtime.InteropServices;

namespace VPNRouter.Core.Platform.Linux;

// Process.StartTime on Linux uses a wall clock estimate cached separately
// by each .NET process. The owner and the signal helper need the exact same
// timestamp, even when they start a few milliseconds apart.
internal static class LinuxProcessClock
{
    // The kernel can adjust btime after a system clock correction. A fresh
    // helper and a long-running desktop must see the same value.
    internal static long ReadBootTicks()
    {
        foreach (var line in File.ReadLines("/proc/stat"))
            if (line.StartsWith("btime ", StringComparison.Ordinal) &&
                long.TryParse(line.AsSpan(6), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
                return DateTimeOffset.FromUnixTimeSeconds(seconds).UtcTicks;
        throw new IOException("Missing Linux boot time.");
    }

    private static readonly Lazy<long> Frequency = new(() => Sysconf(2)); // _SC_CLK_TCK

    [DllImport("libc", EntryPoint = "sysconf")]
    private static extern nint Sysconf(int name);

    internal static (long Start, int Parent) Read(int pid, long? bootTicks = null) =>
        Parse(File.ReadAllText($"/proc/{pid}/stat"), bootTicks ?? ReadBootTicks(), Frequency.Value);

    internal static (long Start, int Parent) Parse(string stat, long bootTicks, long frequency)
    {
        // Field 2 (comm) can itself contain spaces and closing parentheses.
        var end = stat.LastIndexOf(')');
        if (end < 0 || end + 2 >= stat.Length || frequency <= 0)
            throw new IOException("Invalid Linux process clock.");
        var fields = stat[(end + 2)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length < 20 ||
            !int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out var parent) ||
            !long.TryParse(fields[19], NumberStyles.None, CultureInfo.InvariantCulture, out var start))
            throw new IOException("Missing Linux process start time.");
        return (checked(bootTicks + start / frequency * TimeSpan.TicksPerSecond +
                        start % frequency * TimeSpan.TicksPerSecond / frequency), parent);
    }

    // The portable runtime's launch cutoff must use the same time origin.
    internal static long LaunchCutoff()
    {
        try
        {
            var uptime = File.ReadAllText("/proc/uptime").Split(' ')[0];
            if (decimal.TryParse(uptime, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds))
                return checked(ReadBootTicks() + (long)(seconds * TimeSpan.TicksPerSecond));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OverflowException) { }
        return long.MaxValue;
    }
}

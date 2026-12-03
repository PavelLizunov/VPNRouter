using System.Globalization;

namespace VPNRouter.Core.Services;

internal static class Hysteria2PortRanges
{
    internal static string Normalize(string input, out int firstPort)
    {
        firstPort = 0;
        var totalPorts = 0;
        var normalized = new List<string>();
        foreach (var item in input.Split(','))
        {
            var bounds = item.Split(['-', ':']);
            if (bounds.Length is < 1 or > 2 || !TryPort(bounds[0], out var low))
                throw new UnsupportedServerOptionException("Hysteria2 server_ports");
            var high = low;
            if (bounds.Length == 2 && (!TryPort(bounds[1], out high) || high < low))
                throw new UnsupportedServerOptionException("Hysteria2 server_ports");
            totalPorts += high - low + 1;
            if (totalPorts > ushort.MaxValue)
                throw new UnsupportedServerOptionException("Hysteria2 server_ports");
            if (firstPort == 0) firstPort = low;
            normalized.Add(FormattableString.Invariant($"{low}:{high}"));
        }
        return string.Join(',', normalized);
    }

    private static bool TryPort(string input, out ushort port) =>
        ushort.TryParse(input.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port) && port > 0;
}

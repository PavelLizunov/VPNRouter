using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Avalonia.Platform;

namespace VPNRouter.App.ViewModels.Internals;

internal static class BundledServerIpCountry
{
    private const int MaxTableBytes = 32 * 1024 * 1024;
    private const int IndexBytes = 65537 * sizeof(int);
    private static Lazy<byte[]> _ipv4 = new(() => Load("ipv4", 4));
    private static Lazy<byte[]> _ipv6 = new(() => Load("ipv6", 16));

    internal static void ReleaseCachedTables()
    {
        Interlocked.Exchange(ref _ipv4, new Lazy<byte[]>(() => Load("ipv4", 4)));
        Interlocked.Exchange(ref _ipv6, new Lazy<byte[]>(() => Load("ipv6", 16)));
    }

    internal static string Code(string endpoint)
    {
        if (!IPAddress.TryParse(endpoint, out var ip)) return string.Empty;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();

        var ipv4 = ip.AddressFamily == AddressFamily.InterNetwork;
        var table = (ipv4 ? Volatile.Read(ref _ipv4) : Volatile.Read(ref _ipv6)).Value;
        Span<byte> address = stackalloc byte[ipv4 ? 4 : 16];
        if (table.Length == 0 || !ip.TryWriteBytes(address, out _)) return string.Empty;

        // IP2 stores changes of country. The first two octets select a slice of
        // starts. Subsequent octets are columns, followed by pairs of ASCII letters.
        var index = BinaryPrimitives.ReadUInt16BigEndian(address) * sizeof(int);
        var lower = BinaryPrimitives.ReadInt32LittleEndian(table.AsSpan(index));
        var upper = BinaryPrimitives.ReadInt32LittleEndian(table.AsSpan(index + sizeof(int)));
        var count = (table.Length - IndexBytes) / address.Length;
        if ((uint)upper > count || (uint)lower > (uint)upper) return string.Empty;

        // Find the first transition strictly above the address. Its predecessor
        // can belong to an earlier prefix, even when this entire slice is empty.
        while (lower < upper)
        {
            var middle = lower + (upper - lower) / 2;
            var comparison = 0;
            for (int octet = 2, offset = IndexBytes + middle; octet < address.Length; octet++, offset += count)
            {
                comparison = address[octet] - table[offset];
                if (comparison != 0) break;
            }
            if (comparison < 0) upper = middle;
            else lower = middle + 1;
        }

        if (lower == 0) return string.Empty;
        var code = table.AsSpan(IndexBytes + (address.Length - 2) * count + (lower - 1) * 2, 2);
        return code.SequenceEqual("ZZ"u8) ? string.Empty : Encoding.ASCII.GetString(code);
    }

    private static byte[] Load(string family, int width)
    {
        var uri = new Uri($"avares://{typeof(BundledServerIpCountry).Assembly.GetName().Name}/Assets/CountryData/{family}.ranges.gz");
        if (!AssetLoader.Exists(uri)) return [];
        using var source = AssetLoader.Open(uri);
        using var gzip = new GZipStream(source, CompressionMode.Decompress);
        Span<byte> header = stackalloc byte[8];
        gzip.ReadExactly(header);
        if (!header[..3].SequenceEqual("IP2"u8) || header[3] != width) return [];
        var count = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
        if (count > (MaxTableBytes - IndexBytes) / width) return [];

        var table = new byte[IndexBytes + (int)count * width];
        gzip.ReadExactly(table);
        return gzip.ReadByte() == -1 ? table : [];
    }
}

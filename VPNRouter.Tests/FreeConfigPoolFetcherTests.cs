using System.IO.Compression;
using System.Net;
using System.Text;
using Serilog;
using VPNRouter.Core;
using VPNRouter.Core.Services.FreeConfigs;
using Xunit;

namespace VPNRouter.Tests;

public sealed class FreeConfigPoolFetcherTests
{
    private static byte[] Gzip(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            gz.Write(raw, 0, raw.Length);
        return ms.ToArray();
    }

    [Fact]
    public async Task DecompressBounded_RejectsBomb()
    {
        var bomb = Gzip(new byte[4 * 1024 * 1024]);
        using var src = new MemoryStream(bomb);
        using var dst = new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            FreeConfigPoolFetcher.DecompressBoundedAsync(src, gzip: true, dst, 64 * 1024, TestContext.Current.CancellationToken));
    }
}

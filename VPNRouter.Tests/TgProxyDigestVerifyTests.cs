using System;
using System.IO;
using System.Security.Cryptography;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public sealed class TgProxyDigestVerifyTests : IDisposable
{
    private readonly string _f = Path.Combine(Path.GetTempPath(), "tgproxy-digest-" + Guid.NewGuid().ToString("N") + ".bin");

    public TgProxyDigestVerifyTests() => File.WriteAllText(_f, "the tg-ws-proxy python payload");

    public void Dispose() { try { if (File.Exists(_f)) File.Delete(_f); } catch { } }

    [Fact]
    public void MismatchedDigest_ThrowsFailClosed()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            TgProxyUpdater.VerifyPinnedSha256Static(
                _f, "0000000000000000000000000000000000000000000000000000000000000000", "test"));
        Assert.Contains("sha256 mismatch", ex.Message);
    }
}

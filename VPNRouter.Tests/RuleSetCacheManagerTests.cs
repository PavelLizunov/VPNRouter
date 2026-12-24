using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public sealed class RuleSetCacheManagerTests : IDisposable
{
    private readonly string _tempCacheDir;

    public RuleSetCacheManagerTests()
    {
        _tempCacheDir = Path.Combine(Path.GetTempPath(),
            "vpnr-rsc-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempCacheDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempCacheDir, recursive: true); } catch { }
    }

    private string ExpectedCachedFile(string filename)
        => Path.Combine(_tempCacheDir, RuleSetCacheManager.CacheSubdir, filename);

    [Fact]
    public void EnsureLocal_PathSeparatorInFilename_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            RuleSetCacheManager.EnsureLocal(
                "https://example.invalid/x.srs",
                "evil/../config.yaml",
                cacheDir: _tempCacheDir));
    }

    [Fact]
    public async Task EnsureLocal_DownloadedInvalidBinary_RejectedAndNotCached()
    {
        var filename = "test-invalid-download.srs";
        var path = ExpectedCachedFile(filename);

        var invalidBinary = Encoding.UTF8.GetBytes("SOME_BINARY_GARBAGE_NOT_SRS");
        var handler = new StaticResponseHandler(HttpStatusCode.OK, invalidBinary);
        var client = new HttpClient(handler);

        var result = await RuleSetCacheManager.EnsureLocalAsync(
            "https://example.invalid/invalid.srs",
            filename,
            checkContents: RuleSetSamples.CheckFixtureContentsAsync,
            httpClient: client,
            cacheDir: _tempCacheDir,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(result);
        Assert.False(File.Exists(path));
    }

    private sealed class StaticResponseHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly byte[] _body;
        public int RequestCount;
        public StaticResponseHandler(HttpStatusCode status, byte[] body) { _status = status; _body = body; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref RequestCount);
            return Task.FromResult(new HttpResponseMessage(_status)
            {
                Content = new ByteArrayContent(_body)
            });
        }
    }
}

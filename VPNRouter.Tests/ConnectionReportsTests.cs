using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public sealed class ConnectionReportsTests
{
    private const string FeedUrl = "https://ninitux.com/sub/test-only";
    private const string Endpoint = "https://ninitux.com/api/v1/vpnrouter/quality";
    private const string RowName = "unique-label-123";
    private const string RowUuid = "11111111-1111-1111-1111-111111111111";

    [Fact]
    public void OffByDefault_ReadsConsentOnce_AndNeverSchedulesReport()
    {
        using var handler = ImmediateHandler();
        var readCalls = 0;
        var writeCalls = 0;
        using var reports = new ConnectionReports(
            () => { readCalls++; return false; },
            _ => { writeCalls++; return true; },
            handler);

        Assert.False(reports.Enabled);
        Assert.Equal(1, readCalls);
        Assert.Null(reports.Begin());
        reports.Complete(null, Target(), ConnectionReportResult.Verified);
        reports.Cancel();

        Assert.Equal(0, handler.Calls);
        Assert.Equal(0, writeCalls);
        Assert.Equal(1, readCalls);
    }

    [Fact]
    public async Task Disable_CancelsPendingAndReenableDoesNotReviveOldAttempt()
    {
        using var handler = ImmediateHandler();
        var writes = new List<bool>();
        using var reports = new ConnectionReports(
            () => false,
            value => { writes.Add(value); return true; },
            handler);

        Assert.True(reports.SetEnabled(true));
        var stale = reports.Begin();
        Assert.NotNull(stale);
        Assert.True(reports.SetEnabled(false));
        Assert.False(reports.Enabled);
        reports.Complete(stale, Target(), ConnectionReportResult.Verified);

        Assert.True(reports.SetEnabled(true));
        Assert.True(reports.Enabled);
        reports.Complete(stale, Target(), ConnectionReportResult.Failed);
        reports.Cancel();
        await WaitForSendAsync(reports);
        Assert.Equal(0, handler.Calls);

        var fresh = reports.Begin();
        Assert.NotNull(fresh);
        Assert.NotEqual(stale, fresh);
        reports.Complete(fresh, Target(), ConnectionReportResult.Unverified);
        await WaitForSendAsync(reports);

        Assert.Equal(1, handler.Calls);
        Assert.EndsWith("\"result\":\"unverified\"}", handler.Requests[0].BodyText);
        Assert.Equal(new[] { true, false, true }, writes);
    }

    [Theory]
    [InlineData((int)ConnectionReportResult.Verified, "verified")]
    [InlineData((int)ConnectionReportResult.Failed, "failed")]
    [InlineData((int)ConnectionReportResult.Unverified, "unverified")]
    public async Task Report_HasExactFiveFieldUtf8PayloadAndFixedHeaders(
        int resultValue,
        string resultToken)
    {
        var result = (ConnectionReportResult)resultValue;
        using var handler = ImmediateHandler();
        using var reports = new ConnectionReports(() => true, _ => true, handler);
        var target = Target();
        Assert.Equal(NodeHash("8.8.8.8"), target.Node);
        Assert.Equal("vless", target.Protocol);
        Assert.Equal("direct", target.Route);

        var attempt = reports.Begin();
        reports.Complete(attempt, target, result);
        await WaitForSendAsync(reports);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(Endpoint, request.Uri);
        Assert.Equal("application/json", request.ContentType);
        Assert.Empty(request.RequestHeaders);
        Assert.Equal(new[] { "Content-Type" }, request.ContentHeaders.Keys);
        Assert.Equal("application/json", request.ContentHeaders["Content-Type"]);

        var expected = $"{{\"schema\":1,\"node\":\"{NodeHash("8.8.8.8")}\"," +
            $"\"protocol\":\"vless\",\"route\":\"direct\",\"result\":\"{resultToken}\"}}";
        Assert.Equal(expected, request.BodyText);
        Assert.Equal(Encoding.UTF8.GetBytes(expected), request.Body);

        using var document = JsonDocument.Parse(request.Body);
        var root = document.RootElement;
        Assert.Equal(5, root.EnumerateObject().Count());
        Assert.Equal(1, root.GetProperty("schema").GetInt32());
        Assert.Equal(NodeHash("8.8.8.8"), root.GetProperty("node").GetString());
        Assert.Equal("vless", root.GetProperty("protocol").GetString());
        Assert.Equal("direct", root.GetProperty("route").GetString());
        Assert.Equal(resultToken, root.GetProperty("result").GetString());

        Assert.DoesNotContain("8.8.8.8", request.BodyText);
        Assert.DoesNotContain(RowName, request.BodyText);
        Assert.DoesNotContain(RowUuid, request.BodyText);
        Assert.DoesNotContain("test-only", request.BodyText);
        Assert.DoesNotContain("ninitux.com", request.BodyText);
    }

    private static Task WaitForSendAsync(ConnectionReports reports) =>
        reports.WaitForSendAsync().WaitAsync(TimeSpan.FromSeconds(5));

    private static RecordingHandler ImmediateHandler() =>
        new((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));

    private static ConnectionReportTarget Target(bool viaIpv6 = false)
    {
        var row = new VlessServerEntry
        {
            Name = RowName,
            Protocol = "vless",
            Server = "8.8.8.8",
            Port = 443,
            Uuid = RowUuid,
            Security = "reality",
            Reality = new VlessRealityConfig
            {
                PublicKey = "vJgL2dRZSp_DOaXEm9wYwK0pH-c5fJqr1L3y7zT8xK4",
                ShortId = "deadbeef",
            },
        };
        var target = ConnectionReportTarget.TryCreate(FeedUrl, row, viaIpv6);
        Assert.NotNull(target);
        return target!;
    }

    private static string NodeHash(string ip) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ip))).ToLowerInvariant();

    private static Dictionary<string, string> CopyHeaders(HttpHeaders headers) =>
        headers.ToDictionary(h => h.Key, h => string.Join(", ", h.Value), StringComparer.OrdinalIgnoreCase);

    private sealed record CapturedRequest(
        HttpMethod Method,
        string Uri,
        IReadOnlyDictionary<string, string> RequestHeaders,
        IReadOnlyDictionary<string, string> ContentHeaders,
        byte[] Body)
    {
        public string BodyText => Encoding.UTF8.GetString(Body);
        public string ContentType =>
            ContentHeaders.TryGetValue("Content-Type", out var value) ? value : string.Empty;
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _respond;
        private readonly object _sync = new();
        private readonly List<CapturedRequest> _requests = new();
        private int _calls;

        public RecordingHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        {
            _respond = respond;
        }

        public int Calls => Volatile.Read(ref _calls);

        public IReadOnlyList<CapturedRequest> Requests
        {
            get { lock (_sync) return _requests.ToArray(); }
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            var requestHeaders = CopyHeaders(request.Headers);
            var contentHeaders = request.Content is null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : CopyHeaders(request.Content.Headers);
            var body = request.Content is null
                ? Array.Empty<byte>()
                : await request.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            var captured = new CapturedRequest(
                request.Method,
                request.RequestUri!.ToString(),
                requestHeaders,
                contentHeaders,
                body);
            lock (_sync)
                _requests.Add(captured);
            return await _respond(request, cancellationToken).ConfigureAwait(false);
        }
    }
}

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
    public async Task ExternalResetBeforeCompletionVetoesSendingInTheOpenClient()
    {
        using var handler = ImmediateHandler();
        var allowed = true;
        using var reports = new ConnectionReports(() => true, _ => true, handler,
            stillAllowed: () => allowed);
        var attempt = reports.Begin();
        Assert.NotNull(attempt);
        allowed = false;
        reports.Complete(attempt, Target(), ConnectionReportResult.Verified);
        await reports.WaitForSendAsync();
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnotherDesktopInstanceCannotReauthorizeAnOlderAttempt(bool legacy)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var local = new ConnectionReportConsent(directory.FullName);
            var other = new ConnectionReportConsent(directory.FullName);
            var path = Path.Combine(directory.FullName, "connection-reports.v1");
            if (legacy) File.WriteAllBytes(path, "opt-in-v1"u8);
            else Assert.True(other.Write(true));

            using var handler = ImmediateHandler();
            using var reports = new ConnectionReports(local.Read, local.Write, handler, readGrant: local.ReadGrant);
            var stale = reports.Begin();
            Assert.NotNull(stale);
            Assert.True(other.Write(false));
            Assert.Null(reports.Begin());
            Assert.True(other.Write(true));
            Assert.Equal("opt-in-v1", File.ReadAllText(path));
            reports.Complete(stale, Target(), ConnectionReportResult.Verified);
            await WaitForSendAsync(reports);
            Assert.Equal(0, handler.Calls);

            var fresh = reports.Begin();
            Assert.NotNull(fresh);
            Assert.True(new BackgroundProbeConsent(directory.FullName).Write(true));
            reports.Complete(fresh, Target(), ConnectionReportResult.Verified);
            await WaitForSendAsync(reports);
            Assert.Equal(1, handler.Calls);

            File.WriteAllBytes(path + ".grant", new byte[16]);
            Assert.Null(reports.Begin());
            Assert.True(other.Write(false));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void UnreadableConsent_FailsClosed()
    {
        using var handler = ImmediateHandler();
        using var reports = new ConnectionReports(
            () => throw new IOException("unreadable"),
            _ => throw new InvalidOperationException("must not write"),
            handler);

        Assert.False(reports.Enabled);
        Assert.Null(reports.Begin());
        reports.Cancel();
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Enable_PersistsAndAllowsOneReport()
    {
        using var handler = ImmediateHandler();
        var writes = new List<bool>();
        using var reports = new ConnectionReports(
            () => false,
            value => { writes.Add(value); return true; },
            handler);

        Assert.True(reports.SetEnabled(true));
        Assert.True(reports.Enabled);
        var attempt = reports.Begin();
        Assert.NotNull(attempt);
        reports.Complete(attempt, Target(), ConnectionReportResult.Verified);
        await WaitForSendAsync(reports);

        Assert.Equal(1, handler.Calls);
        Assert.Equal(new[] { true }, writes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Enable_PersistenceFailureStaysOffAndDropsReports(bool throws)
    {
        using var handler = ImmediateHandler();
        var writes = new List<bool>();
        using var reports = new ConnectionReports(
            () => false,
            value =>
            {
                writes.Add(value);
                if (throws) throw new IOException("disk");
                return false;
            },
            handler);

        Assert.False(reports.SetEnabled(true));
        Assert.False(reports.Enabled);
        Assert.Null(reports.Begin());
        reports.Complete(1, Target(), ConnectionReportResult.Verified);
        await WaitForSendAsync(reports);

        Assert.Equal(new[] { true }, writes);
        Assert.Equal(0, handler.Calls);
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
    [InlineData(false)]
    [InlineData(true)]
    public async Task Disable_PersistenceFailureStillFailsClosed(bool throws)
    {
        using var handler = ImmediateHandler();
        var writeCalls = 0;
        using var reports = new ConnectionReports(
            () => true,
            value =>
            {
                writeCalls++;
                if (!value && throws) throw new IOException("disk");
                return value;
            },
            handler);

        Assert.True(reports.Enabled);
        var attempt = reports.Begin();
        Assert.NotNull(attempt);
        Assert.False(reports.SetEnabled(false));
        Assert.False(reports.Enabled);
        reports.Complete(attempt, Target(), ConnectionReportResult.Verified);
        await WaitForSendAsync(reports);

        Assert.Equal(1, writeCalls);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task NewerAttempt_SupersedesPending_AndCompleteIsSingleShot()
    {
        using var handler = ImmediateHandler();
        using var reports = new ConnectionReports(() => true, _ => true, handler);

        var first = reports.Begin();
        var second = reports.Begin();
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotEqual(first, second);

        reports.Complete(first, Target(), ConnectionReportResult.Verified);
        await WaitForSendAsync(reports);
        Assert.Equal(0, handler.Calls);

        reports.Complete(second, Target(), ConnectionReportResult.Failed);
        await WaitForSendAsync(reports);
        reports.Complete(second, Target(), ConnectionReportResult.Unverified);
        await WaitForSendAsync(reports);

        Assert.Equal(1, handler.Calls);
        Assert.EndsWith("\"result\":\"failed\"}", handler.Requests[0].BodyText);
    }

    [Fact]
    public async Task NewerAttemptCancelsInFlightAndRejectsLateCompletion()
    {
        using var handler = new FirstCallCancellationHandler();
        using var reports = new ConnectionReports(() => true, _ => true, handler);
        var first = reports.Begin();
        reports.Complete(first, Target(), ConnectionReportResult.Verified);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var next = reports.Begin();
        await handler.Canceled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await WaitForSendAsync(reports);
        reports.Complete(first, Target(), ConnectionReportResult.Failed);
        await WaitForSendAsync(reports);
        Assert.Equal(1, handler.Calls);

        reports.Complete(next, Target(), ConnectionReportResult.Unverified);
        await WaitForSendAsync(reports);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task CompleteWithoutTargetOrWithInvalidResult_DropsAndConsumesAttempt()
    {
        using var handler = ImmediateHandler();
        using var reports = new ConnectionReports(() => true, _ => true, handler);

        var first = reports.Begin();
        reports.Complete(first, null, ConnectionReportResult.Verified);
        reports.Complete(first, Target(), ConnectionReportResult.Verified);

        var second = reports.Begin();
        reports.Complete(second, Target(), (ConnectionReportResult)999);
        reports.Complete(second, Target(), ConnectionReportResult.Verified);

        await WaitForSendAsync(reports);
        Assert.Equal(0, handler.Calls);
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

    [Theory]
    [InlineData(302)]
    [InlineData(503)]
    public async Task NonSuccessResponse_IsDroppedWithoutRetry(int statusCode)
    {
        var content = new TrackingContent();
        using var handler = new RecordingHandler((_, _) =>
        {
            var response = new HttpResponseMessage((HttpStatusCode)statusCode)
            {
                Content = content,
            };
            if (statusCode == 302)
                response.Headers.Location = new Uri("https://example.invalid/next");
            return Task.FromResult(response);
        });
        using var reports = new ConnectionReports(() => true, _ => true, handler);

        reports.Complete(reports.Begin(), Target(), ConnectionReportResult.Failed);
        await WaitForSendAsync(reports);

        Assert.Equal(1, handler.Calls);
        Assert.False(content.WasRead);
        Assert.True(content.Disposed);
    }

    [Fact]
    public async Task ResponseBody_IsNeverRead_AndResponseIsDisposed()
    {
        var content = new TrackingContent();
        using var handler = new RecordingHandler((_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = content }));
        using var reports = new ConnectionReports(() => true, _ => true, handler);

        reports.Complete(reports.Begin(), Target(), ConnectionReportResult.Verified);
        await WaitForSendAsync(reports);

        Assert.Equal(1, handler.Calls);
        Assert.False(content.WasRead);
        Assert.True(content.Disposed);
    }

    [Fact]
    public async Task HandlerException_IsDroppedSilentlyWithoutRetry()
    {
        using var handler = new RecordingHandler((_, _) => throw new HttpRequestException("offline"));
        using var reports = new ConnectionReports(() => true, _ => true, handler);

        reports.Complete(reports.Begin(), Target(), ConnectionReportResult.Failed);
        await WaitForSendAsync(reports);

        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Timeout_CancelsSingleAttemptWithoutRetry()
    {
        using var handler = new FirstCallCancellationHandler();
        using var reports = new ConnectionReports(
            () => true,
            _ => true,
            handler,
            requestTimeout: TimeSpan.FromMilliseconds(100));

        reports.Complete(reports.Begin(), Target(), ConnectionReportResult.Unverified);
        await handler.Canceled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await WaitForSendAsync(reports);

        Assert.Equal(1, handler.Calls);
        Assert.True(handler.Started.Task.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task DisableDuringInFlight_CancelsAndReenableStartsFreshOnly()
    {
        using var handler = new FirstCallCancellationHandler();
        var writes = new List<bool>();
        using var reports = new ConnectionReports(
            () => false,
            value => { writes.Add(value); return true; },
            handler);

        Assert.True(reports.SetEnabled(true));
        var first = reports.Begin();
        reports.Complete(first, Target(), ConnectionReportResult.Verified);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(reports.SetEnabled(false));
        await handler.Canceled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await WaitForSendAsync(reports);
        Assert.Equal(1, handler.Calls);
        Assert.False(reports.Enabled);

        Assert.True(reports.SetEnabled(true));
        var second = reports.Begin();
        reports.Complete(second, Target(), ConnectionReportResult.Failed);
        await WaitForSendAsync(reports);

        Assert.Equal(2, handler.Calls);
        Assert.Equal(new[] { true, false, true }, writes);
    }

    [Fact]
    public async Task Cancel_DropsPendingAndCancelsInFlight()
    {
        using var handler = new FirstCallCancellationHandler();
        using var reports = new ConnectionReports(() => true, _ => true, handler);

        var pending = reports.Begin();
        reports.Cancel();
        reports.Complete(pending, Target(), ConnectionReportResult.Verified);
        await WaitForSendAsync(reports);
        Assert.Equal(0, handler.Calls);

        var inFlight = reports.Begin();
        reports.Complete(inFlight, Target(), ConnectionReportResult.Verified);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        reports.Cancel();
        await handler.Canceled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await WaitForSendAsync(reports);
        Assert.Equal(1, handler.Calls);

        var next = reports.Begin();
        reports.Complete(next, Target(), ConnectionReportResult.Unverified);
        await WaitForSendAsync(reports);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task Dispose_CancelsInFlight_BlocksFurtherWork_AndIsIdempotent()
    {
        using var handler = new FirstCallCancellationHandler();
        var writeCalls = 0;
        var reports = new ConnectionReports(
            () => true,
            _ => { writeCalls++; return true; },
            handler);

        var attempt = reports.Begin();
        reports.Complete(attempt, Target(), ConnectionReportResult.Verified);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        reports.Dispose();
        await handler.Canceled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await WaitForSendAsync(reports);

        Assert.False(reports.Enabled);
        Assert.Null(reports.Begin());
        reports.Cancel();
        reports.Dispose();
        Assert.False(reports.SetEnabled(true));
        reports.Complete(attempt, Target(), ConnectionReportResult.Verified);
        await WaitForSendAsync(reports);

        Assert.Equal(1, handler.Calls);
        Assert.Equal(0, writeCalls);
    }

    [Fact]
    public async Task CompleteRunsOffConnectionPath_AndInvokesNoConsentCallbacks()
    {
        using var handler = new SyncBlockingHandler();
        var readCalls = 0;
        var writeCalls = 0;
        using var reports = new ConnectionReports(
            () => { readCalls++; return false; },
            _ => { writeCalls++; return true; },
            handler);

        Assert.True(reports.SetEnabled(true));
        readCalls = 0;
        writeCalls = 0;

        var attempt = reports.Begin();
        Assert.Equal(0, readCalls);
        Assert.Equal(0, writeCalls);

        try
        {
            reports.Complete(attempt, Target(), ConnectionReportResult.Verified);
            Assert.True(handler.WaitStarted(TimeSpan.FromSeconds(5)));
            Assert.NotEqual(Environment.CurrentManagedThreadId, handler.HandlerThreadId);
            Assert.False(handler.Completed);
        }
        finally
        {
            handler.Release.Set();
        }

        await WaitForSendAsync(reports);
        Assert.Equal(0, readCalls);
        Assert.Equal(0, writeCalls);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public void DefaultTransport_DisablesCookiesRedirectsProxyAndTracingPropagation()
    {
        using var handler = ConnectionReports.CreateTransportHandler();
        Assert.False(handler.UseCookies);
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseProxy);
        Assert.Equal(DecompressionMethods.None, handler.AutomaticDecompression);
        Assert.False(handler.PreAuthenticate);
        Assert.Null(handler.Credentials);
        Assert.Null(handler.ActivityHeadersPropagator);
    }

    [Fact]
    public async Task CompleteCancelRace_NeverThrowsOrSendsMoreThanOnce()
    {
        var target = Target();
        for (var i = 0; i < 50; i++)
        {
            using var handler = ImmediateHandler();
            using var reports = new ConnectionReports(() => true, _ => true, handler);
            var attempt = reports.Begin();
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task CompleteAfterSignal()
            {
                await ready.Task;
                reports.Complete(attempt, target, ConnectionReportResult.Verified);
            }
            async Task CancelAfterSignal()
            {
                await ready.Task;
                reports.Cancel();
            }
            var complete = CompleteAfterSignal();
            var cancel = CancelAfterSignal();
            ready.SetResult();
            await Task.WhenAll(complete, cancel);
            await WaitForSendAsync(reports);
            Assert.InRange(handler.Calls, 0, 1);
        }
    }

    [Fact]
    public async Task DisposeCompleteRace_NeverThrowsOrLeavesWorkRunning()
    {
        var target = Target();
        for (var i = 0; i < 50; i++)
        {
            using var handler = new FirstCallCancellationHandler();
            var reports = new ConnectionReports(() => true, _ => true, handler);
            var attempt = reports.Begin();
            var complete = Task.Run(() => reports.Complete(attempt, target, ConnectionReportResult.Verified));
            var dispose = Task.Run(reports.Dispose);
            await Task.WhenAll(complete, dispose);
            await WaitForSendAsync(reports);
            Assert.InRange(handler.Calls, 0, 1);
        }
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

    private sealed class FirstCallCancellationHandler : HttpMessageHandler
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);
        public TaskCompletionSource<bool> Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Canceled { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                Started.TrySetResult(true);
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    Canceled.TrySetResult(true);
                    throw;
                }
            }
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class SyncBlockingHandler : HttpMessageHandler
    {
        private readonly ManualResetEventSlim _started = new();
        private int _calls;
        private int _handlerThreadId;
        private int _completed;

        public ManualResetEventSlim Release { get; } = new();
        public int Calls => Volatile.Read(ref _calls);
        public int HandlerThreadId => Volatile.Read(ref _handlerThreadId);
        public bool Completed => Volatile.Read(ref _completed) != 0;
        public bool WaitStarted(TimeSpan timeout) => _started.Wait(timeout);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            Volatile.Write(ref _handlerThreadId, Environment.CurrentManagedThreadId);
            _started.Set();
            Release.Wait(TimeSpan.FromSeconds(5));
            Volatile.Write(ref _completed, 1);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _started.Dispose();
                Release.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    private sealed class TrackingContent : HttpContent
    {
        private int _read;
        private int _disposed;

        public bool WasRead => Volatile.Read(ref _read) != 0;
        public bool Disposed => Volatile.Read(ref _disposed) != 0;

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            Interlocked.Exchange(ref _read, 1);
            return Task.FromException(new InvalidOperationException("Response body must not be read."));
        }

        protected override Task<Stream> CreateContentReadStreamAsync()
        {
            Interlocked.Exchange(ref _read, 1);
            return Task.FromException<Stream>(
                new InvalidOperationException("Response body must not be read."));
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override void Dispose(bool disposing)
        {
            Interlocked.Exchange(ref _disposed, 1);
            base.Dispose(disposing);
        }
    }
}

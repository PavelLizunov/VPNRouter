using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class BackgroundProbesTests
{
    private const string OfficialFeedUrl = "https://ninitux.com/sub/test-only";

    private static NicSnapshot PhysicalNic(string name = "Ethernet", int index = 7, string ip = "192.168.1.50") =>
        new(name, "Intel Ethernet", NetworkInterfaceType.Ethernet, IsUp: true, HasV4Gateway: true,
            V4: IPAddress.Parse(ip), V6: null, Index: index);

    private static BackgroundProbeTarget Target(string ip) =>
        BackgroundProbeTarget.TryCreate(OfficialFeedUrl, BackgroundProbeTargetTests.DirectReality(ip))!;

    [Fact]
    public void TransportHandlerDisablesProxyCookiesRedirectsAuthAndPooling()
    {
        using var handler = BackgroundProbes.CreatePhysicalTransportHandler(7, TimeSpan.FromSeconds(5));
        Assert.False(handler.UseProxy);
        Assert.False(handler.UseCookies);
        Assert.False(handler.AllowAutoRedirect);
        Assert.Equal(DecompressionMethods.None, handler.AutomaticDecompression);
        Assert.False(handler.PreAuthenticate);
        Assert.Null(handler.Credentials);
        Assert.Null(handler.ActivityHeadersPropagator);
        Assert.Equal(TimeSpan.Zero, handler.PooledConnectionLifetime);
        Assert.NotNull(handler.ConnectCallback);
    }

    [Fact]
    public void PostRequestUsesExactEndpointAndMinimalJsonHeaders()
    {
        var target = Target("8.8.8.8");
        Assert.True(BackgroundProbes.TryWritePayload(target, ConnectionReportResult.Verified, out var payload));

        using var request = BackgroundProbes.CreateProbePostRequest(payload);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://ninitux.com/api/v1/vpnrouter/probes", request.RequestUri!.AbsoluteUri);
        Assert.Empty(request.Headers);
        Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);

        using var doc = JsonDocument.Parse(payload);
        var root = doc.RootElement;
        Assert.Equal(new[] { "schema", "node", "protocol", "route", "result" },
            root.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal(1, root.GetProperty("schema").GetInt32());
        Assert.Equal(target.Node, root.GetProperty("node").GetString());
        Assert.Equal("vless", root.GetProperty("protocol").GetString());
        Assert.Equal("direct", root.GetProperty("route").GetString());
        Assert.Equal("verified", root.GetProperty("result").GetString());
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent, "", true)]
    [InlineData(HttpStatusCode.NoContent, "unexpected", false)]
    [InlineData(HttpStatusCode.OK, "", false)]
    [InlineData(HttpStatusCode.Found, "", false)]
    [InlineData(HttpStatusCode.InternalServerError, "", false)]
    public async Task ControlCheckRequiresExact204WithEmptyBody(HttpStatusCode status, string body, bool expected)
    {
        using var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage(status)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body)),
        }));
        using var req = BackgroundProbes.CreateControlRequest();
        Assert.StartsWith("https://www.gstatic.com/generate_204?probe=", req.RequestUri!.AbsoluteUri, StringComparison.Ordinal);
        Assert.Equal(expected, await BackgroundProbes.SendControlAsync(http, req, CancellationToken.None));
    }

    [Theory]
    [InlineData(true, null, true, null, nameof(BackgroundProbeOutcome.Verified))]
    [InlineData(true, null, false, "http timeout", nameof(BackgroundProbeOutcome.Unverified))]
    [InlineData(false, "http timeout", true, null, nameof(BackgroundProbeOutcome.Unverified))]
    [InlineData(false, "http timeout", false, "http timeout", nameof(BackgroundProbeOutcome.Failed))]
    [InlineData(false, "HTTP verification failed", false, "http 502", nameof(BackgroundProbeOutcome.Unverified))]
    [InlineData(false, "http 503", false, "http 504", nameof(BackgroundProbeOutcome.Unverified))]
    [InlineData(false, "http timeout", false, "proxy reflects host public ip", nameof(BackgroundProbeOutcome.Skipped))]
    [InlineData(true, null, false, "proxy reflects host public ip", nameof(BackgroundProbeOutcome.Skipped))]
    [InlineData(false, "unexpected HTTPS control response", false, "http timeout", nameof(BackgroundProbeOutcome.Unverified))]
    [InlineData(false, "http timeout", false, "bad response", nameof(BackgroundProbeOutcome.Unverified))]
    [InlineData(false, "http 403", false, "http timeout", nameof(BackgroundProbeOutcome.Unverified))]
    [InlineData(false, "HTTP verification failed", false, "HTTP verification failed", nameof(BackgroundProbeOutcome.Unverified))]
    public void ClassifyBackgroundHttpsChecksSeparatesVerifiedFailedUnverifiedAndSkipped(
        bool noContentOk, string? noContentErr,
        bool traceOk, string? traceErr,
        string expected)
    {
        var outcome = VlessDeepVerifier.ClassifyBackgroundHttpsChecks(
            (noContentOk, noContentOk ? 50 : 0, noContentErr),
            (traceOk, traceOk ? 60 : 0, traceErr));
        Assert.Equal(expected, outcome.ToString());
    }

    [Fact]
    public async Task UnsupportedPlatformCannotEnableAndNeverWritesOrProbes()
    {
        var writes = new List<bool>();
        var probes = 0;
        var posts = 0;
        using var sut = new BackgroundProbes(
            readConsent: () => true,
            writeConsent: value => { writes.Add(value); return true; },
            readEnvironment: () => new BackgroundProbeEnvironment(true, PhysicalNic(), 1, null, [Target("8.8.8.8")]),
            checkControl: (_, _) => Task.FromResult(true),
            probeTarget: (_, _, _, _) => { probes++; return Task.FromResult(BackgroundProbeOutcome.Verified); },
            postReport: (_, _, _) => { posts++; return Task.FromResult(true); },
            platformSupported: false,
            autoStartLoop: false);

        Assert.False(sut.PlatformSupported);
        Assert.False(sut.Enabled);
        Assert.False(sut.SetEnabled(true));
        Assert.Empty(writes);
        await sut.RunSingleRoundAsync();
        Assert.Equal(0, probes);
        Assert.Equal(0, posts);

        // Revoking on an unsupported platform still clears any stale marker.
        Assert.True(sut.SetEnabled(false));
        Assert.Equal(new[] { false }, writes);
    }

    [Fact]
    public async Task OffByDefaultDoesNothingAndControlFailureSkipsRound()
    {
        var probes = 0;
        var posts = 0;
        var controlHealthy = false;
        using var sut = new BackgroundProbes(
            readConsent: () => false,
            writeConsent: _ => true,
            readEnvironment: () => new BackgroundProbeEnvironment(true, PhysicalNic(), 1, null, [Target("8.8.8.8")]),
            checkControl: (_, _) => Task.FromResult(controlHealthy),
            probeTarget: (_, _, _, _) => { probes++; return Task.FromResult(BackgroundProbeOutcome.Verified); },
            postReport: (_, _, _) => { posts++; return Task.FromResult(true); },
            platformSupported: true,
            autoStartLoop: false);

        Assert.False(sut.Enabled);
        await sut.RunSingleRoundAsync();
        Assert.Equal(0, probes);
        Assert.Equal(0, posts);

        Assert.True(sut.SetEnabled(true));
        await sut.RunSingleRoundAsync();
        Assert.Equal(0, probes);
        Assert.Equal(0, posts);
    }

    [Fact]
    public async Task VerifiedUnverifiedSkippedAndConfirmedFailedFollowContract()
    {
        var posted = new List<string>();
        var controlCalls = 0;
        var t1 = Target("8.8.8.8");
        var t2 = Target("1.1.1.1");
        var t3 = Target("9.9.9.9");
        var t4 = Target("4.2.2.1");

        var outcomes = new Dictionary<string, BackgroundProbeOutcome>
        {
            [t1.Node] = BackgroundProbeOutcome.Verified,
            [t2.Node] = BackgroundProbeOutcome.Skipped,
            [t3.Node] = BackgroundProbeOutcome.Unverified,
            [t4.Node] = BackgroundProbeOutcome.Failed,
        };

        using var sut = new BackgroundProbes(
            readConsent: () => true,
            writeConsent: _ => true,
            readEnvironment: () => new BackgroundProbeEnvironment(true, PhysicalNic(), 1, null, [t1, t2, t3, t4]),
            checkControl: (_, _) => { controlCalls++; return Task.FromResult(true); },
            probeTarget: (target, _, _, _) => Task.FromResult(outcomes[target.Node]),
            postReport: (_, payload, _) => { posted.Add(Encoding.UTF8.GetString(payload)); return Task.FromResult(true); },
            platformSupported: true,
            autoStartLoop: false,
            maxNodesPerRound: 4);

        await sut.RunSingleRoundAsync();

        // 1 initial control check + 1 post-failure control check for t4.
        Assert.Equal(2, controlCalls);
        Assert.Equal(3, posted.Count);

        using var d1 = JsonDocument.Parse(posted[0]);
        Assert.Equal(t1.Node, d1.RootElement.GetProperty("node").GetString());
        Assert.Equal("verified", d1.RootElement.GetProperty("result").GetString());

        using var d2 = JsonDocument.Parse(posted[1]);
        Assert.Equal(t3.Node, d2.RootElement.GetProperty("node").GetString());
        Assert.Equal("unverified", d2.RootElement.GetProperty("result").GetString());

        using var d3 = JsonDocument.Parse(posted[2]);
        Assert.Equal(t4.Node, d3.RootElement.GetProperty("node").GetString());
        Assert.Equal("failed", d3.RootElement.GetProperty("result").GetString());
    }

    [Fact]
    public async Task FailedCandidateWithUnhealthyPostControlIsNeverReportedAsFailed()
    {
        var controlCalls = 0;
        var posts = 0;
        using var sut = new BackgroundProbes(
            readConsent: () => true,
            writeConsent: _ => true,
            readEnvironment: () => new BackgroundProbeEnvironment(true, PhysicalNic(), 1, null, [Target("8.8.8.8")]),
            checkControl: (_, _) => Task.FromResult(++controlCalls == 1),
            probeTarget: (_, _, _, _) => Task.FromResult(BackgroundProbeOutcome.Failed),
            postReport: (_, _, _) => { posts++; return Task.FromResult(true); },
            platformSupported: true,
            autoStartLoop: false);

        await sut.RunSingleRoundAsync();

        Assert.Equal(2, controlCalls);
        Assert.Equal(0, posts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NetworkOrSubscriptionChangeDuringProbeAbortsRoundWithoutPosting(bool networkChanged)
    {
        long netGen = 1;
        long settingsRevision = 1;
        var posts = 0;
        using var sut = new BackgroundProbes(
            readConsent: () => true,
            writeConsent: _ => true,
            readEnvironment: () => new BackgroundProbeEnvironment(true, PhysicalNic(), netGen, null, [Target("8.8.8.8"), Target("1.1.1.1")], settingsRevision),
            checkControl: (_, _) => Task.FromResult(true),
            probeTarget: (_, _, _, _) =>
            {
                if (networkChanged) netGen++;
                else settingsRevision++;
                return Task.FromResult(BackgroundProbeOutcome.Verified);
            },
            postReport: (_, _, _) => { posts++; return Task.FromResult(true); },
            platformSupported: true,
            autoStartLoop: false);

        await sut.RunSingleRoundAsync();
        Assert.Equal(0, posts);
    }

    [Fact]
    public async Task ExternalReenableDuringProbeDropsResultAndAllowsOnlyAFreshRound()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var local = new BackgroundProbeConsent(directory.FullName);
            var other = new BackgroundProbeConsent(directory.FullName);
            Assert.True(other.Write(true));
            var probes = 0;
            var posts = 0;
            var rotate = false;
            using var sut = new BackgroundProbes(local.Read, local.Write,
                () => new BackgroundProbeEnvironment(true, PhysicalNic(), 1, null, [Target("8.8.8.8")]),
                checkControl: (_, _) => Task.FromResult(true),
                probeTarget: (_, _, _, _) =>
                {
                    if (++probes == 1) rotate = other.Write(false) && other.Write(true);
                    return Task.FromResult(BackgroundProbeOutcome.Verified);
                },
                postReport: (_, _, _) => { posts++; return Task.FromResult(true); },
                platformSupported: true, autoStartLoop: false, readGrant: local.ReadGrant);

            await sut.RunSingleRoundAsync();
            Assert.True(rotate);
            Assert.Equal(0, posts);
            await sut.RunSingleRoundAsync();
            Assert.Equal(2, probes);
            Assert.Equal(1, posts);
            Assert.True(other.Write(false));
            await sut.RunSingleRoundAsync();
            Assert.Equal(2, probes);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task ProbesRunSequentiallyAndRotateAcrossBoundedRounds()
    {
        var candidates = new[] { Target("8.8.8.8"), Target("1.1.1.1"), Target("9.9.9.9"), Target("4.2.2.1"), Target("4.2.2.2") };
        var inFlight = 0;
        var maxInFlight = 0;
        var probedNodes = new List<string>();
        var postedNodes = new List<string>();

        using var sut = new BackgroundProbes(
            readConsent: () => true,
            writeConsent: _ => true,
            readEnvironment: () => new BackgroundProbeEnvironment(true, PhysicalNic(), 1, null, candidates),
            checkControl: (_, _) => Task.FromResult(true),
            probeTarget: async (target, _, _, ct) =>
            {
                var current = Interlocked.Increment(ref inFlight);
                maxInFlight = Math.Max(maxInFlight, current);
                await Task.Yield();
                probedNodes.Add(target.Node);
                Interlocked.Decrement(ref inFlight);
                return BackgroundProbeOutcome.Verified;
            },
            postReport: (_, payload, _) =>
            {
                using var doc = JsonDocument.Parse(payload);
                postedNodes.Add(doc.RootElement.GetProperty("node").GetString()!);
                return Task.FromResult(true);
            },
            platformSupported: true,
            autoStartLoop: false,
            maxNodesPerRound: 3);

        await sut.RunSingleRoundAsync();
        Assert.Equal(1, maxInFlight);
        Assert.Equal(candidates.Take(3).Select(c => c.Node).ToArray(), postedNodes);

        await sut.RunSingleRoundAsync();
        Assert.Equal(6, postedNodes.Count);
        Assert.Equal(
            new[] { candidates[3].Node, candidates[4].Node, candidates[0].Node },
            postedNodes.Skip(3).ToArray());
    }

    [Fact]
    public async Task DisablingCancelsActiveProbeImmediatelyWithoutQueueOrRetry()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = false;
        var posts = 0;

        using var sut = new BackgroundProbes(
            readConsent: () => true,
            writeConsent: _ => true,
            readEnvironment: () => new BackgroundProbeEnvironment(true, PhysicalNic(), 1, null, [Target("8.8.8.8")]),
            checkControl: (_, _) => Task.FromResult(true),
            probeTarget: async (_, _, _, ct) =>
            {
                started.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                    return BackgroundProbeOutcome.Verified;
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                    throw;
                }
            },
            postReport: (_, _, _) => { posts++; return Task.FromResult(true); },
            platformSupported: true,
            autoStartLoop: false);

        var round = sut.RunSingleRoundAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(sut.SetEnabled(false));
        await round.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(sut.Enabled);
        Assert.True(cancelled);
        Assert.Equal(0, posts);
    }

    [Fact]
    public async Task RevokingConsentDuringUploadCancelsItAndDoesNotSendTheNextNode()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        CancellationToken upload = default;
        byte[]? sent = null;
        using var sut = new BackgroundProbes(
            readConsent: () => true,
            writeConsent: _ => true,
            readEnvironment: () => new BackgroundProbeEnvironment(true, PhysicalNic(), 1, null,
                [Target("8.8.8.8"), Target("1.1.1.1")]),
            checkControl: (_, _) => Task.FromResult(true),
            probeTarget: (_, _, _, _) => Task.FromResult(BackgroundProbeOutcome.Verified),
            postReport: async (_, payload, ct) =>
            {
                calls++;
                sent = payload;
                upload = ct;
                started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return true;
            },
            platformSupported: true,
            autoStartLoop: false);

        var round = sut.RunSingleRoundAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(upload.IsCancellationRequested);
        Assert.True(sut.SetEnabled(false));
        Assert.True(upload.IsCancellationRequested);
        await round.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, calls);
        Assert.NotNull(sent);
        Assert.NotEmpty(sent);
        Assert.All(sent, value => Assert.Equal((byte)0, value));
    }

    [Fact]
    public async Task PostNon204OrFailureDoesNotRetryOrQueue()
    {
        var postCalls = 0;
        using var sut = new BackgroundProbes(
            readConsent: () => true,
            writeConsent: _ => true,
            readEnvironment: () => new BackgroundProbeEnvironment(true, PhysicalNic(), 1, null, [Target("8.8.8.8"), Target("1.1.1.1")]),
            checkControl: (_, _) => Task.FromResult(true),
            probeTarget: (_, _, _, _) => Task.FromResult(BackgroundProbeOutcome.Verified),
            postReport: (_, _, _) => { postCalls++; return Task.FromResult(false); },
            platformSupported: true,
            autoStartLoop: false);

        await sut.RunSingleRoundAsync();
        Assert.Equal(1, postCalls);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}

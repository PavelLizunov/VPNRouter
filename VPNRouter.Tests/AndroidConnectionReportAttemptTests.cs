#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

[Trait("Category", "Unit")]
public sealed class AndroidConnectionReportAttemptTests
{
    private const string FeedUrl = "https://ninitux.com/sub/test-only";
    private const string Node8888 = "838c4c2573848f58e74332341a7ca6bc5cd86a8aec7d644137d53b4d597f10f5";

    [Fact]
    public void Manual_connected_service_reports_unverified_once()
    {
        var harness = new Harness();
        var target = Target();
        harness.Start("cmd-1");
        harness.Attempt.CaptureTarget("cmd-1", target);
        Assert.True(harness.Attempt.Owns("cmd-1"));

        var owner = Event("cmd-1");
        harness.Attempt.ObserveConnected(owner, owner, VpnConnectionState.Connected, liveTunnel: true);
        harness.Attempt.ObserveConnected(owner, owner, VpnConnectionState.Connected, liveTunnel: true);

        var complete = Assert.Single(harness.Completes);
        Assert.Equal(1, complete.Id);
        Assert.Same(target, complete.Target);
        Assert.Equal(ConnectionReportResult.Unverified, complete.Result);
        Assert.Equal(0, harness.Cancels);
        Assert.False(harness.Attempt.HasActiveAttempt);
    }

    [Fact]
    public void Missing_consent_or_stale_command_does_not_begin()
    {
        var disabled = new Harness(enabled: false);
        disabled.Start("cmd-1");
        Assert.Empty(disabled.Begins);
        Assert.False(disabled.Attempt.HasActiveAttempt);

        var stale = new Harness();
        stale.CurrentCommand = "cmd-current";
        stale.Attempt.Start("cmd-old");
        stale.Attempt.Start(null);
        stale.Attempt.Start(string.Empty);

        Assert.Empty(stale.Begins);
        Assert.Empty(stale.Completes);
        Assert.False(stale.Attempt.HasActiveAttempt);
    }

    [Fact]
    public void Unqualified_target_drops_pending_attempt_without_a_report()
    {
        var harness = new Harness();
        harness.Start("cmd-1");
        harness.Attempt.CaptureTarget("cmd-1", null);

        var owner = Event("cmd-1");
        harness.Attempt.ObserveConnected(owner, owner, VpnConnectionState.Connected, liveTunnel: true);

        Assert.Equal(1, harness.Cancels);
        Assert.Empty(harness.Completes);
        Assert.False(harness.Attempt.HasActiveAttempt);
    }

    [Fact]
    public void Canceled_stopped_or_revoked_pending_attempt_never_reports()
    {
        var canceled = new Harness();
        canceled.Start("cmd-1");
        canceled.Attempt.CaptureTarget("cmd-1", Target());
        canceled.Attempt.Cancel();

        var owner = Event("cmd-1");
        canceled.Attempt.ObserveConnected(owner, owner, VpnConnectionState.Connected, liveTunnel: true);

        Assert.Equal(1, canceled.Cancels);
        Assert.Empty(canceled.Completes);

        var stopped = new Harness();
        stopped.Start("cmd-1");
        stopped.Attempt.CaptureTarget("cmd-1", Target());
        stopped.Attempt.Stop(owner.Command);
        stopped.Attempt.ObserveConnected(owner, owner, VpnConnectionState.Connected, liveTunnel: true);

        Assert.Equal(1, stopped.Cancels);
        Assert.Empty(stopped.Completes);
    }

    [Fact]
    public void Interrupted_command_cannot_report_a_previous_or_retried_tunnel()
    {
        var harness = new Harness();
        harness.Start("cmd-1");
        harness.Attempt.CaptureTarget("cmd-1", Target());
        harness.Attempt.Stop("old-command");
        Assert.True(harness.Attempt.Owns("cmd-1"));
        harness.Attempt.Stop("cmd-1");
        harness.Attempt.CaptureTarget("cmd-1", Target());
        var owner = Event("cmd-1");
        harness.Attempt.ObserveConnected(owner, owner, VpnConnectionState.Connected, true);
        Assert.Equal(1, harness.Cancels);
        Assert.Empty(harness.Completes);
    }

    [Fact]
    public void Stale_commands_are_dropped_and_new_manual_attempt_replaces_old_one()
    {
        var stale = new Harness();
        stale.Start("cmd-1");
        stale.Attempt.CaptureTarget("cmd-1", Target());
        stale.CurrentCommand = "cmd-2";
        stale.Attempt.ObserveConnected(Event("cmd-1"), Event("cmd-1"), VpnConnectionState.Connected, true);

        Assert.Equal(1, stale.Cancels);
        Assert.Empty(stale.Completes);

        var replaced = new Harness();
        replaced.Start("cmd-1");
        replaced.Attempt.CaptureTarget("cmd-1", Target());
        replaced.Start("cmd-2");
        replaced.Attempt.CaptureTarget("cmd-2", Target());
        replaced.Attempt.ObserveConnected(Event("cmd-1"), Event("cmd-1"), VpnConnectionState.Connected, true);
        var second = Event("cmd-2", "state-2", "session-2");
        replaced.Attempt.ObserveConnected(second, second, VpnConnectionState.Connected, true);

        Assert.Equal(1, replaced.Cancels);
        Assert.Equal(new long[] { 1, 2 }, replaced.Begins);
        var complete = Assert.Single(replaced.Completes);
        Assert.Equal(2, complete.Id);
        Assert.Equal(ConnectionReportResult.Unverified, complete.Result);
    }

    [Theory]
    [InlineData("stale-event")]
    [InlineData("stale-session")]
    [InlineData("superseded")]
    [InlineData("missing")]
    [InlineData("error")]
    [InlineData("redispatch")]
    public void Uncertain_service_snapshot_drops_attempt(string reason)
    {
        var harness = new Harness();
        harness.Start("cmd-1");
        harness.Attempt.CaptureTarget("cmd-1", Target());
        var owner = Event("cmd-1");
        AndroidTunnelEvent? published = reason switch
        {
            "stale-event" => Event("cmd-1", "other"),
            "stale-session" => Event("cmd-1", session: "other"),
            "superseded" => Event("cmd-1", superseded: true),
            "missing" => null,
            _ => owner,
        };
        if (reason == "redispatch") harness.Attempt.CaptureTarget("cmd-1", Target());
        harness.Attempt.ObserveConnected(owner, published,
            reason == "error" ? VpnConnectionState.Error : VpnConnectionState.Connected, true);
        harness.Attempt.ObserveConnected(owner, owner, VpnConnectionState.Connected, true);
        Assert.Empty(harness.Completes);
        Assert.Equal(1, harness.Cancels);
    }

    [Fact]
    public void Unobserved_attempt_or_unconfirmed_live_tunnel_is_skipped()
    {
        var noDispatch = new Harness();
        noDispatch.Start("cmd-1");
        var owner = Event("cmd-1");
        noDispatch.Attempt.ObserveConnected(owner, owner, VpnConnectionState.Connected, liveTunnel: true);
        Assert.Empty(noDispatch.Completes);
        Assert.Equal(1, noDispatch.Cancels);

        var noLive = new Harness();
        noLive.Start("cmd-1");
        noLive.Attempt.CaptureTarget("cmd-1", Target());
        noLive.Attempt.ObserveConnected(owner, owner, VpnConnectionState.Connected, liveTunnel: false);
        noLive.Attempt.ObserveConnected(owner, owner, VpnConnectionState.Connected, liveTunnel: true);
        Assert.Empty(noLive.Completes);
        Assert.Equal(1, noLive.Cancels);

        var noSession = new Harness();
        noSession.Start("cmd-1");
        noSession.Attempt.CaptureTarget("cmd-1", Target());
        var missingSession = Event("cmd-1", "state-1", session: null);
        noSession.Attempt.ObserveConnected(missingSession, missingSession, VpnConnectionState.Connected, true);
        Assert.Empty(noSession.Completes);
        Assert.Equal(1, noSession.Cancels);
    }

    [Fact]
    public async Task Real_reports_send_one_unverified_fixed_payload()
    {
        using var handler = new RecordingHandler();
        var consent = true;
        using var reports = new ConnectionReports(() => consent, value => { consent = value; return true; }, handler);
        var current = "cmd-1";
        var attempt = new AndroidConnectionReportAttempt(
            () => reports.Begin(),
            (id, target, result) => reports.Complete(id, target, result),
            () => reports.Cancel(),
            command => command == current);

        attempt.Start("cmd-1");
        attempt.CaptureTarget("cmd-1", Target());
        var owner = Event("cmd-1");
        attempt.ObserveConnected(owner, owner, VpnConnectionState.Connected, liveTunnel: true);
        await reports.WaitForSendAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(ConnectionReports.Endpoint, request.Uri);
        using var document = JsonDocument.Parse(request.Body);
        var root = document.RootElement;
        Assert.Equal(5, root.EnumerateObject().Count());
        Assert.Equal(1, root.GetProperty("schema").GetInt32());
        Assert.Equal(Node8888, root.GetProperty("node").GetString());
        Assert.Equal("vless", root.GetProperty("protocol").GetString());
        Assert.Equal("direct", root.GetProperty("route").GetString());
        Assert.Equal("unverified", root.GetProperty("result").GetString());
    }

    [Fact]
    public async Task Disabled_at_click_stays_silent_after_consent_is_enabled_later()
    {
        using var handler = new RecordingHandler();
        var consent = false;
        using var reports = new ConnectionReports(() => consent, value => { consent = value; return true; }, handler);
        var current = "cmd-1";
        var attempt = new AndroidConnectionReportAttempt(
            () => reports.Begin(),
            (id, target, result) => reports.Complete(id, target, result),
            () => reports.Cancel(),
            command => command == current);

        attempt.Start("cmd-1");
        Assert.True(reports.SetEnabled(true));
        attempt.CaptureTarget("cmd-1", Target());
        var owner = Event("cmd-1");
        attempt.ObserveConnected(owner, owner, VpnConnectionState.Connected, liveTunnel: true);
        await reports.WaitForSendAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Revocation_between_click_and_connect_and_reenable_suppresses_report()
    {
        using var handler = new RecordingHandler();
        var consent = true;
        using var reports = new ConnectionReports(() => consent, value => { consent = value; return true; }, handler);
        var current = "cmd-1";
        var attempt = new AndroidConnectionReportAttempt(
            () => reports.Begin(),
            (id, target, result) => reports.Complete(id, target, result),
            () => reports.Cancel(),
            command => command == current);

        attempt.Start("cmd-1");
        attempt.CaptureTarget("cmd-1", Target());
        Assert.True(reports.SetEnabled(false));
        Assert.True(reports.SetEnabled(true));
        var owner = Event("cmd-1");
        attempt.ObserveConnected(owner, owner, VpnConnectionState.Connected, liveTunnel: true);
        await reports.WaitForSendAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Empty(handler.Requests);
    }

    private static ConnectionReportTarget Target() =>
        Assert.IsType<ConnectionReportTarget>(ConnectionReportTarget.TryCreate(FeedUrl, Row(), false));

    private static AndroidTunnelEvent Event(
        string command, string? stateEvent = "state-1", string? session = "session-1", bool superseded = false) =>
        new(command, stateEvent, session, superseded);

    private static VlessServerEntry Row() => new()
    {
        Name = "synthetic-report-row",
        Server = "8.8.8.8",
        Port = 443,
        Uuid = "11111111-1111-1111-1111-111111111111",
        Protocol = "vless",
        Security = "none",
        Transport = new VlessTransportConfig { Type = "tcp" },
    };

    private sealed class Harness
    {
        private readonly bool _enabled;
        private long _nextId = 1;

        public Harness(bool enabled = true)
        {
            _enabled = enabled;
            Attempt = new AndroidConnectionReportAttempt(
                () =>
                {
                    if (!_enabled) return null;
                    var id = _nextId++;
                    Begins.Add(id);
                    return id;
                },
                (id, target, result) => Completes.Add((id ?? 0, target, result)),
                () => Cancels++,
                command => command != null && command == CurrentCommand);
        }

        public string? CurrentCommand { get; set; }
        public List<long> Begins { get; } = [];
        public List<(long Id, ConnectionReportTarget? Target, ConnectionReportResult Result)> Completes { get; } = [];
        public int Cancels { get; private set; }
        public AndroidConnectionReportAttempt Attempt { get; }

        public void Start(string command)
        {
            CurrentCommand = command;
            Attempt.Start(command);
        }
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly object _lock = new();
        private readonly List<CapturedRequest> _requests = [];

        public IReadOnlyList<CapturedRequest> Requests
        {
            get { lock (_lock) return _requests.ToArray(); }
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : Encoding.UTF8.GetString(await request.Content.ReadAsByteArrayAsync(cancellationToken));
            lock (_lock)
                _requests.Add(new CapturedRequest(request.Method, request.RequestUri!.ToString(), body));
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed record CapturedRequest(HttpMethod Method, string Uri, string Body);
}

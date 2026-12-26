#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using VPNRouter.App.ViewModels;
using VPNRouter.App.ViewModels.Internals;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SubscriptionFetcherCollection.Name)]
public sealed class ConnectionReportAttemptTests : IDisposable
{
    private const string FeedUrl = "https://ninitux.com/sub/test-only";
    private const string RowName = "synthetic-report-row";
    private const string SecondRowName = "synthetic-report-row-2";
    private const string RowUuid = "11111111-1111-1111-1111-111111111111";
    private const string Node8888 = "838c4c2573848f58e74332341a7ca6bc5cd86a8aec7d644137d53b4d597f10f5";
    private const string Node8844 = "842b949c6959da939d116c163ce37f979c7dbb8b4a23f1edf889e5b75852ddc0";

    private readonly string _previousDir = AppPaths.DataDir;
    private readonly DirectoryInfo _testDir = Directory.CreateTempSubdirectory();
    private readonly IHttpClient _previousSubscriptionHttp = SubscriptionFetcher.Http;

    public ConnectionReportAttemptTests()
    {
        AppPaths.OverrideDataDir(_testDir.FullName);
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(FeedUrl, "", statusCode: 503);
    }

    public void Dispose()
    {
        SubscriptionFetcher.Http = _previousSubscriptionHttp;
        AppPaths.OverrideDataDir(_previousDir);
        _testDir.Delete(recursive: true);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Manual_official_subscription_connect_reports_verified_once(bool simpleMode)
    {
        var settings = OfficialSettings(simpleMode);
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var handler = new RecordingHandler();
        var consent = true;
        using var reports = new ConnectionReports(() => consent, value => { consent = value; return true; }, handler);
        using var vm = CreateVm(store, reports);
        using var engine = new EngineFixture(vm);
        StartWith(engine, warmupSucceeded: true);

        var command = simpleMode ? vm.SmpToggleConnectCommand : vm.ToggleConnectionCommand;
        await command.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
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
        Assert.Equal("verified", root.GetProperty("result").GetString());
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Connected_without_warmup_proof_reports_unverified(bool evidenceKnownFalse)
    {
        var store = new InMemorySettingsStore();
        store.Save(OfficialSettings(simple: false), AppPaths.ConfigYamlPath);
        using var handler = new RecordingHandler();
        using var reports = new ConnectionReports(() => true, _ => true, handler);
        using var vm = CreateVm(store, reports);
        using var engine = new EngineFixture(vm);
        StartWith(engine, warmupSucceeded: evidenceKnownFalse ? false : null);

        await vm.ToggleConnectionCommand.ExecuteAsync(null)
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await reports.WaitForSendAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.EndsWith("\"result\":\"unverified\"}", request.Body);
    }

    [AvaloniaTheory]
    [InlineData(nameof(TwoPhaseStartOutcome.PhaseBTimeout), false, "failed")]
    [InlineData(nameof(TwoPhaseStartOutcome.PhaseBTimeout), true, null)]
    [InlineData(nameof(TwoPhaseStartOutcome.PhaseBTimeout), null, null)]
    [InlineData(nameof(TwoPhaseStartOutcome.PhaseATimeout), false, null)]
    [InlineData(nameof(TwoPhaseStartOutcome.Cancelled), false, null)]
    public async Task Failed_requires_known_exact_target_network_failure(
        string outcomeName, bool? evidence, string? expectedResult)
    {
        var outcome = Enum.Parse<TwoPhaseStartOutcome>(outcomeName);
        var store = new InMemorySettingsStore();
        store.Save(OfficialSettings(simple: false), AppPaths.ConfigYamlPath);
        using var handler = new RecordingHandler();
        using var reports = new ConnectionReports(() => true, _ => true, handler);
        using var vm = CreateVm(store, reports);
        using var engine = new EngineFixture(vm);
        StartWith(engine, warmupSucceeded: evidence, outcome: outcome);

        await vm.ToggleConnectionCommand.ExecuteAsync(null)
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await reports.WaitForSendAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        if (expectedResult == null)
        {
            Assert.Empty(handler.Requests);
            return;
        }
        var request = Assert.Single(handler.Requests);
        Assert.EndsWith($"\"result\":\"{expectedResult}\"}}", request.Body);
    }

    [AvaloniaFact]
    public async Task Manual_start_error_is_never_reported_as_failed()
    {
        var store = new InMemorySettingsStore();
        store.Save(OfficialSettings(simple: false), AppPaths.ConfigYamlPath);
        using var handler = new RecordingHandler();
        using var reports = new ConnectionReports(() => true, _ => true, handler);
        using var vm = CreateVm(store, reports);
        using var engine = new EngineFixture(vm);
        vm.SimpleTunnelStart = (_, _, _) => throw new InvalidOperationException("start failed");

        await vm.ToggleConnectionCommand.ExecuteAsync(null)
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await reports.WaitForSendAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Empty(handler.Requests);
    }

    [AvaloniaFact]
    public async Task Canceled_manual_connect_never_reports()
    {
        var store = new InMemorySettingsStore();
        store.Save(OfficialSettings(simple: true), AppPaths.ConfigYamlPath);
        using var handler = new RecordingHandler();
        using var reports = new ConnectionReports(() => true, _ => true, handler);
        using var vm = CreateVm(store, reports);
        using var engine = new EngineFixture(vm);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.SimpleTunnelStart = async (snapshot, token, _) =>
        {
            var tunnel = Generate(snapshot);
            tunnel.RecordExactProxyHttpsWarmup(true);
            engine.Activate(tunnel);
            started.TrySetResult();
            await release.Task.WaitAsync(token);
            return (Task.CompletedTask, TwoPhaseStartOutcome.Connected);
        };

        var connect = vm.SmpToggleConnectCommand.ExecuteAsync(null);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        vm.CancelSimpleConnectCommand.Execute(null);
        release.TrySetCanceled();
        await connect.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await reports.WaitForSendAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Empty(handler.Requests);
    }

    [AvaloniaFact]
    public async Task Automatic_button_start_and_external_tunnel_are_not_reported()
    {
        var settings = OfficialSettings(simple: true);
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var handler = new RecordingHandler();
        using var reports = new ConnectionReports(() => true, _ => true, handler);
        using var vm = CreateVm(store, reports);
        using var engine = new EngineFixture(vm);
        StartWith(engine, warmupSucceeded: true);

        await vm.ConnectAutomaticallyAsync().WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await reports.WaitForSendAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Empty(handler.Requests);

        vm.IsConnected = true;
        vm.SyncConnectedWithVpnRuntime(vpnRunning: true);
        await reports.WaitForSendAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Empty(handler.Requests);
    }

    [AvaloniaFact]
    public async Task Off_at_click_never_starts_an_attempt_even_if_enabled_before_completion()
    {
        var store = new InMemorySettingsStore();
        store.Save(OfficialSettings(simple: false), AppPaths.ConfigYamlPath);
        using var handler = new RecordingHandler();
        var consent = false;
        using var reports = new ConnectionReports(() => consent, value => { consent = value; return true; }, handler);
        using var vm = CreateVm(store, reports);
        using var engine = new EngineFixture(vm);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.SimpleTunnelStart = async (snapshot, _, _) =>
        {
            var tunnel = Generate(snapshot);
            tunnel.RecordExactProxyHttpsWarmup(true);
            engine.Activate(tunnel);
            entered.TrySetResult();
            await release.Task;
            return (Task.CompletedTask, TwoPhaseStartOutcome.Connected);
        };

        var connect = vm.ToggleConnectionCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.True(reports.SetEnabled(true));
        release.TrySetResult();
        await connect.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await reports.WaitForSendAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Empty(handler.Requests);
    }

    [AvaloniaFact]
    public async Task Disable_and_reenable_during_attempt_drops_old_attempt()
    {
        var store = new InMemorySettingsStore();
        store.Save(OfficialSettings(simple: false), AppPaths.ConfigYamlPath);
        using var handler = new RecordingHandler();
        var consent = true;
        using var reports = new ConnectionReports(() => consent, value => { consent = value; return true; }, handler);
        using var vm = CreateVm(store, reports);
        using var engine = new EngineFixture(vm);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.SimpleTunnelStart = async (snapshot, _, _) =>
        {
            var tunnel = Generate(snapshot);
            tunnel.RecordExactProxyHttpsWarmup(true);
            engine.Activate(tunnel);
            entered.TrySetResult();
            await release.Task;
            return (Task.CompletedTask, TwoPhaseStartOutcome.Connected);
        };

        var connect = vm.ToggleConnectionCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.True(reports.SetEnabled(false));
        Assert.True(reports.SetEnabled(true));
        release.TrySetResult();
        await connect.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await reports.WaitForSendAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Empty(handler.Requests);
    }

    [AvaloniaFact]
    public async Task Stale_process_owner_is_skipped()
    {
        var store = new InMemorySettingsStore();
        store.Save(OfficialSettings(simple: false), AppPaths.ConfigYamlPath);
        using var handler = new RecordingHandler();
        using var reports = new ConnectionReports(() => true, _ => true, handler);
        using var vm = CreateVm(store, reports);
        using var engine = new EngineFixture(vm);
        StartWith(engine, warmupSucceeded: true, afterCommit: _ => engine.Handle.SignalExit(0));

        await vm.ToggleConnectionCommand.ExecuteAsync(null)
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await reports.WaitForSendAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Empty(handler.Requests);
    }

    [AvaloniaFact]
    public async Task Service_managed_owner_is_skipped()
    {
        var store = new InMemorySettingsStore();
        store.Save(OfficialSettings(simple: false), AppPaths.ConfigYamlPath);
        using var handler = new RecordingHandler();
        using var reports = new ConnectionReports(() => true, _ => true, handler);
        using var vm = CreateVm(store, reports);
        using var engine = new EngineFixture(vm);
        StartWith(engine, warmupSucceeded: true, afterCommit: _ =>
            SetField(engine.Engine, "_singBox", null));

        await vm.ToggleConnectionCommand.ExecuteAsync(null)
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await reports.WaitForSendAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Empty(handler.Requests);
    }

    [AvaloniaTheory]
    [InlineData(null, null)]
    [InlineData(true, "ipv6")]
    [InlineData(false, "direct")]
    public async Task Paired_route_requires_verified_primary_ipv6_evidence(bool? verifiedIpv6, string? expectedRoute)
    {
        var settings = OfficialSettings(simple: false);
        string Grpc(string host, string suffix) =>
            $"vless://{RowUuid}@{host}:443?security=tls&type=grpc&serviceName=mobile&alpn=h2&sni=gw.example#" +
            Uri.EscapeDataString($"Synthetic{suffix} gRPC ~test");
        var rows = SubscriptionFetcher.ParseBody(Grpc("8.8.8.8", "") + "\n" + Grpc("[2001:db8::11]", " IPv6"));
        var row = Assert.Single(rows);
        Assert.NotNull(DualStackRoutes.Alternate(row));
        settings.App.Subscriptions[0].Servers = rows;
        ReportSubscriptionOrigin.Shared.Remember(settings.App.Subscriptions[0]);
        settings.App.ActiveSubscriptionRow = SubscriptionEntry.RowKey(row);
        settings.App.ActiveSubscriptionServer = settings.Vless.ActiveServer = row.Name;
        settings.Vless.Servers = rows;
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var handler = new RecordingHandler();
        using var reports = new ConnectionReports(() => true, _ => true, handler);
        using var vm = CreateVm(store, reports);
        using var engine = new EngineFixture(vm, verifiedPrimaryIpv6: verifiedIpv6);
        StartWith(engine, warmupSucceeded: true);

        await vm.ToggleConnectionCommand.ExecuteAsync(null)
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await reports.WaitForSendAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        if (expectedRoute == null)
        {
            Assert.Empty(handler.Requests);
            return;
        }
        var request = Assert.Single(handler.Requests);
        using var document = JsonDocument.Parse(request.Body);
        Assert.Equal("grpc", document.RootElement.GetProperty("protocol").GetString());
        Assert.Equal(expectedRoute, document.RootElement.GetProperty("route").GetString());
        Assert.Equal("verified", document.RootElement.GetProperty("result").GetString());
    }

    [AvaloniaTheory]
    [InlineData("exhausted", "failed")]
    [InlineData("connected", "verified")]
    [InlineData("cancelled", null)]
    [InlineData("network-interrupted", null)]
    [InlineData("local-phase-a", null)]
    public async Task Simple_automatic_retry_reports_only_the_final_route(string scenario, string? expectedResult)
    {
        var settings = OfficialSettings(simple: true);
        var feed = settings.App.Subscriptions[0];
        var first = feed.Servers[0];
        var second = OfficialRow(SecondRowName, "8.8.4.4");
        feed.Servers = [first, second];
        feed.LastRefreshedAt = DateTimeOffset.UtcNow;
        ReportSubscriptionOrigin.Shared.Remember(feed);
        settings.Vless.Servers = feed.Servers;
        settings.App.SubscriptionPreference = new()
        {
            Automatic = true, FeedId = feed.Id, RowKey = SubscriptionEntry.RowKey(first),
        };
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var handler = new RecordingHandler();
        using var reports = new ConnectionReports(() => true, _ => true, handler);
        using var vm = CreateVm(store, reports);
        var launches = new List<EngineFixture>();
        var routes = new List<string>();
        var retryStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var interrupted = false;
        var ct = TestContext.Current.CancellationToken;
        try
        {
            vm.CategoryProbe = (row, _, _) =>
            {
                if (scenario == "network-interrupted" && row.Server == second.Server)
                {
                    vm.InvalidateAutoPickNetwork();
                    interrupted = true;
                }
                return Task.FromResult(new DeepVerifyResult(true, 15, null, null));
            };
            vm.SimpleTunnelStart = async (snapshot, token, _) =>
            {
                var fixture = new EngineFixture(vm, pid: 5600 + launches.Count);
                launches.Add(fixture);
                var tunnel = Generate(snapshot);
                routes.Add(tunnel.Server.Address);
                var connected = launches.Count == 2 && scenario == "connected";
                tunnel.RecordExactProxyHttpsWarmup(connected);
                fixture.Activate(tunnel);
                if (launches.Count == 1)
                    return (Task.CompletedTask, TwoPhaseStartOutcome.PhaseBTimeout);
                if (scenario == "cancelled")
                {
                    retryStarted.TrySetResult();
                    await release.Task.WaitAsync(token);
                }
                if (scenario == "local-phase-a")
                    return (Task.CompletedTask, TwoPhaseStartOutcome.PhaseATimeout);
                return (Task.CompletedTask, connected
                    ? TwoPhaseStartOutcome.Connected : TwoPhaseStartOutcome.PhaseBTimeout);
            };

            var connect = vm.SmpToggleConnectCommand.ExecuteAsync(null);
            if (scenario == "cancelled")
            {
                await retryStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
                vm.CancelSimpleConnectCommand.Execute(null);
                release.TrySetCanceled();
            }
            await connect.WaitAsync(TimeSpan.FromSeconds(10), ct);
            await reports.WaitForSendAsync().WaitAsync(TimeSpan.FromSeconds(5), ct);

            Assert.Equal(scenario == "network-interrupted", interrupted);
            Assert.Equal(interrupted ? new[] { first.Server } : new[] { first.Server, second.Server }, routes);
            Assert.Equal(scenario == "connected", vm.IsConnected);
            Assert.Equal(vm.IsConnected, Engine(vm).HasActiveTunnel);
            Assert.All(launches.Take(vm.IsConnected ? 1 : launches.Count), fixture =>
            {
                Assert.True(fixture.Handle.HasExited);
                Assert.Equal(1, fixture.Handle.DisposeCallCount);
                Assert.Null(fixture.Manager.OwnedProcessHandle);
                Assert.Equal(SingBoxState.Stopped, fixture.Manager.State);
            });
            if (expectedResult == null)
            {
                Assert.Empty(handler.Requests);
                return;
            }
            var request = Assert.Single(handler.Requests);
            using var document = JsonDocument.Parse(request.Body);
            Assert.Equal(Node8844, document.RootElement.GetProperty("node").GetString());
            Assert.Equal(expectedResult, document.RootElement.GetProperty("result").GetString());
        }
        finally
        {
            release.TrySetCanceled();
            foreach (var fixture in launches) fixture.Dispose();
        }
    }

    private static VlessServerEntry OfficialRow(string name, string server) => new()
    {
        Name = name,
        Server = server,
        Port = 443,
        Uuid = RowUuid,
        Protocol = "vless",
        Security = "none",
    };

    private static AppSettings OfficialSettings(bool simple)
    {
        var row = OfficialRow(RowName, "8.8.8.8");
        var feed = new SubscriptionEntry
        {
            Id = "feed-1",
            Name = "Synthetic official",
            LastRefreshedAt = DateTimeOffset.UtcNow,
            Url = FeedUrl,
            Enabled = true,
            Servers = [row],
        };
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.UiMode = simple ? "simple" : "advanced";
        settings.App.BypassRussianTraffic = false;
        settings.App.RoutingMode = "full";
        settings.App.Subscriptions = [feed];
        ReportSubscriptionOrigin.Shared.Remember(feed);
        settings.App.ActiveSubscriptionId = feed.Id;
        settings.App.ActiveSubscriptionRow = SubscriptionEntry.RowKey(row);
        settings.App.ActiveSubscriptionServer = row.Name;
        settings.Vless.Servers = [row];
        settings.Vless.ActiveServer = row.Name;
        return settings;
    }

    private static MainWindowViewModel CreateVm(InMemorySettingsStore store, ConnectionReports reports)
    {
        return new MainWindowViewModel(store, null, connectionReports: reports)
        {
            CategoryProbe = (_, _, _) => Task.FromResult(new DeepVerifyResult(true, 12, null, null)),
            SimpleProbe = (rows, _) => Task.FromResult(rows.Select(row => new ServerLiveness(row, true, 1)).ToList()),
        };
    }

    private static void StartWith(EngineFixture engine, bool? warmupSucceeded,
        TwoPhaseStartOutcome outcome = TwoPhaseStartOutcome.Connected,
        Action<AcceptedTunnelInfo>? afterCommit = null)
    {
        engine.Vm.SimpleTunnelStart = (snapshot, _, _) =>
        {
            var tunnel = Generate(snapshot);
            if (warmupSucceeded is bool evidence) tunnel.RecordExactProxyHttpsWarmup(evidence);
            engine.Activate(tunnel);
            afterCommit?.Invoke(tunnel);
            return Task.FromResult((Task.CompletedTask, outcome));
        };
    }

    private static VpnEngine Engine(MainWindowViewModel vm) =>
        Assert.IsType<VpnEngine>(typeof(MainWindowViewModel)
            .GetField("_engine", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm));

    private static AcceptedTunnelInfo Generate(AppSettings settings)
    {
        settings.App.BypassRussianTraffic = false;
        var sources = new Dictionary<string, VlessServerEntry>();
        var json = ConfigPipeline.Generate(new Profile { Name = "offline" }, [], settings, proxySources: sources);
        return new AcceptedTunnelInfo(settings, json, "", null, sources);
    }

    private static FieldInfo FindField(object target, string name)
    {
        var type = target.GetType();
        return type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? type.GetField($"<{name}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new InvalidOperationException($"Field '{name}' not found on {type.FullName}.");
    }

    private static object? GetField(object target, string name) => FindField(target, name).GetValue(target);

    private static void SetField(object target, string name, object? value) =>
        FindField(target, name).SetValue(target, value);

    private sealed class EngineFixture : IDisposable
    {
        private readonly CancellationTokenSource _session = new();
        private readonly TunOwnershipLock _tunLease = new();
        public MainWindowViewModel Vm { get; }
        public VpnEngine Engine { get; }
        public SingBoxManager Manager { get; }
        public FakeProcessHandle Handle { get; }

        public EngineFixture(MainWindowViewModel vm, bool? verifiedPrimaryIpv6 = null, int pid = 4242)
        {
            Vm = vm;
            Engine = ConnectionReportAttemptTests.Engine(vm);
            var runner = new FakeProcessRunner();
            Handle = new FakeProcessHandle(pid);
            // A macOS launcher may be retired without killing its handle.
            _session.Token.Register(() => Handle.SignalExit(0));
            runner.OnStart(_ => true, _ => Handle);
            Manager = new SingBoxManager(new SingBoxSettings { ClashApi = "127.0.0.1:9090" },
                logger: null, http: new FakeHttpClient(), runner: runner);
            // An isolated owned lease drives the real handle stop path without touching the process-wide lock or OS processes.
            SetField(Manager, "_tunLock", _tunLease);
            SetField(Manager, "_ownsTunLock", true);
            SetField(Manager, "_handle", Handle);
            SetField(Manager, "State", SingBoxState.Running);
            if (verifiedPrimaryIpv6 is bool viaIpv6) SetField(Manager, "_pathMonitor", VirtualMonitor(viaIpv6));
        }

        public void Activate(AcceptedTunnelInfo tunnel)
        {
            Engine.CommitTunnelInfo(tunnel);
            SetField(Engine, "_singBox", Manager);
            SetField(Engine, "_warmupConfirmed", true);
            SetField(Engine, "_sessionCts", _session);
        }

        public void Dispose()
        {
            if (ReferenceEquals(GetField(Engine, "_singBox"), Manager))
            {
                SetField(Engine, "_singBox", null);
                SetField(Engine, "_warmupConfirmed", false);
            }
            if (ReferenceEquals(GetField(Engine, "_sessionCts"), _session))
                SetField(Engine, "_sessionCts", null);
            SetField(Manager, "_pathMonitor", null);
            Handle.SignalExit(0);
            Manager.Dispose();
            Handle.Dispose();
            _session.Dispose();
            _tunLease.Dispose();
        }
    }

    private static DualStackMonitor VirtualMonitor(bool viaIpv6)
    {
        var monitor = (DualStackMonitor)RuntimeHelpers.GetUninitializedObject(typeof(DualStackMonitor));
        var path = new DualStackMonitor.PrimaryPath();
        var pair = new DualStackMonitor.Pair("proxy", "original", "ipv6");
        path.Observe("proxy", pair, viaIpv6 ? "ipv6" : "original", path.Network);
        typeof(DualStackMonitor).GetField("_primary", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(monitor, path);
        return monitor;
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly object _lock = new();
        private readonly List<CapturedRequest> _requests = new();

        public IReadOnlyList<CapturedRequest> Requests
        {
            get { lock (_lock) return _requests.ToArray(); }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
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

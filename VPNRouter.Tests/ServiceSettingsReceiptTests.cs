using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public class ServiceSettingsReceiptTests
{
    [Theory]
    [InlineData("0.0.0.0:9555", "http://127.0.0.1:9555/")]
    [InlineData(":9555", "http://127.0.0.1:9555/")]
    [InlineData("[::]:9555", "http://[::1]:9555/")]
    [InlineData("localhost:9555", "http://localhost:9555/")]
    public void ReadinessAndRecoveryUseTheSameLocalControlAddress(string bind, string expected)
    {
        var config = System.Text.Json.JsonSerializer.Serialize(new
        {
            experimental = new { clash_api = new { external_controller = bind, secret = "fixture" } }
        });
        var controller = ClashSingBoxApi.ReadLocalController(config);
        Assert.Equal(expected, controller.Endpoint.AbsoluteUri);
        using var healthApi = ClashSingBoxApi.ForController(controller.Endpoint, controller.Secret, logger: null);
    }

    [Theory]
    [InlineData("", false, "shorthand-fixture")]
    [InlineData("[::1]", true, "import-fixture")]
    [InlineData("[::]", true, "wildcard-fixture")]
    [InlineData("localhost", false, null)]
    [InlineData("localhost", true, "localhost-fixture")]
    public async Task UnixStartupReadinessUsesTheControllerAndSecretFromTheLaunchedJson(string host, bool ipv6, string? secret)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "Unix startup waits for the Clash API.");
        Assert.SkipUnless(!ipv6 || System.Net.Sockets.Socket.OSSupportsIPv6, "IPv6 loopback is required.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var ct = deadline.Token;
        using var listener = new System.Net.Sockets.TcpListener(
            ipv6 ? System.Net.IPAddress.IPv6Loopback : System.Net.IPAddress.Loopback, 0);
        if (ipv6) listener.Server.DualMode = false;
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;

        var settings = new AppSettings();
        settings.App.BypassRussianTraffic = false;
        settings.App.BlockAds = false;
        settings.SingBox.ClashApi = "127.0.0.1:0";
        settings.SingBox.ClashApiSecret = "unused-settings-fixture";
        var clash = new System.Text.Json.Nodes.JsonObject { ["external_controller"] = $"{host}:{port}" };
        if (secret != null) clash["secret"] = secret;
        var raw = new System.Text.Json.Nodes.JsonObject
        {
            ["experimental"] = new System.Text.Json.Nodes.JsonObject { ["clash_api"] = clash },
            ["outbounds"] = System.Text.Json.Nodes.JsonNode.Parse(
                """[{"type":"socks","tag":"proxy","server":"proxy.invalid","server_port":1080},{"type":"direct","tag":"direct"}]""")
        };
        var config = CustomConfigInjector.Inject(raw.ToJsonString(), [], settings);
        var controller = ClashSingBoxApi.ReadLocalController(config);
        // Even an injected general-purpose client must use the controller's direct socket policy.
        using var generalHandler = new GeneralHttpHandler();
        using var generalClient = new HttpClient(generalHandler);
        using var injected = new PolicyHttpClient(generalClient);
        using var manager = new SingBoxManager(settings.SingBox, controller, http: host == "localhost" ? injected : null);
        var ready = Task.Run(manager.IsRunning, ct);
        using var peer = await listener.AcceptTcpClientAsync(ct);
        using var stream = peer.GetStream();
        using var reader = new StreamReader(stream, leaveOpen: true);
        Assert.Equal("GET /configs HTTP/1.1", await reader.ReadLineAsync(ct));
        var headers = new List<string>();
        while (await reader.ReadLineAsync(ct) is { Length: > 0 } line) headers.Add(line);
        Assert.Contains($"Host: {controller.Endpoint.Authority}", headers);
        var auth = headers.Where(line => line.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase));
        if (secret == null) Assert.Empty(auth);
        else Assert.Equal($"Authorization: Bearer {secret}", Assert.Single(auth));
        await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}"u8.ToArray(), ct);
        Assert.True(await ready);
        Assert.False(generalHandler.Called);
    }

    private sealed class GeneralHttpHandler : HttpMessageHandler
    {
        public bool Called { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Called = true;
            throw new InvalidOperationException("Controller request reached the general HTTP handler.");
        }
    }

    [Fact]
    public void UnixReadinessUsesInjectedTransportAndRejectsNonlocalController()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "Unix startup waits for the Clash API.");
        var transport = new FakeHttpClient().Setup("/configs", "{}");
        var settings = new SingBoxSettings { ClashApi = ":9090", ClashApiSecret = "local-fixture" };
        using var manager = new SingBoxManager(settings, http: transport);
        Assert.True(manager.IsRunning());
        var first = Assert.Single(transport.SentRequests);
        Assert.Equal("http://127.0.0.1:9090/configs", first.Uri.AbsoluteUri);
        Assert.Equal("Bearer local-fixture", first.Headers!["Authorization"]);

        manager.SetClashController((new Uri("http://localhost:9090"), "local-fixture"));
        Assert.True(manager.IsRunning());
        var local = transport.SentRequests[1];
        Assert.True(System.Net.IPAddress.TryParse(local.Uri.IdnHost.Trim('[', ']'), out var address));
        Assert.True(System.Net.IPAddress.IsLoopback(address!));
        Assert.Equal("/configs", local.Uri.AbsolutePath);
        Assert.Equal("Bearer local-fixture", local.Headers!["Authorization"]);

        manager.SetClashController(ClashSingBoxApi.ReadLocalController(
            """{"experimental":{"clash_api":{"external_controller":"192.0.2.77:9090","secret":"nonlocal-fixture"}}}"""));
        Assert.False(manager.IsRunning());
        Assert.Equal(2, transport.SentRequests.Count);
    }

    [Theory]
    [InlineData("127.0.0.1:9090", "127.0.0.1:49301")]
    [InlineData("[::1]:9090", "[::1]:49301")]
    public void ControlConnectionMatchesBothEndpointsAndTheReplacementProcess(string service, string client)
    {
        var serverEndpoint = System.Net.IPEndPoint.Parse(service);
        var clientEndpoint = System.Net.IPEndPoint.Parse(client);
        var table = $"  TCP    {client}    {service}    ESTABLISHED    100\r\n" +
                    $"  TCP    {service}    {client}    ESTABLISHED    42\r\n";
        Assert.True(ServiceTunnelReadiness.OwnsConnection(table, 42, serverEndpoint, clientEndpoint));
        Assert.False(ServiceTunnelReadiness.OwnsConnection(table, 100, serverEndpoint, clientEndpoint));
        Assert.False(ServiceTunnelReadiness.OwnsConnection(table, 42, clientEndpoint, serverEndpoint));
    }

    [Theory]
    [InlineData(true, "0.0.0.0", false)]
    [InlineData(false, "0.0.0.0", false)]
    [InlineData(false, "[::]", true)]
    [InlineData(false, "localhost", false)]
    [InlineData(false, "localhost", true)]
    public async Task Characterization_ReadinessAndHealthUseTheConfiguredLocalListener(bool verifyOwner, string bind, bool ipv6)
    {
        Assert.SkipUnless(!verifyOwner || OperatingSystem.IsWindows(), "The service verifies TCP ownership on Windows.");
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        lifetime.CancelAfter(TimeSpan.FromSeconds(15));
        Assert.SkipUnless(!ipv6 || System.Net.Sockets.Socket.OSSupportsIPv6, "IPv6 loopback is required.");
        var address = ipv6 ? System.Net.IPAddress.IPv6Loopback : System.Net.IPAddress.Loopback;
        using var server = new System.Net.Sockets.TcpListener(address, 0);
        if (ipv6) server.Server.DualMode = false;
        server.Start();
        var config = System.Text.Json.JsonSerializer.Serialize(new
        {
            experimental = new { clash_api = new { external_controller = $"{bind}:{((System.Net.IPEndPoint)server.LocalEndpoint).Port}", secret = "fixture" } }
        });
        using var handle = new FakeProcessHandle(Environment.ProcessId);
        var target = ClashSingBoxApi.ReadLocalController(config);
        using var api = ClashSingBoxApi.ForController(target.Endpoint, target.Secret, logger: null);
        async Task<bool> CheckHealth() => await api.GetVersionAsync(lifetime.Token) == "fixture";
        var verify = verifyOwner ? ServiceTunnelReadiness.WaitAsync(handle, config, lifetime.Token) : CheckHealth();
        using var connection = await server.AcceptTcpClientAsync(lifetime.Token);
        using var stream = connection.GetStream();
        using var reader = new StreamReader(stream, leaveOpen: true);
        Assert.Equal("GET /version HTTP/1.1", await reader.ReadLineAsync(lifetime.Token));
        var headers = new List<string>();
        while (await reader.ReadLineAsync(lifetime.Token) is { Length: > 0 } line) headers.Add(line);
        Assert.Contains("Authorization: Bearer fixture", headers);
        var body = """{"version":"fixture"}""";
        var bytes = System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\n\r\n{body}");
        await stream.WriteAsync(bytes, lifetime.Token);
        Assert.True(await verify);
    }

    [Fact]
    public void OnlyAFreshResultForTheSavedSettingsFromTheSameManagerConfirmsApply()
    {
        var settings = new AppSettings().EnsureSane();
        var previousRevision = SettingsLoader.GetSubmittedRevision(settings);
        var oldId = Guid.NewGuid().ToString("N");
        settings.App.BlockAds = !settings.App.BlockAds;
        var adsRevision = SettingsLoader.GetSubmittedRevision(settings);
        Assert.NotEqual(previousRevision, adsRevision);
        settings.App.BypassRussianTraffic = !settings.App.BypassRussianTraffic;
        var ruRevision = SettingsLoader.GetSubmittedRevision(settings);
        Assert.NotEqual(adsRevision, ruRevision);
        settings.App.ConfigMode = "custom";
        settings.App.ActiveCustomConfig = "test-import";
        var revision = SettingsLoader.GetSubmittedRevision(settings);
        Assert.NotEqual(ruRevision, revision);
        string[] result = [Guid.NewGuid().ToString("N"), "42", revision, "applied"];

        Assert.True(ServiceSettingsReceipt.Match(result, oldId, 42, revision));
        Assert.Null(ServiceSettingsReceipt.Match(result, result[0], 42, revision));
        Assert.Null(ServiceSettingsReceipt.Match(result, oldId, 43, revision));
        Assert.Null(ServiceSettingsReceipt.Match(result, oldId, 42, previousRevision));
        result[3] = "rejected";
        Assert.False(ServiceSettingsReceipt.Match(result, oldId, 42, revision));
    }

    [Fact]
    public void ServiceRestartRetriesTheSameRejectedFileWithCompleteRuleSets()
    {
        const string yaml = "app:\n  block_ads: true";
        var revision = SettingsLoader.GetRevision(yaml);
        string[] receipt = [Guid.NewGuid().ToString("N"), "42", revision, "rejected"];
        Assert.Equal(yaml, ServiceSettingsReceipt.ReadRejectedCandidate(receipt, () => yaml));
        Assert.Null(ServiceSettingsReceipt.ReadRejectedCandidate(receipt, () => "app: {}"));
        receipt[3] = "applied";
        Assert.Null(ServiceSettingsReceipt.ReadRejectedCandidate(receipt, () => yaml));
        var cold = new StartupContext(new AppSettings(), StartupMode.ColdStart);
        Assert.False(cold.ValidateRequiredRuleSets);
        Assert.True((cold with { RequireCompleteRuleSets = true }).ValidateRequiredRuleSets);
    }

    [Fact]
    public void SubmittedRevisionMatchesTheSavedFileReadByTheWatcher()
    {
        var temp = Directory.CreateTempSubdirectory("vpnrouter-service-settings-");
        try
        {
            var path = Path.Combine(temp.FullName, "config.yaml");
            var settings = new AppSettings().EnsureSane();
            settings.App.BlockAds = true;
            SettingsLoader.Save(settings, path);
            var persisted = File.ReadAllText(path);
            Assert.Equal(SettingsLoader.GetSubmittedRevision(settings), SettingsLoader.GetRevision(persisted));
            var candidate = Assert.IsType<AppSettings>(SettingsLoader.ParseLiveCandidate(persisted));
            Assert.True(candidate.App.BlockAds);
        }
        finally { temp.Delete(recursive: true); }
    }

    [Fact]
    public void JournalChangeDefersOrdinarySavesButAllowsFreshExplicitApplyForTheSameManager()
    {
        var temp = Directory.CreateTempSubdirectory("vpnrouter-service-rejection-");
        try
        {
            const int manager = 42;
            var path = Path.Combine(temp.FullName, "config.yaml");
            var journal = new SubscriptionRejectionJournal(path);
            var accepted = journal.CaptureRevision();
            var settings = new AppSettings().EnsureSane();
            settings.App.BlockAds = true;
            SettingsLoader.Save(settings, path);
            var normal = File.ReadAllText(path);
            var usedRequests = new HashSet<Guid>();
            Assert.True(ServiceSettingsReceipt.TryAdmitWatchedApply(normal, usedRequests, manager, accepted, accepted));

            var feed = new SubscriptionEntry { Url = "https://registered.invalid/sub" };
            journal.Record(new(feed, [], feed, true, "Hysteria2 pinSHA256"));
            var revoked = journal.CaptureRevision();
            Assert.NotEqual(accepted, revoked);
            Assert.False(ServiceSettingsReceipt.TryAdmitWatchedApply(normal, usedRequests, manager, accepted, revoked));

            var request = SettingsLoader.SaveServiceApply(settings, path, manager);
            var explicitYaml = File.ReadAllText(path);
            Assert.NotNull(request);
            Assert.Equal(SettingsLoader.GetRevision(explicitYaml), request);
            Assert.True(Assert.IsType<AppSettings>(SettingsLoader.ParseLiveCandidate(explicitYaml)).App.BlockAds);
            Assert.False(ServiceSettingsReceipt.TryAdmitWatchedApply(explicitYaml, usedRequests, manager + 1, accepted, revoked));
            Assert.False(ServiceSettingsReceipt.TryAdmitWatchedApply(explicitYaml, usedRequests, manager, accepted, accepted));
            Assert.True(ServiceSettingsReceipt.TryAdmitWatchedApply(explicitYaml, usedRequests, manager, accepted, revoked));
            Assert.False(ServiceSettingsReceipt.TryAdmitWatchedApply(explicitYaml, usedRequests, manager, accepted, revoked));

            SettingsLoader.Save(SettingsLoader.Load(path), path);
            Assert.False(ServiceSettingsReceipt.HasApplyStamp(File.ReadAllText(path)));
            Assert.False(ServiceSettingsReceipt.TryAdmitWatchedApply(normal, usedRequests, manager, accepted, revoked));
            Assert.True(ServiceSettingsReceipt.TryAdmitWatchedApply(normal, usedRequests, manager, revoked, revoked));
        }
        finally { temp.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitApplyNonceCannotBeReusedAfterAnotherRequest(bool secondApplied)
    {
        const int manager = 42;
        const string current = "journal-revision";
        var usedRequests = new HashSet<Guid>();
        var first = ServiceSettingsReceipt.StampApply("app: { block_ads: true }", manager, current);
        var second = ServiceSettingsReceipt.StampApply("app: { block_ads: false }", manager, current);

        Assert.True(ServiceSettingsReceipt.TryAdmitWatchedApply(first, usedRequests, manager, "previous", current));
        Assert.True(ServiceSettingsReceipt.TryAdmitWatchedApply(second, usedRequests, manager, "previous", current));
        var accepted = secondApplied ? current : "previous";

        Assert.False(ServiceSettingsReceipt.TryAdmitWatchedApply(first, usedRequests, manager, accepted, current));
        Assert.False(ServiceSettingsReceipt.TryAdmitWatchedApply(second, usedRequests, manager, accepted, current));
        Assert.Equal(2, usedRequests.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("app: [")]
    [InlineData("app:\n  config_mode: invalid")]
    public void LiveReloadRejectsInvalidFilesWithoutRecoveringToDefaults(string yaml)
    {
        Assert.Null(SettingsLoader.ParseLiveCandidate(yaml));
    }
}

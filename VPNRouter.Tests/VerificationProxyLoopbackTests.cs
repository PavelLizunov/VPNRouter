using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Nodes;
using VPNRouter.Core;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class VerificationProxyLoopbackTests
{
    [Fact]
    public Task PinnedRuntimeStartsWithTheLinuxPkexecMemoryConfig() =>
        WithOwnedProxyAsync((_, _) => Task.CompletedTask, prepareConfig: SingBoxManager.WithPkexecMemoryTarget);

    [Fact]
    public async Task LosingIpv6RestoresHttpsThroughTheOriginalVlessEntry()
    {
        Assert.SkipUnless(!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VPNROUTER_TEST_VERIFIER_RUNTIME")),
            "Requires the verified sing-box fixture");
        using var v4 = new TcpListener(IPAddress.Loopback, 0);
        using var v6 = new TcpListener(IPAddress.IPv6Loopback, 0);
        DualStackMonitor.Plan? plan = null;
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));

        await WithOwnedProxyAsync(async (_, ct) =>
        {
            Assert.NotNull(plan);
            var pair = Assert.Single(plan.Pairs);
            using var http = new HttpClient(new LocalProbeHandler());
            using var api = new ClashSingBoxApi(http, plan.Endpoint.AbsoluteUri, secret: plan.Secret);
            // The HTTP inbound binds before sing-box starts the controller.
            // Only wait for availability. A wrong initial path must fail immediately.
            using (var ready = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                ready.CancelAfter(TimeSpan.FromSeconds(5));
                string? initial;
                while ((initial = await api.GetGroupNowAsync(pair.Group, ready.Token)) is null)
                    await Task.Delay(50, ready.Token);
                Assert.Equal(pair.Original, initial);
            }

            async Task CheckRoute(TcpListener destination, bool usingIpv6, string expected)
            {
                var probe = ServeLocalHeadAsync(destination, cert, ct);
                await pair.CheckAsync(api, usingIpv6, ct);
                await probe.WaitAsync(TimeSpan.FromSeconds(2), ct);
                Assert.Equal(expected, await api.GetGroupNowAsync(pair.Group, ct));
                // A separate request through the parent must reach the same origin.
                var selected = ServeLocalHeadAsync(destination, cert, ct);
                Assert.True(await api.GetProxyDelayAsync(pair.Group, DeepVerifyConstants.NoContentProbeUrl, 2000, ct) > 0);
                await selected;
            }

            await CheckRoute(v6, false, pair.Ipv6);
            v6.Stop();
            await CheckRoute(v4, true, pair.Original);
            v4.Stop();
            await pair.CheckAsync(api, false, ct);
            Assert.Equal(pair.Original, await api.GetGroupNowAsync(pair.Group, ct));
        }, proxy =>
        {
            v4.Start();
            v6.Start();
            var uuid = Guid.NewGuid().ToString();
            var verify = proxy.CreateInbound();
            var ports = new HashSet<int> { verify["listen_port"]!.GetValue<int>(), ((IPEndPoint)v6.LocalEndpoint).Port };
            int Port()
            {
                int port;
                do { port = NetPortUtil.FindFreePort(); } while (!ports.Add(port));
                return port;
            }
            var controller = Port();
            var entry = Port();
            var original = Port();
            var alternate = Port();
            object Inbound(string tag, string listen, int port) => new
            {
                type = "vless", tag, listen, listen_port = port, users = new[] { new { uuid } }
            };
            object Forward(string inbound, string address, int port) => new
            {
                inbound, action = "route", outbound = "fixture", override_address = address, override_port = port
            };
            const string primary = "vpnrouter-path-0-base", ipv6 = "vpnrouter-path-0-ipv6";
            var config = System.Text.Json.JsonSerializer.SerializeToNode(new
            {
                log = new { level = "info" },
                experimental = new { clash_api = new { external_controller = $"127.0.0.1:{controller}",
                    secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)) } },
                inbounds = new object[] { verify, Inbound("entry", "127.0.0.1", entry),
                    Inbound("v4", "127.0.0.1", original), Inbound("v6", "::1", alternate) },
                outbounds = new object[]
                {
                    new { type = "selector", tag = "proxy", outbounds = new[] { primary, ipv6 } },
                    // Only the entry can forward this deliberately unused port to the IPv4 exit.
                    new { type = "vless", tag = primary, server = "127.0.0.1", server_port = Port(), uuid, detour = "chain-entry" },
                    new { type = "vless", tag = "chain-entry", server = "127.0.0.1", server_port = entry, uuid },
                    new { type = "vless", tag = ipv6, server = "::1", server_port = alternate, uuid },
                    new { type = "direct", tag = "fixture" }
                },
                route = new { final = "proxy", rules = new[]
                {
                    Forward("entry", "127.0.0.1", original),
                    Forward("v4", "127.0.0.1", ((IPEndPoint)v4.LocalEndpoint).Port),
                    Forward("v6", "::1", ((IPEndPoint)v6.LocalEndpoint).Port)
                } }
            })!.AsObject();
            plan = DualStackMonitor.Plan.Read(config.ToJsonString());
            return config;
        }, trustedCertificatePem: cert.ExportCertificatePem());
    }

    // Substitute the origin before the controller sees the request. All traffic stays on loopback.
    private sealed class LocalProbeHandler() : DelegatingHandler(ClashSingBoxApi.CreateControllerHandler())
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath.EndsWith("/delay", StringComparison.Ordinal))
                request.RequestUri = new UriBuilder(uri) { Query = "timeout=1400&url=https%3A%2F%2F127.0.0.1%2Fready" }.Uri;
            return base.SendAsync(request, ct);
        }
    }

    private static async Task ServeLocalHeadAsync(TcpListener origin, X509Certificate2 cert, CancellationToken ct)
    {
        using var connection = await origin.AcceptTcpClientAsync(ct);
        using var stream = new SslStream(connection.GetStream());
        await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = cert }, ct);
        using var reader = new StreamReader(stream, leaveOpen: true);
        Assert.Equal("HEAD /ready HTTP/1.1", await reader.ReadLineAsync(ct));
        while (await reader.ReadLineAsync(ct) is { Length: > 0 }) { }
        await Task.Delay(10, ct); // sing-box reports whole milliseconds, zero means unavailable.
        await stream.WriteAsync("HTTP/1.1 204 No Content\r\nConnection: close\r\n\r\n"u8.ToArray(), ct);
    }

    [Fact]
    public Task OwnedProxyDeliversHttpsWithIndependentDestinationTrust() => WithOwnedProxyAsync(async (proxy, ct) =>
    {
        var now = DateTimeOffset.UtcNow;
        using var rootKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var rootRequest = new CertificateRequest("CN=Trace fixture root", rootKey, HashAlgorithmName.SHA256);
        rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        rootRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        using var root = rootRequest.CreateSelfSigned(now.AddMinutes(-5), now.AddHours(1));
        using var originKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=localhost", originKey, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        using var signed = request.Create(root, now.AddMinutes(-1), now.AddMinutes(15), RandomNumberGenerator.GetBytes(16));
        using var originCert = signed.CopyWithPrivateKey(originKey);

        using var origin = new TcpListener(IPAddress.Loopback, 0);
        origin.Start();
        var endpoint = (IPEndPoint)origin.LocalEndpoint;
        using var originCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var handler = proxy.CreateHttpHandler(TimeSpan.FromSeconds(4));
        var connect = handler.ConnectCallback!;
        var originTunnels = 0;
        handler.ConnectCallback = (context, token) =>
        {
            Interlocked.Increment(ref originTunnels);
            return connect(context, token);
        };
        var trust = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust, RevocationMode = X509RevocationMode.NoCheck };
        trust.CustomTrustStore.Add(root);
        handler.SslOptions.CertificateChainPolicy = trust;
        using var http = new HttpClient(handler);
        var serve = ServeTraceAsync(origin, originCert, originCts.Token);
        try
        {
            var response = await http.GetStringAsync($"https://127.0.0.1:{endpoint.Port}/trace", originCts.Token);
            Assert.Equal("ip=198.51.100.42\n", response);
            await serve;
            Assert.Equal(1, originTunnels);
        }
        finally
        {
            await originCts.CancelAsync();
            try { await serve; } catch (OperationCanceledException) { }
        }
    });

    [Fact]
    public Task ParallelHttpCanariesKeepSeparateTunnelsAndRespectOriginStatus() => WithOwnedProxyAsync(async (proxy, ct) =>
    {
        using var heldOrigin = new TcpListener(IPAddress.Loopback, 0);
        using var otherOrigin = new TcpListener(IPAddress.Loopback, 0);
        heldOrigin.Start();
        otherOrigin.Start();
        var heldAddress = $"http://{heldOrigin.LocalEndpoint}";
        var otherAddress = $"http://{otherOrigin.LocalEndpoint}";
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);

        var held = VlessDeepVerifier.ProbeCanaryAsync(proxy, heldAddress + "/held", stop.Token);
        var sibling = VlessDeepVerifier.ProbeCanaryAsync(proxy, otherAddress + "/moved", ct);
        using var first = await heldOrigin.AcceptTcpClientAsync(ct);
        using var second = await otherOrigin.AcceptTcpClientAsync(ct);
        await ReadOriginRequestAsync(first.GetStream(), "/held", ct);
        await ReadOriginRequestAsync(second.GetStream(), "/moved", ct);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => held);

        // Follow an origin redirect across ports on the surviving request.
        await ReplyAsync(second, $"302 Found\r\nLocation: {heldAddress}/ready", ct);
        using var redirected = await heldOrigin.AcceptTcpClientAsync(ct);
        await ReadOriginRequestAsync(redirected.GetStream(), "/ready", ct);
        await ReplyAsync(redirected, "204 No Content", ct);
        Assert.True(await sibling);

        var rejected = VlessDeepVerifier.ProbeCanaryAsync(proxy, otherAddress + "/status", ct);
        using var status = await otherOrigin.AcceptTcpClientAsync(ct);
        await ReadOriginRequestAsync(status.GetStream(), "/status", ct);
        await ReplyAsync(status, "407 Proxy Authentication Required", ct);
        Assert.False(await rejected);
    });

    [Theory]
    [InlineData("204 No Content", true)]
    [InlineData("200 OK", false)]
    [InlineData("302 Found", false)]
    public Task SelectionControlRequiresExactNoContentResponse(string status, bool expected) => WithOwnedProxyAsync(async (proxy, ct) =>
    {
        using var origin = new TcpListener(IPAddress.Loopback, 0);
        origin.Start();
        var probe = DeepVerifyProbe.ProbeViaProxyAsync(proxy, TimeSpan.FromSeconds(5), ct,
            $"http://{origin.LocalEndpoint}/control", expectNoContent: true);
        using var connection = await origin.AcceptTcpClientAsync(ct);
        await ReadOriginRequestAsync(connection.GetStream(), "/control", ct);
        await ReplyAsync(connection, status, ct);

        Assert.Equal(expected, (await probe).ok);
    });

    [Fact]
    public async Task SelectionStunRetriesThroughTheSingBoxUdpInbound()
    {
        using var target = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var targetPort = ((IPEndPoint)target.Client.LocalEndPoint!).Port;
        var probePort = NetPortUtil.FindFreeUdpPort();
        await WithOwnedProxyAsync(async (_, ct) =>
        {
            var probe = DeepVerifyProbe.ProbeStunAsync(probePort, ct);
            var dropped = await target.ReceiveAsync(ct);
            var retried = await target.ReceiveAsync(ct);
            Assert.Equal(dropped.Buffer, retried.Buffer);

            var response = StunSuccessResponse(retried.Buffer);
            await target.SendAsync(response.AsMemory(), retried.RemoteEndPoint, ct);
            Assert.True(await probe);
        }, proxy =>
        {
            var config = JsonNode.Parse(VlessDeepVerifier.BuildSingleOutboundConfig(
                VlessDeepVerifierTests.CleanVlessEntry(), proxy, udpPort: probePort))!.AsObject();
            var inbound = config["inbounds"]![1]!;
            inbound["override_address"] = "127.0.0.1";
            inbound["override_port"] = targetPort;
            config["outbounds"]![0] = new JsonObject { ["type"] = "direct", ["tag"] = "proxy" };
            return config;
        });
    }

    [Fact]
    public async Task SelectionStunRidesTheAuthenticatedTunnelAsUotV2Frames()
    {
        using var target = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var targetPort = ((IPEndPoint)target.Client.LocalEndPoint!).Port;
        await WithOwnedProxyAsync(async (proxy, ct) =>
        {
            var probe = DeepVerifyProbe.ProbeStunOverTunnelAsync(proxy, "127.0.0.1", targetPort, ct);
            var dropped = await target.ReceiveAsync(ct);
            var retried = await target.ReceiveAsync(ct);
            Assert.Equal(dropped.Buffer, retried.Buffer);

            var response = StunSuccessResponse(retried.Buffer);
            await target.SendAsync(response.AsMemory(), retried.RemoteEndPoint, ct);
            Assert.True(await probe);
        }, proxy => FixtureConfig(proxy));
    }

    [Fact]
    public async Task TunnelStunRejectsAnUnattributedResponse()
    {
        using var target = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var targetPort = ((IPEndPoint)target.Client.LocalEndPoint!).Port;
        await WithOwnedProxyAsync(async (proxy, ct) =>
        {
            var probe = DeepVerifyProbe.ProbeStunOverTunnelAsync(proxy, "127.0.0.1", targetPort, ct);
            for (int attempt = 0; attempt < DeepVerifyProbe.TunnelStunAttempts; attempt++)
            {
                var request = await target.ReceiveAsync(ct);
                var tampered = StunSuccessResponse(request.Buffer);
                tampered[19]++; // different STUN transaction
                await target.SendAsync(tampered.AsMemory(), request.RemoteEndPoint, ct);
            }

            Assert.False(await probe);
        }, proxy => FixtureConfig(proxy));
    }

    [Fact]
    public async Task TunnelStunFailsClosedWhenTheCandidateDropsTheDatagram()
    {
        using var target = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var targetPort = ((IPEndPoint)target.Client.LocalEndPoint!).Port;
        await WithOwnedProxyAsync(async (proxy, ct) =>
        {
            var probe = DeepVerifyProbe.ProbeStunOverTunnelAsync(proxy, "127.0.0.1", targetPort, ct);
            for (int attempt = 0; attempt < DeepVerifyProbe.TunnelStunAttempts; attempt++)
                await target.ReceiveAsync(ct);

            Assert.False(await probe);
        }, proxy => FixtureConfig(proxy));
    }

    [Fact]
    public async Task TunnelStunHonoursCancellationWithoutALocalListener()
    {
        using var target = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var targetPort = ((IPEndPoint)target.Client.LocalEndPoint!).Port;
        await WithOwnedProxyAsync(async (proxy, ct) =>
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var probe = DeepVerifyProbe.ProbeStunOverTunnelAsync(proxy, "127.0.0.1", targetPort, stop.Token);
            await target.ReceiveAsync(ct);
            await stop.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => probe);
        }, proxy => FixtureConfig(proxy));
    }

    private static JsonObject FixtureConfig(VerificationProxy proxy)
    {
        var config = JsonNode.Parse(VlessDeepVerifier.BuildSingleOutboundConfig(
            VlessDeepVerifierTests.CleanVlessEntry(), proxy, embedded: true))!.AsObject();
        Assert.Single(config["inbounds"]!.AsArray());
        config["log"]!["level"] = "info";
        config["outbounds"]![0] = new JsonObject { ["type"] = "direct", ["tag"] = "proxy" };
        return config;
    }

    private static byte[] StunSuccessResponse(ReadOnlySpan<byte> request)
    {
        var response = new byte[32];
        request[..20].CopyTo(response);
        response[0] = 1;
        response[3] = 12;
        response[21] = 0x20;
        response[23] = 8;
        response[25] = 1;
        return response;
    }

    private static async Task ReplyAsync(TcpClient client, string statusAndHeaders, CancellationToken ct)
    {
        var response = $"HTTP/1.1 {statusAndHeaders}\r\nConnection: close\r\nContent-Length: 0\r\n\r\n";
        await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(response), ct);
    }

    private static async Task WithOwnedProxyAsync(Func<VerificationProxy, CancellationToken, Task> test,
        Func<VerificationProxy, JsonObject>? buildConfig = null, Func<string, string>? prepareConfig = null,
        string? trustedCertificatePem = null)
    {
        var runtime = Environment.GetEnvironmentVariable("VPNROUTER_TEST_VERIFIER_RUNTIME");
        Assert.SkipUnless(!string.IsNullOrEmpty(runtime), "Requires the verified sing-box fixture");
        Assert.True(File.Exists(runtime));

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(20));
        var proxy = new VerificationProxy(NetPortUtil.FindFreePort());
        var config = buildConfig?.Invoke(proxy) ?? new JsonObject
        {
            ["log"] = new JsonObject { ["level"] = "info" },
            ["inbounds"] = new JsonArray(proxy.CreateInbound()),
            ["outbounds"] = new JsonArray(new JsonObject { ["type"] = "direct", ["tag"] = "fixture" }),
        };
        var path = Path.Combine(Path.GetTempPath(), $"vpnrouter-verify-fixture-{Guid.NewGuid():N}.json");
        try
        {
            var json = config.ToJsonString();
            await using (var writer = new StreamWriter(AppPaths.CreatePrivateFile(path, FileMode.CreateNew)))
                await writer.WriteAsync((prepareConfig?.Invoke(json) ?? json).AsMemory(), cts.Token);

            // Clash delay probes use the Go system root pool outside the sing-box config context.
            Dictionary<string, string>? environment = null;
            if (trustedCertificatePem != null)
            {
                await using var trust = new StreamWriter(AppPaths.CreatePrivateFile(path + ".pem", FileMode.CreateNew));
                await trust.WriteAsync(trustedCertificatePem.AsMemory(), cts.Token);
                environment = new() { ["SSL_CERT_FILE"] = path + ".pem" };
            }

            using var child = new ProcessRunner().Start(new ProcessRequest(runtime!, ["run", "-c", path],
                EnvironmentOverrides: environment), process =>
            {
                process.OutputLine += (_, line) => proxy.ObserveChildOutput(line);
                process.ErrorLine += (_, line) => proxy.ObserveChildOutput(line);
            });
            Assert.True(await proxy.WaitUntilBoundAsync(TimeSpan.FromSeconds(5), cts.Token));

            await test(proxy, cts.Token);
        }
        finally
        {
            if (trustedCertificatePem != null) File.Delete(path + ".pem");
            File.Delete(path);
        }
    }

    private static async Task ServeTraceAsync(TcpListener origin, X509Certificate2 cert, CancellationToken ct)
    {
        using var connection = await origin.AcceptTcpClientAsync(ct);
        using var stream = new SslStream(connection.GetStream());
        await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = cert }, ct);
        await ReadOriginRequestAsync(stream, "/trace", ct);
        const string body = "ip=198.51.100.42\n";
        var reply = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\n\r\n{body}");
        await stream.WriteAsync(reply, ct);
        await stream.ShutdownAsync().WaitAsync(ct);
    }

    private static async Task ReadOriginRequestAsync(Stream stream, string path, CancellationToken ct)
    {
        using var reader = new StreamReader(stream, leaveOpen: true);
        Assert.Equal($"GET {path} HTTP/1.1", await reader.ReadLineAsync(ct));
        while (await reader.ReadLineAsync(ct) is { Length: > 0 } header)
            Assert.False(header.StartsWith("Proxy-Authorization:", StringComparison.OrdinalIgnoreCase));
    }
}

using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using VPNRouter.Core.Json;
using Serilog;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

public enum DeepVerifyFailurePhase
{
    None = 0,
    Precondition,
    LocalSpawn,
    SocksBind,
    ProxiedHttp,
    Timeout,
    Cancelled,
    UnsupportedByVerifier,
}

internal enum BackgroundProbeOutcome
{
    Skipped = 0,
    Verified,
    Failed,
    Unverified,
}

public sealed record DeepVerifyResult(
    bool Ok,
    int HttpLatencyMs,
    double? BandwidthMbps,
    string? Error,
    DeepVerifyFailurePhase FailurePhase = DeepVerifyFailurePhase.None,
    PhaseOutcome BlockedCanary = PhaseOutcome.Unknown)
{
    public static DeepVerifyResult Failed(string error) => new(false, 0, null, error);

    public static DeepVerifyResult Failed(string error, DeepVerifyFailurePhase phase)
        => new(false, 0, null, error, phase);
}

public sealed class VlessDeepVerifier
{
    private readonly ILogger _logger;
    private readonly string _singBoxPath;
    private readonly IProcessRunner _runner;
    private SingBoxRuntimePolicy? _policy;

    private SingBoxRuntimePolicy? EffectivePolicy => SingBoxRuntimePolicy.Capture(ref _policy);

    private static readonly TimeSpan SingBoxWarmup = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan OverallTimeout = DeepVerifyConstants.OverallTimeout;
    private static readonly TimeSpan HttpTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan BackgroundChildExitWait = TimeSpan.FromMilliseconds(250);

    private static readonly TimeSpan WarmupPerConcurrencySlack = TimeSpan.FromMilliseconds(300);

    public int MaxConcurrency { get; set; } = 5;

    internal TimeSpan EffectiveSocksBindWait =>
        SingBoxWarmup + WarmupPerConcurrencySlack * Math.Max(0, MaxConcurrency - 1);

    internal static IProcessRunner Runner { get; set; } = new ProcessRunner();

    public VlessDeepVerifier(ILogger logger, IProcessRunner? runner = null)
    {
        _logger = logger;
        _policy = SingBoxRuntimePolicy.Current;
        _singBoxPath = _policy?.SelectedExecutablePath ?? AppPaths.SingBoxExePath;
        _runner = runner ?? Runner;
    }

    internal VlessDeepVerifier(ILogger logger, string singBoxPath, IProcessRunner? runner = null)
    {
        _logger = logger;
        _policy = SingBoxRuntimePolicy.Current;
        _singBoxPath = _policy?.SelectedExecutablePath ?? singBoxPath;
        _runner = runner ?? Runner;
    }

    public bool IsAvailable => EffectivePolicy?.IsAvailable ??
        (AppPaths.IsPackageRuntimeAllowed(_singBoxPath) && File.Exists(_singBoxPath));

    public async Task VerifyBatchAsync(
        IReadOnlyList<VlessServerEntry> servers,
        Action<VlessServerEntry, DeepVerifyResult> onOneDone,
        bool measureBandwidth,
        IProgress<(int done, int total)>? progress = null,
        CancellationToken ct = default)
    {
        var policy = EffectivePolicy;
        using var policyScope = SingBoxRuntimePolicy.EnterScope(policy);
        if (policy != null)
        {
            if (!policy.IsAvailable)
            {
                _logger.Warning("[VlessDeepVerifier] sing-box binary unavailable under runtime policy");
                foreach (var s in servers)
                    onOneDone(s, DeepVerifyResult.Failed("sing-box runtime is unavailable or untrusted", DeepVerifyFailurePhase.LocalSpawn));
                return;
            }
        }
        else if (!IsAvailable)
        {
            _logger.Warning("[VlessDeepVerifier] sing-box not found at {Path}", _singBoxPath);
            foreach (var s in servers)
                onOneDone(s, DeepVerifyResult.Failed("sing-box binary missing", DeepVerifyFailurePhase.LocalSpawn));
            return;
        }

        using var sem = new SemaphoreSlim(MaxConcurrency);
        var total = servers.Count;
        var done = 0;

        var tasks = servers.Select(async entry =>
        {
            await sem.WaitAsync(ct);
            try
            {
                var result = await VerifyAsync(entry, measureBandwidth, ct);
                onOneDone(entry, result);
            }
            catch (OperationCanceledException)
            {
                onOneDone(entry, DeepVerifyResult.Failed("cancelled", DeepVerifyFailurePhase.Cancelled));
                throw;
            }
            catch (Exception ex)
            {
                onOneDone(entry, DeepVerifyResult.Failed(ex.GetType().Name));
            }
            finally
            {
                sem.Release();
                var n = Interlocked.Increment(ref done);
                progress?.Report((n, total));
            }
        });

        await Task.WhenAll(tasks);
    }

    public Task<DeepVerifyResult> VerifyAsync(
        VlessServerEntry entry,
        bool measureBandwidth,
        CancellationToken ct = default) => VerifyAsync(entry, measureBandwidth, null, null, forSelection: false, ct);

    internal Task<DeepVerifyResult> VerifyForSelectionAsync(VlessServerEntry entry, string? localDns,
        string? outboundInterface, CancellationToken ct) =>
        VerifyAsync(entry, measureBandwidth: false, localDns, outboundInterface, forSelection: true, ct);

    internal async Task<BackgroundProbeOutcome> VerifyForBackgroundProbeAsync(
        VlessServerEntry entry,
        string? localDns,
        string outboundInterface,
        TimeSpan overallTimeout,
        TimeSpan httpTimeout,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (entry is null || string.IsNullOrWhiteSpace(outboundInterface) ||
            overallTimeout <= TimeSpan.Zero || httpTimeout <= TimeSpan.Zero)
            return BackgroundProbeOutcome.Skipped;

        // Defense in depth: background probes only verify direct VLESS REALITY IPv4 profiles
        // with no relay/detour, no paired IPv6 alternate, and no placeholder credentials.
        if (entry.DirectIpv6 != null || !string.IsNullOrEmpty(entry.DetourVia) || entry.PairHop != null ||
            entry.IsTurnRelay || entry.IsRetiredDnsTunnel() || entry.RequiresSingleOutbound() ||
            PlaceholderDefense.Inspect(entry) != null ||
            !string.Equals((entry.Protocol ?? string.Empty).Trim(), "vless", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals((entry.Security ?? string.Empty).Trim(), "reality", StringComparison.OrdinalIgnoreCase))
            return BackgroundProbeOutcome.Skipped;

        var policy = EffectivePolicy;
        using var policyScope = SingBoxRuntimePolicy.EnterScope(policy);
        if (policy != null)
        {
            try { policy.Authorize(SingBoxRuntimeOperation.Verify); }
            catch (SingBoxRuntimePolicyException) { return BackgroundProbeOutcome.Skipped; }
        }
        else if (!IsAvailable)
        {
            return BackgroundProbeOutcome.Skipped;
        }

        using var probeScope = DeepVerifyProbe.BeginProbeScope();
        string? tmpConfigPath = null;
        IProcessHandle? handle = null;

        using var overallCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        overallCts.CancelAfter(overallTimeout);

        try
        {
            var proxy = new VerificationProxy(NetPortUtil.FindFreePort());
            var configJson = BuildSingleOutboundConfig(
                entry, proxy, localDns: localDns, udpPort: null,
                outboundInterface: outboundInterface, detectInterface: false);
            tmpConfigPath = Path.Combine(Path.GetTempPath(), $"sb-hp-{Guid.NewGuid():N}.json");
            await using (var writer = new StreamWriter(AppPaths.CreatePrivateFile(tmpConfigPath, FileMode.CreateNew)))
                await writer.WriteAsync(configJson.AsMemory(), overallCts.Token).ConfigureAwait(false);
            overallCts.Token.ThrowIfCancellationRequested();

            var request = new ProcessRequest(
                ExecutablePath: policy?.SelectedExecutablePath ?? AppPaths.VerifySingBoxExecutable(_singBoxPath),
                Arguments: new[] { "run", "-c", tmpConfigPath },
                CaptureStdout: true,
                CaptureStderr: true,
                EnvironmentOverrides: SingBoxManager.BuildGoMemLimitOverride(SingBoxManager.DeepVerifyGoMemLimit));
            try
            {
                handle = _runner.Start(request, child =>
                {
                    child.OutputLine += (_, line) => proxy.ObserveChildOutput(line);
                    child.ErrorLine += (_, line) => proxy.ObserveChildOutput(line);
                    child.Exited += OnVerifierExit;
                });
            }
            catch (Exception)
            {
                return BackgroundProbeOutcome.Skipped;
            }

            var bindBudget = TimeSpan.FromMilliseconds(Math.Min(2500, Math.Max(500, overallTimeout.TotalMilliseconds / 3)));
            if (handle.HasExited || !await proxy.WaitUntilBoundAsync(bindBudget, overallCts.Token).ConfigureAwait(false))
                return BackgroundProbeOutcome.Skipped;
            TryDeleteTempFile(tmpConfigPath);

            var noContentTask = DeepVerifyProbe.ProbeViaProxyAsync(
                proxy, httpTimeout, overallCts.Token,
                $"{DeepVerifyConstants.NoContentProbeUrl}?probe={Guid.NewGuid():N}",
                expectNoContent: true);
            var traceTask = DeepVerifyProbe.ProbeViaProxyAsync(
                proxy, httpTimeout, overallCts.Token,
                $"{DeepVerifyConstants.ProbeUrl}?probe={Guid.NewGuid():N}",
                expectNoContent: false);
            await Task.WhenAll(noContentTask, traceTask).ConfigureAwait(false);

            ct.ThrowIfCancellationRequested();
            if (handle.HasExited)
                return BackgroundProbeOutcome.Skipped;

            return ClassifyBackgroundHttpsChecks(
                await noContentTask.ConfigureAwait(false),
                await traceTask.ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            // The total budget includes local setup and cannot prove a network timeout.
            return BackgroundProbeOutcome.Skipped;
        }
        catch (Exception)
        {
            return BackgroundProbeOutcome.Skipped;
        }
        finally
        {
            TryDeleteTempFile(tmpConfigPath);

            if (handle != null)
            {
                try { handle.Exited -= OnVerifierExit; } catch { }
                await WaitForOwnedChildExitAsync(handle).ConfigureAwait(false);
                try { handle.DisposeAfterExit(); } catch { }
                TryDeleteTempFile(tmpConfigPath);
            }
        }

        void OnVerifierExit(object? sender, int exitCode)
        {
            try { overallCts.Cancel(); } catch (ObjectDisposedException) { }
        }
    }

    private static async Task WaitForOwnedChildExitAsync(IProcessHandle handle)
    {
        if (TryQueryHasExited(handle) == true)
            return;

        try { handle.SuppressExitedEvent(); } catch { }

        while (true)
        {
            if (TryQueryHasExited(handle) == true)
                return;

            try { handle.Kill(entireProcessTree: true); } catch { }

            if (TryQueryHasExited(handle) == true)
                return;

            var timedOut = false;
            try
            {
                using var exitCts = new CancellationTokenSource(BackgroundChildExitWait);
                try
                {
                    await handle.WaitForExitAsync(exitCts.Token).ConfigureAwait(false);
                    return;
                }
                catch (OperationCanceledException) when (exitCts.IsCancellationRequested)
                {
                    timedOut = true;
                }
            }
            catch
            {
            }

            if (!timedOut)
                await Task.Delay(BackgroundChildExitWait).ConfigureAwait(false);
        }
    }

    private static bool? TryQueryHasExited(IProcessHandle handle)
    {
        try { return handle.QueryHasExited(); }
        catch { return null; }
    }

    private static void TryDeleteTempFile(string? path)
    {
        if (path == null) return;
        try { File.Delete(path); } catch { }
    }

    internal static BackgroundProbeOutcome ClassifyBackgroundHttpsChecks(
        (bool ok, int latencyMs, string? err) noContent,
        (bool ok, int latencyMs, string? err) trace)
    {
        if (string.Equals(trace.err, "proxy reflects host public ip", StringComparison.Ordinal))
            return BackgroundProbeOutcome.Skipped;

        if (noContent.ok && trace.ok)
            return BackgroundProbeOutcome.Verified;

        if (noContent.ok || trace.ok)
            return BackgroundProbeOutcome.Unverified;

        // A 5xx response or an unspecified local HTTP error cannot establish a route outage.
        return noContent.err == "http timeout" && trace.err == "http timeout"
            ? BackgroundProbeOutcome.Failed
            : BackgroundProbeOutcome.Unverified;
    }

    private async Task<DeepVerifyResult> VerifyAsync(VlessServerEntry entry, bool measureBandwidth,
        string? localDns, string? outboundInterface, bool forSelection, CancellationToken ct)
    {
        var protocol = (entry.Protocol ?? "vless").Trim().ToLowerInvariant();
        ct.ThrowIfCancellationRequested();
        if (DualStackRoutes.Alternate(entry) is { } alternate)
        {
            using var first = CancellationTokenSource.CreateLinkedTokenSource(ct);
            first.CancelAfter(TimeSpan.FromMilliseconds(1600));
            try
            {
                var result = await VerifyAsync(alternate, measureBandwidth, localDns, outboundInterface,
                    forSelection, first.Token).ConfigureAwait(false);
                if (result.Ok && !first.IsCancellationRequested) return result;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            ct.ThrowIfCancellationRequested();
        }
        if (!string.IsNullOrEmpty(entry.DetourVia) && entry.PairHop == null)
            return DeepVerifyResult.Failed(DeepVerifyConstants.DetourNote, DeepVerifyFailurePhase.UnsupportedByVerifier);

        var placeholderField = PlaceholderDefense.Inspect(entry);
        if (placeholderField != null)
        {
            _logger.Warning(
                "[VlessDeepVerifier] Placeholder credential detected ({Field})", placeholderField);
            return DeepVerifyResult.Failed($"placeholder credential: {placeholderField}",
                DeepVerifyFailurePhase.Precondition);
        }

        var isAwg = protocol is "amneziawg" or "awg";
        var isXhttp = "xhttp".Equals(entry.Transport?.Type, StringComparison.OrdinalIgnoreCase);
        if (isAwg && !SingBoxFeatures.AwgAvailable)
        {
            _logger.Information("[VlessDeepVerifier] AWG deep verify unsupported (core lacks with_awg)");
            return DeepVerifyResult.Failed("deep verify: AmneziaWG needs the lx core (with_awg)",
                DeepVerifyFailurePhase.UnsupportedByVerifier);
        }
        if (isXhttp && !SingBoxFeatures.XhttpAvailable)
        {
            _logger.Information("[VlessDeepVerifier] xhttp deep verify unsupported (core lacks with_xhttp)");
            return DeepVerifyResult.Failed("deep verify: xhttp needs the lx core (with_xhttp)",
                DeepVerifyFailurePhase.UnsupportedByVerifier);
        }

        if (entry.IsNativeTransport && !ConfigGenerator.IsServerRuntimeAvailable(entry))
            return DeepVerifyResult.Failed("deep verify: this profile requires a compatible sing-box core",
                DeepVerifyFailurePhase.UnsupportedByVerifier);

        if (entry.IsRetiredDnsTunnel())
            return DeepVerifyResult.Failed(Localization.Strings.RetiredDnsTunnelSelection,
                DeepVerifyFailurePhase.UnsupportedByVerifier);

        if (entry.IsTurnRelay)
        {
            _logger.Information("[VlessDeepVerifier] TurnRelay hop deep verify skipped (chain entry only)");
            return DeepVerifyResult.Failed("deep verify: turnrelay is a chain entry; verify its VLESS target",
                DeepVerifyFailurePhase.UnsupportedByVerifier);
        }

        var policy = EffectivePolicy;
        using var policyScope = SingBoxRuntimePolicy.EnterScope(policy);
        if (policy != null)
        {
            try
            {
                policy.Authorize(SingBoxRuntimeOperation.Verify);
            }
            catch (SingBoxRuntimePolicyException)
            {
                return DeepVerifyResult.Failed("sing-box runtime is unavailable or untrusted", DeepVerifyFailurePhase.LocalSpawn);
            }
        }
        else if (!IsAvailable)
        {
            _logger.Warning("[VlessDeepVerifier] sing-box binary missing");
            return DeepVerifyResult.Failed("sing-box binary missing", DeepVerifyFailurePhase.LocalSpawn);
        }

        if ("naive".Equals(entry.Protocol, StringComparison.OrdinalIgnoreCase))
        {
            if (!ServerUriParser.NaiveRuntimeAvailable)
            {
                _logger.Warning("[VlessDeepVerifier] NaiveProxy unavailable in this runtime");
                return DeepVerifyResult.Failed("NaiveProxy requires a compatible core with Cronet",
                    DeepVerifyFailurePhase.UnsupportedByVerifier);
            }
            if (policy == null)
                SingBoxManager.TryColocateCronet(_singBoxPath, AppContext.BaseDirectory, _logger);
        }

        using var probeScope = DeepVerifyProbe.BeginProbeScope();

        string? tmpConfigPath = null;
        IProcessHandle? handle = null;

        using var overallCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        overallCts.CancelAfter(OverallTimeout);

        try
        {
            var proxy = new VerificationProxy(NetPortUtil.FindFreePort());
            int? udpPort = forSelection && ProtocolGroups.Of(entry) == ProtocolGroup.GamesVoice
                ? NetPortUtil.FindFreeUdpPort() : null;
            var configJson = BuildSingleOutboundConfig(entry, proxy, localDns: localDns, udpPort: udpPort,
                outboundInterface: outboundInterface, detectInterface: forSelection);
            tmpConfigPath = Path.Combine(Path.GetTempPath(), $"sb-dv-{Guid.NewGuid():N}.json");
            await using (var writer = new StreamWriter(AppPaths.CreatePrivateFile(tmpConfigPath, FileMode.CreateNew)))
                await writer.WriteAsync(configJson.AsMemory(), overallCts.Token);

            var request = new ProcessRequest(
                ExecutablePath: policy?.SelectedExecutablePath ?? AppPaths.VerifySingBoxExecutable(_singBoxPath),
                Arguments: new[] { "run", "-c", tmpConfigPath },
                CaptureStdout: true,
                CaptureStderr: true,
                EnvironmentOverrides: SingBoxManager.BuildGoMemLimitOverride(SingBoxManager.DeepVerifyGoMemLimit));
            try
            {
                handle = _runner.Start(request, child =>
                {
                    child.OutputLine += (_, line) => proxy.ObserveChildOutput(line);
                    child.ErrorLine += (_, line) => proxy.ObserveChildOutput(line);
                    child.Exited += OnVerifierExit;
                });
            }
            catch (Exception ex)
            {
                _logger.Warning("[VlessDeepVerifier] Engine start failed ({Type})", ex.GetType().Name);
                return DeepVerifyResult.Failed("sing-box spawn failed", DeepVerifyFailurePhase.LocalSpawn);
            }

            if (handle.HasExited || !await proxy.WaitUntilBoundAsync(EffectiveSocksBindWait, overallCts.Token))
                return DeepVerifyResult.Failed(proxy.StartupError, DeepVerifyFailurePhase.SocksBind);

            var (httpOk, httpLatencyMs, httpErr) = forSelection
                ? await DeepVerifyProbe.ProbeForSelectionAsync(proxy, HttpTimeout, overallCts.Token, udpPort)
                : await DeepVerifyProbe.ProbeViaProxyAsync(proxy, HttpTimeout, overallCts.Token);
            if (!httpOk)
            {
                _logger.Information("[VlessDeepVerifier] HTTP probe failed");
                return DeepVerifyResult.Failed(httpErr ?? "http failed", DeepVerifyFailurePhase.ProxiedHttp);
            }

            var canary = forSelection ? PhaseOutcome.Unknown : await ProbeCanariesViaProxyAsync(proxy, overallCts.Token);

            double? mbps = null;
            if (measureBandwidth)
            {
                try
                {
                    var (bwOk, measuredMbps, _) = await DeepVerifyProbe.MeasureBandwidthViaProxyAsync(proxy, overallCts.Token);
                    if (bwOk) mbps = measuredMbps;
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested && !handle.HasExited)
                {
                    _logger.Debug("[VlessDeepVerifier] bandwidth probe hit the overall budget — reporting unmeasured");
                }
            }

            ct.ThrowIfCancellationRequested();
            if (handle.HasExited)
                return DeepVerifyResult.Failed("verification engine stopped", DeepVerifyFailurePhase.LocalSpawn);
            _logger.Information("[VlessDeepVerifier] Verified in {LatencyMs} ms", httpLatencyMs);
            return new DeepVerifyResult(true, httpLatencyMs, mbps, null, BlockedCanary: canary);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) when (handle?.HasExited == true)
        {
            return DeepVerifyResult.Failed("verification engine stopped", DeepVerifyFailurePhase.LocalSpawn);
        }
        catch (OperationCanceledException)
        {
            return DeepVerifyResult.Failed("timeout", DeepVerifyFailurePhase.Timeout);
        }
        catch (Exception ex)
        {
            _logger.Warning("[VlessDeepVerifier] Verification failed ({Type})", ex.GetType().Name);
            return DeepVerifyResult.Failed(ex.GetType().Name);
        }
        finally
        {
            try
            {
                if (handle != null)
                {
                    handle.Exited -= OnVerifierExit;
                    if (!handle.HasExited)
                    {
                        handle.SuppressExitedEvent();
                        handle.Kill(entireProcessTree: true);
                    }
                    handle.Dispose();
                }
            }
            catch { }

            if (tmpConfigPath != null)
            {
                try { File.Delete(tmpConfigPath); } catch { }
            }
        }

        void OnVerifierExit(object? sender, int exitCode)
        {
            try { overallCts.Cancel(); } catch (ObjectDisposedException) { }
        }
    }

    internal static string BuildSingleOutboundConfig(VlessServerEntry s, VerificationProxy proxy,
        bool embedded = false, string? localDns = null, int? udpPort = null, string? outboundInterface = null,
        bool detectInterface = false, string? androidDpiMode = null)
    {
        if (embedded && udpPort != null)
            throw new InvalidOperationException("Embedded verification requires an authenticated datagram tunnel.");
        if (s.IsTurnRelay || !string.IsNullOrEmpty(s.DetourVia) && s.PairHop == null)
            throw new InvalidOperationException(DeepVerifyConstants.DetourNote);
        var protocol = (s.Protocol ?? "vless").Trim().ToLowerInvariant();
        var dnsTag = protocol == "vmess" ? "local-dns" : "dns-google";
        JsonObject? outbound = null;
        JsonNode? awgEndpoint = null;

        var outboundsArray = new JsonArray();
        if (!string.IsNullOrEmpty(s.DetourVia))
        {
            foreach (var item in ConfigGenerator.VerificationChain(s))
                outboundsArray.Add(JsonSerializer.SerializeToNode(item, AppJsonContext.Default.SingBoxOutbound));
        }
        else if (protocol == "dnstt")
        {
            foreach (var item in ConfigGenerator.BuildDnsttProxyPair(s))
                outboundsArray.Add(JsonSerializer.SerializeToNode(item, AppJsonContext.Default.SingBoxOutbound));
        }
        else if (protocol is "trusttunnel" or "mieru")
        {
            outboundsArray.Add(JsonSerializer.SerializeToNode(
                ConfigGenerator.BuildVlessOutbound(s, "proxy"), AppJsonContext.Default.SingBoxOutbound));
        }
        else if (protocol is "amneziawg" or "awg" or "awg3" or "amneziawg3")
        {
            awgEndpoint = System.Text.Json.JsonSerializer.SerializeToNode(
                ConfigGenerator.BuildAmneziaWgEndpoint(s, "proxy"));
        }
        else
        {
            outbound = protocol switch
            {
                "hysteria2" or "hy2"  => BuildHysteria2Outbound(s),
                "tuic"                => BuildTuicOutbound(s),
                "shadowsocks" or "ss" => BuildShadowsocksOutbound(s),
                "naive"               => BuildNaiveOutbound(s),
                "vmess"               => BuildVmessOutbound(s),
                _                     => BuildVlessOutbound(s),
            };
        }

        if (outbound != null)
        {
            outboundsArray.Add((JsonNode?)outbound);
        }
        outboundsArray.Add((JsonNode?)new JsonObject { ["type"] = "direct", ["tag"] = "dns-direct-out", ["udp_fragment"] = true });

        var resolver = ConfigGenerator.BuildLocalDnsServer(localDns, out var bootstrap, dnsTag);
        if (resolver.Detour != null) resolver.Detour = "dns-direct-out";
        var dnsServers = new JsonArray(JsonSerializer.SerializeToNode(resolver, AppJsonContext.Default.DnsServer));
        if (bootstrap != null)
            dnsServers.Add(JsonSerializer.SerializeToNode(bootstrap, AppJsonContext.Default.DnsServer));

        var inbounds = new JsonArray(proxy.CreateInbound());
        if (udpPort is int listenPort)
        {
            inbounds.Add(new JsonObject
            {
                ["type"] = "direct", ["tag"] = "verify-udp", ["listen"] = "127.0.0.1",
                ["listen_port"] = listenPort, ["network"] = "udp",
                ["override_address"] = DeepVerifyConstants.StunHost, ["override_port"] = DeepVerifyConstants.StunPort,
            });
        }

        var root = new JsonObject
        {
            ["log"] = new JsonObject { ["level"] = embedded ? "error" : "info" },
            ["dns"] = new JsonObject
            {
                ["servers"] = dnsServers,
                ["final"] = dnsTag,
            },
            ["inbounds"] = inbounds,
            ["outbounds"] = outboundsArray,
            ["route"] = new JsonObject
            {
                ["final"] = "proxy",
                ["default_domain_resolver"] = new JsonObject { ["server"] = dnsTag },
                ["rules"] = new JsonArray
                {
                    (JsonNode?)new JsonObject { ["action"] = "sniff" },
                    (JsonNode?)new JsonObject { ["protocol"] = "dns", ["action"] = "hijack-dns" },
                },
            },
        };

        if (outboundInterface != null)
            root["route"]!["default_interface"] = outboundInterface;
        else if (detectInterface)
            root["route"]!["auto_detect_interface"] = true;

        if (awgEndpoint != null)
        {
            root["endpoints"] = new JsonArray { awgEndpoint };
        }

        return AndroidDpiBypassInjector.Inject(root.ToJsonString(), androidDpiMode ?? "off");
    }

    private async Task<PhaseOutcome> ProbeCanariesViaProxyAsync(VerificationProxy proxy, CancellationToken ct)
    {
        try
        {
            var targets = CanaryTargets.Load();
            var now = DateTimeOffset.UtcNow;
            var probes = targets.Select(async t =>
            {
                var stale = CanaryPolicy.IsStale(t, now, CanaryTargets.ReviewTtl);
                var passed = await ProbeCanaryAsync(proxy, t.Url, ct);
                return (passed, stale);
            });

            var agg = CanaryPolicy.Evaluate(controlPassed: true, await Task.WhenAll(probes));
            if (agg.BlockedTargetCanary == PhaseOutcome.Fail)
                _logger.Information("[VlessDeepVerifier] Canary check failed");
            return agg.BlockedTargetCanary;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.Debug("[VlessDeepVerifier] Canary stage failed ({Type})", ex.GetType().Name);
            return PhaseOutcome.Unknown;
        }
    }

    internal static async Task<bool> ProbeCanaryAsync(VerificationProxy proxy, string url, CancellationToken ct)
    {
        var timeout = TimeSpan.FromSeconds(4);
        using var http = new HttpClient(proxy.CreateHttpHandler(timeout)) { Timeout = timeout };
        try
        {
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            return (int)response.StatusCode < 500 && response.StatusCode != HttpStatusCode.ProxyAuthenticationRequired;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return false; }
    }

    internal static JsonObject BuildVmessOutbound(VlessServerEntry server) =>
        JsonSerializer.SerializeToNode(ConfigGenerator.BuildVmessOutbound(server, "proxy"),
            AppJsonContext.Default.SingBoxOutbound)!.AsObject();

    internal static JsonObject BuildVlessOutbound(VlessServerEntry entry)
    {
        var outbound = ConfigGenerator.BuildVlessOutboundCore(entry, "proxy");
        outbound.DomainResolver = null;
        return JsonSerializer.SerializeToNode(outbound, AppJsonContext.Default.SingBoxOutbound)!.AsObject();
    }

    internal static JsonObject BuildHysteria2Outbound(VlessServerEntry s)
    {
        var outbound = ConfigGenerator.BuildHysteria2Outbound(s, "proxy");
        outbound.DomainResolver = null;
        return JsonSerializer.SerializeToNode(outbound, AppJsonContext.Default.SingBoxOutbound)!.AsObject();
    }

    internal static JsonObject BuildTuicOutbound(VlessServerEntry s)
    {
        var outbound = ConfigGenerator.BuildTuicOutbound(s, "proxy");
        outbound.DomainResolver = null;
        return JsonSerializer.SerializeToNode(outbound, AppJsonContext.Default.SingBoxOutbound)!.AsObject();
    }

    internal static JsonObject BuildShadowsocksOutbound(VlessServerEntry s)
    {
        var outbound = ConfigGenerator.BuildShadowsocksOutbound(s, "proxy");
        outbound.DomainResolver = null;
        return JsonSerializer.SerializeToNode(outbound, AppJsonContext.Default.SingBoxOutbound)!.AsObject();
    }

    internal static JsonObject BuildNaiveOutbound(VlessServerEntry s)
    {
        var outbound = new JsonObject
        {
            ["type"] = "naive",
            ["tag"] = "proxy",
            ["server"] = s.Server,
            ["server_port"] = s.Port,
            ["username"] = s.Username ?? string.Empty,
            ["password"] = s.Password ?? string.Empty,
            ["tls"] = new JsonObject
            {
                ["enabled"] = true,
                ["server_name"] = string.IsNullOrEmpty(s.Tls?.ServerName) ? s.Server : s.Tls!.ServerName,
            },
        };
        if (s.NaiveQuic) outbound["quic"] = true;
        return outbound;
    }
}

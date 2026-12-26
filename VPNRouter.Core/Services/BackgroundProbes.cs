#if !PLATFORM_ANDROID
using System.Buffers;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;
using Serilog;

namespace VPNRouter.Core.Services;

internal sealed record BackgroundProbeEnvironment(
    bool CanProbe,
    NicSnapshot? Uplink,
    long NetworkGeneration,
    string? LocalDns,
    IReadOnlyList<BackgroundProbeTarget> Candidates,
    long SettingsRevision = 0);

// Opt-in desktop "Help the project" background verifier.
// Runs bounded, sequential HTTPS probes over direct VLESS REALITY IPv4 profiles from
// official owner subscriptions while the app is open, strictly bound to a verified
// single physical IPv4 interface, and reports 5-field results directly to ninitux.com.
internal sealed class BackgroundProbes : IDisposable
{
    internal const string Endpoint = "https://ninitux.com/api/v1/vpnrouter/probes";
    internal const string ControlUrl = DeepVerifyConstants.NoContentProbeUrl;
    internal const int DefaultMaxNodesPerRound = 3;

    internal static readonly TimeSpan DefaultInitialDelay = TimeSpan.FromSeconds(15);
    internal static readonly TimeSpan DefaultRoundInterval = TimeSpan.FromMinutes(15);
    internal static readonly TimeSpan DefaultRoundBudget = TimeSpan.FromSeconds(45);
    internal static readonly TimeSpan DefaultControlTimeout = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan DefaultCandidateTimeout = TimeSpan.FromSeconds(10);
    internal static readonly TimeSpan DefaultCandidateHttpTimeout = TimeSpan.FromSeconds(6);
    internal static readonly TimeSpan DefaultPostTimeout = TimeSpan.FromSeconds(8);
    internal static readonly TimeSpan DefaultDrainTimeout = TimeSpan.FromSeconds(3);

    private static readonly Uri EndpointUri = new(Endpoint, UriKind.Absolute);

    private readonly object _consentGate = new();
    private readonly object _gate = new();
    private readonly Func<bool, bool> _writeConsent;
    private readonly Func<BackgroundProbeEnvironment?> _readEnvironment;
    private readonly Func<bool>? _stillAllowed;
    private readonly Func<Guid?>? _readGrant;
    private readonly Func<NicSnapshot, CancellationToken, Task<bool>> _checkControl;
    private readonly Func<BackgroundProbeTarget, NicSnapshot, string?, CancellationToken, Task<BackgroundProbeOutcome>> _probeTarget;
    private readonly Func<NicSnapshot, byte[], CancellationToken, Task<bool>> _postReport;
    private readonly bool _platformSupported;
    private readonly bool _autoStartLoop;
    private readonly TimeSpan _initialDelay;
    private readonly TimeSpan _roundInterval;
    private readonly TimeSpan _roundBudget;
    private readonly TimeSpan _controlTimeout;
    private readonly TimeSpan _candidateTimeout;
    private readonly TimeSpan _candidateHttpTimeout;
    private readonly TimeSpan _postTimeout;
    private readonly TimeSpan _drainTimeout;
    private readonly int _maxNodesPerRound;
    private readonly ILogger? _logger;

    private readonly HashSet<CancellationTokenSource> _activeCts = new();
    private readonly HashSet<Task> _activeWork = new();

    private bool _enabled;
    private bool _suspended;
    private bool _shutdownCommitted;
    private bool _disposed;
    private bool _roundRunning;
    private long _consentGeneration;
    private int _roundRobinCursor;
    private CancellationTokenSource? _activeSessionCts;

    internal BackgroundProbes(
        Func<bool> readConsent,
        Func<bool, bool> writeConsent,
        Func<BackgroundProbeEnvironment?> readEnvironment,
        Func<bool>? stillAllowed = null,
        Func<NicSnapshot, CancellationToken, Task<bool>>? checkControl = null,
        Func<BackgroundProbeTarget, NicSnapshot, string?, CancellationToken, Task<BackgroundProbeOutcome>>? probeTarget = null,
        Func<NicSnapshot, byte[], CancellationToken, Task<bool>>? postReport = null,
        bool? platformSupported = null,
        bool autoStartLoop = true,
        bool deferInitialStart = false,
        TimeSpan? initialDelay = null,
        TimeSpan? roundInterval = null,
        TimeSpan? roundBudget = null,
        TimeSpan? controlTimeout = null,
        TimeSpan? candidateTimeout = null,
        TimeSpan? candidateHttpTimeout = null,
        TimeSpan? postTimeout = null,
        int maxNodesPerRound = DefaultMaxNodesPerRound,
        ILogger? logger = null,
        TimeSpan? drainTimeout = null,
        Func<Guid?>? readGrant = null)
    {
        ArgumentNullException.ThrowIfNull(readConsent);
        _writeConsent = writeConsent ?? throw new ArgumentNullException(nameof(writeConsent));
        _readEnvironment = readEnvironment ?? throw new ArgumentNullException(nameof(readEnvironment));

        _platformSupported = platformSupported ?? OperatingSystem.IsWindows();
        _autoStartLoop = autoStartLoop;
        _initialDelay = initialDelay ?? DefaultInitialDelay;
        _roundInterval = roundInterval ?? DefaultRoundInterval;
        _roundBudget = roundBudget ?? DefaultRoundBudget;
        _controlTimeout = controlTimeout ?? DefaultControlTimeout;
        _candidateTimeout = candidateTimeout ?? DefaultCandidateTimeout;
        _candidateHttpTimeout = candidateHttpTimeout ?? DefaultCandidateHttpTimeout;
        _postTimeout = postTimeout ?? DefaultPostTimeout;
        _drainTimeout = drainTimeout ?? DefaultDrainTimeout;
        _maxNodesPerRound = maxNodesPerRound;
        _logger = logger;

        if (_initialDelay < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(initialDelay));
        if (_roundInterval <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(roundInterval));
        if (_roundBudget <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(roundBudget));
        if (_controlTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(controlTimeout));
        if (_candidateTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(candidateTimeout));
        if (_candidateHttpTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(candidateHttpTimeout));
        if (_postTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(postTimeout));
        if (_drainTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(drainTimeout));
        if (_maxNodesPerRound < 1) throw new ArgumentOutOfRangeException(nameof(maxNodesPerRound));

        _stillAllowed = stillAllowed;
        _readGrant = readGrant;
        _checkControl = checkControl ?? CheckDirectControlDefaultAsync;
        _probeTarget = probeTarget ?? ProbeTargetDefaultAsync;
        _postReport = postReport ?? PostReportDefaultAsync;

        _enabled = _platformSupported && ReadConsentSafe(readConsent);
        _consentGeneration = _enabled ? 1 : 0;

        if (!deferInitialStart) StartIfEnabled();
    }

    internal void StartIfEnabled()
    {
        lock (_gate)
            StartLoopIfEnabledLocked();
    }

    internal bool PlatformSupported => _platformSupported;

    internal bool Enabled
    {
        get
        {
            lock (_gate)
                return !_disposed && _platformSupported && _enabled;
        }
    }

    internal bool SetEnabled(bool enabled)
    {
        lock (_consentGate)
        {
            lock (_gate)
            {
                if (_disposed) return false;
            }

            if (!enabled)
            {
                Revoke();
                return TryWriteConsent(false);
            }

            if (!_platformSupported)
                return false;

            if (!TryWriteConsent(true))
            {
                Revoke();
                return false;
            }

            bool disposed = false;
            lock (_gate)
            {
                if (_disposed)
                {
                    disposed = true;
                }
                else if (!_enabled)
                {
                    _consentGeneration++;
                    _enabled = true;
                    StartLoopIfEnabledLocked();
                }
            }

            if (disposed)
            {
                Revoke();
                TryWriteConsent(false);
                return false;
            }

            return true;
        }
    }

    internal Task WaitForLoopAsync()
    {
        Task[] active;
        lock (_gate)
            active = _activeWork.ToArray();
        return active.Length switch
        {
            0 => Task.CompletedTask,
            1 => active[0],
            _ => Task.WhenAll(active),
        };
    }

    internal Task RunSingleRoundAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_disposed || _suspended || !_platformSupported || !_enabled || ct.IsCancellationRequested)
                return Task.CompletedTask;
            var generation = _consentGeneration;
            return StartTrackedWorkLocked(() => RunRoundCoreAsync(generation, ct));
        }
    }

    internal Action<bool> SuspendForRestart() => SuspendForShutdown(quitting: false);

    internal Action<bool> SuspendForQuit() => SuspendForShutdown(quitting: true);

    private Action<bool> SuspendForShutdown(bool quitting)
    {
        var pendingMessage = quitting ? Localization.Strings.HelpProjectQuitPending : Localization.Strings.ZapretRestartPending;
        CancellationTokenSource[] toCancel;
        Task[] toWait;
        lock (_gate)
        {
            // The updater may request normal desktop shutdown after a successful drain.
            if (quitting && _shutdownCommitted) return static _ => { };
            if (_disposed || _suspended)
                throw new InvalidOperationException(pendingMessage);

            _suspended = true;
            _consentGeneration++;
            _activeSessionCts = null;
            toCancel = _activeCts.ToArray();
            toWait = _activeWork.ToArray();
        }

        CancelAll(toCancel);

        if (!WaitAllBounded(toWait, _drainTimeout))
        {
            FinishShutdown(committed: false);
            throw new InvalidOperationException(pendingMessage);
        }

        var completed = 0;
        return committed =>
        {
            if (Interlocked.Exchange(ref completed, 1) != 0) return;
            FinishShutdown(committed);
        };
    }

    public void Dispose()
    {
        CancellationTokenSource[] toCancel;
        Task[] toWait;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _enabled = false;
            _consentGeneration++;
            _activeSessionCts = null;
            toCancel = _activeCts.ToArray();
            toWait = _activeWork.ToArray();
        }
        CancelAll(toCancel);
        if (!WaitAllBounded(toWait, _drainTimeout))
            _logger?.Debug("[HelpProject] Timed out waiting for background probes to drain on disposal");
    }

    private void FinishShutdown(bool committed)
    {
        lock (_gate)
        {
            _shutdownCommitted = committed;
            _suspended = committed;
            if (!committed) StartLoopIfEnabledLocked();
        }
    }

    private void Revoke()
    {
        CancellationTokenSource[] toCancel;
        lock (_gate)
        {
            _enabled = false;
            _consentGeneration++;
            _activeSessionCts = null;
            toCancel = _activeCts.ToArray();
        }
        CancelAll(toCancel);
    }

    private void StartLoopIfEnabledLocked()
    {
        if (_disposed || _suspended || !_platformSupported || !_enabled || !_autoStartLoop || _activeSessionCts != null)
            return;
        var generation = _consentGeneration;
        var cts = new CancellationTokenSource();
        _activeSessionCts = cts;
        _activeCts.Add(cts);
        StartTrackedWorkLocked(() => LoopAsync(generation, cts));
    }

    private Task StartTrackedWorkLocked(Func<Task> body)
    {
        // The caller holds _gate until registration, so even a synchronously
        // completed body removes itself only after it has been added.
        Task? tracked = null;
        tracked = Task.Run(async () =>
        {
            try
            {
                await body().ConfigureAwait(false);
            }
            finally
            {
                lock (_gate)
                {
                    if (tracked != null)
                        _activeWork.Remove(tracked);
                }
            }
        });
        _activeWork.Add(tracked);
        return tracked;
    }

    private async Task LoopAsync(long generation, CancellationTokenSource cts)
    {
        var token = cts.Token;
        try
        {
            if (_initialDelay > TimeSpan.Zero)
                await Task.Delay(_initialDelay, token).ConfigureAwait(false);

            while (IsGenerationActive(generation, token))
            {
                await RunRoundCoreAsync(generation, token).ConfigureAwait(false);
                if (!IsGenerationActive(generation, token)) break;
                await Task.Delay(_roundInterval, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on disable, suspension, or disposal.
        }
        catch (Exception ex)
        {
            _logger?.Debug("[HelpProject] Background probe loop stopped ({Type})", ex.GetType().Name);
        }
        finally
        {
            lock (_gate)
            {
                _activeCts.Remove(cts);
                if (ReferenceEquals(_activeSessionCts, cts))
                    _activeSessionCts = null;
            }
            try { cts.Dispose(); } catch { }
        }
    }

    private async Task RunRoundCoreAsync(long generation, CancellationToken ct)
    {
        CancellationTokenSource? roundCts;
        lock (_gate)
        {
            if (_roundRunning || _disposed || _suspended || !_platformSupported || !_enabled ||
                _consentGeneration != generation || ct.IsCancellationRequested)
                return;

            try
            {
                roundCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            _roundRunning = true;
            _activeCts.Add(roundCts);
        }

        try
        {
            if (!StillAllowedSafe() || ConnectionReports.ReadGrantSafe(_readGrant) is not { } grant)
                return;

            var initial = ReadEnvironmentSafe();
            if (initial is not { CanProbe: true, Uplink: { Index: > 0 } uplink, Candidates.Count: > 0 })
                return;

            roundCts.CancelAfter(_roundBudget);
            var roundToken = roundCts.Token;

            if (!IsGenerationActive(generation, roundToken) || !GrantStillActive(grant))
                return;

            if (!await CheckControlSafeAsync(uplink, roundToken).ConfigureAwait(false))
                return;

            if (!IsGenerationActive(generation, roundToken) || !IsSamePhysicalRoute(initial) || !GrantStillActive(grant))
                return;

            var batch = SelectBoundedBatch(initial.Candidates);
            foreach (var target in batch)
            {
                if (!IsGenerationActive(generation, roundToken) || !IsSamePhysicalRoute(initial) || !GrantStillActive(grant))
                    return;

                BackgroundProbeOutcome outcome;
                try
                {
                    using var candidateCts = CancellationTokenSource.CreateLinkedTokenSource(roundToken);
                    candidateCts.CancelAfter(_candidateTimeout);
                    outcome = await _probeTarget(target, uplink, initial.LocalDns, candidateCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested || roundToken.IsCancellationRequested)
                {
                    return;
                }
                catch (OperationCanceledException)
                {
                    // Per-candidate outer deadline hit without explicit outcome -> skip safely.
                    continue;
                }
                catch (Exception)
                {
                    continue;
                }

                if (outcome == BackgroundProbeOutcome.Skipped)
                    continue;

                if (!IsGenerationActive(generation, roundToken) || !IsSamePhysicalRoute(initial) || !GrantStillActive(grant))
                    return;

                ConnectionReportResult result;
                if (outcome == BackgroundProbeOutcome.Verified)
                {
                    result = ConnectionReportResult.Verified;
                }
                else if (outcome == BackgroundProbeOutcome.Unverified)
                {
                    result = ConnectionReportResult.Unverified;
                }
                else
                {
                    // Never report "failed" without re-confirming healthy direct physical
                    // internet and unchanged physical route after the failure.
                    if (!await CheckControlSafeAsync(uplink, roundToken).ConfigureAwait(false))
                        return;
                    if (!IsGenerationActive(generation, roundToken) || !IsSamePhysicalRoute(initial) || !GrantStillActive(grant))
                        return;
                    result = ConnectionReportResult.Failed;
                }

                if (!TryWritePayload(target, result, out var payload))
                    continue;

                try
                {
                    if (!IsGenerationActive(generation, roundToken) || !IsSamePhysicalRoute(initial) || !GrantStillActive(grant))
                        return;

                    using var postCts = CancellationTokenSource.CreateLinkedTokenSource(roundToken);
                    postCts.CancelAfter(_postTimeout);
                    if (!await _postReport(uplink, payload, postCts.Token).ConfigureAwait(false))
                        return;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested || roundToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception)
                {
                    // Best-effort single attempt: drop silently, no retries or queue, stop round.
                    return;
                }
                finally
                {
                    Array.Clear(payload);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelled by disable, disposal, or round budget expiration.
        }
        catch (Exception ex)
        {
            _logger?.Debug("[HelpProject] Round skipped ({Type})", ex.GetType().Name);
        }
        finally
        {
            lock (_gate)
            {
                _activeCts.Remove(roundCts);
                _roundRunning = false;
            }
            try { roundCts.Dispose(); } catch { }
        }
    }

    private IReadOnlyList<BackgroundProbeTarget> SelectBoundedBatch(IReadOnlyList<BackgroundProbeTarget> candidates)
    {
        var count = Math.Min(_maxNodesPerRound, candidates.Count);
        if (count == 0) return Array.Empty<BackgroundProbeTarget>();

        int start;
        lock (_gate)
        {
            start = _roundRobinCursor % candidates.Count;
            _roundRobinCursor = (start + count) % candidates.Count;
        }

        var batch = new List<BackgroundProbeTarget>(count);
        for (int i = 0; i < count; i++)
            batch.Add(candidates[(start + i) % candidates.Count]);
        return batch;
    }

    private bool IsGenerationActive(long generation, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return false;
        lock (_gate)
            return !_disposed && !_suspended && _platformSupported && _enabled && _consentGeneration == generation;
    }

    private bool GrantStillActive(Guid grant) =>
        StillAllowedSafe() && ConnectionReports.ReadGrantSafe(_readGrant) == grant;

    private bool StillAllowedSafe() => _stillAllowed == null || ReadConsentSafe(_stillAllowed);

    private BackgroundProbeEnvironment? ReadEnvironmentSafe()
    {
        try { return _readEnvironment(); }
        catch { return null; }
    }

    private bool IsSamePhysicalRoute(BackgroundProbeEnvironment initial)
    {
        var current = ReadEnvironmentSafe();
        return current is { CanProbe: true, Uplink: { Index: > 0 } currentUplink } &&
               initial.Uplink is { Index: > 0 } initialUplink &&
               currentUplink == initialUplink &&
               current.NetworkGeneration == initial.NetworkGeneration &&
               current.SettingsRevision == initial.SettingsRevision;
    }

    private async Task<bool> CheckControlSafeAsync(NicSnapshot uplink, CancellationToken ct)
    {
        try
        {
            using var controlCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            controlCts.CancelAfter(_controlTimeout);
            return await _checkControl(uplink, controlCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    private async Task<bool> CheckDirectControlDefaultAsync(NicSnapshot uplink, CancellationToken ct)
    {
        using var http = new HttpClient(CreatePhysicalTransportHandler(uplink.Index, _controlTimeout), disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan,
            MaxResponseContentBufferSize = 1024,
        };
        http.DefaultRequestHeaders.Clear();
        using var request = CreateControlRequest();
        return await SendControlAsync(http, request, ct).ConfigureAwait(false);
    }

    private Task<BackgroundProbeOutcome> ProbeTargetDefaultAsync(
        BackgroundProbeTarget target, NicSnapshot uplink, string? localDns, CancellationToken ct)
    {
        var verifier = new VlessDeepVerifier(_logger ?? Log.Logger) { MaxConcurrency = 1 };
        return verifier.VerifyForBackgroundProbeAsync(
            target.ProbeServer, localDns, uplink.Name, _candidateTimeout, _candidateHttpTimeout, ct);
    }

    private async Task<bool> PostReportDefaultAsync(NicSnapshot uplink, byte[] payload, CancellationToken ct)
    {
        using var http = new HttpClient(CreatePhysicalTransportHandler(uplink.Index, _postTimeout), disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan,
            MaxResponseContentBufferSize = 1024,
        };
        http.DefaultRequestHeaders.Clear();
        using var request = CreateProbePostRequest(payload);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        return response.StatusCode == HttpStatusCode.NoContent;
    }

    internal static async Task<bool> SendControlAsync(HttpClient http, HttpRequestMessage request, CancellationToken ct)
    {
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.NoContent) return false;
        var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        return bytes.Length == 0;
    }

    internal static HttpRequestMessage CreateControlRequest()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"{ControlUrl}?probe={Guid.NewGuid():N}");
        request.Headers.Clear();
        return request;
    }

    internal static HttpRequestMessage CreateProbePostRequest(byte[] payload)
    {
        var content = new ByteArrayContent(payload);
        content.Headers.Clear();
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        var request = new HttpRequestMessage(HttpMethod.Post, EndpointUri)
        {
            Content = content,
        };
        request.Headers.Clear();
        return request;
    }

    internal static SocketsHttpHandler CreatePhysicalTransportHandler(int interfaceIndex, TimeSpan connectTimeout) => new()
    {
        UseProxy = false,
        UseCookies = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.None,
        PreAuthenticate = false,
        Credentials = null,
        ActivityHeadersPropagator = null,
        ConnectTimeout = connectTimeout,
        PooledConnectionLifetime = TimeSpan.Zero,
        ConnectCallback = (context, ct) => ConnectPhysicalIpv4Async(context, interfaceIndex, ct),
    };

    private static async ValueTask<Stream> ConnectPhysicalIpv4Async(
        SocketsHttpConnectionContext context, int interfaceIndex, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows() || interfaceIndex <= 0)
            throw new IOException("Physical IPv4 interface binding is unavailable on this platform.");

        var addresses = await Dns.GetHostAddressesAsync(
            context.DnsEndPoint.Host, AddressFamily.InterNetwork, ct).ConfigureAwait(false);
        var ipv4Addresses = addresses
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork &&
                        !IPAddress.IsLoopback(a) && !a.Equals(IPAddress.Any))
            .ToArray();
        if (ipv4Addresses.Length == 0)
            throw new SocketException((int)SocketError.HostNotFound);

        Exception? lastError = null;
        foreach (var ip in ipv4Addresses)
        {
            ct.ThrowIfCancellationRequested();
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)
            {
                NoDelay = true,
            };
            try
            {
                // IP_UNICAST_IF (31) on Windows pins the IPv4 socket to the verified physical
                // interface so traffic leaves through the volunteer's real network even if a TUN is up.
                socket.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)31,
                    IPAddress.HostToNetworkOrder(interfaceIndex));
                await socket.ConnectAsync(new IPEndPoint(ip, context.DnsEndPoint.Port), ct).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                socket.Dispose();
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
                socket.Dispose();
            }
        }

        throw lastError ?? new SocketException((int)SocketError.HostUnreachable);
    }

    internal static bool TryWritePayload(
        BackgroundProbeTarget target,
        ConnectionReportResult result,
        out byte[] payload)
    {
        payload = [];
        if (target is null) return false;
        var node = target.Node;
        if (!IsLowerHex64(node) || target.Protocol != "vless" || target.Route != "direct")
            return false;

        string? resultToken = result switch
        {
            ConnectionReportResult.Verified => "verified",
            ConnectionReportResult.Failed => "failed",
            ConnectionReportResult.Unverified => "unverified",
            _ => null,
        };
        if (resultToken is null) return false;

        var buffer = new ArrayBufferWriter<byte>(144);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schema", 1);
            writer.WriteString("node", node);
            writer.WriteString("protocol", "vless");
            writer.WriteString("route", "direct");
            writer.WriteString("result", resultToken);
            writer.WriteEndObject();
            writer.Flush();
        }
        payload = buffer.WrittenSpan.ToArray();
        return true;
    }

    private static bool IsLowerHex64(string? value)
    {
        if (value is not { Length: 64 }) return false;
        foreach (var c in value)
            if (!(c is >= '0' and <= '9' or >= 'a' and <= 'f'))
                return false;
        return true;
    }

    private bool TryWriteConsent(bool enabled)
    {
        try { return _writeConsent(enabled); }
        catch { return false; }
    }

    private static bool ReadConsentSafe(Func<bool> readConsent)
    {
        try { return readConsent(); }
        catch { return false; }
    }

    private static void CancelAll(CancellationTokenSource[] sources)
    {
        foreach (var cts in sources)
            CancelOnly(cts);
    }

    private static bool WaitAllBounded(Task[] tasks, TimeSpan timeout)
    {
        if (tasks.Length == 0) return true;
        var all = tasks.Length == 1 ? tasks[0] : Task.WhenAll(tasks);
        if (all.IsCompleted) return true;
        try
        {
            return all.Wait(timeout);
        }
        catch (AggregateException)
        {
            return all.IsCompleted;
        }
    }

    private static void CancelOnly(CancellationTokenSource? cts)
    {
        if (cts == null) return;
        try { cts.Cancel(); } catch { }
    }
}
#endif

using System.Buffers;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace VPNRouter.Core.Services;

internal enum ConnectionReportResult
{
    Verified,
    Failed,
    Unverified
}

internal sealed class ConnectionReports : IDisposable
{
    internal const string Endpoint = "https://ninitux.com/api/v1/vpnrouter/quality";
    internal static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(10);

    private static readonly Uri EndpointUri = new(Endpoint, UriKind.Absolute);

    private readonly object _consentGate = new();
    private readonly object _gate = new();
    private readonly Func<bool, bool> _writeConsent;
    private readonly Func<bool>? _stillAllowed;
    private readonly Func<Guid?>? _readGrant;
    private readonly HttpClient _http;
    private readonly TimeSpan _requestTimeout;

    private bool _enabled;
    private bool _disposed;
    private long _consentGeneration;
    private long _nextAttemptId;
    private long? _pendingAttemptId;
    private long _pendingGeneration;
    private Guid _pendingGrant;
    private InFlight? _inFlight;
    private Task _lastSend = Task.CompletedTask;

    internal ConnectionReports(
        Func<bool> readConsent,
        Func<bool, bool> writeConsent,
        HttpMessageHandler? handler = null,
        TimeSpan? requestTimeout = null,
        Func<bool>? stillAllowed = null,
        Func<Guid?>? readGrant = null)
    {
        ArgumentNullException.ThrowIfNull(readConsent);
        _writeConsent = writeConsent ?? throw new ArgumentNullException(nameof(writeConsent));
        _requestTimeout = requestTimeout ?? DefaultRequestTimeout;
        if (_requestTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(requestTimeout));

        _stillAllowed = stillAllowed;
        _readGrant = readGrant;
        _enabled = ReadConsentSafe(readConsent);
        _consentGeneration = _enabled ? 1 : 0;

        var transport = handler ?? CreateTransportHandler();
        _http = new HttpClient(transport, disposeHandler: handler is null)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        _http.DefaultRequestHeaders.Clear();
    }

    internal bool Enabled
    {
        get
        {
            lock (_gate)
                return !_disposed && _enabled;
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
                    _pendingAttemptId = null;
                    _pendingGeneration = 0;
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

    internal long? Begin()
    {
        InFlight? replaced;
        long attempt;
        lock (_gate)
        {
            if (_disposed || !_enabled || ReadGrantSafe(_readGrant) is not { } grant) return null;
            _pendingGrant = grant;
            replaced = _inFlight;
            _inFlight = null;
            attempt = ++_nextAttemptId;
            _pendingAttemptId = attempt;
            _pendingGeneration = _consentGeneration;
        }
        CancelWork(replaced);
        return attempt;
    }

    internal void Complete(long? attempt, ConnectionReportTarget? target, ConnectionReportResult result)
    {
        if (attempt is not { } id) return;

        lock (_gate)
        {
            if (_disposed || !_enabled || _pendingAttemptId != id ||
                _pendingGeneration != _consentGeneration)
                return;

            _pendingAttemptId = null;
            _pendingGeneration = 0;
            if (target is null || !TryWritePayload(target, result, out var payload)) return;

            // Begin superseded any prior request. Retain only the task for tests,
            // never a completed request's payload or cancellation source.
            var work = new InFlight(_requestTimeout, payload, _consentGeneration, _pendingGrant);
            _inFlight = work;
            _lastSend = Task.Run(() => SendCoreAsync(work));
        }
    }

    internal void Cancel()
    {
        InFlight? work;
        lock (_gate)
        {
            _pendingAttemptId = null;
            _pendingGeneration = 0;
            work = _inFlight;
            _inFlight = null;
        }
        CancelWork(work);
    }

    internal Task WaitForSendAsync()
    {
        lock (_gate)
            return _lastSend;
    }

    internal static SocketsHttpHandler CreateTransportHandler() => new()
    {
        UseProxy = false,
        UseCookies = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.None,
        PreAuthenticate = false,
        Credentials = null,
        ActivityHeadersPropagator = null,
    };

    public void Dispose()
    {
        InFlight? work;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _enabled = false;
            _consentGeneration++;
            _pendingAttemptId = null;
            _pendingGeneration = 0;
            work = _inFlight;
            _inFlight = null;
        }
        CancelWork(work);
        try { _http.Dispose(); }
        catch { }
    }

    private void Revoke()
    {
        InFlight? work;
        lock (_gate)
        {
            _enabled = false;
            _consentGeneration++;
            _pendingAttemptId = null;
            _pendingGeneration = 0;
            work = _inFlight;
            _inFlight = null;
        }
        CancelWork(work);
    }

    private async Task SendCoreAsync(InFlight work)
    {
        try
        {
            lock (_gate)
            {
                if (_disposed || !_enabled || _consentGeneration != work.Generation ||
                    !ReferenceEquals(_inFlight, work) || work.Cts.IsCancellationRequested)
                    return;
            }

            // A reset or an off/on cycle in another process revokes this attempt.
            if ((_stillAllowed != null && !ReadConsentSafe(_stillAllowed)) ||
                ReadGrantSafe(_readGrant) != work.Grant) return;
            work.Cts.CancelAfter(work.Timeout);
            using var request = CreateRequest(work.Payload);
            using var response = await _http.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                work.Cts.Token).ConfigureAwait(false);
        }
        catch
        {
            // Best-effort report: all failures and cancellations are dropped silently.
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_inFlight, work))
                    _inFlight = null;
            }
            Array.Clear(work.Payload);
            work.Dispose();
        }
    }

    private static HttpRequestMessage CreateRequest(byte[] payload)
    {
        var content = new ByteArrayContent(payload);
        content.Headers.Clear();
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return new HttpRequestMessage(HttpMethod.Post, EndpointUri)
        {
            Content = content,
        };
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

    private static void CancelWork(InFlight? work)
    {
        work?.Cancel();
    }

    private static bool TryWritePayload(
        ConnectionReportTarget target,
        ConnectionReportResult result,
        out byte[] payload)
    {
        payload = [];
        var node = target.Node;
        var protocol = target.Protocol;
        var route = target.Route;
        if (!IsLowerHex64(node) || !IsProtocol(protocol) || !IsRoute(route)) return false;

        string? resultToken = result switch
        {
            ConnectionReportResult.Verified => "verified",
            ConnectionReportResult.Failed => "failed",
            ConnectionReportResult.Unverified => "unverified",
            _ => null,
        };
        if (resultToken is null) return false;

        var buffer = new ArrayBufferWriter<byte>(128);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schema", 1);
            writer.WriteString("node", node);
            writer.WriteString("protocol", protocol);
            writer.WriteString("route", route);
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

    private static bool IsProtocol(string? value) =>
        value is "vless" or "grpc" or "ws" or "xhttp" or "hysteria2" or "tuic" or "wireguard" or "other";

    private static bool IsRoute(string? value) => value is "direct" or "relay" or "ipv6";

    // Android owns one sender per process and uses the in-memory generation.
    internal static Guid? ReadGrantSafe(Func<Guid?>? readGrant)
    {
        try { return readGrant == null ? Guid.Empty : readGrant(); }
        catch { return null; }
    }

    private sealed class InFlight
    {
        public InFlight(TimeSpan timeout, byte[] payload, long generation, Guid grant)
        {
            Timeout = timeout;
            Payload = payload;
            Generation = generation;
            Grant = grant;
        }

        public TimeSpan Timeout { get; }
        public byte[] Payload { get; }
        public long Generation { get; }
        public Guid Grant { get; }
        public CancellationTokenSource Cts { get; } = new();

        public void Cancel()
        {
            try { Cts.Cancel(); }
            catch { }
        }

        public void Dispose()
        {
            try { Cts.Dispose(); }
            catch { }
        }
    }
}

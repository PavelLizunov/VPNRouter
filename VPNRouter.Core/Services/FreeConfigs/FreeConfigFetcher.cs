using System.Net;
using System.Net.Http;
using System.Text;
using Serilog;
using VPNRouter.Core.Services;
using VPNRouter.Core.Services.Diagnostics;

namespace VPNRouter.Core.Services.FreeConfigs;

public sealed class FreeConfigFetcher
{
    private readonly IHttpClient _http;
    private readonly ILogger _logger;

    internal const int MaxSourceBytes = 4 * 1024 * 1024;
    private static readonly TimeSpan PerAttemptTimeout = TimeSpan.FromSeconds(10);

    public FreeConfigFetcher(ILogger logger)
        : this(logger, PolicyHttpClient.Shared) { }

    internal FreeConfigFetcher(ILogger logger, IHttpClient http)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    public async Task<List<string>> FetchAsync(FreeConfigSource source, CancellationToken ct = default) =>
        await TryFetchAsync(source, ct).ConfigureAwait(false) ?? [];

    // A successful response may have no supported entries. Keep that distinct
    // from a request that failed or was refused, without retaining its body.
    internal async Task<List<string>?> TryFetchAsync(FreeConfigSource source, CancellationToken ct)
    {
        if (!source.Enabled) return null;

        if (string.IsNullOrWhiteSpace(source.Url) ||
            !Uri.TryCreate(source.Url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            _logger.Warning("FreeConfigFetcher: refused non-http(s) or malformed source URL");
            return null;
        }

        try
        {
            var request = new HttpRequest(
                HttpMethod.Get,
                uri,
                Timeout: PerAttemptTimeout,
                RetryCount: 1)
            {
                MaxResponseBytes = MaxSourceBytes,
            };
            var response = await _http.SendAsync(request, ct).ConfigureAwait(false);

            if (response.StatusCode != (int)HttpStatusCode.OK)
            {
                _logger.Warning("FreeConfigFetcher: {src} HTTP {code}",
                    source.Name, response.StatusCode);
                return null;
            }

            if (response.Body.Length > MaxSourceBytes)
            {
                _logger.Warning("FreeConfigFetcher: {src} body exceeds {max} bytes",
                    source.Name, MaxSourceBytes);
                return null;
            }

            var lines = ExtractVlessLines(Encoding.UTF8.GetString(response.Body));
            _logger.Information("FreeConfigFetcher: {src} → {count} vless URIs",
                source.Name, lines.Count);
            return lines;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var detail = ShortMsg(DiagnosticsRedactor.RedactLogText(ex.Message));
            _logger.Warning("FreeConfigFetcher: {src} {type}: {detail}",
                source.Name, ex.GetType().Name, detail);
            return null;
        }
    }

    private static string ShortMsg(string s) => s.Length > 120 ? s[..120] + "…" : s;

    internal static List<string> ExtractVlessLines(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return new List<string>();

        var maybeDecoded = TryDecodeBase64(body);
        if (!string.IsNullOrEmpty(maybeDecoded))
            body = maybeDecoded;

        var result = new List<string>(capacity: 256);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in MemoryExtensions.EnumerateLines(body.AsSpan()))
        {
            var trimmed = line.Trim();
            if (trimmed.Length < 15) continue;
            if (!IsSupportedScheme(trimmed)) continue;
            var str = trimmed.ToString();
            if (seen.Add(str))
                result.Add(str);
        }

        return result;
    }

    private static bool IsSupportedScheme(ReadOnlySpan<char> span)
    {
        return span.StartsWith("vless://", StringComparison.OrdinalIgnoreCase) ||
               span.StartsWith("vmess://", StringComparison.OrdinalIgnoreCase) ||
               span.StartsWith("hysteria2://", StringComparison.OrdinalIgnoreCase) ||
               span.StartsWith("hy2://", StringComparison.OrdinalIgnoreCase) ||
               span.StartsWith("tuic://", StringComparison.OrdinalIgnoreCase) ||
               span.StartsWith("ss://", StringComparison.OrdinalIgnoreCase) ||
               span.StartsWith("awg://", StringComparison.OrdinalIgnoreCase) ||
               span.StartsWith("awg3://", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ContainsSupportedScheme(string text)
    {
        return text.Contains("vless://", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("vmess://", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("hysteria2://", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("hy2://", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("tuic://", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("ss://", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("awg://", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("awg3://", StringComparison.OrdinalIgnoreCase);
    }

    private static string? TryDecodeBase64(string body)
    {
        var trimmed = body.Trim();

        if (ContainsSupportedScheme(trimmed)) return null;

        if (trimmed.Length < 60) return null;

        var padded = trimmed.Replace("\n", "").Replace("\r", "").Replace(" ", "");
        var pad = (4 - padded.Length % 4) % 4;
        padded += new string('=', pad);

        try
        {
            var bytes = Convert.FromBase64String(padded);
            var text = System.Text.Encoding.UTF8.GetString(bytes);
            if (ContainsSupportedScheme(text))
                return text;
        }
        catch
        {
        }

        return null;
    }
}

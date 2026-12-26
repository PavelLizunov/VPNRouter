using System.Net;
using System.Net.Sockets;

namespace VPNRouter.Core.Services;

// Observe the connection made for the ordinary subscription request. Never
// bypass a proxy, bind a socket to another network, or issue a second probe.
internal static class SubscriptionHintRequest
{
    internal static async Task<(HttpResponse Response, bool Accept, bool FirstHop)> SendAsync(
        IHttpClient http, HttpRequest request, IReadOnlyDictionary<string, string> ordinaryHeaders, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (request.Timeout is { } limit) timeout.CancelAfter(limit);
        var (response, direct) = http is IDirectHttpClient
            ? (await http.SendAsync(request, timeout.Token).ConfigureAwait(false), true)
            : await SendObservedAsync(request, timeout.Token).ConfigureAwait(false);
        // A redirect may still deliver the list, but must never carry the
        // capability further or supply ordering evidence, even on a round trip.
        if (response.StatusCode is 300 or 301 or 302 or 303 or 307 or 308 &&
            response.Headers.TryGetValue("Location", out var location) &&
            Uri.TryCreate(request.Uri, location, out var target) && target.Scheme == Uri.UriSchemeHttps)
        {
            var next = request with { Uri = target, Headers = ordinaryHeaders };
            return (await http.SendAsync(next, timeout.Token).ConfigureAwait(false), false, false);
        }
        // A missing hint or an unknown uplink does not invalidate HTTPS origin.
        return (response, direct, true);
    }

    private static async Task<(HttpResponse, bool)> SendObservedAsync(HttpRequest request, CancellationToken ct)
    {
        IPAddress? source = null;
        // One connection owner per refresh. A pooled socket might still
        // belong to a previous network after a handover.
        using var handler = PolicyHttpClient.SubscriptionFirstHop();
        handler.ConnectCallback = async (context, token) =>
        {
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(context.DnsEndPoint, token).ConfigureAwait(false);
                source = context.DnsEndPoint.Host == request.Uri.IdnHost &&
                    context.DnsEndPoint.Port == request.Uri.Port &&
                    context.InitialRequestMessage.Method == HttpMethod.Get &&
                    socket.LocalEndPoint is IPEndPoint local ? local.Address : null;
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        };
        using var client = new HttpClient(handler);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("VPNRouter");
        using var transport = new PolicyHttpClient(client);
        var result = await transport.SendAsync(request with { ReadErrorBody = false }, ct).ConfigureAwait(false);
        if (source == null || !result.Headers.ContainsKey(ProviderAutoHints.Header)) return (result, false);
        try
        {
            var address = source.IsIPv4MappedToIPv6 ? source.MapToIPv4() : source;
            return (result, address.AddressFamily == AddressFamily.InterNetwork &&
                ProviderAutoHints.Shared.MatchesUplink?.Invoke(address) == true);
        }
        catch (Exception)
        {
            // An unavailable interface or platform API must not break the feed.
            return (result, false);
        }
    }
}

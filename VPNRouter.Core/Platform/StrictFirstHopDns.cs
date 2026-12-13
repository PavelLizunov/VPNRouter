using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Services;

namespace VPNRouter.Core.Platform;

internal static class StrictFirstHopDns
{
    internal const string Resolver = "1.1.1.1";

    // Never use the OS resolver, a proxy, or a redirect to reach the bootstrap service.
    internal static IReadOnlyList<string> Resolve(string host, ISuperStrictFirewall? guard = null,
        SuperStrictGuardSpec? disconnected = null)
    {
        var name = new IdnMapping().GetAscii(host.TrimEnd('.'));
        if (name.Length > 253 || Uri.CheckHostName(name) != UriHostNameType.Dns)
            throw new ArgumentException("Invalid VPN server hostname.");
        foreach (var type in new[] { 1, 28 })
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)
                { ExclusiveAddressUse = true };
            socket.Bind(new IPEndPoint(IPAddress.Any, 0));
            var port = checked((ushort)((IPEndPoint)socket.LocalEndPoint!).Port);
            IReadOnlyList<string> Lookup() => QueryAsync(socket, name, type).GetAwaiter().GetResult();
            var addresses = guard == null && OperatingSystem.IsAndroid()
                ? Lookup()
                : WithBootstrapPermission(guard!, disconnected!, port, Lookup);
            if (addresses.Count > 0) return addresses;
        }
        return [];
    }

    internal static IReadOnlyList<string> WithBootstrapPermission(ISuperStrictFirewall guard,
        SuperStrictGuardSpec disconnected, ushort port, Func<IReadOnlyList<string>> lookup)
    {
        if (guard == null || disconnected == null || disconnected.UnderlayEndpoints.Count != 0 ||
            disconnected.BootstrapSourcePort != null || port < 1024)
            throw new SuperStrictGuardUnavailableException("Invalid disconnected VPN guard.");

        void Apply(SuperStrictGuardSpec spec)
        {
            try
            {
                if (guard.ApplySuperStrict(spec) is not { Applied: true, Verified: true })
                    throw new SuperStrictGuardUnavailableException("Cannot verify VPN bootstrap policy.");
            }
            catch (Exception ex) when (ex is not SuperStrictGuardUnavailableException)
            {
                throw new SuperStrictGuardUnavailableException("Cannot apply VPN bootstrap policy.", ex);
            }
        }

        try
        {
            Apply(disconnected with { BootstrapSourcePort = port });
            return lookup();
        }
        finally
        {
            // Keep the port reserved until the deny policy has been restored and verified.
            Apply(disconnected);
        }
    }

    private static async Task<IReadOnlyList<string>> QueryAsync(Socket socket, string name, int type)
    {
        using var client = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false, UseCookies = false, AllowAutoRedirect = false,
            ConnectCallback = async (_, ct) =>
            {
                await socket.ConnectAsync(new IPEndPoint(IPAddress.Parse(Resolver), 443), ct).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: false);
            }
        }) { Timeout = TimeSpan.FromSeconds(5), MaxResponseContentBufferSize = 65536 };
        client.DefaultRequestHeaders.Accept.ParseAdd("application/dns-json");
        var url = $"https://cloudflare-dns.com/dns-query?name={Uri.EscapeDataString(name)}&type={type}";
        return ReadAnswers(await client.GetStringAsync(url).ConfigureAwait(false), type);
    }

    internal static IReadOnlyList<string> ReadAnswers(string json, int type)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.GetProperty("Status").GetInt32() != 0 || !root.TryGetProperty("Answer", out var answers))
            return [];
        var result = new List<string>();
        foreach (var answer in answers.EnumerateArray())
            if (answer.GetProperty("type").GetInt32() == type &&
                IPAddress.TryParse(answer.GetProperty("data").GetString(), out var ip) &&
                ip.AddressFamily == (type == 1 ? AddressFamily.InterNetwork : AddressFamily.InterNetworkV6))
                result.Add(ip.ToString());
        return result;
    }
}

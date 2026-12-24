using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class BackgroundProbeTargetTests
{
    private static readonly string ValidRealityKey = Convert.ToBase64String(
        Enumerable.Range(1, 32).Select(i => (byte)i).ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    internal static VlessServerEntry DirectReality(string server, int port = 443) => new()
    {
        Name = $"Test {server}",
        Protocol = "vless",
        Server = server,
        Port = port,
        Uuid = "11111111-2222-3333-4444-555555555555",
        Security = "reality",
        Reality = new VlessRealityConfig
        {
            Enabled = true,
            ServerName = "www.cloudflare.com",
            PublicKey = ValidRealityKey,
            ShortId = "a1b2c3d4",
        },
        Transport = new VlessTransportConfig { Type = "tcp" },
    };
}

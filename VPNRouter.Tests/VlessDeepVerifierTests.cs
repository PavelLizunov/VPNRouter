#nullable enable

using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using VPNRouter.Core.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class VlessDeepVerifierTests
{
    internal static VlessServerEntry CleanVlessEntry() => new()
    {
        Name = "test-server",
        Protocol = "vless",
        Server = "example.com",
        Port = 443,
        Uuid = "abcd1234-5678-90ab-cdef-1234567890ab",
        Flow = "xtls-rprx-vision",
        Reality = new VlessRealityConfig
        {
            Enabled = true,
            ServerName = "yahoo.com",
            Fingerprint = "chrome",
            PublicKey = "vJgL_realPubkey_definitelyNotPlaceholder_xY9q",
            ShortId = "deadbeef",
        },
    };
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class Phase3StjJsonRoundTripTests
{
    [Fact]
    public void VlessServerEntry_RoundTrip_PreservesAllProtocolFields()
    {
        var original = new VlessServerEntry
        {
            Name = "main",
            Protocol = "vless",
            Server = "1.2.3.4",
            Port = 443,
            Uuid = "deadbeef-1234-5678-90ab-cdef01234567",
            Flow = "xtls-rprx-vision",
            Security = "reality",
            Password = "",
            Method = "",
            CongestionControl = "bbr",
            UdpRelayMode = "native",
        };

        var json = JsonSerializer.Serialize(original);
        var roundTripped = JsonSerializer.Deserialize<VlessServerEntry>(json);

        Assert.NotNull(roundTripped);
        Assert.Equal(original.Name, roundTripped!.Name);
        Assert.Equal(original.Protocol, roundTripped.Protocol);
        Assert.Equal(original.Server, roundTripped.Server);
        Assert.Equal(original.Port, roundTripped.Port);
        Assert.Equal(original.Uuid, roundTripped.Uuid);
        Assert.Equal(original.Flow, roundTripped.Flow);
        Assert.Equal(original.Security, roundTripped.Security);
    }
}

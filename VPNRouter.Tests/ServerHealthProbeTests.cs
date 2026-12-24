using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public class ServerHealthProbeTests
{
    private static VlessServerEntry Srv(string name, string host, int port = 443)
        => new() { Name = name, Server = host, Port = port };

    private static ServerLiveness Live(string name, string host, bool alive, int ms)
        => new(Srv(name, host), alive, alive ? ms : int.MaxValue);

    [Fact]
    public void PickForConnect_ActiveAlive_KeepsActive_EvenIfSlower()
    {
        var results = new[] { Live("DE", "1", true, 100), Live("IS", "2", true, 40) };
        Assert.Equal("DE", ServerHealthProbe.PickForConnect(results, "DE")!.Name);
    }

    [Fact]
    public void PickForConnect_ActiveDead_SwitchesToFastestLive()
    {
        var results = new[] { Live("DE", "1", false, 0), Live("IS", "2", true, 40), Live("NL", "3", true, 200) };
        Assert.Equal("IS", ServerHealthProbe.PickForConnect(results, "DE")!.Name);
    }
}

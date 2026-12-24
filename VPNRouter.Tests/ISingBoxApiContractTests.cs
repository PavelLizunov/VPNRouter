#nullable enable
using System.Net;
using System.Text;
using System.Text.Json;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class ISingBoxApiContractTests
{
    [Fact]
    public void ClashSingBoxApi_RejectsNonLoopbackBaseUrl()
    {
        Assert.Throws<ArgumentException>(() =>
            new ClashSingBoxApi(baseUrl: "http://example.com:9090"));

        Assert.Throws<ArgumentException>(() =>
            new ClashSingBoxApi(baseUrl: "http://192.168.1.1:9090"));

        Assert.Throws<ArgumentException>(() =>
            new ClashSingBoxApi(baseUrl: "not-a-url"));

        using var localhostApi = new ClashSingBoxApi(baseUrl: "http://localhost:9090");
        using var loopback = new ClashSingBoxApi(baseUrl: "http://127.0.0.1:9090");
        using var v6Loopback = new ClashSingBoxApi(baseUrl: "http://[::1]:9090");
    }
}

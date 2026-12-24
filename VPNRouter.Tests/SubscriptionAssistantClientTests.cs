using System.Net.Http;
using System.Text;
using System.Text.Json;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class SubscriptionAssistantClientTests
{
    private const string Device = "0123456789abcdef0123456789abcdef";
    private const string DeviceUrl = "https://ninitux.com/api/v1/app/config/" + Device;
    private const string Endpoint = "https://ninitux.com/api/v1/assistant/vpnrouter/plan";
    private const string Action = """{"schema":1,"result":{"operation":"route_only_app"}}""";

    [Theory]
    [InlineData("http://ninitux.com/sub/token")]
    [InlineData("https://ninitux.com.example/sub/token")]
    [InlineData("https://ninitux.com:8443/sub/token")]
    [InlineData("https://user@ninitux.com/sub/token")]
    [InlineData("https://ninitux.com/sub/token/suffix")]
    [InlineData("https://ninitux.com/api/v1/app/config/012345")]
    public async Task Unrecognized_subscription_never_leaves_the_client(string url)
    {
        var http = new FakeHttpClient();
        var client = new SubscriptionAssistantClient(http);

        var result = await client.PlanAsync(url, "Test", true, false, TestContext.Current.CancellationToken);

        Assert.Equal(AssistantPlanStatus.AccessDenied, result.Status);
        Assert.Empty(http.SentRequests);
    }

    [Theory]
    [InlineData(Action, false)]
    [InlineData("""{"schema":1,"result":{"operation":"route_only_app","target":"wrong"}}""", true)]
    [InlineData("""{"schema":1,"result":{"operation":"run_command"}}""", true)]
    [InlineData("""{"schema":2,"result":{"operation":"route_only_app"}}""", true)]
    [InlineData("""{"schema":"1","result":{"operation":"route_only_app"}}""", true)]
    [InlineData("{", true)]
    public async Task Invalid_reply_never_grants_an_action(string body, bool targetAvailable)
    {
        var http = new FakeHttpClient().Setup(Endpoint, body);
        var client = new SubscriptionAssistantClient(http);

        var result = await client.PlanAsync(DeviceUrl, "Test", targetAvailable, false, TestContext.Current.CancellationToken);

        Assert.Equal(AssistantPlanStatus.Unavailable, result.Status);
    }
}

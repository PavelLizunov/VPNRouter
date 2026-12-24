using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public class DeepVerifySelectionTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task BothIndependentHttpsChecksMustPass(bool traceOk, bool controlOk)
    {
        var requests = new List<(Uri Uri, bool Control)>();
        var result = await DeepVerifyProbe.ConfirmSelectionAsync((url, control, _) =>
        {
            requests.Add((new Uri(url), control));
            return Task.FromResult(control ? (controlOk, 9, (string?)null) : (traceOk, 41, (string?)null));
        }, TestContext.Current.CancellationToken);

        Assert.Equal(traceOk && controlOk, result.ok);
        Assert.Equal(result.ok ? 41 : 0, result.latencyMs);
        Assert.Collection(requests, request => Assert.False(request.Control), request => Assert.True(request.Control));
        Assert.NotEqual(requests[0].Uri.Host, requests[1].Uri.Host);
        Assert.All(requests, request =>
        {
            Assert.Equal(Uri.UriSchemeHttps, request.Uri.Scheme);
            Assert.StartsWith("?probe=", request.Uri.Query);
        });
        Assert.NotEqual(requests[0].Uri.Query, requests[1].Uri.Query);
    }
}

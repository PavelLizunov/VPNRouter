using VPNRouter.Core.Services;

namespace VPNRouter.Tests.Fakes;

internal sealed class ControlledSubscriptionResponse(IHttpClient response, bool ignoreCancellation) : IHttpClient
{
    private readonly TaskCompletionSource<CancellationToken> _request = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal Task<CancellationToken> Request => _request.Task;

    internal void Release() => _release.TrySetResult();

    public async Task<HttpResponse> SendAsync(HttpRequest request, CancellationToken ct = default)
    {
        _request.TrySetResult(ct);
        await _release.Task.WaitAsync(ignoreCancellation ? CancellationToken.None : ct);
        return await response.SendAsync(request);
    }

    public Task<IHttpStreamingResponse> SendStreamingAsync(HttpRequest request, CancellationToken ct = default) =>
        throw new NotSupportedException();
}

using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public class ConfigSanityCheckTests
{
    internal sealed class MockHandler : HttpMessageHandler
    {
        private readonly Queue<Func<HttpResponseMessage>> _responses;

        public MockHandler(IEnumerable<Func<HttpResponseMessage>> responses)
        {
            _responses = new Queue<Func<HttpResponseMessage>>(responses);
        }

        public List<Uri> Requests { get; } = [];
        public List<string?> BearerTokens { get; } = [];
        public int Calls => Requests.Count;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            BearerTokens.Add(request.Headers.Authorization?.Parameter);
            if (_responses.Count == 0)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
                {
                    Content = new StringContent("no more queued responses"),
                });
            }
            return Task.FromResult(_responses.Dequeue()());
        }
    }
}

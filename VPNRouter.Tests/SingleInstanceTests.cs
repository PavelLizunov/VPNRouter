using System.IO.Pipes;
using System.Text;
using System.Threading.Channels;
using VPNRouter.App.Services;

namespace VPNRouter.Tests;

public sealed class SingleInstanceTests
{
    [Theory]
    [InlineData("verb")]
    [InlineData("path")]
    [InlineData("category")]
    [InlineData("truncated-category")]
    public async Task Incomplete_client_releases_the_pipe_for_later_handoffs(string stallAt)
    {
        var pipeName = $"vpnrouter-test-{Guid.NewGuid():N}";
        var received = Channel.CreateUnbounded<SingleInstance.Request>();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var ct = deadline.Token;
        var listener = SingleInstance.ListenAsync(pipeName, TimeSpan.FromMilliseconds(300),
            request => received.Writer.TryWrite(request), ct);
        try
        {
            using var stalled = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.Asynchronous);
            await stalled.ConnectAsync(ct);
            switch (stallAt)
            {
                case "path":
                    await stalled.WriteAsync(new byte[] { 0x03, 0x04 }, ct);
                    break;
                case "category":
                case "truncated-category":
                    await stalled.WriteAsync(Message(0x02, "sample.exe"), ct);
                    await stalled.WriteAsync(new byte[] { 0x04 }, ct);
                    if (stallAt == "truncated-category") stalled.Dispose();
                    break;
            }

            await SendAsync(pipeName, new byte[] { 0x01 }, ct);
            Assert.Equal(new SingleInstance.Request(0x01), await received.Reader.ReadAsync(ct));

            await SendAsync(pipeName, Message(0x02, "example.exe"), ct);
            Assert.Equal(new SingleInstance.Request(0x02, "example.exe"), await received.Reader.ReadAsync(ct));

            await SendAsync(pipeName, Message(0x02, "example.exe", "Games"), ct);
            Assert.Equal(new SingleInstance.Request(0x02, "example.exe", "Games"), await received.Reader.ReadAsync(ct));

            await SendAsync(pipeName, Message(0x03, "example.exe"), ct);
            Assert.Equal(new SingleInstance.Request(0x03, "example.exe"), await received.Reader.ReadAsync(ct));
        }
        finally
        {
            deadline.Cancel();
            await listener;
        }
    }

    private static async Task SendAsync(string pipeName, byte[] message, CancellationToken ct)
    {
        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.Asynchronous);
        await client.ConnectAsync(ct);
        await client.WriteAsync(message, ct);
    }

    private static byte[] Message(byte verb, params string[] fields)
    {
        using var stream = new MemoryStream();
        stream.WriteByte(verb);
        foreach (var field in fields)
        {
            var utf8 = Encoding.UTF8.GetBytes(field);
            stream.Write(BitConverter.GetBytes(utf8.Length));
            stream.Write(utf8);
        }
        return stream.ToArray();
    }
}

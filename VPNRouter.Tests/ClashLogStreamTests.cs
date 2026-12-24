#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public sealed class ClashLogStreamTests
{
    [Theory]
    [InlineData("simpleSecret123")]
    [InlineData("p@ss&word=123+456?#/:;,$%")]
    [InlineData("секрет \U0001F511")]
    public void LogStreamFailure_NestedExceptionContainingTokenOrUri_NeverLeaksIntoRenderPropertiesOrException(string secret)
    {
        var (logger, sink) = BuildCapturingLogger();
        var uri = ClashLogStream.BuildLogsUri("http://127.0.0.1:9090", secret);
        var rawUri = uri.ToString();
        var encodedSecret = Uri.EscapeDataString(secret);

        var innerException = new InvalidOperationException($"Transport connection failed for {rawUri} (token={secret})");
        var outerException = new System.Net.WebSockets.WebSocketException(
            $"WebSocket handshake failed on {rawUri} with secret {secret}",
            innerException);

        ClashLogStream.LogStreamFailure(logger, outerException, TimeSpan.FromSeconds(5));

        var logEvent = Assert.Single(sink.Events);
        Assert.Equal(LogEventLevel.Debug, logEvent.Level);

        Assert.Null(logEvent.Exception);

        Assert.True(logEvent.Properties.TryGetValue("ErrorType", out var errorTypeVal));
        var errorType = Assert.IsType<ScalarValue>(errorTypeVal).Value?.ToString();
        Assert.Equal(nameof(System.Net.WebSockets.WebSocketException), errorType);

        Assert.True(logEvent.Properties.TryGetValue("Sec", out var secVal));
        var sec = Convert.ToDouble(Assert.IsType<ScalarValue>(secVal).Value);
        Assert.Equal(5.0, sec);

        var rendered = logEvent.RenderMessage();
        Assert.Contains(nameof(System.Net.WebSockets.WebSocketException), rendered);
        Assert.Contains("5", rendered);
        Assert.DoesNotContain(secret, rendered, StringComparison.Ordinal);
        Assert.DoesNotContain(encodedSecret, rendered, StringComparison.Ordinal);
        Assert.DoesNotContain(rawUri, rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("token=", rendered, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(outerException.Message, rendered, StringComparison.Ordinal);
        Assert.DoesNotContain(innerException.Message, rendered, StringComparison.Ordinal);

        foreach (var kvp in logEvent.Properties)
        {
            var propText = kvp.Value.ToString();
            Assert.DoesNotContain(secret, propText, StringComparison.Ordinal);
            Assert.DoesNotContain(encodedSecret, propText, StringComparison.Ordinal);
            Assert.DoesNotContain(rawUri, propText, StringComparison.Ordinal);
        }
    }

    private static (ILogger logger, CapturingSink sink) BuildCapturingLogger()
    {
        var sink = new CapturingSink();
        var logger = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .WriteTo.Sink(sink)
            .CreateLogger();
        return (logger, sink);
    }

    private sealed class CapturingSink : ILogEventSink
    {
        private readonly List<LogEvent> _events = new();
        private readonly object _gate = new();

        public void Emit(LogEvent logEvent)
        {
            lock (_gate) _events.Add(logEvent);
        }

        public IReadOnlyList<LogEvent> Events
        {
            get { lock (_gate) return _events.ToList(); }
        }
    }
}

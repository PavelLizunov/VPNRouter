using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class TgProxyAutostartLoggingTests
{
    [Fact]
    public void Logger_OverallLogChain_DoesNotEmitPlaintextSecret()
    {
        var sink = new InMemorySink();
        var logger = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .WriteTo.Sink(sink)
            .CreateLogger();

        const string testSecret = "0123456789abcdef0123456789abcdef";

        _ = TgProxyUpdater.IsInstalled(logger);

        var args = $"-m proxy.tg_ws_proxy --port 1443 --host 127.0.0.1 --secret {testSecret}";
        var redacted = TgProxyManager.RedactSecretInArgs(args);

        logger.Information("[TgProxy] Spawn ProcessStartInfo: Arguments={Arguments}", redacted);

        var lines = sink.Render();
        foreach (var line in lines)
        {
            Assert.DoesNotContain(testSecret, line);
        }
    }

    private sealed class InMemorySink : ILogEventSink
    {
        private readonly List<string> _events = new();
        public void Emit(LogEvent logEvent)
        {
            var rendered = logEvent.RenderMessage();
            foreach (var kvp in logEvent.Properties)
            {
                rendered += " | " + kvp.Value.ToString();
            }
            lock (_events) _events.Add(rendered);
        }

        public IReadOnlyList<string> Render()
        {
            lock (_events) return _events.ToList();
        }
    }
}

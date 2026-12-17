using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Serilog;

namespace VPNRouter.App.Services;

public static class SingleInstance
{
    private const string MutexName = "Global\\VPNRouter.App.SingleInstance.v2";
    private const string WindowsPipeName = "VPNRouter.App.ShowWindow.v2";
    private const string LinuxMutexName = "VPNRouter.App.SingleInstance.v2";

    private static string PipeName => OperatingSystem.IsWindows()
        ? WindowsPipeName
        : $"{WindowsPipeName}.{Environment.UserName}";

    private const byte SignalShowWindow = 0x01;

    private const byte SignalRouteApp = 0x02;

    private const byte SignalUnrouteApp = 0x03;

    private const int MaxRouteAppPayloadBytes = 64 * 1024;

    private const int RouteProbeConnectMs = 400;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromMilliseconds(300);

    internal readonly record struct Request(byte Verb, string? Path = null, string? Category = null);

    private static Mutex? _mutex;
    private static CancellationTokenSource? _serverCts;

    public static event Action? ShowWindowRequested;

    public static event Action<string, string?>? RouteAppRequested;

    public static event Action<string>? UnrouteAppRequested;

    public static bool TryAcquireOrSignal(ILogger? logger = null)
    {
        try
        {
            bool createdNew;
            _mutex = OperatingSystem.IsWindows()
                ? new Mutex(initiallyOwned: false, MutexName, out createdNew)
                : new Mutex(initiallyOwned: false, LinuxMutexName,
                    new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false }, out createdNew);

            bool acquired;
            try
            {
                acquired = _mutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                logger?.Information("[SingleInstance] previous owner abandoned the mutex — claiming ownership");
                acquired = true;
            }

            if (!acquired)
            {
                logger?.Information("[SingleInstance] another instance detected — signalling it to surface");
                TrySignalShow(logger);
                _mutex.Dispose();
                _mutex = null;
                return false;
            }

            _serverCts = new CancellationTokenSource();
            var token = _serverCts.Token;
            _ = ListenAsync(PipeName, RequestTimeout, request => Dispatch(request, logger), token, logger);
            logger?.Debug("[SingleInstance] acquired single-instance slot (createdNew={CreatedNew})", createdNew);
            return true;
        }
        catch (Exception ex)
        {
            logger?.Warning(ex, "[SingleInstance] mutex acquisition failed — falling back to single-instance off");
            return true;
        }
    }

    public static void Release()
    {
        var server = Interlocked.Exchange(ref _serverCts, null);
        try { server?.Cancel(); } catch { }
        server?.Dispose();
        try
        {
            _mutex?.ReleaseMutex();
        }
        catch (ApplicationException)
        {
        }
        try { _mutex?.Dispose(); } catch { }
        _mutex = null;
    }

    private static void TrySignalShow(ILogger? logger)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(2000);
            client.WriteByte(SignalShowWindow);
            client.Flush();
            logger?.Debug("[SingleInstance] sent show-window signal");
        }
        catch (Exception ex)
        {
            logger?.Warning(ex, "[SingleInstance] failed to signal existing instance");
            Program.AppendLaunchDiagnostic(
                "single-instance",
                $"another VPNRouter instance holds the single-instance mutex but did not respond to show-window signal ({ex.GetType().Name}: {ex.Message})");
        }
    }

    public static bool TrySendRouteAppToRunningInstance(string path, string? category = null, ILogger? logger = null)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(RouteProbeConnectMs);
            var bytes = Encoding.UTF8.GetBytes(path ?? string.Empty);
            client.WriteByte(SignalRouteApp);
            client.Write(BitConverter.GetBytes(bytes.Length), 0, 4);
            client.Write(bytes, 0, bytes.Length);
            if (!string.IsNullOrWhiteSpace(category))
            {
                var catBytes = Encoding.UTF8.GetBytes(category);
                client.Write(BitConverter.GetBytes(catBytes.Length), 0, 4);
                client.Write(catBytes, 0, catBytes.Length);
            }
            client.Flush();
            logger?.Information("[SingleInstance] route-app handed to running instance: {Path} (cat={Cat})", path, category ?? "<default>");
            return true;
        }
        catch (Exception ex)
        {
            logger?.Debug(ex, "[SingleInstance] no running instance for route-app (processing locally)");
            return false;
        }
    }

    public static bool TrySendUnrouteAppToRunningInstance(string path, ILogger? logger = null)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(RouteProbeConnectMs);
            var bytes = Encoding.UTF8.GetBytes(path ?? string.Empty);
            client.WriteByte(SignalUnrouteApp);
            client.Write(BitConverter.GetBytes(bytes.Length), 0, 4);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            logger?.Information("[SingleInstance] unroute-app handed to running instance: {Path}", path);
            return true;
        }
        catch (Exception ex)
        {
            logger?.Debug(ex, "[SingleInstance] no running instance for unroute-app (processing locally)");
            return false;
        }
    }

    private static NamedPipeServerStream CreateServerStream(string pipeName, ILogger? logger)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
                var sid = identity.User;
                if (sid != null)
                {
                    var ps = new PipeSecurity();
                    ps.AddAccessRule(new PipeAccessRule(
                        sid, PipeAccessRights.FullControl,
                        System.Security.AccessControl.AccessControlType.Allow));
                    return NamedPipeServerStreamAcl.Create(
                        pipeName, PipeDirection.In, maxNumberOfServerInstances: 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous,
                        inBufferSize: 0, outBufferSize: 0, pipeSecurity: ps);
                }
            }
            catch (Exception ex)
            {
                logger?.Debug(ex, "[SingleInstance] current-user pipe ACL setup failed; using the default DACL");
            }
        }

        var options = PipeOptions.Asynchronous;
        if (!OperatingSystem.IsWindows()) options |= PipeOptions.CurrentUserOnly;
        return new NamedPipeServerStream(pipeName, PipeDirection.In, maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte, options);
    }

    internal static async Task ListenAsync(string pipeName, TimeSpan requestTimeout, Action<Request> received,
        CancellationToken ct, ILogger? logger = null)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var server = CreateServerStream(pipeName, logger);
                while (!ct.IsCancellationRequested)
                {
                    await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    deadline.CancelAfter(requestTimeout);
                    Request? request = null;
                    try
                    {
                        request = await ReadRequestAsync(server, deadline.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        logger?.Debug("[SingleInstance] incomplete pipe message timed out");
                    }
                    catch (IOException ex)
                    {
                        logger?.Debug(ex, "[SingleInstance] pipe peer disconnected during a request");
                    }
                    finally
                    {
                        server.Disconnect();
                    }

                    if (request is { } complete && !ct.IsCancellationRequested) received(complete);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger?.Debug(ex, "[SingleInstance] pipe server iteration error");
                try { await Task.Delay(200, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    private static async Task<Request?> ReadRequestAsync(Stream stream, CancellationToken ct)
    {
        var verbBuffer = new byte[1];
        if (await ReadFieldAsync(stream, verbBuffer, ct).ConfigureAwait(false) != 1) return null;
        var verb = verbBuffer[0];
        if (verb == SignalShowWindow) return new Request(verb);
        if (verb is not (SignalRouteApp or SignalUnrouteApp)) return null;

        var length = new byte[sizeof(int)];
        if (await ReadFieldAsync(stream, length, ct).ConfigureAwait(false) != length.Length) return null;
        var path = await ReadStringAsync(stream, BitConverter.ToInt32(length), ct).ConfigureAwait(false);
        if (path == null) return null;
        if (verb == SignalUnrouteApp) return new Request(verb, path);

        // Older route clients close the pipe immediately after the path when no category is given.
        int read = await ReadFieldAsync(stream, length, ct).ConfigureAwait(false);
        if (read == 0) return new Request(verb, path);
        if (read != length.Length) return null;
        var category = await ReadStringAsync(stream, BitConverter.ToInt32(length), ct).ConfigureAwait(false);
        return category == null ? null : new Request(verb, path, category);
    }

    private static ValueTask<int> ReadFieldAsync(Stream stream, byte[] buffer, CancellationToken ct) =>
        stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken: ct);

    private static async Task<string?> ReadStringAsync(Stream stream, int length, CancellationToken ct)
    {
        if (length <= 0 || length > MaxRouteAppPayloadBytes) return null;
        var buffer = new byte[length];
        return await ReadFieldAsync(stream, buffer, ct).ConfigureAwait(false) == length
            ? Encoding.UTF8.GetString(buffer)
            : null;
    }

    private static void Dispatch(Request request, ILogger? logger) => Dispatcher.UIThread.Post(() =>
    {
        try
        {
            switch (request.Verb)
            {
                case SignalShowWindow:
                    ShowWindowRequested?.Invoke();
                    break;
                case SignalRouteApp:
                    RouteAppRequested?.Invoke(request.Path!, request.Category);
                    break;
                case SignalUnrouteApp:
                    UnrouteAppRequested?.Invoke(request.Path!);
                    break;
            }
        }
        catch (Exception ex) { logger?.Warning(ex, "[SingleInstance] request handler threw"); }
    });
}

#nullable enable

using VPNRouter.Core;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests.Fakes;

internal sealed class StubProcessScanner(params string[] processNames) : IProcessScanner
{
    public ScanResult ScanForProfile(Profile profile) =>
        new() { ProcessNames = [.. processNames], ScannedAt = DateTime.Now };
}

internal sealed class StubFirewallManager : IFirewallManager
{
    public int CreateBlockRulesCount;
    public int EnableBlockRulesCount;
    public int DisableBlockRulesCount;
    public int DeleteAllRulesCount;
    public int DisposeCount;

    public void CreateBlockRules(IEnumerable<string> processNames, bool isFullTunnel = true) => CreateBlockRulesCount++;
    public void EnableBlockRules() => EnableBlockRulesCount++;
    public void DisableBlockRules() => DisableBlockRulesCount++;
    public void DeleteAllRules() => DeleteAllRulesCount++;
    public void Dispose() => DisposeCount++;
}

internal sealed class StubProcessMonitor : IProcessMonitor
{
    public event EventHandler<ProcessEventArgs>? ProcessStarted;
    public event EventHandler<ProcessEventArgs>? ProcessStopped;
    public int StartCount;
    public int StopCount;
    public int DisposeCount;

    public void Start() => StartCount++;
    public void Stop() => StopCount++;
    public void Dispose() => DisposeCount++;

    public void RaiseDummy()
    {
        ProcessStarted?.Invoke(this, new());
        ProcessStopped?.Invoke(this, new());
    }
}

internal static class VpnEngineTestHarness
{
    public static AppSettings BuildSettings(
        string singBoxExePath,
        bool dnsLeakLockdown = false,
        string routingMode = "full",
        string activeProfile = "") =>
        new()
        {
            App = new AppConfig
            {
                ConfigMode = "generated",
                RoutingMode = routingMode,
                FlushDnsOnStart = false,
                BypassRussianTraffic = false,
                Subscriptions = [],
                DnsLeakLockdown = dnsLeakLockdown,
            },
            Vless = new VlessConfig
            {
                ActiveServer = "main",
                Servers =
                [
                    new()
                    {
                        Name = "main",
                        Server = "10.0.0.1",
                        Port = 443,
                        Uuid = "11111111-2222-3333-4444-555555555555",
                        Flow = "xtls-rprx-vision",
                        Security = "reality",
                        Reality = new VlessRealityConfig
                        {
                            Enabled = true,
                            ServerName = "www.cloudflare.com",
                            Fingerprint = "chrome",
                            PublicKey = "gDawCMB0X6iGXZkG8nZIFW5TaaW29x0DMzWijN-gc2A",
                            ShortId = "d86e92a0c6dd2271",
                        },
                    },
                ],
            },
            Tun = new TunSettings(),
            Dns = new DnsSettings { VpnDns = "https://1.1.1.1/dns-query" },
            SingBox = new SingBoxSettings
            {
                ExecutablePath = singBoxExePath,
                ClashApi = "127.0.0.1:65535",
            },
            Monitoring = new MonitoringSettings
            {
                HealthCheckInterval = 3600,
                MaxRestartAttempts = 5,
                RestartOnFailure = true,
            },
            ActiveProfile = activeProfile,
        };

    public static string CreateStubExe(string prefix = "vpnrouter-lifecycle-stub")
    {
        var path = Path.Combine(Path.GetTempPath(), $"{prefix}-{Guid.NewGuid():N}.exe");
        File.WriteAllText(path, "stub");
        return path;
    }

    public static FakeProcessRunner BuildTunCleanupFake() =>
        new FakeProcessRunner()
            .OnRun(
                r => r.ExecutablePath == "netsh"
                  && r.Arguments.Count >= 3
                  && r.Arguments[0] == "interface"
                  && r.Arguments[1] == "show",
                new ProcessResult(
                    ExitCode: 0,
                    Stdout: "Admin State    State          Type             Interface Name\r\n"
                          + "----------------------------------------------------------\r\n"
                          + "Enabled        Connected      Dedicated        Ethernet\r\n",
                    Stderr: "",
                    Duration: TimeSpan.FromMilliseconds(1),
                    TimedOut: false))
            .OnRun(
                r => r.ExecutablePath == "netsh"
                  && r.Arguments.Contains("admin=disabled"),
                new ProcessResult(
                    ExitCode: 5,
                    Stdout: "",
                    Stderr: "Adapter not found (synthetic)",
                    Duration: TimeSpan.FromMilliseconds(1),
                    TimedOut: false));

    public static (FakeProcessRunner runner, FakeProcessHandle handle) BuildSingBoxSpawnFake(int pid = 99001)
    {
        var handle = new FakeProcessHandle(pid);
        var runner = new FakeProcessRunner();
        runner.OnStart(_ => true, _ => handle);
        return (runner, handle);
    }

    public static (FakeProcessRunner runner, List<FakeProcessHandle> handles) BuildFreshSingBoxSpawnFake(
        int startPid = 99001, Action<int>? beforeSpawn = null)
    {
        var handles = new List<FakeProcessHandle>();
        var runner = new FakeProcessRunner();
        var nextPid = startPid;
        var attempts = 0;
        runner.OnStart(_ => true, _ =>
        {
            beforeSpawn?.Invoke(++attempts);
            var handle = new FakeProcessHandle(nextPid++);
            handles.Add(handle);
            return handle;
        });
        return (runner, handles);
    }

    public sealed class EngineCleanup(
        VpnEngine engine,
        string stubExe,
        IProcessRunner prevSingBoxRunner,
        IProcessRunner prevTunDiagRunner,
        bool restoreWarmupHttp = false,
        IHttpClient? prevWarmupHttp = null,
        bool restoreControllerTransport = false,
        IHttpClient? prevControllerTransport = null,
        string? previousDataDir = null,
        string? tempDataDir = null) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { engine.Stop(); } catch { }
            try { engine.Dispose(); } catch { }
            SingBoxManager.Runner = prevSingBoxRunner;
            TunAdapterDiagnostics.Runner = prevTunDiagRunner;
            if (restoreWarmupHttp) StartupPipeline.WarmupHttp = prevWarmupHttp;
            if (restoreControllerTransport) SingBoxManager.ControllerTransportForTests = prevControllerTransport;
            TunAdapterDiagnostics.ResetRemoveNetAdapterLatchForTests();
            try { File.Delete(stubExe); } catch { }
            if (previousDataDir != null) AppPaths.OverrideDataDir(previousDataDir);
            if (tempDataDir != null)
            {
                try { if (Directory.Exists(tempDataDir)) Directory.Delete(tempDataDir, recursive: true); }
                catch { }
            }
        }
    }
}

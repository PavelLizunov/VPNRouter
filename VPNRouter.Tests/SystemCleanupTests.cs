#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

/// <summary>
/// The cleanup command removes what VPNRouter leaves in Windows. Every system call here goes through a fake process
/// runner or a fake registry: no test touches the real firewall, services, DNS settings or registry.
/// </summary>
[Trait("Category", "Unit")]
[Trait("Layer", "Core")]
public sealed class SystemCleanupTests
{
    private const string OwnDriver = @"\??\C:\Program Files\VPNRouter\app\driver\mullvad-split-tunnel.sys";
    private const string MullvadDriver = @"\??\C:\Program Files\Mullvad VPN\resources\driver\mullvad-split-tunnel.sys";

    private sealed class FakeRegistry : ICleanupRegistry
    {
        private readonly List<string> _events;

        public FakeRegistry(List<string> events) => _events = events;

        public bool DnsState { get; set; }
        public bool RunValue { get; set; }
        public int RestoreCalls { get; private set; }
        public int RemoveCalls { get; private set; }
        public bool ThrowOnRestore { get; set; }

        public bool DnsHardeningStatePresent() => DnsState;

        public void RestoreDnsHardening()
        {
            RestoreCalls++;
            _events.Add("dns-restore");
            if (ThrowOnRestore) throw new InvalidOperationException("registry is locked");
            DnsState = false;
        }

        public bool AutostartValuePresent() => RunValue;

        public void RemoveAutostartValue()
        {
            RemoveCalls++;
            _events.Add("run-remove");
            RunValue = false;
        }
    }

    private sealed class Harness
    {
        public readonly List<string> Events = new();
        public readonly FakeProcessRunner Runner = new();
        public readonly FakeRegistry Registry;
        public readonly List<string> Rules = new();
        public readonly Dictionary<string, string> Services = new(StringComparer.OrdinalIgnoreCase);
        public int DeleteExitCode { get; set; }

        public Harness()
        {
            Registry = new FakeRegistry(Events);

            Runner.OnRun(r => IsNetsh(r) && r.Arguments.Contains("show"), _ =>
                Task.FromResult(new ProcessResult(0, BuildNetshOutput(Rules), string.Empty, TimeSpan.Zero, false)));

            Runner.OnRun(r => IsNetsh(r) && r.Arguments.Contains("delete"), r =>
            {
                var name = r.Arguments.First(a => a.StartsWith("name=", StringComparison.Ordinal))["name=".Length..];
                Events.Add("netsh-delete:" + name);
                Rules.Remove(name);
                return Task.FromResult(new ProcessResult(0, "Ok.", string.Empty, TimeSpan.Zero, false));
            });

            Runner.OnRun(r => IsSc(r, "query"), r =>
            {
                var name = r.Arguments[1];
                return Task.FromResult(Services.ContainsKey(name)
                    ? new ProcessResult(0, $"SERVICE_NAME: {name}\r\n        TYPE               : 1  KERNEL_DRIVER\r\n        STATE              : 1  STOPPED\r\n", string.Empty, TimeSpan.Zero, false)
                    : new ProcessResult(1060, "[SC] EnumQueryServicesStatus:OpenService FAILED 1060:\r\n\r\nThe specified service does not exist as an installed service.", string.Empty, TimeSpan.Zero, false));
            });

            Runner.OnRun(r => IsSc(r, "qc"), r =>
            {
                var name = r.Arguments[1];
                var bin = Services.TryGetValue(name, out var b) ? b : string.Empty;
                var stdout = string.IsNullOrEmpty(bin)
                    ? $"[SC] QueryServiceConfig SUCCESS\r\n\r\nSERVICE_NAME: {name}\r\n        TYPE               : 1  KERNEL_DRIVER\r\n"
                    : $"[SC] QueryServiceConfig SUCCESS\r\n\r\nSERVICE_NAME: {name}\r\n        TYPE               : 1  KERNEL_DRIVER\r\n        BINARY_PATH_NAME   : {bin}\r\n";
                return Task.FromResult(new ProcessResult(0, stdout, string.Empty, TimeSpan.Zero, false));
            });

            Runner.OnRun(r => IsSc(r, "stop"), r =>
            {
                Events.Add("sc-stop:" + r.Arguments[1]);
                return Task.FromResult(new ProcessResult(0, "STATE : 1  STOPPED", string.Empty, TimeSpan.Zero, false));
            });

            Runner.OnRun(r => IsSc(r, "delete"), r =>
            {
                var name = r.Arguments[1];
                Events.Add("sc-delete:" + name);
                if (DeleteExitCode == 0) Services.Remove(name);
                return Task.FromResult(new ProcessResult(DeleteExitCode, DeleteExitCode == 0 ? "[SC] DeleteService SUCCESS" : "[SC] DeleteService FAILED", string.Empty, TimeSpan.Zero, false));
            });
        }

        internal static readonly string ZapretBin = Path.Combine("test edition", "zapret", "bin");
        public SystemCleanup Create() => new(Runner, Registry, logger: null, scPath: "sc.exe")
        {
            SplitTunnelImage = OwnDriver[4..],
            ZapretPaths = () => new(ZapretBin, ZapretBin + "-protected"),
            OpenService = (name, writable) =>
            {
                if (!Services.TryGetValue(name, out var image)) return null;
                return new FakeRegistration(new(image, name == "zapret" ? 16u : 1u, 3))
                {
                    OnStop = () => Events.Add("sc-stop:" + name),
                    OnDelete = () =>
                    {
                        Events.Add("sc-delete:" + name);
                        if (DeleteExitCode != 0) throw new InvalidOperationException("Deletion failed");
                        Services.Remove(name);
                    }
                };
            }
        };

        private static bool IsNetsh(ProcessRequest r) => r.ExecutablePath == "netsh.exe";

        private static bool IsSc(ProcessRequest r, string verb) =>
            r.ExecutablePath == "sc.exe" && r.Arguments.Count > 0 && r.Arguments[0] == verb;

        private static string BuildNetshOutput(IEnumerable<string> names)
        {
            var sb = new StringBuilder();
            foreach (var n in names)
            {
                sb.AppendLine($"Rule Name:                            {n}");
                sb.AppendLine("----------------------------------------------------------------------");
                sb.AppendLine("Enabled:                              Yes");
                sb.AppendLine("Direction:                            Out");
                sb.AppendLine();
            }
            return sb.ToString();
        }
    }

    private static Harness WithEverything()
    {
        var h = new Harness();
        h.Rules.AddRange(new[]
        {
            "VPNRouter_Block_discord",
            "VPNRouter-DnsLockdown-UDP53",
            "0_VPNRouter-DnsLockdown-TunAllow",
            "Microsoft Edge (mDNS-Out)",
        });
        h.Registry.DnsState = true;
        h.Registry.RunValue = true;
        h.Services["mullvad-split-tunnel"] = OwnDriver;
        h.Services["zapret"] = "\"" + Path.Combine(Harness.ZapretBin + "-protected", "winws.exe") + "\" --wf-tcp=443";
        return h;
    }

    [Fact]
    public void DryRun_ReportsEverythingAndChangesNothing()
    {
        var h = WithEverything();

        var report = h.Create().Run(dryRun: true);

        Assert.True(report.DryRun);
        Assert.False(report.HasFailures);
        Assert.Equal(7, report.Count(CleanupOutcome.WouldRemove));
        Assert.Empty(h.Events);
        Assert.Equal(0, h.Registry.RestoreCalls);
        Assert.Equal(0, h.Registry.RemoveCalls);
        Assert.Equal(4, h.Rules.Count);
        Assert.Equal(2, h.Services.Count);
        Assert.DoesNotContain(h.Runner.RunCalls, c => c.Arguments.Contains("delete") || (c.Arguments.Count > 0 && c.Arguments[0] is "stop" or "delete"));
        Assert.Contains("nothing was changed", report.Format());
    }

    [Fact]
    public void Run_RemovesOnlyTheRulesWithProjectPrefixes()
    {
        var h = WithEverything();

        var report = h.Create().Run(dryRun: false);

        Assert.Equal(new[] { "Microsoft Edge (mDNS-Out)" }, h.Rules);
        Assert.Equal(3, report.Actions.Count(a => a.Area == "firewall" && a.Outcome == CleanupOutcome.Removed));
        Assert.DoesNotContain(h.Events, e => e.Contains("Microsoft Edge"));
        Assert.Equal(1, h.Events.Count(e => e == "netsh-delete:VPNRouter_Block_discord"));
    }

    [Fact]
    public void Run_LeavesAnotherVpnsSplitTunnelDriverAlone()
    {
        var h = WithEverything();
        h.Services["mullvad-split-tunnel"] = MullvadDriver;

        var report = h.Create().Run(dryRun: false);

        Assert.True(h.Services.ContainsKey("mullvad-split-tunnel"));
        Assert.DoesNotContain(h.Events, e => e.EndsWith("mullvad-split-tunnel", StringComparison.Ordinal));
        var action = Assert.Single(report.Actions, a => a.Area == "driver");
        Assert.Equal(CleanupOutcome.Skipped, action.Outcome);
        Assert.Contains("another program", action.Detail);
        Assert.False(report.HasFailures);
    }
}

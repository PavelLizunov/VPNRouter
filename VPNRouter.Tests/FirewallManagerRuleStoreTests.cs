using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

public sealed class FirewallManagerRuleStoreTests
{
    private sealed class FakeStore : IFirewallRuleStore
    {
        public List<(string Name, string Path, bool Enabled)> Added { get; } = new();
        public List<(IReadOnlyCollection<string> Names, bool Enabled)> Toggled { get; } = new();
        public List<IReadOnlyCollection<string>> Removed { get; } = new();
        public List<string> Existing { get; } = new();
        public bool Throw { get; set; }

        public int DisposeCount { get; private set; }
        public bool DisposedBeforeRemove { get; private set; }
        public Action? OnFind { get; set; }
        public void Dispose() => DisposeCount++;

        public bool AddOutboundBlockRule(string name, string programPath, bool enabled, string description)
        {
            if (Throw) throw new InvalidOperationException("com down");
            Added.Add((name, programPath, enabled));
            return true;
        }

        public List<FirewallRuleSpec> Specs { get; } = new();

        public bool AddRule(FirewallRuleSpec spec)
        {
            if (Throw) throw new InvalidOperationException("com down");
            Specs.Add(spec);
            return true;
        }

        public int SetEnabled(IReadOnlyCollection<string> names, bool enabled)
        {
            if (Throw) throw new InvalidOperationException("com down");
            Toggled.Add((names.ToList(), enabled));
            return names.Count;
        }

        public int Remove(IReadOnlyCollection<string> names)
        {
            if (DisposeCount > 0) DisposedBeforeRemove = true;
            if (Throw) throw new InvalidOperationException("com down");
            Removed.Add(names.ToList());
            return names.Count;
        }

        public List<string> FindByPrefixes(IReadOnlyList<string> prefixes)
        {
            OnFind?.Invoke();
            if (Throw) throw new InvalidOperationException("com down");
            return Existing.Where(n => prefixes.Any(p => n.StartsWith(p, StringComparison.OrdinalIgnoreCase))).ToList();
        }
    }

    private static string SelfExe()
    {
        using var self = Process.GetCurrentProcess();
        return self.ProcessName + ".exe";
    }

    private static FakeProcessRunner OkRunner()
    {
        var fake = new FakeProcessRunner();
        fake.OnRun(_ => true, new ProcessResult(0, "", "", TimeSpan.FromMilliseconds(2), false));
        return fake;
    }

    [Fact]
    public void DisposalCleansOnlyOwnedRulesAndStopsEveryRuleOperation()
    {
        var store = new FakeStore();
        var runner = OkRunner();
        var firewall = new FirewallManager(null, runner, store, name => $"fixture/{name}");
        firewall.UpdateCommittedProfile(["Editor.exe"], enabled: true);
        firewall.Dispose();
        firewall.Dispose();

        store.Existing.Add("VPNRouter_Block_NextSession");
        firewall.CleanupOrphanedRules();
        firewall.CreateBlockRules(["NextSession.exe"]);
        firewall.EnableBlockRules();
        firewall.DisableBlockRules();
        firewall.DeleteAllRules();
        Assert.False(firewall.DeleteRuleByName("VPNRouter_Block_NextSession"));
        Assert.Empty(firewall.FindRulesByPrefixes(["VPNRouter_Block_"]));
        Assert.Single(store.Added);
        Assert.Equal("VPNRouter_Block_Editor", Assert.Single(Assert.Single(store.Removed)));
        Assert.Empty(store.Toggled);
        Assert.Empty(runner.RunCalls);
        Assert.False(store.DisposedBeforeRemove);
        Assert.Equal(1, store.DisposeCount);
    }

    [Fact]
    public async Task DisposalCannotRetireAnInFlightRuleStore()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var proceed = new ManualResetEventSlim();
        var store = new FakeStore();
        store.Existing.Add("VPNRouter_Block_Editor");
        store.OnFind = () =>
        {
            entered.SetResult();
            if (!proceed.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
        };
        var runner = OkRunner();
        using var firewall = new FirewallManager(null, runner, store);
        var token = TestContext.Current.CancellationToken;
        var read = Task.Run(() => firewall.FindRulesByPrefixes(["VPNRouter_"]), token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
        var dispose = Task.Run(() =>
        {
            disposing.SetResult();
            firewall.Dispose();
        }, token);
        try
        {
            await disposing.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            Assert.NotSame(dispose, await Task.WhenAny(dispose, Task.Delay(100, token)));
            Assert.Equal(0, store.DisposeCount);
        }
        finally { proceed.Set(); }
        Assert.Equal(store.Existing, await read);
        await dispose;
        Assert.Equal(1, store.DisposeCount);
        Assert.Empty(runner.RunCalls);
    }

    [Fact]
    public void BrokenStoreIsDisposedOnceBeforeTheNextOperationUsesNetsh()
    {
        var store = new FakeStore { Throw = true };
        var runner = OkRunner();
        var firewall = new FirewallManager(null, runner, store);
        Assert.Empty(firewall.FindRulesByPrefixes(["VPNRouter_"]));
        Assert.Equal(1, store.DisposeCount);
        store.Throw = false;
        firewall.CleanupOrphanedRules();
        firewall.Dispose();
        Assert.Equal(2, runner.RunCalls.Count);
        Assert.Equal(1, store.DisposeCount);
    }

    [Fact]
    public void RepeatedNativeScansKeepRuleNamesAndBoundThreadAllocations()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows Firewall is Windows-only");
        if (!OperatingSystem.IsWindows()) return;
        using var store = Assert.IsType<ComFirewallRuleStore>(ComFirewallRuleStore.TryCreate(Serilog.Log.Logger));
        string[] all = [string.Empty];
        var names = store.FindByPrefixes(all);
        Assert.True(store.LastScanUsedNativeSnapshot);
        string[] none = ["VPNRouter_nonexistent_scan_fixture_"];
        for (int i = 0; i < 3; i++) Assert.Empty(store.FindByPrefixes(none));

        // The rejected dynamic visitor allocated over 20 KiB per rule. Measure
        // only this thread so concurrent tests and GC cannot mask regressions.
        const int scans = 8;
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < scans; i++)
            Assert.Empty(store.FindByPrefixes(none));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.InRange(allocated, 0L, scans * (65536L + 2048L * names.Count));
        Assert.True(store.LastScanUsedNativeSnapshot);
        store.Dispose();
        Assert.Throws<ObjectDisposedException>(() => store.FindByPrefixes(none));
        Assert.Throws<ObjectDisposedException>(() => store.SetEnabled([], true));
        Assert.Throws<ObjectDisposedException>(() => store.Remove([]));
    }

    [Fact]
    public void CommittedProfile_UpdatesExecutableScopeAndDisabledStateWithoutRemovingDnsRules()
    {
        var store = new FakeStore();
        store.Existing.AddRange(["VPNRouter_Block_stale", FirewallManager.DnsLockdownUdp53Rule]);
        var runner = OkRunner();
        using var firewall = new FirewallManager(null, runner, store, name => $"fixture/{name}");

        firewall.UpdateCommittedProfile(["OldApp.exe", "oldapp.exe", "wild*.exe"], enabled: true);
        firewall.EnableBlockRules();
        Assert.Equal(new[] { "VPNRouter_Block_OldApp" }, store.Toggled[^1].Names);

        firewall.UpdateCommittedProfile(["NewApp.exe"], enabled: true);
        Assert.Contains("VPNRouter_Block_OldApp", store.Removed[^1]);
        Assert.Equal(("VPNRouter_Block_NewApp", "fixture/NewApp.exe", false), store.Added[^1]);
        firewall.EnableBlockRules();
        Assert.Equal(new[] { "VPNRouter_Block_NewApp" }, store.Toggled[^1].Names);

        firewall.UpdateCommittedProfile(["NewApp.exe"], enabled: false);
        Assert.Contains("VPNRouter_Block_NewApp", store.Removed[^1]);
        firewall.EnableBlockRules();
        Assert.Empty(store.Toggled[^1].Names);
        Assert.Equal(2, store.Added.Count);
        Assert.All(store.Removed, rules => Assert.DoesNotContain(FirewallManager.DnsLockdownUdp53Rule, rules));
        Assert.Empty(runner.RunCalls);
    }

    [Fact]
    public void WithAStore_RulesAreAddedTogglesAndRemovedWithoutStartingNetsh()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "FirewallManager is Windows-only");
        var store = new FakeStore();
        var runner = OkRunner();

        using var fw = new FirewallManager(null, runner, store);
        fw.CreateBlockRules(new[] { SelfExe() });
        fw.EnableBlockRules();
        fw.DisableBlockRules();
        fw.DeleteAllRules();

        var added = Assert.Single(store.Added);
        Assert.False(added.Enabled);
        Assert.StartsWith("VPNRouter_Block_", added.Name);
        Assert.Equal(2, store.Toggled.Count);
        Assert.True(store.Toggled[0].Enabled);
        Assert.False(store.Toggled[1].Enabled);
        Assert.Equal(new[] { added.Name }, store.Toggled[0].Names);
        Assert.Equal(new[] { added.Name }, Assert.Single(store.Removed));
        Assert.DoesNotContain(runner.RunCalls, c => c.Arguments.Contains("add") || c.Arguments.Contains("set") || c.Arguments.Contains("delete"));
    }

    [Fact]
    public void WithAStore_OrphanedRulesAreFoundAndRemovedThroughIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "FirewallManager is Windows-only");
        var store = new FakeStore();
        store.Existing.AddRange(new[] { "VPNRouter_Block_old", "Unrelated rule", "0_VPNRouter-DnsLockdown-LoopbackAllow" });

        using var fw = new FirewallManager(null, OkRunner(), store);
        fw.CleanupOrphanedRules();

        Assert.Equal(new[] { "VPNRouter_Block_old", "0_VPNRouter-DnsLockdown-LoopbackAllow" }, Assert.Single(store.Removed));
    }

    [Fact]
    public void WhenTheStoreFails_TheManagerFallsBackToNetshAndKeepsWorking()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "FirewallManager is Windows-only");
        var store = new FakeStore { Throw = true };
        var runner = OkRunner();

        using var fw = new FirewallManager(null, runner, store);
        fw.CreateBlockRules(new[] { SelfExe() });
        fw.DisableBlockRules();
        fw.DeleteAllRules();

        Assert.Empty(store.Added);
        Assert.Contains(runner.RunCalls, c => c.Arguments.Contains("add") && c.Arguments.Any(a => a.StartsWith("program=", StringComparison.OrdinalIgnoreCase)));
        Assert.Contains(runner.RunCalls, c => c.Arguments.Contains("delete"));
    }

    [Fact]
    public void ComStore_AddsTogglesFindsAndRemovesARealRule()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows Firewall is Windows-only");
        Assert.SkipUnless(new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent())
            .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator), "needs an elevated process");

        using var store = ComFirewallRuleStore.TryCreate(Serilog.Log.Logger);
        Assert.NotNull(store);
        var name = "VPNRouter_Block_TestRule_" + Guid.NewGuid().ToString("N");
        try
        {
            Assert.True(store!.AddOutboundBlockRule(name, @"C:\Windows\System32\notepad.exe", enabled: false, "VPNRouter test"));
            Assert.Contains(name, store.FindByPrefixes(new[] { "VPNRouter_Block_TestRule_" }));
            Assert.Equal(1, store.SetEnabled(new[] { name }, true));
            Assert.Equal(1, store.SetEnabled(new[] { name }, false));
        }
        finally
        {
            store!.Remove(new[] { name });
        }

        Assert.DoesNotContain(name, store.FindByPrefixes(new[] { "VPNRouter_Block_TestRule_" }));
    }
}

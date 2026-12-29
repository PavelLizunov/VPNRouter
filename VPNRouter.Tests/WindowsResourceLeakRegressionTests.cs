#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Serilog;
using VPNRouter.App.ViewModels;
using VPNRouter.App.Views.Pages;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public sealed class WindowsResourceLeakRegressionTests
{
    private sealed class CountingFirewallStore : IFirewallRuleStore
    {
        public bool ThrowOnCall { get; set; }
        public int DisposeCount { get; private set; }
        public List<string> CallOrder { get; } = new();

        public void Dispose()
        {
            DisposeCount++;
            CallOrder.Add("dispose");
        }

        public bool AddOutboundBlockRule(string name, string programPath, bool enabled, string description)
        {
            CallOrder.Add("add-block");
            if (ThrowOnCall) throw new InvalidOperationException("simulated com failure");
            return true;
        }

        public bool AddRule(FirewallRuleSpec spec)
        {
            CallOrder.Add("add-rule");
            if (ThrowOnCall) throw new InvalidOperationException("simulated com failure");
            return true;
        }

        public int SetEnabled(IReadOnlyCollection<string> names, bool enabled)
        {
            CallOrder.Add("set-enabled");
            if (ThrowOnCall) throw new InvalidOperationException("simulated com failure");
            return names.Count;
        }

        public int Remove(IReadOnlyCollection<string> names)
        {
            CallOrder.Add("remove");
            if (ThrowOnCall) throw new InvalidOperationException("simulated com failure");
            return names.Count;
        }

        public List<string> FindByPrefixes(IReadOnlyList<string> prefixes)
        {
            CallOrder.Add("find");
            if (ThrowOnCall) throw new InvalidOperationException("simulated com failure");
            return new List<string>();
        }
    }

    private static void ForceFullGc()
    {
        for (int i = 0; i < 3; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CreateDetachedPanelWithDataContext(MainWindowViewModel vm)
    {
        var panel = new AssistantSetupPanel { DataContext = vm };
        return new WeakReference(panel);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AttachDetachAndReassignDataContext(MainWindowViewModel vm)
    {
        var panel = new AssistantSetupPanel { DataContext = vm };
        var window = new Window { Width = 360, Height = 400, Content = panel };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.Content = null;
        Dispatcher.UIThread.RunJobs();
        window.Close();
        Dispatcher.UIThread.RunJobs();

        panel.DataContext = null;
        panel.DataContext = vm;
        return new WeakReference(panel);
    }

    [AvaloniaFact]
    public void AssistantSetupPanel_DataContextChangedWhileDetached_DoesNotRetainInstance()
    {
        var previousDir = AppPaths.DataDir;
        var tempDir = Directory.CreateTempSubdirectory("vr-assistant-leak-");
        try
        {
            AppPaths.OverrideDataDir(tempDir.FullName);
            var settings = new AppSettings();
            settings.App.ConfigMode = "subscribe";
            settings.App.Subscriptions = [new() { Url = "https://ninitux.com/sub/synthetic-leak-check", Enabled = true }];
            var store = new InMemorySettingsStore();
            store.Save(settings, AppPaths.ConfigYamlPath);

            using var logger = new LoggerConfiguration().CreateLogger();
            using var vm = new MainWindowViewModel(store, logger);

            var preAttachRefs = Enumerable.Range(0, 5)
                .Select(_ => CreateDetachedPanelWithDataContext(vm))
                .ToList();
            var postDetachRefs = Enumerable.Range(0, 5)
                .Select(_ => AttachDetachAndReassignDataContext(vm))
                .ToList();

            // Clear Avalonia's single-slot last-focused/active window cache without referencing any test panel.
            var neutral = new Window { Width = 100, Height = 100, Content = new Button { Content = "X" } };
            neutral.Show();
            ((Button)neutral.Content).Focus();
            Dispatcher.UIThread.RunJobs();
            neutral.Close();
            Dispatcher.UIThread.RunJobs();
            neutral = null;

            ForceFullGc();
            Dispatcher.UIThread.RunJobs();
            ForceFullGc();

            Assert.Equal(0, preAttachRefs.Count(r => r.IsAlive));
            Assert.Equal(0, postDetachRefs.Count(r => r.IsAlive));

            // Positive control: attaching still binds and reacts to ViewModel changes.
            var livePanel = new AssistantSetupPanel { DataContext = vm };
            var liveWindow = new Window { Width = 360, Height = 400, Content = livePanel };
            liveWindow.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                Assert.True(livePanel.IsVisible);
                vm.Subscriptions.Single().Enabled = false;
                Dispatcher.UIThread.RunJobs();
                Assert.False(livePanel.IsVisible);
            }
            finally
            {
                liveWindow.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            AppPaths.OverrideDataDir(previousDir);
            try { tempDir.Delete(recursive: true); } catch { }
        }
    }

    [Fact]
    public void FirewallManager_Dispose_DeletesManagedRulesBeforeDisposingRuleStore()
    {
        var store = new CountingFirewallStore();
        var runner = new FakeProcessRunner().OnRun(_ => true, new ProcessResult(0, "", "", TimeSpan.FromMilliseconds(1), false));

        var fw = new FirewallManager(null, runner, store, name => $"fixture/{name}");
        fw.UpdateCommittedProfile(["ProbeApp.exe"], enabled: true);
        Assert.Equal(0, store.DisposeCount);

        fw.Dispose();
        fw.Dispose(); // idempotent

        Assert.Equal(1, store.DisposeCount);
        int removeIndex = store.CallOrder.LastIndexOf("remove");
        int disposeIndex = store.CallOrder.IndexOf("dispose");
        Assert.True(removeIndex >= 0 && disposeIndex > removeIndex,
            $"Expected DeleteAllRules to remove rules via COM store before disposing it; order was [{string.Join(", ", store.CallOrder)}]");
    }

    [Fact]
    public void FirewallManager_ComFailureFallback_DisposesStoreImmediately()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "FirewallManager is Windows-only");
        var store = new CountingFirewallStore { ThrowOnCall = true };
        var runner = new FakeProcessRunner().OnRun(_ => true, new ProcessResult(0, "", "", TimeSpan.FromMilliseconds(1), false));

        using var fw = new FirewallManager(null, runner, store, name => $"fixture/{name}");
        _ = fw.FindRulesByPrefixes(["VPNRouter_Block_"]);

        Assert.Equal(1, store.DisposeCount);
    }

    [Fact]
    public void ComFirewallRuleStore_RepeatedReadOnlyEnumerations_ReleaseComObjectsDeterministically()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows Firewall COM API is Windows-only");
        if (!OperatingSystem.IsWindows()) return;

        using var logger = new LoggerConfiguration().CreateLogger();

        // Verify double-dispose idempotence and ObjectDisposedException guard.
        var disposedCheck = ComFirewallRuleStore.TryCreate(logger);
        Assert.NotNull(disposedCheck);
        disposedCheck!.Dispose();
        disposedCheck.Dispose();
        Assert.Throws<ObjectDisposedException>(() => disposedCheck.FindByPrefixes(["VPNRouter_NonExistent_LeakCheck_"]));

        // Warmup 5 read-only calls to initialize COM runtime / FirewallAPI.dll caches.
        for (int i = 0; i < 5; i++)
        {
            using var warm = Assert.IsType<ComFirewallRuleStore>(ComFirewallRuleStore.TryCreate(logger));
            _ = warm.FindByPrefixes(["VPNRouter_NonExistent_LeakCheck_"]);
            Assert.True(warm.LastEnumerationUsedDirectEnumVariant,
                "Expected ComFirewallRuleStore to enumerate rules via direct IEnumVARIANT (DISPID -4) for deterministic snapshot release.");
        }

        ForceFullGc();
        using var proc = Process.GetCurrentProcess();
        proc.Refresh();
        long beforePrivateBytes = proc.PrivateMemorySize64;

        // 50 consecutive read-only COM enumerations WITHOUT forcing GC between calls.
        for (int i = 0; i < 50; i++)
        {
            using var store = Assert.IsType<ComFirewallRuleStore>(ComFirewallRuleStore.TryCreate(logger));
            _ = store.FindByPrefixes(["VPNRouter_NonExistent_LeakCheck_"]);
            Assert.True(store.LastEnumerationUsedDirectEnumVariant);
        }

        proc.Refresh();
        long afterPrivateBytes = proc.PrivateMemorySize64;
        double deltaMb = (afterPrivateBytes - beforePrivateBytes) / 1048576.0;

        // Prior to deterministic COM RCW + IEnumVARIANT release, 30 calls grew PrivateBytes by +57 MB (+1.9 MB/call).
        Assert.True(deltaMb < 25.0,
            $"Expected deterministic COM RCW + IEnumVARIANT release to keep 50-call PrivateBytes growth < 25 MB without forced GC, observed {deltaMb:F2} MB.");
    }
}

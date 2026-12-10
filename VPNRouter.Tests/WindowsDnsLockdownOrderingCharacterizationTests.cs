#nullable enable

#if PLATFORM_WINDOWS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public sealed class WindowsDnsLockdownOrderingCharacterizationTests : IDisposable
{
    private readonly IProcessRunner _previousRunner = FirewallManager.Runner;

    private static readonly FieldInfo EffectiveField = typeof(WindowsDnsHardening).GetField(
        "_lockdownEffective", BindingFlags.NonPublic | BindingFlags.Static)!;

    public void Dispose()
    {
        FirewallManager.Runner = _previousRunner;
        EffectiveField.SetValue(null, false);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EnableThenDisable_RunInCallOrder_EvenWhenEnableIsSlow(bool disableSetting)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows firewall commands only.");

        var commands = new List<string>();
        var gate = new object();
        var firstAddEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstAdd = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lastDelete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deletes = 0;

        var runner = new FakeProcessRunner().OnRun(_ => true, async request =>
        {
            var op = request.Arguments.Contains("add") ? "add" : "delete";
            bool first;
            lock (gate)
            {
                first = commands.Count == 0;
                commands.Add(op);
                if (op == "delete" && ++deletes == FirewallManager.DnsLockdownRuleNames.Length)
                    lastDelete.TrySetResult();
            }

            if (first)
            {
                firstAddEntered.TrySetResult(true);
                await releaseFirstAdd.Task;
            }

            return new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, false);
        });

        FirewallManager.Runner = runner;
        EffectiveField.SetValue(null, false);

        var settings = new AppSettings();
        settings.App.DnsLeakLockdown = true;

        try
        {
            WindowsDnsHardening.ReconcileLockdownForHealth(tunnelServing: true, settings);
            await firstAddEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            settings.App.DnsLeakLockdown = !disableSetting;
            WindowsDnsHardening.ReconcileLockdownForHealth(tunnelServing: disableSetting, settings);

            lock (gate)
                Assert.DoesNotContain("delete", commands);
        }
        finally
        {
            releaseFirstAdd.TrySetResult(true);
        }

        await lastDelete.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);

        lock (gate)
        {
            Assert.True(commands.Count(c => c == "delete") >= 9, "The disable never completed.");
            Assert.True(commands.LastIndexOf("add") < commands.IndexOf("delete"),
                "Every add must finish before the first delete.");
        }
    }
}
#endif

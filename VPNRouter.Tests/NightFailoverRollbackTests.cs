#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public sealed class NightFailoverRollbackTests
{
#pragma warning disable CS0618
#pragma warning restore CS0618

    private static AppSettings CreateTestSettings(string activeServerName, string candidateServerName) =>
        new()
        {
            App = new AppConfig
            {
                ConfigMode = "generated",
                RoutingMode = "split",
                FlushDnsOnStart = false,
                BypassRussianTraffic = false,
                Subscriptions = new List<SubscriptionEntry>(),
            },
            Vless = new VlessConfig
            {
                ActiveServer = activeServerName,
                Servers = new List<VlessServerEntry>
                {
                    new()
                    {
                        Name = activeServerName,
                        Server = "10.0.0.1",
                        Port = 443,
                        Uuid = Guid.NewGuid().ToString(),
                        Flow = "xtls-rprx-vision",
                        Security = "reality",
                    },
                    new()
                    {
                        Name = candidateServerName,
                        Server = "10.0.0.2",
                        Port = 443,
                        Uuid = Guid.NewGuid().ToString(),
                        Flow = "xtls-rprx-vision",
                        Security = "reality",
                    }
                }
            },
            Tun = new TunSettings(),
            Dns = new DnsSettings(),
            SingBox = new SingBoxSettings(),
            Monitoring = new MonitoringSettings(),
            ActiveProfile = "TestProfile",
        };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleDeadConfigAsync_WhenRestartAwaits_AndCommittedIntentBumpsGenerationAndSetsSelectionC_RetainsSelectionC_AndDoesNotSaveStore(bool restartResult)
    {
        var sameSettings = CreateTestSettings("server-a", "server-b");
        var store = new InMemorySettingsStore();

        long generation = 1;
        var restartStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var restartTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var failover = new AutoFailoverEngine(
            sameSettings,
            new ConfigSanityCheck(),
            restart: async (ct) =>
            {
                restartStarted.TrySetResult(true);
                return await restartTcs.Task;
            },
            store: store)
        {
            IsCurrentIntent = () => generation == 1
        };

        var handleTask = failover.HandleDeadConfigAsync("probe failed", CancellationToken.None);

        await restartStarted.Task;
        Assert.Equal("server-b", sameSettings.Vless.ActiveServer);

        generation++;
        sameSettings.Vless.ActiveServer = "server-c";
        sameSettings.App.ActiveSubscriptionServer = "server-c";

        restartTcs.SetResult(restartResult);
        var outcome = await handleTask;

        Assert.False(outcome.Switched);
        Assert.Null(outcome.NewActiveServer);
        Assert.Null(outcome.UserFacingMessage);

        Assert.Equal("server-c", sameSettings.Vless.ActiveServer);
        Assert.Equal("server-c", sameSettings.App.ActiveSubscriptionServer);

        Assert.Equal(0, store.SaveCount);
    }
}

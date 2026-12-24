using System.Collections.Generic;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public class SettingsMigratorAppsModeTests
{
    [Fact]
    public void Migrate_FromV0_RunsAllSteps_LandsOnV3()
    {
        var s = new AppSettings { SchemaVersion = 0 };
        s.CustomApps.Add("Slack.exe");

        var migrated = SettingsMigrator.Migrate(s, from: 0, to: 3);

        Assert.Equal(3, migrated.SchemaVersion);
        Assert.Single(migrated.App.RoutingAppsInclude);
        Assert.Equal("Slack.exe", migrated.App.RoutingAppsInclude[0]);
    }
}

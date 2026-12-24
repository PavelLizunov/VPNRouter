#nullable enable

using System;
using System.IO;
using VPNRouter.Core.Localization;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public sealed class UpdateCheckerDowngradeTests
{
    [Fact]
    public void BackupConfigForDowngrade_ExistingConfig_CreatesExactPrivateCopy()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"vpnrouter-downgrade-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var config = Path.Combine(dir, "config.yaml");
        const string contents = "schema_version: 8\napp:\n  language: ru\n";
        File.WriteAllText(config, contents);

        try
        {
            var backup = UpdateChecker.BackupConfigForDowngrade("2.49.2", config);

            Assert.NotNull(backup);
            Assert.True(File.Exists(backup));
            Assert.Equal(contents, File.ReadAllText(backup!));
            Assert.Contains("before-downgrade-to-2.49.2", backup, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

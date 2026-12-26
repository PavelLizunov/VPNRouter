#nullable enable

using System;
using System.IO;
using VPNRouter.Core.Localization;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public sealed class UpdateCheckerDowngradeTests
{
    [Theory]
    [InlineData("2.49.3", "2.49.2", true)]
    [InlineData("2.49.3", "2.49.3", false)]
    [InlineData("2.49.3", "2.50.0", false)]
    public void IsVersionDowngrade_TargetRelation_ReturnsExpected(
        string current,
        string target,
        bool expected)
    {
        Assert.Equal(expected, UpdateChecker.IsVersionDowngrade(current, target));
    }

    [Fact]
    public void ShouldWriteInstallReceipt_Downgrade_ReturnsFalseForOldClientCompatibility()
    {
        Assert.False(UpdateChecker.ShouldWriteInstallReceipt("2.49.3", "2.49.2"));
        Assert.True(UpdateChecker.ShouldWriteInstallReceipt("2.49.3", "2.49.4"));
    }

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

    [Fact]
    public void BackupConfigForDowngrade_RechecksTheSavedPinBeforeWritingAnything()
    {
        var dir = Directory.CreateTempSubdirectory("vpnrouter-pinned-rollback-");
        try
        {
            var config = Path.Combine(dir.FullName, "config.yaml");
            File.WriteAllText(config, $"""
                schema_version: 8
                vless:
                  servers:
                    - name: pinned
                      protocol: hysteria2
                      server: edge.invalid
                      port: 443
                      hysteria_spki_sha256: "{new string('a', 64)}"
                """, System.Text.Encoding.UTF8);
            var original = File.ReadAllBytes(config);

            var early = Assert.Throws<InvalidOperationException>(
                () => UpdateChecker.CheckSavedConfigForDowngrade("2.53.2", config));
            var error = Assert.Throws<InvalidOperationException>(
                () => UpdateChecker.BackupConfigForDowngrade("2.53.2", config));
            Assert.Equal(early.Message, error.Message);
            Assert.Contains("Hysteria2", error.Message);
            Assert.Single(dir.GetFiles());
            Assert.Equal(original, File.ReadAllBytes(config));

            UpdateChecker.CheckSavedConfigForDowngrade("2.53.3-r2", config);
            var backup = UpdateChecker.BackupConfigForDowngrade("2.53.3-r2", config);
            Assert.NotNull(backup);
            Assert.Equal(original, File.ReadAllBytes(backup));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Downgrade_OnlyAnAbsentConfigMaySkipThePinCheck()
    {
        var dir = Directory.CreateTempSubdirectory("vpnrouter-rollback-check-");
        try
        {
            var config = Path.Combine(dir.FullName, "config.yaml");
            UpdateChecker.CheckSavedConfigForDowngrade("2.53.2", config);
            Assert.Null(UpdateChecker.BackupConfigForDowngrade("2.53.2", config));
            const string broken = "vless: [invalid";
            File.WriteAllText(config, broken);
            var error = Assert.Throws<InvalidOperationException>(
                () => UpdateChecker.CheckSavedConfigForDowngrade("2.53.2", config));
            Assert.Equal(Strings.RollbackConfigUnreadable, error.Message);
            Assert.Throws<InvalidOperationException>(
                () => UpdateChecker.BackupConfigForDowngrade("2.53.2", config));
            Assert.Single(dir.GetFiles());
            Assert.Equal(broken, File.ReadAllText(config));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void BackupConfigForDowngrade_InvalidVersion_FailsBeforeWriting()
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => UpdateChecker.BackupConfigForDowngrade("../../bad", "missing.yaml"));

        Assert.Equal(Strings.DowngradeInvalidVersion, ex.Message);
    }

    [Fact]
    public void DeleteInstallReceiptForDowngrade_RemovesStaleFailureMarker()
    {
        var dir = Directory.CreateTempSubdirectory("vpnrouter-receipt-");
        try
        {
            var receipt = Path.Combine(dir.FullName, ".update-installed-version");
            File.WriteAllText(receipt, "timestamp\n2.50.0\n");

            UpdateChecker.DeleteInstallReceiptForDowngrade(dir.FullName);

            Assert.False(File.Exists(receipt));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}

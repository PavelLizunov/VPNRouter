#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Core.Services.UpdateSources;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class UpdateCheckerTests
{
    [Fact]
    public void TryParseSemVer_RollingCandidate_DoubleDigit_NumericNotLexicographic()
    {
        Assert.True(UpdateChecker.TryParseSemVer("v2.35.0-r18", out var v));
        Assert.Equal(18, v.Rc);
    }

    [Theory]
    [InlineData("copy", 11, "old", "old")]
    [InlineData("launch", 12, "old", "new old")]
    [InlineData("restore", 13, null, "new")]
    [InlineData("success", 0, "new", "new")]
    public async Task MacUpdater_PreservesPreviousBundleUntilLaunch(
        string scenario, int expectedExit, string? expectedBundle, string launches)
    {
        if (!OperatingSystem.IsLinux()) return;
        var root = Directory.CreateTempSubdirectory("vpnrouter mac's ");
        try
        {
            var path = root.FullName;
            var stage = Directory.CreateDirectory(Path.Combine(path, "staged.app")).FullName;
            var target = Directory.CreateDirectory(Path.Combine(path, "installed.app")).FullName;
            File.WriteAllText(Path.Combine(stage, "version"), "new");
            File.WriteAllText(Path.Combine(target, "version"), "old");
            var log = Path.Combine(path, "update.log");
            var script = Path.Combine(path, "apply.sh");
            var commands = Path.Combine(path, "commands.sh");
            File.WriteAllText(commands, """
                xattr() { :; }
                ditto() { cp -R "$2" "$3" && [ "$scenario" != copy ]; }
                open() {
                  local version=$(cat "$1/version")
                  echo "$version" >> launches
                  [ "$version" = old ] || [ "$scenario" = success ]
                }
                mv() {
                  if [[ "$scenario" = restore && "$1" = */previous.app ]]; then return 1; fi
                  command mv "$@"
                }
                """);
            File.WriteAllText(script, UpdateChecker.BuildMacUpdateScript(stage, target, int.MaxValue, log, script));
            var start = new ProcessStartInfo("/bin/bash") { WorkingDirectory = path, UseShellExecute = false };
            start.ArgumentList.Add(script);
            start.Environment["BASH_ENV"] = commands;
            start.Environment["scenario"] = scenario;
            using var process = Process.Start(start)!;
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(25));
            Assert.Equal(expectedExit, process.ExitCode);
            Assert.Equal(launches, string.Join(" ", File.ReadAllLines(Path.Combine(path, "launches"))));
            Assert.False(File.Exists(script));
            Assert.Equal(expectedExit == 0, File.ReadAllText(log).Contains("Done."));
            if (expectedBundle == null)
            {
                Assert.False(Directory.Exists(target));
                var backup = Assert.Single(root.GetDirectories("installed.app.update.*"));
                Assert.Equal("old", File.ReadAllText(Path.Combine(backup.FullName, "previous.app", "version")));
                Assert.Contains("Backup retained", File.ReadAllText(log));
            }
            else
            {
                Assert.Equal(expectedBundle, File.ReadAllText(Path.Combine(target, "version")));
                Assert.Empty(root.GetDirectories("installed.app.update.*"));
            }
        }
        finally { root.Delete(true); }
    }
}

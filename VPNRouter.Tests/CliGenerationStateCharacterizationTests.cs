#nullable enable
using System;
using System.IO;
using System.Threading.Tasks;
using VPNRouter.CLI.Commands;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public class CliGenerationStateCharacterizationTests
{
    [Fact]
    public void OldGeneration_ClearCannotDeleteReplacement()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "VPNRouter_Test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var path = Path.Combine(tempDir, "state.json");
        var mutexName = "VPNRouter_StateFile_TestMutex_" + Guid.NewGuid().ToString("N");

        try
        {
            var genA = Guid.NewGuid();
            var genB = Guid.NewGuid();

            var stateB = new RunState
            {
                ActiveProfile = "ReplacementB",
                SingBoxPid = 2000,
                OwnerPid = 1000,
                RunGeneration = genB
            };

            StateFile.Write(stateB, path, mutexName);

            bool cleared = StateFile.ClearIfGeneration(genA, path, mutexName);
            Assert.False(cleared);

            Assert.True(File.Exists(path));
            var current = StateFile.Read(path, mutexName);
            Assert.NotNull(current);
            Assert.Equal(genB, current.RunGeneration);
            Assert.Equal("ReplacementB", current.ActiveProfile);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
    }
}

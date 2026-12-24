using System;
using System.Buffers.Binary;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public class PackagedRuntimePolicyTests
{
    [Theory]
    [InlineData(0, 0x81ED, false, true)] // root-owned regular 0755
    [InlineData(0, 0x41ED, true, true)]  // root-owned directory 0755
    [InlineData(1000, 0x81ED, false, false)]
    [InlineData(1000, 0x41ED, true, false)]
    [InlineData(0, 0x81FD, false, false)] // group writable
    [InlineData(0, 0x81EF, false, false)] // other writable
    [InlineData(0, 0x41FD, true, false)]
    [InlineData(0, 0x41EF, true, false)]
    [InlineData(0, 0xA1FF, false, false)] // symlink
    [InlineData(0, 0xA1FF, true, false)]
    [InlineData(0, 0x11ED, false, false)] // FIFO
    public void PackageMetadata_RequiresRootOwnedNonWritableRegularFileOrDirectory(
        int uid, int mode, bool directory, bool expected)
        => Assert.Equal(expected, SingBoxRuntimePolicy.IsTrustedPackageMetadata(0x7FF, (uint)uid, (uint)mode, directory));
}

using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class WindowsPnpDeviceManagerTests
{
    private const string AdapterName = "VPNRouter-TUN";
    private const string InterfaceId = "{55555555-5555-5555-5555-555555555555}";
    private const string InstanceId = @"SWD\Wintun\{77777777-7777-7777-7777-777777777777}";
    private static readonly NativeNetworkConnectionRecord IncompleteConnection = new(InterfaceId, AdapterName, null);

    [Fact]
    public void NativeLookup_RejectsNamesOutsideOwnedWhitelist()
    {
        var result = WindowsPnpDeviceManager.FindNetworkAdapterInstanceIds(
            "Other VPN", () => throw new InvalidOperationException("Unexpected connection read."),
            () => [], () => []);

        Assert.False(result.Success);
        Assert.Empty(result.InstanceIds);
        Assert.Contains("owned-name whitelist", result.Error);
    }

    [Fact]
    public void NativeLookup_IncompleteConnectionWithoutDeviceOrInterface_IsAlreadyAbsent()
    {
        var result = WindowsPnpDeviceManager.FindNetworkAdapterInstanceIds(
            AdapterName, () => [IncompleteConnection],
            () => [new(Guid.NewGuid(), InstanceId)],
            () => [new(Guid.NewGuid().ToString("B"), "Ethernet")]);

        Assert.True(result.Success, result.Error);
        Assert.Empty(result.InstanceIds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NativeLookup_IncompleteConnection_MatchesDevnodeByNetworkGuid(bool live)
    {
        var result = WindowsPnpDeviceManager.FindNetworkAdapterInstanceIds(
            AdapterName, () => [IncompleteConnection],
            () => [new(Guid.Parse(InterfaceId), InstanceId)],
            () => live ? [new(InterfaceId, AdapterName)] : []);

        Assert.True(result.Success, result.Error);
        Assert.Equal(InstanceId, Assert.Single(result.InstanceIds));
    }

    [Fact]
    public void NativeLookup_IncompleteConnectionWithInvalidInterfaceId_FailsClosed()
    {
        var result = WindowsPnpDeviceManager.FindNetworkAdapterInstanceIds(
            AdapterName, () => [IncompleteConnection with { ConnectionId = "invalid" }],
            () => throw new InvalidOperationException("Unexpected fallback."), () => []);

        Assert.False(result.Success);
        Assert.Empty(result.InstanceIds);
        Assert.Contains("invalid interface GUID", result.Error);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(AdapterName, false)]
    [InlineData("Other VPN", true)]
    public void NativeLookup_DevnodeWithoutInterfaceId_RequiresEvidenceOfUnrelatedName(
        string? registeredName, bool canProveAbsence)
    {
        var result = WindowsPnpDeviceManager.FindNetworkAdapterInstanceIds(
            AdapterName, () => [IncompleteConnection],
            () => [new(null, InstanceId, registeredName)], () => []);

        Assert.Equal(canProveAbsence, result.Success);
        Assert.Empty(result.InstanceIds);
    }

    [Theory]
    [InlineData(InterfaceId, AdapterName, false)]
    [InlineData(InterfaceId, "Different alias", true)]
    [InlineData("{99999999-9999-9999-9999-999999999999}", AdapterName, true)]
    public void NativeLookup_IncompleteConnectionWithUnmatchedLiveInterface_FailsClosed(
        string liveInterfaceId, string liveName, bool hasWintunMatch)
    {
        var result = WindowsPnpDeviceManager.FindNetworkAdapterInstanceIds(
            AdapterName, () => [IncompleteConnection],
            () => hasWintunMatch ? [new(Guid.Parse(InterfaceId), InstanceId)] : [],
            () => [new(liveInterfaceId, liveName)]);

        Assert.False(result.Success);
        Assert.Empty(result.InstanceIds);
        Assert.Contains("live Windows interface", result.Error);
    }

    [Fact]
    public void NativeLookup_IncompleteConnectionWithAmbiguousWintunDevices_FailsClosed()
    {
        var interfaceId = Guid.Parse(InterfaceId);
        var result = WindowsPnpDeviceManager.FindNetworkAdapterInstanceIds(
            AdapterName, () => [IncompleteConnection],
            () => [new(interfaceId, InstanceId), new(interfaceId, @"SWD\Wintun\{aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa}")],
            () => []);

        Assert.False(result.Success);
        Assert.Empty(result.InstanceIds);
        Assert.Contains("Multiple Wintun devnodes", result.Error);
    }

    [Fact]
    public void NativeLookup_IncompleteConnectionWithUnavailableDeviceInventory_FailsClosed()
    {
        var result = WindowsPnpDeviceManager.FindNetworkAdapterInstanceIds(
            AdapterName, () => [IncompleteConnection],
            () => throw new UnauthorizedAccessException("Device inventory is unavailable."), () => []);

        Assert.False(result.Success);
        Assert.Empty(result.InstanceIds);
        Assert.Contains("UnauthorizedAccessException", result.Error);
    }

#if PLATFORM_WINDOWS
    [Fact]
    public void NativeLookup_IncompleteSyntheticConnection_ReadsRealWindowsInventory()
    {
        var adapterName = $"sing-box-tun-{Guid.NewGuid():N}";
        var result = WindowsPnpDeviceManager.FindNetworkAdapterInstanceIds(
            adapterName, () => [new(Guid.NewGuid().ToString("B"), adapterName, null)]);

        Assert.True(result.Success, result.Error);
        Assert.Empty(result.InstanceIds);
    }
#endif

    [Fact]
    public void NativeLookup_ForeignPnpMappingFailsClosed()
    {
        var result = WindowsPnpDeviceManager.FindNetworkAdapterInstanceIds(
            "VPNRouter-TUN",
            () => new[]
            {
                new NativeNetworkConnectionRecord(
                    "{77777777-7777-7777-7777-777777777777}",
                    "VPNRouter-TUN",
                    @"ROOT\NET\TAILSCALE"),
            }, () => throw new InvalidOperationException("Unexpected fallback."), () => []);

        Assert.False(result.Success);
        Assert.Empty(result.InstanceIds);
        Assert.Contains(@"SWD\Wintun\{GUID}", result.Error);
    }

    [Fact]
    public void NativeLookup_RegistryReadFailureFailsClosed()
    {
        var result = WindowsPnpDeviceManager.FindNetworkAdapterInstanceIds(
            "VPNRouter-TUN",
            () => throw new UnauthorizedAccessException("blocked"), () => [], () => []);

        Assert.False(result.Success);
        Assert.Empty(result.InstanceIds);
        Assert.Contains("UnauthorizedAccessException", result.Error);
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
#if PLATFORM_WINDOWS
using System.ComponentModel;
using System.Net.NetworkInformation;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
#endif

namespace VPNRouter.Core.Services;

internal readonly record struct NativePnpRemovalResult(
    bool Success,
    bool RestartRequired,
    int ErrorCode);

internal enum NativePnpPresence
{
    Present,
    Absent,
    Error,
}

internal readonly record struct NativePnpPresenceResult(
    NativePnpPresence Presence,
    uint ConfigManagerResult);

internal readonly record struct NativePnpLookupResult(
    bool Success,
    IReadOnlyList<string> InstanceIds,
    string? Error);

internal readonly record struct NativeNetworkConnectionRecord(
    string? ConnectionId,
    string? Name,
    string? PnpInstanceId);

internal readonly record struct NativeWintunDevice(Guid? InterfaceId, string InstanceId, string? RegisteredName = null);

internal readonly record struct NativeNetworkInterface(string Id, string Name);

internal static class WindowsPnpDeviceManager
{
    private const string WintunEnumerator = @"SWD\Wintun";
    private const string NetworkConnectionsRegistryPath =
        @"SYSTEM\CurrentControlSet\Control\Network\{4D36E972-E325-11CE-BFC1-08002BE10318}";
    private static readonly IntPtr InvalidHandleValue = new(-1);
    private const uint CrSuccess = 0;
    private const uint CrNoSuchDevNode = 0x0000000D;
    private const uint CmLocateDevNodePhantom = 0x00000001;

    internal static NativePnpLookupResult FindNetworkAdapterInstanceIds(string adapterName)
    {
#if PLATFORM_WINDOWS
        return FindNetworkAdapterInstanceIds(adapterName, ReadNetworkConnections);
#else
        return new(false, Array.Empty<string>(), "Native network-adapter lookup is Windows-only.");
#endif
    }

#if PLATFORM_WINDOWS
    internal static NativePnpLookupResult FindNetworkAdapterInstanceIds(
        string adapterName, Func<IReadOnlyList<NativeNetworkConnectionRecord>> readConnections) =>
        FindNetworkAdapterInstanceIds(adapterName, readConnections, ReadWintunDevices, ReadNetworkInterfaces);
#endif

    internal static NativePnpLookupResult FindNetworkAdapterInstanceIds(
        string adapterName,
        Func<IReadOnlyList<NativeNetworkConnectionRecord>> readConnections,
        Func<IReadOnlyList<NativeWintunDevice>> readWintunDevices,
        Func<IReadOnlyList<NativeNetworkInterface>> readNetworkInterfaces)
    {
        if (!IsOwnedAdapterName(adapterName))
        {
            return new(false, Array.Empty<string>(), "Adapter name is outside the owned-name whitelist.");
        }

        try
        {
            var ids = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            IReadOnlyList<NativeWintunDevice>? wintunDevices = null;
            IReadOnlyList<NativeNetworkInterface>? networkInterfaces = null;
            foreach (var connection in readConnections())
            {
                if (!string.Equals(connection.Name, adapterName, StringComparison.OrdinalIgnoreCase))
                    continue;

                var id = connection.PnpInstanceId?.Trim();
                if (string.IsNullOrEmpty(id))
                {
                    if (!Guid.TryParseExact(connection.ConnectionId?.Trim(), "B", out var interfaceId) ||
                        interfaceId == Guid.Empty)
                    {
                        return new(false, Array.Empty<string>(),
                            "A Windows network connection without PnpInstanceID has an invalid interface GUID.");
                    }

                    var recovery = RecoverDeviceId(adapterName, interfaceId,
                        wintunDevices ??= readWintunDevices(), networkInterfaces ??= readNetworkInterfaces());
                    if (!recovery.Success) return recovery;
                    if (recovery.InstanceIds.Count == 0) continue;
                    id = recovery.InstanceIds[0];
                }

                if (!TryValidateOwnedWintunMapping(connection.ConnectionId, id))
                {
                    return new(false, Array.Empty<string>(),
                        "A matching Windows network connection is not mapped to its exact " +
                        @"SWD\Wintun\{GUID} PnpInstanceID.");
                }

                if (seen.Add(id)) ids.Add(id);
            }

            return new(true, ids, null);
        }
        catch (Exception ex)
        {
            return new(false, Array.Empty<string>(), $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private static NativePnpLookupResult RecoverDeviceId(
        string adapterName, Guid interfaceId, IReadOnlyList<NativeWintunDevice> wintunDevices,
        IReadOnlyList<NativeNetworkInterface> networkInterfaces)
    {
        if (wintunDevices.Any(device => device.InterfaceId is null &&
                (device.RegisteredName is null ||
                 string.Equals(device.RegisteredName, adapterName, StringComparison.OrdinalIgnoreCase))))
        {
            return new(false, Array.Empty<string>(), "A possible Wintun match has no verified interface GUID.");
        }

        var matches = wintunDevices.Where(device => device.InterfaceId == interfaceId)
            .Select(device => device.InstanceId).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (matches.Length > 1)
            return new(false, Array.Empty<string>(), "Multiple Wintun devnodes match the network interface GUID.");

        foreach (var adapter in networkInterfaces)
        {
            var sameName = string.Equals(adapter.Name, adapterName, StringComparison.OrdinalIgnoreCase);
            var sameInterface = Guid.TryParse(adapter.Id, out var id) && id == interfaceId;
            if (sameName != sameInterface || (sameInterface && matches.Length == 0))
            {
                return new(false, Array.Empty<string>(),
                    "A live Windows interface cannot be matched to the exact Wintun devnode.");
            }
        }

        return new(true, matches, null);
    }

    private static bool IsOwnedAdapterName(string? adapterName)
    {
        if (string.Equals(adapterName, "VPNRouter-TUN", StringComparison.OrdinalIgnoreCase))
            return true;
        if (string.Equals(adapterName, "sing-box-tun", StringComparison.OrdinalIgnoreCase))
            return true;
        if (adapterName == null ||
            !adapterName.StartsWith("sing-box-tun-", StringComparison.OrdinalIgnoreCase))
            return false;

        var suffix = adapterName["sing-box-tun-".Length..];
        return suffix.Length > 0 &&
               suffix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    }

    private static bool TryValidateOwnedWintunMapping(
        string? connectionId,
        string pnpInstanceId)
    {
        const string prefix = WintunEnumerator + @"\";
        if (string.IsNullOrWhiteSpace(connectionId) ||
            !Guid.TryParseExact(connectionId.Trim(), "B", out _) ||
            !pnpInstanceId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            !Guid.TryParseExact(pnpInstanceId[prefix.Length..], "B", out _))
        {
            return false;
        }

        return true;
    }

#if PLATFORM_WINDOWS
    private static readonly Guid NetworkAdapterClass = new("4d36e972-e325-11ce-bfc1-08002be10318");
    // Wintun stores its adapter name in this property when it creates a device.
    private static readonly DevPropKey WintunNameProperty = new(new("3361c968-2f2e-4660-b47e-699cdc4c32b9"), 3);
    private const int ErrorNoMoreItems = 259;
    private const int MaxDeviceIdLength = 200;
    private const uint DicsFlagGlobal = 1;
    private const uint DiregDriver = 2;
    private const uint KeyQueryValue = 1;
    private const uint DevPropTypeString = 0x12;

    private static IReadOnlyList<NativeNetworkConnectionRecord> ReadNetworkConnections()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Windows network connections are Windows-only.");

        using var root = Registry.LocalMachine.OpenSubKey(NetworkConnectionsRegistryPath);
        if (root == null)
            throw new InvalidOperationException(
                $"Windows network-connections key is unavailable: HKLM\\{NetworkConnectionsRegistryPath}");

        var connections = new List<NativeNetworkConnectionRecord>();
        foreach (var connectionId in root.GetSubKeyNames())
        {
            using var connection = root.OpenSubKey($@"{connectionId}\Connection");
            if (connection == null) continue;

            connections.Add(new(
                connectionId,
                connection.GetValue("Name") as string,
                connection.GetValue("PnpInstanceID") as string));
        }

        return connections;
    }

    private static IReadOnlyList<NativeNetworkInterface> ReadNetworkInterfaces() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Select(adapter => new NativeNetworkInterface(adapter.Id, adapter.Name)).ToArray();

    private static IReadOnlyList<NativeWintunDevice> ReadWintunDevices()
    {
        var adapterClass = NetworkAdapterClass;
        // Match Wintun's enumeration of present and phantom devices.
        var deviceInfoSet = SetupDiGetClassDevsW(ref adapterClass, WintunEnumerator, IntPtr.Zero, 0);
        if (deviceInfoSet == InvalidHandleValue)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not enumerate Wintun devices.");

        try
        {
            var devices = new List<NativeWintunDevice>();
            for (uint index = 0; ; index++)
            {
                var info = new SpDevInfoData { Size = (uint)Marshal.SizeOf<SpDevInfoData>() };
                if (!SetupDiEnumDeviceInfo(deviceInfoSet, index, ref info))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == ErrorNoMoreItems) return devices;
                    throw new Win32Exception(error, "Could not read a Wintun device.");
                }

                var instance = new StringBuilder(MaxDeviceIdLength);
                if (!SetupDiGetDeviceInstanceIdW(deviceInfoSet, ref info, instance, (uint)instance.Capacity, out _))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not read a Wintun device ID.");

                var interfaceId = ReadWintunInterfaceId(deviceInfoSet, ref info);
                var registeredName = interfaceId is null ? ReadWintunRegisteredName(deviceInfoSet, ref info) : null;
                devices.Add(new(interfaceId, instance.ToString(), registeredName));
            }
        }
        finally
        {
            _ = SetupDiDestroyDeviceInfoList(deviceInfoSet);
        }
    }

    private static Guid? ReadWintunInterfaceId(IntPtr deviceInfoSet, ref SpDevInfoData info)
    {
        var key = SetupDiOpenDevRegKey(deviceInfoSet, ref info, DicsFlagGlobal, 0, DiregDriver, KeyQueryValue);
        if (key == InvalidHandleValue) return null;

        using var handle = new SafeRegistryHandle(key, ownsHandle: true);
        using var driver = RegistryKey.FromHandle(handle);
        return Guid.TryParse(driver.GetValue("NetCfgInstanceId") as string, out var interfaceId) &&
               interfaceId != Guid.Empty ? interfaceId : null;
    }

    private static string? ReadWintunRegisteredName(IntPtr deviceInfoSet, ref SpDevInfoData info)
    {
        var name = new byte[1024];
        if (!SetupDiGetDevicePropertyW(deviceInfoSet, ref info, in WintunNameProperty,
                out var type, name, (uint)name.Length, out var size, 0) ||
            type != DevPropTypeString || size < 2 || size > name.Length || size % 2 != 0 ||
            name[size - 1] != 0 || name[size - 2] != 0)
        {
            return null;
        }

        var value = Encoding.Unicode.GetString(name, 0, (int)size).TrimEnd('\0').Trim();
        return value.Length > 0 && !value.Contains('\0') ? value : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct DevPropKey(Guid propertySet, uint propertyId)
    {
        public readonly Guid PropertySet = propertySet;
        public readonly uint PropertyId = propertyId;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr SetupDiGetClassDevsW(
        ref Guid classGuid, string enumerator, IntPtr parentWindow, uint flags);

    [DllImport("setupapi.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, uint index, ref SpDevInfoData data);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInstanceIdW(
        IntPtr deviceInfoSet, ref SpDevInfoData data, StringBuilder instanceId, uint capacity, out uint requiredSize);

    [DllImport("setupapi.dll", SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr SetupDiOpenDevRegKey(
        IntPtr deviceInfoSet, ref SpDevInfoData data, uint scope, uint profile, uint keyType, uint access);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDevicePropertyW(
        IntPtr deviceInfoSet, ref SpDevInfoData data, in DevPropKey propertyKey, out uint propertyType,
        [Out] byte[] buffer, uint capacity, out uint requiredSize, uint flags);
#endif

    internal static NativePnpRemovalResult RemoveDevice(string instanceId)
    {
        var deviceInfoSet = SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
        if (deviceInfoSet == InvalidHandleValue)
            return new(false, false, Marshal.GetLastWin32Error());

        try
        {
            var deviceInfo = new SpDevInfoData
            {
                Size = (uint)Marshal.SizeOf<SpDevInfoData>(),
            };
            if (!SetupDiOpenDeviceInfoW(
                    deviceInfoSet, instanceId, IntPtr.Zero, 0, ref deviceInfo))
            {
                return new(false, false, Marshal.GetLastWin32Error());
            }

            if (!DiUninstallDevice(
                    IntPtr.Zero, deviceInfoSet, ref deviceInfo, 0, out var restartRequired))
            {
                return new(false, restartRequired, Marshal.GetLastWin32Error());
            }

            return new(true, restartRequired, 0);
        }
        finally
        {
            _ = SetupDiDestroyDeviceInfoList(deviceInfoSet);
        }
    }

    internal static NativePnpPresenceResult QueryPresence(string instanceId)
    {
        // Include phantom devnodes: Wintun rejects creation while a non-present record still exists.
        var result = CMLocateDevNodeW(out _, instanceId, CmLocateDevNodePhantom);
        return result switch
        {
            CrSuccess => new(NativePnpPresence.Present, result),
            CrNoSuchDevNode => new(NativePnpPresence.Absent, result),
            _ => new(NativePnpPresence.Error, result),
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDevInfoData
    {
        internal uint Size;
        internal Guid ClassGuid;
        internal uint DeviceInstance;
        internal UIntPtr Reserved;
    }

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern IntPtr SetupDiCreateDeviceInfoList(
        IntPtr classGuid,
        IntPtr parentWindow);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true,
        ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiOpenDeviceInfoW(
        IntPtr deviceInfoSet,
        string deviceInstanceId,
        IntPtr parentWindow,
        uint openFlags,
        ref SpDevInfoData deviceInfoData);

    [DllImport("newdev.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DiUninstallDevice(
        IntPtr parentWindow,
        IntPtr deviceInfoSet,
        ref SpDevInfoData deviceInfoData,
        uint flags,
        [MarshalAs(UnmanagedType.Bool)] out bool restartRequired);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode,
        EntryPoint = "CM_Locate_DevNodeW", ExactSpelling = true)]
    private static extern uint CMLocateDevNodeW(
        out uint deviceInstance,
        string deviceInstanceId,
        uint flags);
}

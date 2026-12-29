#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace VPNRouter.Core.Services;

/// <summary>
/// Minimal, fail-safe managed reader for Windows Shell Link (<c>.lnk</c>, MS-SHLLINK) local target paths.
/// Returns <c>true</c> only when a complete, unambiguous local file path is extracted from <c>LinkInfo</c>
/// (either Unicode offsets or pure-ASCII ANSI offsets); on any other format (network paths, relative-only
/// links, non-ASCII ANSI codepage, truncated or malformed bytes) it returns <c>false</c> so callers fall
/// back to Windows Shell COM (<c>WScript.Shell</c>).
/// </summary>
internal static class ShellLinkReader
{
    private const int HeaderSize = 0x4C;
    private const uint FlagHasLinkTargetIdList = 0x00000001;
    private const uint FlagHasLinkInfo = 0x00000002;
    private const uint LinkInfoFlagVolumeIdAndLocalBasePath = 0x00000001;

    // 00021401-0000-0000-C000-000000000046 (IShellLink CLSID)
    private static ReadOnlySpan<byte> ShellLinkClsid =>
    [
        0x01, 0x14, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46
    ];

    internal static bool TryReadLocalTarget(string lnkPath, out string targetPath)
    {
        targetPath = string.Empty;
        try
        {
            var info = new FileInfo(lnkPath);
            if (!info.Exists || info.Length < HeaderSize || info.Length > 256 * 1024)
                return false;
            var data = File.ReadAllBytes(lnkPath);
            return TryReadLocalTarget(data, out targetPath);
        }
        catch
        {
            return false;
        }
    }

    internal static bool TryReadLocalTarget(ReadOnlySpan<byte> data, out string targetPath)
    {
        targetPath = string.Empty;
        if (data.Length < HeaderSize)
            return false;

        if (BinaryPrimitives.ReadUInt32LittleEndian(data[0..4]) != HeaderSize)
            return false;

        if (!data.Slice(4, 16).SequenceEqual(ShellLinkClsid))
            return false;

        uint linkFlags = BinaryPrimitives.ReadUInt32LittleEndian(data[20..24]);
        if ((linkFlags & FlagHasLinkInfo) == 0)
            return false;

        int pos = HeaderSize;
        if ((linkFlags & FlagHasLinkTargetIdList) != 0)
        {
            if (pos + 2 > data.Length)
                return false;
            ushort idListSize = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(pos, 2));
            pos += 2 + idListSize;
        }

        if (pos + 28 > data.Length)
            return false;

        int linkInfoStart = pos;
        uint linkInfoSize = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(linkInfoStart, 4));
        uint linkInfoHeaderSize = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(linkInfoStart + 4, 4));
        uint linkInfoFlags = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(linkInfoStart + 8, 4));

        if (linkInfoSize < 28 || linkInfoHeaderSize < 28 || linkInfoHeaderSize > linkInfoSize)
            return false;
        if ((long)linkInfoStart + linkInfoSize > data.Length)
            return false;
        if ((linkInfoFlags & LinkInfoFlagVolumeIdAndLocalBasePath) == 0)
            return false;

        var linkInfo = data.Slice(linkInfoStart, (int)linkInfoSize);

        if (linkInfoHeaderSize >= 36)
        {
            uint localBasePathOffsetUnicode = BinaryPrimitives.ReadUInt32LittleEndian(linkInfo.Slice(28, 4));
            uint commonPathSuffixOffsetUnicode = BinaryPrimitives.ReadUInt32LittleEndian(linkInfo.Slice(32, 4));
            if (localBasePathOffsetUnicode > 0 &&
                TryReadUtf16Z(linkInfo, localBasePathOffsetUnicode, out var basePath) &&
                basePath.Length > 0)
            {
                if (commonPathSuffixOffsetUnicode == 0)
                {
                    targetPath = basePath;
                    return true;
                }
                if (TryReadUtf16Z(linkInfo, commonPathSuffixOffsetUnicode, out var suffix))
                {
                    targetPath = suffix.Length == 0 ? basePath : basePath + suffix;
                    return true;
                }
                return false;
            }
        }

        uint localBasePathOffset = BinaryPrimitives.ReadUInt32LittleEndian(linkInfo.Slice(16, 4));
        uint commonPathSuffixOffset = BinaryPrimitives.ReadUInt32LittleEndian(linkInfo.Slice(24, 4));
        if (localBasePathOffset == 0 ||
            !TryReadAsciiZ(linkInfo, localBasePathOffset, out var asciiBase) ||
            asciiBase.Length == 0)
            return false;

        if (commonPathSuffixOffset == 0)
        {
            targetPath = asciiBase;
            return true;
        }

        if (!TryReadAsciiZ(linkInfo, commonPathSuffixOffset, out var asciiSuffix))
            return false;

        targetPath = asciiSuffix.Length == 0 ? asciiBase : asciiBase + asciiSuffix;
        return true;
    }

    private static bool TryReadAsciiZ(ReadOnlySpan<byte> buf, uint offset, out string value)
    {
        value = string.Empty;
        if (offset >= (uint)buf.Length) return false;

        int start = (int)offset;
        int end = start;
        while (end < buf.Length && buf[end] != 0)
        {
            // Any non-ASCII byte requires Windows ACP decoding; fall back to COM rather than guessing.
            if (buf[end] >= 0x80) return false;
            end++;
        }

        if (end >= buf.Length) return false; // Missing NUL terminator
        value = end == start ? string.Empty : Encoding.ASCII.GetString(buf.Slice(start, end - start));
        return true;
    }

    private static bool TryReadUtf16Z(ReadOnlySpan<byte> buf, uint offset, out string value)
    {
        value = string.Empty;
        if (offset >= (uint)buf.Length) return false;

        int start = (int)offset;
        int end = start;
        while (end + 1 < buf.Length && (buf[end] != 0 || buf[end + 1] != 0))
            end += 2;

        if (end + 1 >= buf.Length) return false; // Missing UTF-16 NUL terminator
        value = end == start ? string.Empty : Encoding.Unicode.GetString(buf.Slice(start, end - start));
        return true;
    }
}

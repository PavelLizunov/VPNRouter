#nullable enable

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using VPNRouter.Core.Services;
using Xunit;

using P = VPNRouter.Core.Services.SplitTunnelDriverProtocol;

namespace VPNRouter.Tests;

public class SplitTunnelProtocolTests
{
    private static ulong U64(byte[] b, int off) => BitConverter.ToUInt64(b, off);
    private static ushort U16(byte[] b, int off) => BitConverter.ToUInt16(b, off);

    [Fact]
    public void BuildAddresses_OrderIsTunnelThenInternet_NotSwapped()
    {
        var tun = IPAddress.Parse("1.1.1.1");
        var inet = IPAddress.Parse("2.2.2.2");

        var buf = P.BuildAddresses(tun, inet, null, null);

        Assert.Equal(new byte[] { 1, 1, 1, 1 }, buf[0..4]);
        Assert.Equal(new byte[] { 2, 2, 2, 2 }, buf[4..8]);
    }

    private const int ConfigHeader = 16;
    private const int ConfigEntry = 16;

    [Fact]
    public void BuildConfiguration_ThreePaths_OffsetsAreStringRegionRelative_AndCumulative()
    {
        string[] paths =
        {
            @"\Device\HarddiskVolume2\a.exe",
            @"\Device\HarddiskVolume2\bb.exe",
            @"\Device\HarddiskVolume3\ccc.exe",
        };
        var wide = new byte[3][];
        for (int i = 0; i < 3; i++) wide[i] = Encoding.Unicode.GetBytes(paths[i]);

        var buf = P.BuildConfiguration(paths);

        Assert.Equal(3UL, U64(buf, 0));

        int blobBase = ConfigHeader + ConfigEntry * 3;
        int runningOff = 0;
        for (int i = 0; i < 3; i++)
        {
            int entryOff = ConfigHeader + ConfigEntry * i;
            Assert.Equal((ulong)runningOff, U64(buf, entryOff));
            Assert.Equal((ushort)wide[i].Length, U16(buf, entryOff + 8));
            Assert.Equal(paths[i], Encoding.Unicode.GetString(buf, blobBase + runningOff, wide[i].Length));
            runningOff += wide[i].Length;
        }

        Assert.Equal((ulong)(blobBase + runningOff), U64(buf, 8));
        Assert.Equal(blobBase + runningOff, buf.Length);
    }

    private static byte[] Event(uint id, byte[] body)
    {
        var buf = new byte[16 + body.Length];
        BitConverter.GetBytes(id).CopyTo(buf, 0);
        BitConverter.GetBytes((ulong)body.Length).CopyTo(buf, 8);
        body.CopyTo(buf, 16);
        return buf;
    }

    private static byte[] Wide(string s) => Encoding.Unicode.GetBytes(s);

    [Fact]
    public void ParseEventBuffer_ImageLengthBeyondBuffer_ClampsInsteadOfOverrunning()
    {
        var body = new byte[14 + 8];
        BitConverter.GetBytes((ulong)1).CopyTo(body, 0);
        BitConverter.GetBytes((uint)P.SplittingReason.ByConfig).CopyTo(body, 8);
        BitConverter.GetBytes((ushort)200).CopyTo(body, 12);
        Wide("AB").CopyTo(body, 14);

        var ev = P.ParseEventBuffer(Event(0u, body));
        Assert.Equal(P.SplitTunnelEventKind.Splitting, ev.Kind);
        Assert.True(ev.Image.Length <= 4);
    }
}


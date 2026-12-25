using System.Runtime.InteropServices;

namespace VPNRouter.Core.Services;

// Linux UAPI (linux/stat.h). Keep the full 256-byte result buffer even
// though both callers only inspect fields in its original prefix.
internal static class LinuxStatx
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct StatxTimestamp
    {
        public long tv_sec;
        public uint tv_nsec;
        public int __pad;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct StatxStruct
    {
        public uint stx_mask;
        public uint stx_blksize;
        public ulong stx_attributes;
        public uint stx_nlink;
        public uint stx_uid;
        public uint stx_gid;
        public ushort stx_mode;
        public ushort __spare0;
        public ulong stx_ino;
        public ulong stx_size;
        public ulong stx_blocks;
        public ulong stx_attributes_mask;
        public StatxTimestamp stx_atime;
        public StatxTimestamp stx_btime;
        public StatxTimestamp stx_ctime;
        public StatxTimestamp stx_mtime;
        public uint stx_rdev_major;
        public uint stx_rdev_minor;
        public uint stx_dev_major;
        public uint stx_dev_minor;
        // Bytes 144..255 include newer kernel fields and reserved space.
        public ulong spare2_0;
        public ulong spare2_1;
        public ulong spare2_2;
        public ulong spare2_3;
        public ulong spare2_4;
        public ulong spare2_5;
        public ulong spare2_6;
        public ulong spare2_7;
        public ulong spare2_8;
        public ulong spare2_9;
        public ulong spare2_10;
        public ulong spare2_11;
        public ulong spare2_12;
        public ulong spare2_13;
    }

    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    internal static extern int Read(
        int dirfd,
        string pathname,
        int flags,
        uint mask,
        out StatxStruct statxbuf);
}

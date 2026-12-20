package com.vpnrouter.leakprobe;

public final class NativeProbe {
    static {
        System.loadLibrary("probe");
    }

    private NativeProbe() {}

    public static native String probeSoBindTcp(
            String iface, String host, int port, String path, int timeoutMs);

    public static native String probeUdpDns(
            String iface, String dnsIp, int dnsPort, String qname, int timeoutMs);
}

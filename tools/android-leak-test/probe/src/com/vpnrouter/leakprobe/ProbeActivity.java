package com.vpnrouter.leakprobe;

import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.net.ConnectivityManager;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.os.Build;
import android.os.Bundle;
import android.util.Log;

import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.nio.charset.StandardCharsets;

public final class ProbeActivity extends Activity {
    private static final String TAG = "LeakProbe";
    private static final String MARKER = "VPN_RELAY_OK";
    private static final int TIMEOUT_MS = 3500;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        final Intent intent = getIntent();
        final String token = extra(intent, "token", "default");
        final String role = extra(intent, "role", "unknown");
        final String targetIp = extra(intent, "target_ip", "203.0.113.10");
        final int targetPort = intent == null ? 80 : intent.getIntExtra("target_port", 80);
        final String dnsIp = extra(intent, "dns_ip", "172.19.0.2");
        final String dnsName = extra(intent, "dns_name", "leakcheck.vpnrouter.test");
        final String tunIface = extra(intent, "tun_iface", "tun0");

        new Thread(() -> {
            String defaultTcp = probeJavaTcp(null, targetIp, targetPort,
                    "/probe/" + role + "/" + token + "/default");
            String defaultDns = NativeProbe.probeUdpDns(
                    "", dnsIp, 53, role + "-default-" + token + "." + dnsName, TIMEOUT_MS);
            String soBindTcp = NativeProbe.probeSoBindTcp(
                    tunIface, targetIp, targetPort,
                    "/probe/" + role + "/" + token + "/sobind", TIMEOUT_MS);
            String soBindDns = NativeProbe.probeUdpDns(
                    tunIface, dnsIp, 53, role + "-sobind-" + token + "." + dnsName, TIMEOUT_MS);
            String vpnNetBindTcp = probeVpnNetworkBindTcp(
                    targetIp, targetPort, "/probe/" + role + "/" + token + "/netbind");

            String json = "{"
                    + "\"pkg\":" + q(getPackageName())
                    + ",\"uid\":" + android.os.Process.myUid()
                    + ",\"sdk\":" + Build.VERSION.SDK_INT
                    + ",\"role\":" + q(role)
                    + ",\"token\":" + q(token)
                    + ",\"defaultTcp\":" + q(defaultTcp)
                    + ",\"defaultDns\":" + q(defaultDns)
                    + ",\"soBindTcp\":" + q(soBindTcp)
                    + ",\"soBindDns\":" + q(soBindDns)
                    + ",\"vpnNetBindTcp\":" + q(vpnNetBindTcp)
                    + "}";

            writeResultFile(token, json);
            Log.i(TAG, "PROBE_RESULT " + json);
            runOnUiThread(this::finish);
        }, "leak-probe").start();
    }

    private void writeResultFile(String token, String json) {
        try {
            File out = new File(getFilesDir(), "result-" + token + ".json");
            try (FileOutputStream fos = new FileOutputStream(out)) {
                fos.write(json.getBytes(StandardCharsets.UTF_8));
                fos.flush();
            }
        } catch (Exception e) {
            Log.w(TAG, "Failed to write result file: " + e);
        }
    }

    private String probeVpnNetworkBindTcp(String host, int port, String path) {
        try {
            ConnectivityManager cm = (ConnectivityManager) getSystemService(Context.CONNECTIVITY_SERVICE);
            if (cm == null) return "ERR:no_cm";
            Network[] networks = cm.getAllNetworks();
            Network vpnNet = null;
            for (Network net : networks) {
                NetworkCapabilities caps = cm.getNetworkCapabilities(net);
                if (caps != null && caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN)) {
                    vpnNet = net;
                    break;
                }
            }
            if (vpnNet == null) return "NO_VPN_NET";
            return probeJavaTcp(vpnNet, host, port, path);
        } catch (Exception e) {
            return "ERR:" + e.getClass().getSimpleName() + ":" + safeMsg(e.getMessage());
        }
    }

    private static String probeJavaTcp(Network network, String host, int port, String path) {
        try (Socket socket = new Socket()) {
            if (network != null) {
                network.bindSocket(socket);
            }
            socket.connect(new InetSocketAddress(host, port), TIMEOUT_MS);
            socket.setSoTimeout(TIMEOUT_MS);
            String req = "GET " + path + " HTTP/1.1\r\nHost: leakcheck.vpnrouter.test\r\nConnection: close\r\n\r\n";
            OutputStream out = socket.getOutputStream();
            out.write(req.getBytes(StandardCharsets.US_ASCII));
            out.flush();

            InputStream in = socket.getInputStream();
            byte[] buf = new byte[512];
            int total = 0;
            while (total < buf.length) {
                int n = in.read(buf, total, buf.length - total);
                if (n <= 0) break;
                total += n;
            }
            String body = new String(buf, 0, total, StandardCharsets.UTF_8);
            if (body.contains(MARKER)) return "OK";
            return "ERR:no_marker:" + total;
        } catch (Exception e) {
            return "ERR:" + e.getClass().getSimpleName() + ":" + safeMsg(e.getMessage());
        }
    }

    private static String extra(Intent intent, String key, String fallback) {
        if (intent == null) return fallback;
        String value = intent.getStringExtra(key);
        return (value == null || value.isEmpty()) ? fallback : value;
    }

    private static String safeMsg(String s) {
        if (s == null) return "";
        String clean = s.replace('\n', ' ').replace('\r', ' ');
        return clean.length() > 80 ? clean.substring(0, 80) : clean;
    }

    private static String q(String value) {
        if (value == null) return "\"\"";
        StringBuilder sb = new StringBuilder(value.length() + 2);
        sb.append('"');
        for (int i = 0; i < value.length(); i++) {
            char c = value.charAt(i);
            if (c == '"' || c == '\\') {
                sb.append('\\').append(c);
            } else if (c >= 0x20) {
                sb.append(c);
            }
        }
        sb.append('"');
        return sb.toString();
    }
}

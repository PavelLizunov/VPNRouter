package com.ninitux.vpnrouter;

import java.util.HashMap;
import java.util.Map;
import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

final class AndroidPathPolicy {
    // Remain offline until libbox has installed the first physical interface.
    static final class Verification {
        private long network;
        private long revision;
        private boolean verified;

        boolean networkChanged(long handle) {
            if (network == handle) return false;
            network = handle;
            invalidate();
            return true;
        }

        void invalidate() {
            revision++;
            verified = false;
        }

        boolean offline() { return network <= 0; }
        long revision() { return revision; }
        boolean verified() { return verified; }

        void confirm(long startedOn) {
            if (!offline() && revision == startedOn) verified = true;
        }
    }

    final String group, original, ipv6;
    volatile String selected;
    boolean usingIpv6;
    private long originalAt, ipv6At, lastSuccess;
    private boolean recovering;

    long begin(long now) {
        return Math.max(now, Math.max(originalAt, ipv6At) + 1);
    }

    void invalidate() {
        lastSuccess = 0;
        recovering = false;
    }

    private AndroidPathPolicy(String group, String prefix) {
        this.group = group;
        original = prefix + "-base";
        ipv6 = prefix + "-ipv6";
    }

    static Map<String, AndroidPathPolicy> read(String json) throws JSONException {
        Map<String, AndroidPathPolicy> pairs = new HashMap<>();
        if (!json.contains("vpnrouter-path-")) return pairs;
        JSONArray rows = new JSONObject(json).getJSONArray("outbounds");
        Map<String, String> types = new HashMap<>();
        for (int i = 0; i < rows.length(); i++) {
            JSONObject row = rows.getJSONObject(i);
            types.put(row.optString("tag"), row.optString("type"));
        }
        for (int i = 0; i < rows.length(); i++) {
            JSONObject row = rows.getJSONObject(i);
            if (!"selector".equals(row.optString("type"))) continue;
            String group = row.optString("tag");
            AndroidPathPolicy pair = new AndroidPathPolicy(group, "vpnrouter-path-" + i);
            JSONArray members = row.optJSONArray("outbounds");
            if (members != null && members.length() == 2 &&
                    pair.original.equals(members.optString(0)) && pair.ipv6.equals(members.optString(1)) &&
                    "vless".equals(types.get(pair.original)) && "vless".equals(types.get(pair.ipv6)))
                pairs.put(group, pair);
        }
        return pairs;
    }

    void sample(String tag, long seconds, int delay) {
        long time = delay > 0 ? seconds : 0;
        if (original.equals(tag)) originalAt = time;
        if (ipv6.equals(tag)) ipv6At = time;
    }

    boolean freshIpv6(long since) { return ipv6At >= since; }
    boolean freshOriginal(long since) { return originalAt >= since; }

    boolean needsMore(long since) {
        return !freshIpv6(since) || (recovering && lastSuccess == 0 && !freshOriginal(since));
    }

    String choose(long since) {
        if (freshIpv6(since)) {
            if (recovering && !usingIpv6 && (lastSuccess == 0 || lastSuccess == ipv6At) && freshOriginal(since)) {
                lastSuccess = ipv6At;
                return original;
            }
            recovering = false;
            return ipv6;
        }
        lastSuccess = 0;
        if (!freshOriginal(since)) return null;
        if (usingIpv6) recovering = true;
        return original;
    }
}

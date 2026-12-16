package com.ninitux.vpnrouter;

public final class AndroidPathPolicyTest {
    private static void check(boolean ok) {
        if (!ok) throw new AssertionError("Unexpected VPN path");
    }

    public static void main(String[] args) throws Exception {
        String config = """
            {"outbounds":[
                {"type":"selector","tag":"proxy","outbounds":["vpnrouter-path-0-base","vpnrouter-path-0-ipv6"]},
                {"type":"vless","tag":"vpnrouter-path-0-base","detour":"chain-entry"},
                {"type":"vless","tag":"vpnrouter-path-0-ipv6"}]}
            """;
        check(AndroidPathPolicy.read(config.replace("vless", "direct")).isEmpty());
        check(AndroidPathPolicy.read("{}").isEmpty());
        AndroidPathPolicy pair = AndroidPathPolicy.read(config).get("proxy");
        pair.sample(pair.ipv6, 10, 30);
        pair.sample(pair.original, 10, 10);
        check(pair.ipv6.equals(pair.choose(10)));
        pair.usingIpv6 = true;
        check(pair.choose(11) == null);
        pair.sample(pair.original, 11, 10);
        check(pair.original.equals(pair.choose(11)));
        pair.usingIpv6 = false;
        pair.sample(pair.ipv6, 12, 45);
        pair.sample(pair.original, 12, 20);
        check(pair.original.equals(pair.choose(12)));
        check(pair.original.equals(pair.choose(12)));
        pair.sample(pair.ipv6, 13, 30);
        check(pair.ipv6.equals(pair.choose(13)));
        pair.sample(pair.ipv6, 14, 0);
        check(pair.choose(14) == null);
    }
}

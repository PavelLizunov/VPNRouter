package com.ninitux.vpnrouter;

public final class AndroidPathPolicyTest {
    private static void check(boolean ok) {
        if (!ok) throw new AssertionError("Unexpected VPN path");
    }

    public static void main(String[] args) throws Exception {
        AndroidPathPolicy.Verification state = new AndroidPathPolicy.Verification();
        check(state.offline());
        state.confirm(state.revision());
        check(!state.verified());
        check(state.networkChanged(11));
        long wifi = state.revision();
        state.confirm(wifi);
        check(state.verified() && !state.networkChanged(11) && state.verified());
        check(state.networkChanged(22) && !state.verified());
        state.confirm(wifi);
        check(!state.verified());
        long cellular = state.revision();
        state.confirm(cellular);
        check(state.verified());
        check(state.networkChanged(0) && state.offline() && !state.verified());
        state.confirm(state.revision());
        check(!state.verified());
        check(state.networkChanged(11) && !state.offline());
        state.confirm(cellular);
        state.confirm(wifi);
        check(!state.verified());
        state.confirm(state.revision());
        check(state.verified());
        long beforeInterfaceUpdate = state.revision();
        check(state.networkChanged(0));
        state.confirm(beforeInterfaceUpdate);
        check(!state.verified());
        check(state.networkChanged(11));
        state.confirm(beforeInterfaceUpdate);
        check(!state.verified());
        state.confirm(state.revision());
        check(state.verified());
        state.invalidate();
        check(!state.verified());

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

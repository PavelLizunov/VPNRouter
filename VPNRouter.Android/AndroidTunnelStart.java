package com.ninitux.vpnrouter;

import java.util.Objects;
import java.util.concurrent.Callable;

/** Serializes short ownership decisions with the managed profile transaction. */
final class AndroidTunnelStart {
    interface Read { String get(String key); }
    interface Available { boolean get(); }
    interface Preflight { String prepare(); }
    interface MonotonicMillis { long now(); }
    interface ReadinessWait { boolean await(long timeoutMillis) throws InterruptedException; }

    static final String COMMAND = "vpn_ui_command";
    static final String SUPERSEDED = "vpn_superseded_selection";
    static final String LAST_GOOD_CONFIG = "last_good_config_json";
    static final String LAST_GOOD_REVISION = "last_good_config_revision";
    // libbox's 15-second HTTP timeout starts after its transport dial.
    private static final long DNSTT_READINESS_MILLIS = 25_000L;
    private static final long READINESS_CANCEL_POLL_MILLIS = 100L;
    final String command;
    private final Object monitor;
    private final Read read;
    private final Available available;
    private final boolean reserved;
    private boolean restoring;
    private String restoreRevision;
    private volatile String switchSource;

    AndroidTunnelStart(Object monitor, Read read, Available available, String command, boolean reserved) {
        this.monitor = monitor;
        this.read = read;
        this.available = available;
        this.command = command;
        this.reserved = reserved;
    }

    boolean current() {
        return current(() -> true);
    }

    boolean current(Available permitted) {
        synchronized (monitor) {
            return available.get() && Objects.equals(command, read.get(COMMAND))
                    && (!reserved || command != null && !command.equals(read.get(SUPERSEDED)))
                    && (!restoring || read.get(LAST_GOOD_CONFIG) != null
                        && Objects.equals(restoreRevision, read.get(LAST_GOOD_REVISION)))
                    && permitted.get();
        }
    }

    void bindRestore(String revision) {
        synchronized (monitor) {
            restoreRevision = revision;
            restoring = true;
        }
    }

    void bindSwitch(String source) {
        switchSource = Objects.requireNonNull(source);
    }

    boolean switching() { return switchSource != null; }

    boolean acceptsSwitch(String owner, String source) {
        return switching() && command != null && command.equals(owner) && switchSource.equals(source) && current();
    }

    boolean commit(Runnable transition) {
        return commit(() -> true, transition);
    }

    boolean commit(Available permitted, Runnable transition) {
        synchronized (monitor) {
            if (!current(permitted)) return false;
            transition.run();
            return true;
        }
    }

    <T> T establishTun(Callable<T> establish) throws Exception {
        return establishRestoredTun(() -> true, establish);
    }

    <T> T establishRestoredTun(Available eligibleSource, Callable<T> establish) throws Exception {
        synchronized (monitor) {
            if (!current()) throw new IllegalStateException("tunnel-closing");
            if (!eligibleSource.get()) throw new IllegalStateException("no-config");
            return establish.call();
        }
    }

    boolean awaitDnsttReadiness(long startedAt, MonotonicMillis clock, ReadinessWait wait,
                                Available passed) throws InterruptedException {
        long deadline = startedAt + DNSTT_READINESS_MILLIS;
        while (current()) {
            long remaining = deadline - clock.now();
            if (remaining <= 0) return false;
            if (wait.await(Math.min(remaining, READINESS_CANCEL_POLL_MILLIS))) {
                return clock.now() <= deadline && passed.get() && current();
            }
        }
        return false;
    }

    String prepareAndClaim(Preflight preflight, Runnable claim) {
        return prepareAndClaim(preflight, () -> true, claim);
    }

    String prepareAndClaim(Preflight preflight, Available permitted, Runnable claim) {
        if (!current()) return null;
        String checked = preflight.prepare();
        return checked != null && commit(permitted, claim) ? checked : null;
    }
}

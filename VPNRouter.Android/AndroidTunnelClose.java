package com.ninitux.vpnrouter;

import java.util.ArrayList;
import java.util.Iterator;
import java.util.List;

/**
 * One process-wide barrier for retired tunnel sessions. A session stays owned until the native
 * engine is idle, its descriptors are closed and its sidecar future has completed successfully.
 * The barrier also bounds how long a caller waits before reporting an actionable failure.
 */
final class AndroidTunnelClose {
    static final long START_WAIT_MILLIS = 20_000L;
    static final long REPORT_STUCK_AFTER_MILLIS = 30_000L;
    static final long POLL_MILLIS = 100L;

    enum WaitResult { CLOSED, CANCELLED, TIMED_OUT }

    interface Clock { long now(); }
    interface Pause { void millis(long value) throws InterruptedException; }
    interface Condition { boolean get(); }

    private final List<AndroidTunnelSession> sessions = new ArrayList<>();
    private long deadline;
    private boolean stuckPublished;

    /** Adds one retired session. Only releases descriptors after {@link #closed(boolean)}. */
    synchronized void add(AndroidTunnelSession session, long now) {
        if (!sessions.contains(session)) sessions.add(session);
        session.retire();
        deadline = now + REPORT_STUCK_AFTER_MILLIS;
        stuckPublished = false;
    }

    /**
     * Releases every owned session only when main is idle. A failed descriptor close or an
     * unfinished sidecar keeps the barrier closed, so a replacement cannot overlap.
     */
    synchronized boolean closed(boolean mainIdle) {
        if (sessions.isEmpty()) return true;
        if (!mainIdle) return false;
        for (Iterator<AndroidTunnelSession> it = sessions.iterator(); it.hasNext(); ) {
            if (!it.next().releaseIfClosed(true)) return false;
            it.remove();
        }
        stuckPublished = false;
        return true;
    }

    synchronized boolean tracking() { return !sessions.isEmpty(); }

    synchronized long deadlineOr(long fallback) { return sessions.isEmpty() ? fallback : deadline; }

    synchronized boolean expired(long now) { return !sessions.isEmpty() && now >= deadline; }

    synchronized void publishedStuck() { stuckPublished = true; }

    synchronized boolean stuckPublished() { return stuckPublished; }

    /** A fresh user stop gets a new bounded window even if an earlier check already reported. */
    synchronized void rearm(long now) {
        if (sessions.isEmpty()) return;
        deadline = now + REPORT_STUCK_AFTER_MILLIS;
        stuckPublished = false;
    }

    /**
     * Waits for a real close, aborts on supersession, and stops at the deadline. The closed
     * check runs first so a close that completes exactly at the deadline still succeeds.
     */
    static WaitResult await(Clock clock, Pause pause, Condition closed, Condition current,
                            long deadline, long pollMillis) throws InterruptedException {
        while (true) {
            if (closed.get()) return WaitResult.CLOSED;
            if (!current.get()) return WaitResult.CANCELLED;
            long now = clock.now();
            if (now >= deadline) return closed.get() ? WaitResult.CLOSED : WaitResult.TIMED_OUT;
            pause.millis(Math.min(pollMillis, deadline - now));
        }
    }
}

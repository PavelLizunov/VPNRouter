package com.ninitux.vpnrouter;

import java.io.FileInputStream;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicBoolean;

public final class AndroidTunnelCloseTest {
    public static void main(String[] args) throws Exception {
        ownershipLastsUntilNativeDescriptorsAndSidecarClose();
        failedSidecarKeepsTheBarrierClosed();
        overlappingSessionsStayOwnedUntilAllClose();
        waitOutcomesAreDeterministic();
        measuredSlowMieruCloseStillStarts();
        slowNativeCloseWithinDeadlineStillStarts();
        stuckDeadlineReportsOnceAndLateCloseSettles();
    }

    private static void ownershipLastsUntilNativeDescriptorsAndSidecarClose() throws Exception {
        AndroidTunnelClose close = new AndroidTunnelClose();
        AndroidTunnelSession session = new AndroidTunnelSession();
        Path fixture = Files.createTempFile("vpn-close", ".test");
        CountDownLatch sidecar = new CountDownLatch(1);
        try (FileInputStream tun = new FileInputStream(fixture.toFile())) {
            session.openTun(() -> tun, FileInputStream::getFD);
            session.sidecarStarted(() -> await(sidecar));
            close.add(session, 0L);
            session.stopSidecar(1);

            require(!close.closed(false), "descriptor released before native idle");
            require(!close.closed(true), "replacement passed an unfinished sidecar");
            sidecar.countDown();
            awaitClosed(close);
            require(!tun.getFD().valid(), "descriptor left open after the barrier closed");
            require(!close.tracking(), "barrier retained a released session");
        } finally {
            sidecar.countDown();
            Files.deleteIfExists(fixture);
        }
    }

    private static void failedSidecarKeepsTheBarrierClosed() {
        AndroidTunnelClose close = new AndroidTunnelClose();
        AndroidTunnelSession failed = new AndroidTunnelSession();
        failed.sidecarStarted(() -> { throw new IllegalStateException("test fixture"); });
        close.add(failed, 0L);
        failed.stopSidecar(1000);
        require(!close.closed(true), "failed native stop was treated as a release");
        require(close.tracking(), "barrier forgot a session whose sidecar failed");
    }

    private static void overlappingSessionsStayOwnedUntilAllClose() throws Exception {
        AndroidTunnelClose close = new AndroidTunnelClose();
        AndroidTunnelSession first = new AndroidTunnelSession();
        AndroidTunnelSession second = new AndroidTunnelSession();
        Path fixture = Files.createTempFile("vpn-overlap", ".test");
        try (FileInputStream tun = new FileInputStream(fixture.toFile())) {
            first.openTun(() -> tun, FileInputStream::getFD);
            close.add(first, 0L);
            close.add(second, 100L);
            require(close.tracking(), "overlapping retirement was dropped");
            require(!close.closed(false), "overlapping descriptors closed before native idle");
            require(close.closed(true), "overlapping sessions did not both release");
            require(!tun.getFD().valid(), "overlapping descriptor leaked");
        } finally {
            Files.deleteIfExists(fixture);
        }
    }

    private static void waitOutcomesAreDeterministic() throws Exception {
        long[] now = {0L};
        AtomicBoolean closed = new AtomicBoolean(false);
        AtomicBoolean current = new AtomicBoolean(true);
        AndroidTunnelClose.Clock clock = () -> now[0];

        AndroidTunnelClose.WaitResult result = AndroidTunnelClose.await(
                clock, millis -> now[0] += millis, closed::get, current::get, 1_000L, 100L);
        require(result == AndroidTunnelClose.WaitResult.TIMED_OUT && now[0] == 1_000L,
                "wait did not stop at its deadline");

        now[0] = 0L;
        closed.set(true);
        result = AndroidTunnelClose.await(
                clock, millis -> now[0] += millis, closed::get, current::get, 1_000L, 100L);
        require(result == AndroidTunnelClose.WaitResult.CLOSED, "closed wait was not immediate");

        now[0] = 0L;
        closed.set(false);
        current.set(true);
        result = AndroidTunnelClose.await(clock, millis -> {
            now[0] += millis;
            current.set(false);
        }, closed::get, current::get, 5_000L, 100L);
        require(result == AndroidTunnelClose.WaitResult.CANCELLED && now[0] == 100L,
                "superseded wait did not stop at the next poll");

        now[0] = 0L;
        closed.set(false);
        current.set(true);
        result = AndroidTunnelClose.await(clock, millis -> {
            now[0] += millis;
            if (now[0] >= 500L) closed.set(true);
        }, closed::get, current::get, 500L, 100L);
        require(result == AndroidTunnelClose.WaitResult.CLOSED && now[0] == 500L,
                "close completing at the deadline was rejected");
    }

    private static void measuredSlowMieruCloseStillStarts() throws Exception {
        long observedCloseAt = 12_530L;
        long[] now = {0L};
        AtomicBoolean closed = new AtomicBoolean(false);
        AtomicBoolean current = new AtomicBoolean(true);
        AndroidTunnelClose.WaitResult result = AndroidTunnelClose.await(
                () -> now[0],
                millis -> {
                    now[0] += millis;
                    if (now[0] >= observedCloseAt) closed.set(true);
                },
                closed::get, current::get, AndroidTunnelClose.REPORT_STUCK_AFTER_MILLIS,
                AndroidTunnelClose.POLL_MILLIS);
        require(result == AndroidTunnelClose.WaitResult.CLOSED && now[0] == 12_600L,
                "the measured 12.5 s Mieru close did not allow the newer start");
    }

    private static void slowNativeCloseWithinDeadlineStillStarts() throws Exception {
        long[] now = {0L};
        long releaseAt = AndroidTunnelClose.REPORT_STUCK_AFTER_MILLIS - 100L;
        AtomicBoolean closed = new AtomicBoolean(false);
        AtomicBoolean current = new AtomicBoolean(true);
        AndroidTunnelClose.WaitResult result = AndroidTunnelClose.await(
                () -> now[0],
                millis -> {
                    now[0] += millis;
                    if (now[0] >= releaseAt) closed.set(true);
                },
                closed::get, current::get, AndroidTunnelClose.REPORT_STUCK_AFTER_MILLIS,
                AndroidTunnelClose.POLL_MILLIS);
        require(result == AndroidTunnelClose.WaitResult.CLOSED && now[0] == releaseAt,
                "a slow native close inside the deadline was rejected");
    }

    private static void stuckDeadlineReportsOnceAndLateCloseSettles() throws Exception {
        AndroidTunnelClose close = new AndroidTunnelClose();
        AndroidTunnelSession session = new AndroidTunnelSession();
        CountDownLatch release = new CountDownLatch(1);
        session.sidecarStarted(() -> await(release));
        close.add(session, 0L);
        session.stopSidecar(1);

        require(!close.expired(AndroidTunnelClose.REPORT_STUCK_AFTER_MILLIS - 1L),
                "stuck error arrived before the deadline");
        require(close.expired(AndroidTunnelClose.REPORT_STUCK_AFTER_MILLIS),
                "stuck deadline never arrived");
        require(!close.stuckPublished(), "stuck state was published without the service");
        close.publishedStuck();
        require(close.stuckPublished(), "stuck publication was not recorded");

        release.countDown();
        awaitClosed(close);
        require(!close.tracking(), "late close did not release ownership");
        require(!close.stuckPublished(), "late close retained the stuck marker");
    }

    private static void awaitClosed(AndroidTunnelClose close) throws Exception {
        long deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(3);
        while (!close.closed(true)) {
            require(System.nanoTime() < deadline, "close barrier did not settle");
            Thread.sleep(1);
        }
    }

    private static void await(CountDownLatch latch) {
        try {
            require(latch.await(3, TimeUnit.SECONDS), "test fixture timed out");
        } catch (InterruptedException e) {
            throw new AssertionError(e);
        }
    }

    private static void require(boolean condition, String error) {
        if (!condition) throw new AssertionError(error);
    }
}

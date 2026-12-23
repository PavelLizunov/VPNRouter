package com.ninitux.vpnrouter;

import android.os.SystemClock;

import java.util.Map;

import io.nekohasekai.libbox.CommandClient;
import io.nekohasekai.libbox.CommandClientHandler;
import io.nekohasekai.libbox.CommandClientOptions;
import io.nekohasekai.libbox.ConnectionEvents;
import io.nekohasekai.libbox.Libbox;
import io.nekohasekai.libbox.LogIterator;
import io.nekohasekai.libbox.OutboundGroup;
import io.nekohasekai.libbox.OutboundGroupItem;
import io.nekohasekai.libbox.OutboundGroupItemIterator;
import io.nekohasekai.libbox.OutboundGroupIterator;
import io.nekohasekai.libbox.StatusMessage;
import io.nekohasekai.libbox.StringIterator;

// One private command stream per tunnel, independent of screen and Activity lifetime.
// libbox tests the two VPN children concurrently using its HTTPS generate_204 probe.
final class AndroidPathMonitor implements CommandClientHandler {
    private final Map<String, AndroidPathPolicy> pairs;
    private final AndroidPathPolicy.Verification verification = new AndroidPathPolicy.Verification();
    private final Thread worker = new Thread(this::run, "vpn-paths");
    private volatile boolean stopped;
    private boolean disconnected;
    private String current;

    AndroidPathMonitor(Map<String, AndroidPathPolicy> pairs) { this.pairs = pairs; }

    boolean start(AndroidTunnelStart owner) throws InterruptedException {
        worker.setDaemon(true);
        worker.start();
        long deadline = SystemClock.elapsedRealtime() + 4500;
        while (owner.current() && SystemClock.elapsedRealtime() < deadline) {
            synchronized (this) {
                if (stopped) return false;
                if (verification.verified()) return true;
                wait(100);
            }
        }
        return false;
    }

    synchronized boolean verified() {
        return !stopped && !disconnected && verification.verified();
    }

    synchronized void close() {
        stopped = true;
        notifyAll();
        worker.interrupt();
    }

    synchronized void networkChanged(long handle) {
        if (stopped || !verification.networkChanged(handle)) return;
        for (AndroidPathPolicy pair : pairs.values()) pair.invalidate();
        notifyAll();
    }

    private void run() {
        try {
            while (!stopped) {
                CommandClient client = null;
                try {
                    synchronized (this) {
                        disconnected = false;
                        current = null;
                    }
                    CommandClientOptions options = new CommandClientOptions();
                    options.addCommand(Libbox.CommandGroup);
                    client = Libbox.newCommandClient(this, options);
                    client.connect();
                    watch(client);
                } catch (InterruptedException e) {
                    return;
                } catch (Exception | LinkageError ignored) {
                    // A transient command failure must not tear down a live TUN.
                } finally {
                    if (client != null) {
                        try { client.disconnect(); } catch (Exception | LinkageError ignored) { }
                    }
                }
                if (!stopped) Thread.sleep(500);
            }
        } catch (InterruptedException ignored) {
            Thread.currentThread().interrupt();
        } finally {
            synchronized (this) {
                stopped = true;
                notifyAll();
            }
        }
    }

    private synchronized void confirm(long generation) {
        if (stopped || disconnected) return;
        verification.confirm(generation);
        notifyAll();
    }

    private void watch(CommandClient client) throws Exception {
        while (!stopped) {
            AndroidPathPolicy pair;
            long generation;
            synchronized (this) {
                while ((current == null || verification.offline()) && !disconnected && !stopped) wait();
                if (disconnected || stopped) return;
                generation = verification.revision();
                pair = pairs.get(current);
            }
            if (pair == null) {
                // An ordinary member of an existing automatic pool keeps its own policy.
                confirm(generation);
            } else {
                long since;
                synchronized (this) { since = pair.begin(System.currentTimeMillis() / 1000); }
                long began = SystemClock.elapsedRealtime();
                long end = began + 2500;
                client.urlTest(pair.group);
                String target;
                synchronized (this) {
                    while (!stopped && !disconnected && generation == verification.revision() && pair.needsMore(since)) {
                        long remaining = end - SystemClock.elapsedRealtime();
                        if (remaining <= 0) break;
                        if (pair.freshOriginal(since) && !pair.usingIpv6 && !verification.verified()) {
                            remaining = Math.min(remaining, began + 500 - SystemClock.elapsedRealtime());
                            if (remaining <= 0) break;
                        }
                        wait(remaining);
                    }
                    if (disconnected || stopped) return;
                    if (generation != verification.revision()) continue;
                    target = pair.choose(since);
                }
                if (target != null) {
                    if (stopped) return;
                    if (!target.equals(pair.selected)) client.selectOutbound(pair.group, target);
                    confirm(generation);
                }
            }
            synchronized (this) {
                long next = SystemClock.elapsedRealtime() + (verification.verified() ? 10000 : 500);
                while (!stopped && !disconnected && generation == verification.revision()) {
                    long remaining = next - SystemClock.elapsedRealtime();
                    if (remaining <= 0) break;
                    wait(remaining);
                }
                if (disconnected) return;
            }
        }
    }

    public synchronized void writeGroups(OutboundGroupIterator groups) {
        while (groups != null && groups.hasNext()) {
            OutboundGroup group = groups.next();
            if (group == null) continue;
            String tag = group.getTag();
            if ("proxy".equals(tag)) {
                String next = pairs.containsKey(tag) ? tag : group.getSelected();
                if (!java.util.Objects.equals(current, next)) verification.invalidate();
                current = next;
            }
            AndroidPathPolicy pair = pairs.get(tag);
            if (pair == null) continue;
            pair.selected = group.getSelected();
            pair.usingIpv6 = pair.ipv6.equals(pair.selected);
            OutboundGroupItemIterator items = group.getItems();
            while (items != null && items.hasNext()) {
                OutboundGroupItem item = items.next();
                if (item != null) pair.sample(item.getTag(), item.getURLTestTime(), item.getURLTestDelay());
            }
        }
        notifyAll();
    }

    public synchronized void disconnected(String message) {
        disconnected = true;
        verification.invalidate();
        notifyAll();
    }
    public void connected() { }
    public void writeOutbounds(OutboundGroupItemIterator items) { }
    public void setDefaultLogLevel(int level) { }
    public void clearLogs() { }
    public void writeLogs(LogIterator logs) { }
    public void writeStatus(StatusMessage status) { }
    public void initializeClashMode(StringIterator modes, String mode) { }
    public void updateClashMode(String mode) { }
    public void writeConnectionEvents(ConnectionEvents events) { }
}

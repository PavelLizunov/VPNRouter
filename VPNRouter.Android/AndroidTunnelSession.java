package com.ninitux.vpnrouter;

import java.io.Closeable;
import java.io.FileDescriptor;
import java.io.IOException;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.Callable;

/** One engine's TUN descriptors. */
final class AndroidTunnelSession {
    private final List<Closeable> descriptors = new ArrayList<>();
    private FileDescriptor establishedTun;
    private int opening;
    private boolean retiring;

    interface DescriptorAccess<T> {
        FileDescriptor get(T descriptor) throws IOException;
    }

    <T extends Closeable> T openTun(Callable<T> establish, DescriptorAccess<T> access) throws Exception {
        synchronized (this) {
            requireActive();
            opening++;
        }
        try {
            T descriptor = establish.call();
            if (descriptor == null) throw new IllegalStateException("tun-not-established");
            synchronized (this) {
                // A callback can finish after stopMain timed out. Keep even that descriptor
                // with its original generation until the engine has actually closed.
                descriptors.add(descriptor);
                requireActive();
                establishedTun = access.get(descriptor);
                requireEstablishedTun();
                return descriptor;
            }
        } finally {
            synchronized (this) { opening--; }
        }
    }

    synchronized boolean hasEstablishedTun() {
        return establishedTun != null && establishedTun.valid();
    }

    synchronized boolean acceptsTraffic() {
        return !retiring && opening == 0 && hasEstablishedTun();
    }

    synchronized void requireEstablishedTun() {
        requireActive();
        if (!hasEstablishedTun()) throw new IllegalStateException("tun-not-established");
    }

    private void requireActive() {
        if (retiring) throw new IllegalStateException("tunnel-closing");
    }

    synchronized void retire() {
        retiring = true;
    }

    synchronized boolean releaseIfClosed(boolean mainIdle) {
        if (!retiring || !mainIdle || opening != 0) return false;
        while (!descriptors.isEmpty()) {
            int last = descriptors.size() - 1;
            try {
                descriptors.get(last).close();
            } catch (IOException e) {
                return false;
            }
            descriptors.remove(last);
        }
        return true;
    }
}

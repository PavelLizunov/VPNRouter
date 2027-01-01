package com.ninitux.vpnrouter;

import android.annotation.SuppressLint;
import android.app.AlarmManager;
import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.net.ConnectivityManager;
import android.net.InetAddresses;
import android.net.LinkProperties;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.net.NetworkRequest;
import android.net.VpnService;
import android.os.Build;
import android.os.Handler;
import android.os.HandlerThread;
import android.os.IBinder;
import android.os.ParcelFileDescriptor;
import android.os.PowerManager;
import android.os.SystemClock;
import android.system.OsConstants;
import android.util.Log;

import androidx.core.app.NotificationCompat;

import java.io.File;
import java.net.Inet6Address;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.InterfaceAddress;
import java.net.NetworkInterface;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashSet;
import java.util.Iterator;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.TreeMap;
import java.util.TreeSet;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ScheduledFuture;
import java.util.concurrent.ScheduledThreadPoolExecutor;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicBoolean;

import io.nekohasekai.libbox.CommandClient;
import io.nekohasekai.libbox.CommandClientHandler;
import io.nekohasekai.libbox.CommandClientOptions;
import io.nekohasekai.libbox.CommandServer;
import io.nekohasekai.libbox.ConnectionEvents;
import io.nekohasekai.libbox.ConnectionOwner;
import io.nekohasekai.libbox.LogIterator;
import io.nekohasekai.libbox.OutboundGroupIterator;
import io.nekohasekai.libbox.OutboundGroupItem;
import io.nekohasekai.libbox.OutboundGroupItemIterator;
import io.nekohasekai.libbox.StatusMessage;
import io.nekohasekai.libbox.InterfaceUpdateListener;
import io.nekohasekai.libbox.Libbox;
import io.nekohasekai.libbox.LocalDNSTransport;
import io.nekohasekai.libbox.NetworkInterfaceIterator;
import io.nekohasekai.libbox.RoutePrefix;
import io.nekohasekai.libbox.RoutePrefixIterator;
import io.nekohasekai.libbox.StringIterator;
import io.nekohasekai.libbox.TunOptions;
import io.nekohasekai.libbox.WIFIState;

public final class VpnRouterService extends VpnService {

    public static final String ACTION_START = "com.ninitux.vpnrouter.START";
    public static final String ACTION_STOP = "com.ninitux.vpnrouter.STOP";
    public static final String ACTION_RESTART = "com.ninitux.vpnrouter.RESTART";
    public static final String EXTRA_CONFIG_JSON = "config_json";
    public static final String EXTRA_COLD_START_ONLY = "cold_start_only";
    private static final String EXTRA_MISSING_GEO = "missing_geo";
    private static final String EXTRA_PROBE_MANAGED_DNSTT = "probe_managed_dnstt";
    private static final String EXTRA_VERIFIED_NETWORK = "verified_network";
    private static final String REASON_VERIFIED_NETWORK_CHANGED = "verified-network-changed";
    public static final String EXTRA_ALLOWED_PACKAGES = "allowed_packages";
    public static final String EXTRA_PER_APP_MODE = "per_app_mode";
    public static final String EXTRA_PER_APP_PACKAGES = "per_app_packages";
    public static final String EXTRA_NOTIF_TEXT = "notif_text";
    public static final String EXTRA_NOTIF_DISCONNECT = "notif_disconnect";

    private String notifText = "Tunnel active. Tap to open VPNRouter.";
    private String notifStarting = "Service running. Tap to check the connection.";
    private String notifChannel = "VPN status";
    private String notifDescription = "Connection status and disconnect action";
    private String notifDisconnect = "Disconnect";
    // Accessed on the main thread. A queued status refresh cannot recreate a removed notification.
    private boolean foregroundPosted;
    public static final String ACTION_TUNNEL_UP = "com.ninitux.vpnrouter.TUNNEL_UP";
    public static final String ACTION_TUNNEL_STOPPING = "com.ninitux.vpnrouter.TUNNEL_STOPPING";
    public static final String ACTION_TUNNEL_DOWN = "com.ninitux.vpnrouter.TUNNEL_DOWN";
    public static final String ACTION_TUNNEL_ERROR = "com.ninitux.vpnrouter.TUNNEL_ERROR";
    public static final String ACTION_STATS = "com.ninitux.vpnrouter.STATS";
    public static final String EXTRA_STATS_DOWN = "stats_down_total";
    public static final String EXTRA_STATS_UP = "stats_up_total";
    public static final String EXTRA_STATS_CONN = "stats_conn";
    public static final String EXTRA_STATS_AT = "stats_at_elapsed_ms";
    public static final String EXTRA_ERROR_MESSAGE = "error_message";

    private static final int NOTIFICATION_ID = 100;
    private static final String NOTIFICATION_CHANNEL_ID = "vpnrouter_tunnel";
    private static final String LOG_TAG = "VpnRouter";
    private static final AtomicBoolean JAVA_CRASH_HANDLER_INSTALLED = new AtomicBoolean(false);
    private static volatile File crashFilesDir;

    private static final String PREFS_NAME = "vpnrouter_settings";
    private static final String KEY_LAST_GOOD_CONFIG = AndroidTunnelStart.LAST_GOOD_CONFIG;
    private static final String KEY_LAST_GOOD_SOURCES = "last_good_config_sources";
    private static final String KEY_LAST_GOOD_REVISION = AndroidTunnelStart.LAST_GOOD_REVISION;
    private static final String KEY_PREPARED_COMMAND = "vpn_prepared_config_command";
    private static final String KEY_PREPARED_SOURCES = "vpn_prepared_config_sources";
    private static final String KEY_LAST_GOOD_SOURCE = "last_good_config_source";
    private static final String EXTRA_RESTORE_SOURCE = "restore_source";
    private static final String KEY_LAST_GOOD_PROBE_MANAGED_DNSTT = "last_good_probe_managed_dnstt";
    private static final String KEY_LAST_GOOD_MISSING_GEO = "last_good_missing_geo";
    private static final String KEY_LAST_GOOD_PER_APP_MODE = "last_good_per_app_mode";
    private static final String KEY_LAST_GOOD_PER_APP_PACKAGES = "last_good_per_app_packages_lines";
    private static final String KEY_LAST_GOOD_PER_APP_PREFS = "last_good_per_app_source_prefs";
    private static final String KEY_AUTO_RECONNECT = "auto_reconnect_on_network_change";
    private static final String KEY_TUNNEL_LIVE = "tunnel_live";

    // Single connection-state record read by the quick-settings tile and the app screen
    // (VPNRouter.Core VpnStateCodec parses these four words; this service is the only writer).
    public static final String ACTION_TILE_START = "com.ninitux.vpnrouter.TILE_START";
    // The managed application installs this when Android creates the process.
    @androidx.annotation.Keep
    private static volatile java.util.concurrent.Callable<?> restoreSourceCheck;
    @androidx.annotation.Keep
    private static volatile java.util.concurrent.Callable<?> serverSwitchCheck;
    private static final String UI_COMMAND = AndroidTunnelStart.COMMAND;
    private static final String STATE_EVENT = "vpn_state_event";
    private static final String STATE_COMMAND = "vpn_state_command";

    // AndroidStorage uses this class monitor for the matching managed selection transaction.
    private static synchronized void supersedeUiCommand(SharedPreferences prefs, String command) {
        prefs.edit().putString(UI_COMMAND, command).apply();
    }

    private static final String RESTART_TICKET = "vpn_swipe_restart";
    private static final int RESTART_FLAGS = PendingIntent.FLAG_ONE_SHOT | PendingIntent.FLAG_IMMUTABLE;

    private static final String STATE_DISCONNECTING = "disconnecting";
    private static final String STATE_DISCONNECTED = "disconnected";
    private static final String STATE_CONNECTING = "connecting";
    private static final String STATE_CONNECTED = "connected";
    private static final String STATE_ERROR = "error";
    private static final String REASON_TUNNEL_CLOSING = "tunnel-closing";
    private static final String REASON_TUNNEL_CLOSE_STUCK = "tunnel-close-stuck";
    private static final String KEY_VPN_STATE = "vpn_state";
    private static final String KEY_VPN_STATE_REASON = "vpn_state_reason";
    private static final String KEY_VPN_STATE_PID = "vpn_state_pid";
    private static final String KEY_VPN_STATE_AT_MS = "vpn_state_at_ms";
    private static final String TILE_SERVICE_CLASS = "com.ninitux.vpnrouter.VpnTileService";
    private static final String KEY_LAST_GOOD_DNS_TUNNEL_DOMAIN = "last_good_dns_tunnel_domain";
    private static final String KEY_LAST_GOOD_DNS_TUNNEL_RESOLVERS = "last_good_dns_tunnel_resolvers_lines";
    private static final String KEY_LAST_GOOD_DNS_TUNNEL_CERT = "last_good_dns_tunnel_cert";
    private static final String KEY_LAST_GOOD_DNS_TUNNEL_PORT = "last_good_dns_tunnel_port";
    private static final String KEY_LAST_GOOD_DNS_TUNNEL_USE_SYSTEM_RESOLVER = "last_good_dns_tunnel_use_system_resolver";

    private static final String SUPER_STRICT = "super_strict_mode";
    private static final String LAST_GOOD_SUPER_STRICT = "last_good_super_strict_mode";
    private boolean pendingSuperStrict;
    private volatile boolean establishedSuperStrict;
    private String pendingConfigJson;
    private String pendingConfigSources;
    private String pendingRestoreSource;
    private boolean pendingProbeManagedDnstt;
    private boolean pendingMissingGeo;
    private String pendingPerAppMode;
    private String[] pendingPerAppPackages;
    private String pendingPerAppPrefs;
    private volatile String establishedAppPolicy;
    private volatile CommandServer commandServer;
    private volatile AndroidPathMonitor pathMonitor;
    private volatile AndroidTunnelSession session;
    private static final AndroidTunnelClose closing = new AndroidTunnelClose();
    private static volatile VpnRouterService closeReporter;
    private static volatile VpnRouterService liveService;
    private static volatile VpnRouterService attachedService;
    private volatile boolean ended;
    private volatile boolean stopRequested;
    private int executingStartId;
    private String executingUiCommand;
    private AndroidTunnelStart executingStart;
    private volatile AndroidTunnelStart establishedStart;
    private volatile String serviceStateEvent;
    private volatile String serviceStateCommand;
    private volatile String serviceStateSession;
    private String tunnelSessionId;
    private static final String ACTIVE_SESSION = "vpn_active_tunnel_session";
    private PowerManager.WakeLock connectWakeLock;

    private HandlerThread netCallbackThread;
    private Handler netCallbackHandler;

    // A new Android service instance can arrive while the previous instance is still closing.
    private static final ScheduledThreadPoolExecutor lifecycleExecutor = newLifecycleExecutor();
    private static final long CLOSE_CHECK_INTERVAL_MILLIS = 500L;
    private static final long CLOSE_CHECK_AFTER_STUCK_MILLIS = 4_000L;
    private final Handler mainHandler = new Handler(android.os.Looper.getMainLooper());

    private static ScheduledThreadPoolExecutor newLifecycleExecutor() {
        ScheduledThreadPoolExecutor executor = new ScheduledThreadPoolExecutor(1, task -> {
            Thread thread = new Thread(task, "vpn-lifecycle");
            thread.setDaemon(true);
            return thread;
        });
        executor.setRemoveOnCancelPolicy(true);
        return executor;
    }

    private void submitLifecycle(Runnable task) {
        lifecycleExecutor.execute(task);
    }

    private void submitCommand(int startId, AndroidTunnelStart start, Runnable task) {
        submitLifecycle(() -> {
            if (ended) return;
            executingStartId = startId;
            executingUiCommand = start.command;
            executingStart = start;
            task.run();
        });
    }

    private void finishCommand(int startId) {
        mainHandler.post(() -> {
            if (stopSelfResult(startId)) removeForegroundNotification();
        });
    }

    @SuppressWarnings("deprecation")
    private void removeForegroundNotification() {
        foregroundPosted = false;
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.N) stopForeground(STOP_FOREGROUND_REMOVE);
        else stopForeground(true);
    }

    private void broadcastTunnelEvent(Intent event) {
        String pkg = getPackageName();
        event.setPackage(pkg);
        if (!ACTION_STATS.equals(event.getAction())) {
            event.putExtra(UI_COMMAND, serviceStateCommand);
            event.putExtra(STATE_EVENT, serviceStateEvent);
            event.putExtra(ACTIVE_SESSION, serviceStateSession);
            // Capture the event under its owner, then release the transaction before the Binder call.
            mainHandler.post(() -> sendBroadcast(event, pkg + ".permission.TUNNEL_STATUS"));
            return;
        }
        sendBroadcast(event, pkg + ".permission.TUNNEL_STATUS");
    }

    @androidx.annotation.Keep
    public static boolean hasLiveTunnel() {
        VpnRouterService service = liveService;
        return service != null && service.ownsLiveTunnel();
    }

    private boolean ownsLiveTunnel() {
        return liveService == this && !ended && !stopRequested && commandServer != null;
    }

    // Returns -1 below API 29 (verification API absent), 0 when unverified/not attached,
    // bit 1 = isAlwaysOn(), bit 2 = isLockdownEnabled() (3 = both confirmed).
    @androidx.annotation.Keep
    public static int getLockdownStatus() {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q)
            return -1;
        VpnRouterService service = attachedService;
        if (service == null || service.ended)
            return 0;
        try {
            int bits = 0;
            if (service.isAlwaysOn()) bits |= 1;
            if (service.isLockdownEnabled()) bits |= 2;
            if (attachedService != service || service.ended) return 0;
            return bits;
        } catch (RuntimeException e) {
            return 0;
        }
    }

    @androidx.annotation.Keep
    public static boolean hasSuperStrictTunnel() {
        VpnRouterService service = liveService;
        return service != null && service.establishedSuperStrict && service.ownsLiveTunnel();
    }

    // Android can return false when this app is not the current VPN owner.
    @androidx.annotation.Keep
    public static int getAlwaysOnStatus() {
        VpnRouterService service = attachedService;
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q || service == null || service.ended)
            return 0;
        try {
            CommandServer server = service.commandServer;
            boolean ownedBeforeRead = server != null && service.ownsLiveTunnel();
            boolean alwaysOn = service.isAlwaysOn();
            if (attachedService != service || service.ended) return 0;
            if (alwaysOn) return 1;
            return ownedBeforeRead && service.ownsLiveTunnel() && service.commandServer == server ? 2 : 0;
        } catch (RuntimeException e) {
            return 0;
        }
    }

    @androidx.annotation.Keep
    public static boolean hasRecentTunnelStatus() {
        VpnRouterService service = liveService;
        return service != null && service.wantsStats() && service.stats.hasRecentStatus(SystemClock.elapsedRealtime());
    }

    private synchronized Handler ensureNetCallbackHandler() {
        if (netCallbackHandler == null) {
            netCallbackThread = new HandlerThread("vpn-net-monitor");
            netCallbackThread.start();
            netCallbackHandler = new Handler(netCallbackThread.getLooper());
        }
        return netCallbackHandler;
    }

    private synchronized void quitNetCallbackThread() {
        if (netCallbackThread != null) {
            try {
                netCallbackThread.quitSafely();
            } catch (Exception e) {
                Log.w(LOG_TAG, "A3: netCallbackThread.quitSafely threw: " + e.getMessage());
            }
            netCallbackThread = null;
            netCallbackHandler = null;
        }
    }

    @Override
    public void onCreate() {
        super.onCreate();
        attachedService = this;
        installJavaUncaughtHandler();
        initScreenStateReceiver();
    }

    private void installJavaUncaughtHandler() {
        try {
            Context appContext = getApplicationContext();
            File dir = appContext != null ? appContext.getFilesDir() : getFilesDir();
            if (dir != null) {
                crashFilesDir = dir;
            }
            if (!JAVA_CRASH_HANDLER_INSTALLED.compareAndSet(false, true)) {
                return;
            }
            final Thread.UncaughtExceptionHandler previous =
                    Thread.getDefaultUncaughtExceptionHandler();
            Thread.setDefaultUncaughtExceptionHandler(new JavaCrashHandler(previous));
            Log.i(LOG_TAG, "AND-CRASH-HOOK: Java uncaught-handler installed");
        } catch (Exception e) {
            Log.w(LOG_TAG, "AND-CRASH-HOOK: install failed: " + e.getMessage());
        }
    }

    private static final class JavaCrashHandler implements Thread.UncaughtExceptionHandler {
        private final Thread.UncaughtExceptionHandler previous;

        JavaCrashHandler(Thread.UncaughtExceptionHandler previous) {
            this.previous = previous;
        }

        @Override
        public void uncaughtException(Thread thread, Throwable throwable) {
            try {
                writeJavaCrashReport(crashFilesDir, thread, throwable);
            } catch (Throwable t) {
                Log.w(LOG_TAG, "AND-CRASH-HOOK: writeJavaCrashReport threw: " + t.getMessage());
            }
            if (previous != null) {
                previous.uncaughtException(thread, throwable);
            }
        }
    }

    private void initScreenStateReceiver() {
        try {
            android.os.PowerManager pm = (android.os.PowerManager) getSystemService(Context.POWER_SERVICE);
            if (pm != null) {
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.KITKAT_WATCH) {
                    isScreenOn = pm.isInteractive();
                } else {
                    isScreenOn = pm.isScreenOn();
                }
            }
        } catch (Exception ignored) {}

        try {
            android.content.IntentFilter filter = new android.content.IntentFilter();
            filter.addAction(Intent.ACTION_SCREEN_ON);
            filter.addAction(Intent.ACTION_SCREEN_OFF);
            screenStateReceiver = new android.content.BroadcastReceiver() {
                @Override
                public void onReceive(Context context, Intent intent) {
                    if (intent == null) return;
                    String action = intent.getAction();
                    if (Intent.ACTION_SCREEN_OFF.equals(action)) {
                        isScreenOn = false;
                        submitLifecycle(VpnRouterService.this::stopStatsPoller);
                    } else if (Intent.ACTION_SCREEN_ON.equals(action)) {
                        isScreenOn = true;
                        submitLifecycle(VpnRouterService.this::startStatsPoller);
                    }
                }
            };
            registerReceiver(screenStateReceiver, filter);
        } catch (Exception ex) {
            Log.w(LOG_TAG, "Failed to register screenStateReceiver: " + ex.getMessage());
        }
    }

    private void releaseScreenStateReceiver() {
        if (screenStateReceiver != null) {
            try {
                unregisterReceiver(screenStateReceiver);
            } catch (Exception ignored) {}
            screenStateReceiver = null;
        }
    }

    private static void writeJavaCrashReport(File filesDir, Thread thread, Throwable throwable) {
        try {
            if (filesDir == null) return;
            File crashesDir = new File(filesDir, "crashes");
            if (!crashesDir.exists() && !crashesDir.mkdirs()) {
                if (!crashesDir.exists()) return;
            }

            String stamp = new java.text.SimpleDateFormat(
                    "yyyyMMdd-HHmmss-SSS", java.util.Locale.US)
                    .format(new java.util.Date());
            File crashFile = new File(crashesDir, "java-crash-" + stamp + ".txt");

            StringBuilder sb = new StringBuilder();
            sb.append("VPNRouter Java crash report\n");
            sb.append("Source:    VpnRouterService (Java)\n");
            sb.append("Thread:    ").append(thread != null ? thread.getName() : "<null>").append('\n');
            sb.append("Time:      ").append(new java.util.Date()).append('\n');
            sb.append("Android:   ").append(Build.VERSION.RELEASE)
                    .append(" (SDK ").append(Build.VERSION.SDK_INT).append(")\n");
            sb.append("Device:    ").append(Build.MANUFACTURER).append(' ').append(Build.MODEL).append('\n');
            sb.append('\n');
            sb.append("──── Exception ────\n");
            if (throwable != null) {
                java.io.StringWriter sw = new java.io.StringWriter();
                throwable.printStackTrace(new java.io.PrintWriter(sw));
                // Crash text can contain vless URIs and keys: scrub before writing.
                sb.append(scrubSecrets(sw.toString()));
            } else {
                sb.append("(no throwable)\n");
            }
            sb.append('\n');

            java.io.FileWriter fw = new java.io.FileWriter(crashFile, false);
            try {
                fw.write(sb.toString());
            } finally {
                try { fw.close(); } catch (Exception ignored) { }
            }
        } catch (Throwable t) {
        }
    }

    private static String scrubSecrets(String s) {
        if (s == null || s.isEmpty()) return s;
        String out = s.replaceAll(
                "(?i)\\b(vless|vmess|trojan|ss|hysteria2?|tuic|naive|dnstt)://\\S+",
                "$1://[redacted]");
        out = out.replaceAll(
                "(?i)(https?://[^\\s/?#]+)/\\S*",
                "$1/[redacted]");
        out = out.replaceAll(
                "\\b[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\\b",
                "<uuid>");
        out = out.replaceAll(
                "\\b[A-Za-z0-9+/_\\-]{40,}={0,2}\\b",
                "<key>");
        return out;
    }

    @Override
    public synchronized int onStartCommand(Intent intent, int flags, int startId) {
        if (ended) return START_NOT_STICKY;
        String action = intent != null ? intent.getAction() : null;
        SharedPreferences prefs = getSharedPreferences(PREFS_NAME, MODE_PRIVATE);
        String uiCommand = intent == null ? null : intent.getStringExtra(UI_COMMAND);
        String restartTicket = intent == null ? null : intent.getStringExtra(RESTART_TICKET);
        boolean explicitRestore = ACTION_TILE_START.equals(action);
        // The external control receiver also sends TILE_START, without a tile reservation.
        boolean tileStart = explicitRestore && uiCommand != null;
        boolean scheduledRestart = ACTION_RESTART.equals(action);
        final String origin;
        if (uiCommand == null && (ACTION_STOP.equals(action) || ACTION_START.equals(action) || explicitRestore)) {
            origin = java.util.UUID.randomUUID().toString();
            supersedeUiCommand(prefs, origin);
        } else {
            origin = uiCommand != null ? uiCommand : prefs.getString(UI_COMMAND, null);
        }
        AndroidTunnelStart start = new AndroidTunnelStart(VpnRouterService.class, key -> prefs.getString(key, null),
                () -> !ended && !stopRequested, origin,
                uiCommand != null || ACTION_START.equals(action) || explicitRestore);
        if (scheduledRestart && (restartTicket == null || !restartTicket.equals(prefs.getString(RESTART_TICKET, null)))) {
            submitCommand(startId, start, () -> { if (commandServer == null) finishCommand(startId); });
            return START_NOT_STICKY;
        }
        if (ACTION_STOP.equals(action)) stopRequested = true;
        else if (uiCommand == null || uiCommand.equals(prefs.getString(UI_COMMAND, null))) stopRequested = false;
        if (ACTION_START.equals(action) || explicitRestore) {
            String nText = intent.getStringExtra(EXTRA_NOTIF_TEXT);
            if (nText != null && !nText.isEmpty()) notifText = nText;
            String nDisc = intent.getStringExtra(EXTRA_NOTIF_DISCONNECT);
            if (nDisc != null && !nDisc.isEmpty()) notifDisconnect = nDisc;
            String nStarting = intent.getStringExtra("notif_starting");
            if (nStarting != null && !nStarting.isEmpty()) notifStarting = nStarting;
            String nChannel = intent.getStringExtra("notif_channel");
            if (nChannel != null && !nChannel.isEmpty()) notifChannel = nChannel;
            String nDescription = intent.getStringExtra("notif_description");
            if (nDescription != null && !nDescription.isEmpty()) notifDescription = nDescription;
        }
        if (ACTION_START.equals(action)) {
            if (!ensureForegroundStarted(startId, start)) {
                return START_NOT_STICKY;
            }
            final String cfg = intent.getStringExtra(EXTRA_CONFIG_JSON);
            final String source = intent.getStringExtra(EXTRA_RESTORE_SOURCE);
            final boolean coldStartOnly = intent.getBooleanExtra(EXTRA_COLD_START_ONLY, false);
            final boolean missingGeo = intent.getBooleanExtra(EXTRA_MISSING_GEO, false);
            final boolean switching = intent.getBooleanExtra("server_switch", false);
            final boolean strictConfig = intent.getBooleanExtra(SUPER_STRICT, false);
            final boolean probeManagedDnstt = intent.getBooleanExtra(EXTRA_PROBE_MANAGED_DNSTT, false);
            final long verifiedNetwork = intent.getLongExtra(EXTRA_VERIFIED_NETWORK, 0L);
            final String[] allowed = intent.getStringArrayExtra(EXTRA_ALLOWED_PACKAGES);
            final String perAppMode = intent.getStringExtra(EXTRA_PER_APP_MODE);
            final String[] perAppPkgs = intent.getStringArrayExtra(EXTRA_PER_APP_PACKAGES);
            submitCommand(startId, start, new Runnable() {
                @Override
                public void run() {
                    if (!start.current()) {
                        if (commandServer == null) finishCommand(startId);
                        return;
                    }
                    if (strictConfig != prefs.getBoolean(SUPER_STRICT, false) ||
                            (strictConfig && getLockdownStatus() != 3)) {
                        reportFailure("config-invalid", commandServer != null);
                        return;
                    }
                    if (coldStartOnly && commandServer != null) {
                        reportFailure(missingGeo ? "geo-unavailable" : "config-invalid", true);
                        return;
                    }
                    if (switching) {
                        if (source == null || source.isEmpty() || uiCommand == null) {
                            reportFailure("config-invalid", commandServer != null);
                            return;
                        }
                        start.bindSwitch(source);
                    }
                    String mode;
                    String[] packages;
                    String sourcePrefs;
                    try {
                        AndroidTunnelPolicy.Preferences selection = readAppPreferences(prefs);
                        sourcePrefs = selection.snapshot();
                        if (strictConfig) {
                            mode = "off";
                            packages = new String[0];
                        } else if (uiCommand != null) {
                            // Establish and record the same picker revision.
                            mode = selection.mode == null ? "off" : selection.mode;
                            packages = selection.packages.toArray(new String[0]);
                        } else {
                            boolean legacyInclude = AndroidTunnelPolicy.usesLegacyAllowlist(perAppMode, perAppPkgs, allowed);
                            mode = legacyInclude ? "include" : perAppMode;
                            packages = legacyInclude ? allowed : perAppPkgs;
                        }
                    } catch (Exception e) {
                        reportStartFailure(e, commandServer != null);
                        return;
                    }
                    startTunnel(() -> prepareTunnelConfig(cfg, mode, packages), () -> {
                        pendingSuperStrict = strictConfig;
                        pendingConfigJson = cfg;
                        pendingConfigSources = start.command.equals(prefs.getString(KEY_PREPARED_COMMAND, null))
                                ? prefs.getString(KEY_PREPARED_SOURCES, null) : null;
                        pendingRestoreSource = source;
                        pendingProbeManagedDnstt = probeManagedDnstt;
                        pendingMissingGeo = missingGeo;
                        pendingPerAppMode = mode;
                        pendingPerAppPackages = packages;
                        pendingPerAppPrefs = sourcePrefs;
                    }, verifiedNetwork);
                }
            });
        } else if (ACTION_STOP.equals(action)) {
            refreshForegroundStatus();
            cancelScheduledRestart();
            submitCommand(startId, start, new Runnable() {
                @Override
                public void run() {
                    stopTunnel(true);
                    finishCommand(startId);
                }
            });
            return START_NOT_STICKY;
        } else {
            String initiator = tileStart ? "tile" : explicitRestore ? "external" : "system";
            Log.i(LOG_TAG, "AND-NETRES: " + initiator + "-initiated start (action=" + action
                    + ") — attempting last-good config restore");
            if (!ensureForegroundStarted(startId, start, tileStart)) {
                return START_NOT_STICKY;
            }
            submitCommand(startId, start, new Runnable() {
                @Override
                public void run() {
                    if (scheduledRestart && !restartTicket.equals(prefs.getString(RESTART_TICKET, null))) {
                        if (commandServer == null) finishCommand(startId);
                        return;
                    }
                    if (scheduledRestart) prefs.edit().remove(RESTART_TICKET).apply();
                    if (!start.current()) {
                        finishSupersededStart(startId, start, tileStart);
                        return;
                    }
                    if (commandServer != null) {
                        if (liveService == VpnRouterService.this && hasLiveTunnel() && session != null) {
                            // The tile can write Connecting before asking to restore an already-established tunnel.
                            start.commit(() -> {
                                writeVpnState(STATE_CONNECTED, null);
                                broadcastTunnelEvent(new Intent(ACTION_TUNNEL_UP));
                            });
                        }
                    } else if (prefs.contains(KEY_LAST_GOOD_DNS_TUNNEL_DOMAIN)) {
                        // Old clients wrote this marker only for a cached Slipstream route.
                        // Leave its configuration untouched for rollback.
                        reportFailure("retired-transport", false);
                    } else if (loadLastGoodConfig()) {
                        startTunnel(() -> prepareTunnelConfig(pendingConfigJson, pendingPerAppMode,
                                pendingPerAppPackages), () -> { }, tileStart, true);
                    } else {
                        Log.w(LOG_TAG, "AND-NETRES: no last-good config saved; "
                                + "user must launch app and tap Connect at least once");
                        start.commit(() -> writeVpnState(STATE_ERROR, "no-config"));
                        finishCommand(startId);
                    }
                }
            });
        }
        return START_STICKY;
    }

    @Override
    public IBinder onBind(Intent intent) {
        return super.onBind(intent);
    }

    private boolean ensureForegroundStarted(int startId, AndroidTunnelStart start) {
        return ensureForegroundStarted(startId, start, false);
    }

    private boolean ensureForegroundStarted(int startId, AndroidTunnelStart start, boolean tileStart) {
        try {
            if (android.os.Build.VERSION.SDK_INT >= android.os.Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
                startForeground(NOTIFICATION_ID, buildNotification(),
                        android.content.pm.ServiceInfo.FOREGROUND_SERVICE_TYPE_SYSTEM_EXEMPTED);
            } else {
                startForeground(NOTIFICATION_ID, buildNotification());
            }
            foregroundPosted = true;
            return true;
        } catch (Exception e) {
            submitCommand(startId, start, () -> {
                if (!start.current()) finishSupersededStart(startId, start, tileStart);
                else reportFailure("foreground-start-blocked", commandServer != null);
            });
            return false;
        }
    }

    // Called inside the command monitor. An intent can name a proposal, never supply its settings.
    private android.os.Bundle currentServerSwitch(AndroidTunnelStart start) {
        try {
            java.util.concurrent.Callable<?> check = serverSwitchCheck;
            if (check == null) return null;
            android.os.Bundle change = (android.os.Bundle) check.call();
            if (change == null || !start.acceptsSwitch(change.getString(UI_COMMAND),
                    change.getString(EXTRA_RESTORE_SOURCE))) return null;
            return change.getBundle("selection");
        } catch (Exception | LinkageError e) {
            return null;
        }
    }

    private boolean allowServerSwitch(AndroidTunnelStart start) {
        if (!start.switching() || currentServerSwitch(start) != null) return true;
        reportFailure("config-invalid", ownsLiveTunnel());
        return false;
    }

    private boolean allowRestore() {
        if (isCachedSourceEligible()) return true;
        reportFailure("no-config", false);
        return false;
    }

    private boolean isCachedSourceEligible() {
        SharedPreferences prefs = getSharedPreferences(PREFS_NAME, MODE_PRIVATE);
        return pendingSuperStrict == prefs.getBoolean(SUPER_STRICT, false) &&
                pendingSuperStrict == prefs.getBoolean(LAST_GOOD_SUPER_STRICT, false) &&
                pendingConfigJson.equals(prefs.getString(KEY_LAST_GOOD_CONFIG, null)) &&
                java.util.Objects.equals(pendingRestoreSource, prefs.getString(KEY_LAST_GOOD_SOURCE, null)) &&
                isSourceCurrent(pendingRestoreSource);
    }

    private boolean isSourceCurrent(String source) {
        java.util.concurrent.Callable<?> check = restoreSourceCheck;
        try {
            return source != null && check != null && source.equals(check.call());
        } catch (Exception e) {
            Log.w(LOG_TAG, "Restore source check failed: " + e.getClass().getSimpleName());
            return false;
        }
    }

    private void finishSupersededStart(int startId, AndroidTunnelStart start, boolean tileStart) {
        if (commandServer != null) return;
        if (tileStart && start.command != null) {
            synchronized (VpnRouterService.class) {
                SharedPreferences prefs = getSharedPreferences(PREFS_NAME, MODE_PRIVATE);
                if (STATE_CONNECTING.equals(prefs.getString(KEY_VPN_STATE, null))
                        && start.command.equals(prefs.getString(STATE_COMMAND, null))) {
                    writeVpnState(STATE_DISCONNECTED, null);
                    broadcastTunnelEvent(new Intent(ACTION_TUNNEL_DOWN));
                }
            }
        }
        finishCommand(startId);
    }

    private boolean publishVpnStateIfOwned(String expectedEvent, String state, String reason) {
        synchronized (VpnRouterService.class) {
            SharedPreferences prefs = getSharedPreferences(PREFS_NAME, MODE_PRIVATE);
            if (!java.util.Objects.equals(executingUiCommand, prefs.getString(UI_COMMAND, null))) return false;
            if (expectedEvent != null
                    && !java.util.Objects.equals(expectedEvent, prefs.getString(STATE_EVENT, null))) return false;
            writeVpnState(state, reason);
            return true;
        }
    }

    private void writeVpnState(String state, String reason) {
        serviceStateEvent = null;
        // A provisional session may already exist when verification fails. Only
        // advertise the session actually published in the matching state record.
        String publishedSession = STATE_CONNECTED.equals(state) ? tunnelSessionId : null;
        String stateEvent = java.util.UUID.randomUUID().toString();
        try {
            getSharedPreferences(PREFS_NAME, MODE_PRIVATE)
                    .edit()
                    .putString(KEY_VPN_STATE, state)
                    .putString(STATE_EVENT, stateEvent)
                    .putString(STATE_COMMAND, executingUiCommand)
                    .putString(ACTIVE_SESSION, publishedSession)
                    .putString("vpn_active_per_app_policy", STATE_CONNECTED.equals(state) ? establishedAppPolicy : null)
                    .putString(KEY_VPN_STATE_REASON, reason)
                    .putInt(KEY_VPN_STATE_PID, android.os.Process.myPid())
                    .putLong(KEY_VPN_STATE_AT_MS, System.currentTimeMillis())
                    .apply();
            serviceStateCommand = executingUiCommand;
            serviceStateSession = publishedSession;
            serviceStateEvent = stateEvent;
        } catch (Exception e) {
            Log.w(LOG_TAG, "writeVpnState(" + state + ") threw: " + e.getMessage());
        }
        mainHandler.post(this::refreshTile);
        mainHandler.post(this::refreshForegroundStatus);
    }

    private String readVpnState() {
        try {
            return getSharedPreferences(PREFS_NAME, MODE_PRIVATE).getString(KEY_VPN_STATE, null);
        } catch (Exception e) {
            return null;
        }
    }

    private void refreshTile() {
        if (android.os.Build.VERSION.SDK_INT < android.os.Build.VERSION_CODES.N) return;
        try {
            android.service.quicksettings.TileService.requestListeningState(
                    this, new android.content.ComponentName(getPackageName(), TILE_SERVICE_CLASS));
        } catch (Exception e) {
            Log.w(LOG_TAG, "refreshTile threw: " + e.getMessage());
        }
    }

    private void setTunnelLive(boolean live) {
        try {
            getSharedPreferences(PREFS_NAME, MODE_PRIVATE)
                    .edit()
                    .putBoolean(KEY_TUNNEL_LIVE, live)
                    .apply();
        } catch (Exception e) {
            Log.w(LOG_TAG, "setTunnelLive(" + live + ") threw: " + e.getMessage());
        }
    }

    private String prepareTunnelConfig(String json, String mode, String[] packages) {
        try {
            LibboxRuntime.ensureSetup(this);
            if (json == null || json.isEmpty()) throw new IllegalArgumentException("VPN configuration is missing");
            List<String> selected = packages == null ? java.util.Collections.emptyList() : java.util.Arrays.asList(packages);
            // Both live switches and cached restores are validated before changing the active tunnel.
            AndroidTunnelPolicy.checkDeclaredPackages(json, mode);
            String checked = AndroidTunnelPolicy.prepare(Libbox.formatConfig(json).getValue(), mode,
                    selected, pkg -> {
                        try {
                            getPackageManager().getApplicationInfo(pkg, 0);
                            return true;
                        } catch (PackageManager.NameNotFoundException e) {
                            return false;
                        }
                    }, getFilesDir());
            Libbox.checkConfig(checked);
            return checked;
        } catch (Exception | LinkageError e) {
            reportStartFailure(e, commandServer != null);
            return null;
        }
    }

    private boolean verifiedNetworkIsCurrent(long verifiedNetwork) {
        if (verifiedNetwork == 0L) return true;
        ConnectivityManager manager = (ConnectivityManager) getSystemService(CONNECTIVITY_SERVICE);
        Network active = manager == null ? null : manager.getActiveNetwork();
        return active != null && active.getNetworkHandle() == verifiedNetwork;
    }

    private void startTunnel(AndroidTunnelStart.Preflight preflight, Runnable select, long verifiedNetwork) {
        if (!verifiedNetworkIsCurrent(verifiedNetwork)) {
            reportFailure(REASON_VERIFIED_NETWORK_CHANGED, commandServer != null);
            return;
        }
        startTunnel(preflight, select, false, false, verifiedNetwork);
    }

    private void startTunnel(AndroidTunnelStart.Preflight preflight, Runnable select, boolean tileStart, boolean restore) {
        startTunnel(preflight, select, tileStart, restore, 0L);
    }

    private void startTunnel(AndroidTunnelStart.Preflight preflight, Runnable select, boolean tileStart,
                             boolean restore, long verifiedNetwork) {
        AndroidTunnelStart start = executingStart;
        AndroidTunnelStart.Available permitted = () -> restore ? allowRestore() : allowServerSwitch(start);
        if (!start.current(permitted)) {
            if (!start.current()) finishSupersededStart(executingStartId, start, tileStart);
            return;
        }
        AndroidTunnelSession previous = session;
        CommandServer previousServer = commandServer;
        String tunnelConfig = start.prepareAndClaim(preflight, permitted, () -> {
            select.run();
            writeVpnState(STATE_CONNECTING, null);
            setTunnelLive(false);
            detachTunnel();
        });
        if (tunnelConfig == null) {
            if (!start.current()) finishSupersededStart(executingStartId, start, tileStart);
            return;
        }
        String connectingEvent = serviceStateEvent;
        closeDetachedTunnel(previous, previousServer);
        AtomicBoolean verifiedNetworkRejected = new AtomicBoolean();
        try {
            if (!start.current()) return;
            if (!closing.tracking() && !LibboxRuntime.isMainIdle()) {
                // Another service instance owns the engine and has not queued its stop yet.
                // Do not block the single lifecycle executor on a barrier we cannot see.
                reportFailure(REASON_TUNNEL_CLOSING, false);
                return;
            }
            AndroidTunnelClose.WaitResult closeWait = awaitPreviousTunnelClosed(start);
            if (closeWait != AndroidTunnelClose.WaitResult.CLOSED) {
                if (closeWait == AndroidTunnelClose.WaitResult.TIMED_OUT)
                    reportFailure(REASON_TUNNEL_CLOSE_STUCK, false);
                return;
            }
            if (!start.current()) return;
            AndroidTunnelSession attempt = new AndroidTunnelSession();
            session = attempt;
            tunnelSessionId = java.util.UUID.randomUUID().toString();
            establishedAppPolicy = null;
            acquireConnectWakeLock();
            if (!start.current(permitted)) return;
            if (!verifiedNetworkIsCurrent(verifiedNetwork)) {
                reportFailure(REASON_VERIFIED_NETWORK_CHANGED, false);
                return;
            }
            Map<String, AndroidPathPolicy> pairs = AndroidPathPolicy.read(tunnelConfig);
            if (!pairs.isEmpty()) pathMonitor = new AndroidPathMonitor(pairs);
            startLibboxService(tunnelConfig, restore, () -> {
                if (!attempt.hasEstablishedTun() && !verifiedNetworkIsCurrent(verifiedNetwork)) {
                    verifiedNetworkRejected.set(true);
                    throw new IllegalStateException(REASON_VERIFIED_NETWORK_CHANGED);
                }
            });
            attempt.requireEstablishedTun();
            if (pendingProbeManagedDnstt && !DnsttReadyProbe.ready(start)) {
                retireTunnel();
                if (start.current()) reportFailure("proxy-unreachable", false);
                return;
            }
            if (pathMonitor != null && !pathMonitor.start(start)) {
                retireTunnel();
                if (start.current()) reportFailure("proxy-unreachable", false);
                return;
            }
            if (start.commit(permitted, () -> {
                if (session != attempt) throw new IllegalStateException("tunnel-closing");
                attempt.requireEstablishedTun();
                if (pathMonitor != null && !pathMonitor.verified()) {
                    verifiedNetworkRejected.set(true);
                    throw new IllegalStateException(REASON_VERIFIED_NETWORK_CHANGED);
                }
                persistLastGoodConfig();
                establishedSuperStrict = pendingSuperStrict;
                establishedStart = start;
                liveService = this;
                writeVpnState(STATE_CONNECTED, null);
                setTunnelLive(true);
                broadcastTunnelEvent(new Intent(ACTION_TUNNEL_UP).putExtra(EXTRA_MISSING_GEO, pendingMissingGeo));
            })) startStatsPoller();
        } catch (Exception | LinkageError e) {
            retireTunnel();
            if (!ended && start.current(permitted))
                reportFailure(verifiedNetworkRejected.get() ? REASON_VERIFIED_NETWORK_CHANGED : "start-failed", false);
        } finally {
            if (liveService != this) {
                retireTunnel();
                // A saved selection may cancel this attempt without queuing another service command.
                // Clear only the Connecting record this attempt published. Stop/revoke own their terminal event.
                if (!ended && !stopRequested && !start.current()) {
                    SharedPreferences prefs = getSharedPreferences(PREFS_NAME, MODE_PRIVATE);
                    synchronized (VpnRouterService.class) {
                        if (connectingEvent != null && connectingEvent.equals(prefs.getString(STATE_EVENT, null))) {
                            writeVpnState(STATE_DISCONNECTED, null);
                            broadcastTunnelEvent(new Intent(ACTION_TUNNEL_DOWN));
                        }
                    }
                    finishCommand(executingStartId);
                }
            }
            releaseConnectWakeLock();
        }
    }

    // The freshly started native instance owns its URL-test history and the private command socket.
    private static final class DnsttReadyProbe implements CommandClientHandler {
        private final CountDownLatch finished = new CountDownLatch(1);
        private volatile String commandStage = "connecting";
        private volatile String outboundStage = "no-snapshot";
        private boolean passed;

        private synchronized void complete(boolean success) {
            if (finished.getCount() == 0) return;
            passed = success;
            finished.countDown();
        }

        static boolean ready(AndroidTunnelStart start) {
            if (!start.current()) return false;
            DnsttReadyProbe probe = new DnsttReadyProbe();
            Thread worker = new Thread(() -> probe.run(start), "dnstt-ready");
            worker.setDaemon(true);
            long startedAt = SystemClock.elapsedRealtime();
            try {
                worker.start();
                return start.awaitDnsttReadiness(startedAt, SystemClock::elapsedRealtime,
                        timeout -> probe.finished.await(timeout, TimeUnit.MILLISECONDS), () -> probe.passed);
            } catch (InterruptedException e) {
                Thread.currentThread().interrupt();
                return false;
            } finally {
                probe.complete(false);
                Log.i(LOG_TAG, "DNSTT readiness: command=" + probe.commandStage
                        + " outbounds=" + probe.outboundStage
                        + " positiveCallback=" + probe.passed
                        + " elapsedMs=" + (SystemClock.elapsedRealtime() - startedAt));
            }
        }

        // Keep the connection and its cleanup on the same worker, including a late connect
        // that returns after the service stopped waiting for the result.
        private void run(AndroidTunnelStart start) {
            CommandClient client = null;
            try {
                if (finished.getCount() == 0 || !start.current()) return;
                CommandClientOptions options = new CommandClientOptions();
                options.addCommand(Libbox.CommandOutbounds);
                client = Libbox.newCommandClient(this, options);
                client.connect();
                commandStage = "connected";
                if (finished.getCount() == 0 || !start.current()) return;
                commandStage = "requesting-test";
                client.urlTest("proxy");
                commandStage = "test-requested";
                finished.await();
            } catch (InterruptedException e) {
                Thread.currentThread().interrupt();
            } catch (Exception | LinkageError e) {
                Log.w(LOG_TAG, "DNSTT readiness command failed");
            } finally {
                complete(false);
                if (client != null) {
                    try { client.disconnect(); }
                    catch (Exception | LinkageError e) { Log.w(LOG_TAG, "DNSTT readiness client disconnect failed"); }
                }
            }
        }

        public void writeOutbounds(OutboundGroupItemIterator items) {
            boolean hasProxy = false;
            while (items != null && items.hasNext()) {
                OutboundGroupItem item = items.next();
                if (item == null || !"proxy".equals(item.getTag()) || !"ssh".equals(item.getType())) continue;
                hasProxy = true;
                if (item.getURLTestDelay() > 0) {
                    outboundStage = "proxy-available";
                    complete(true);
                    return;
                }
            }
            outboundStage = hasProxy ? "proxy-pending" : "proxy-missing";
        }

        public void connected() { }
        public void disconnected(String message) { complete(false); }
        public void setDefaultLogLevel(int level) { }
        public void clearLogs() { }
        public void writeLogs(LogIterator logs) { }
        public void writeStatus(StatusMessage status) { }
        public void writeGroups(OutboundGroupIterator groups) { }
        public void initializeClashMode(StringIterator modes, String currentMode) { }
        public void updateClashMode(String mode) { }
        public void writeConnectionEvents(ConnectionEvents events) { }
    }

    private void reportStartFailure(Throwable error, boolean previousTunnelActive) {
        // A native parser may include the supplied configuration in an exception message.
        String code = "config-invalid";
        if (error instanceof IllegalArgumentException && error.getMessage() != null) {
            switch (error.getMessage()) {
                case "apps-empty":
                case "The TUN application allowlist is empty":
                case "Select at least one installed app for per-app VPN":
                    code = "apps-empty";
                    break;
                case "Cannot enforce an Android package exclusion":
                    code = "apps-missing";
                    break;
                case "per-app-listener":
                case "Per-app VPN requires a single TUN inbound":
                case "This service is incompatible with per-app VPN":
                case "This endpoint is incompatible with per-app VPN":
                case "Tor's SOCKS listener is incompatible with per-app VPN":
                case "ACME challenge listeners are incompatible with per-app VPN":
                    code = "per-app-listener";
                    break;
                case "Unsupported TUN DNS mode":
                case "Android cannot use a wildcard or loopback VPN DNS server":
                case "Android cannot use a loopback TUN DNS server":
                case "TUN needs a usable DNS address for an enabled address family":
                    code = "dns-invalid";
                    break;
            }
        }
        if (!ended) reportFailure(code, previousTunnelActive);
    }

    private void reportFailure(String code, boolean previousTunnelActive) {
        if (!executingStart.commit(() -> publishStartFailure(code, previousTunnelActive)) && !previousTunnelActive)
            finishCommand(executingStartId);
    }

    private void publishStartFailure(String code, boolean previousTunnelActive) {
        Log.w(LOG_TAG, "VPN start failed: " + code);
        Intent err = new Intent(ACTION_TUNNEL_ERROR);
        err.putExtra(EXTRA_ERROR_MESSAGE, code);
        err.putExtra("previous_tunnel_active", previousTunnelActive);
        if (!previousTunnelActive) {
            writeVpnState(STATE_ERROR, code);
            setTunnelLive(false);
        } else if (liveService == this) {
            // Record which request finished even if a recreated activity misses its rejection broadcast.
            writeVpnState(STATE_CONNECTED, null);
        }
        broadcastTunnelEvent(err);
        if (!previousTunnelActive) finishCommand(executingStartId);
    }

    private void persistLastGoodConfig() {
        try {
            SharedPreferences prefs = getSharedPreferences(PREFS_NAME, MODE_PRIVATE);
            SharedPreferences.Editor editor = prefs.edit();
            if (executingStart.switching()) {
                android.os.Bundle selection = currentServerSwitch(executingStart);
                if (selection == null || !executingStart.acceptsSwitch(executingUiCommand, pendingRestoreSource))
                    throw new IllegalStateException("VPN switch superseded");
                // Publish the pin and its recovery config in the same preferences transaction.
                for (String key : selection.keySet()) editor.putString(key, selection.getString(key));
                editor.putBoolean("auto_select_best_server", false);
            } else if (!isSourceCurrent(pendingRestoreSource)) {
                editor.remove(KEY_LAST_GOOD_CONFIG).remove(KEY_LAST_GOOD_SOURCE)
                        .remove(KEY_LAST_GOOD_MISSING_GEO)
                        .remove(KEY_LAST_GOOD_SOURCES).remove(KEY_LAST_GOOD_REVISION)
                        .remove(KEY_LAST_GOOD_PROBE_MANAGED_DNSTT).remove(KEY_LAST_GOOD_PER_APP_PREFS)
                        .remove(KEY_LAST_GOOD_PER_APP_MODE).remove(KEY_LAST_GOOD_PER_APP_PACKAGES).apply();
                return;
            }
            editor.putBoolean(LAST_GOOD_SUPER_STRICT, pendingSuperStrict);
            editor.putString(KEY_LAST_GOOD_CONFIG, pendingConfigJson);
            editor.putString(KEY_LAST_GOOD_SOURCES, pendingConfigSources);
            editor.putString(KEY_LAST_GOOD_REVISION, java.util.UUID.randomUUID().toString());
            editor.putString(KEY_LAST_GOOD_SOURCE, pendingRestoreSource);
            editor.putBoolean(KEY_LAST_GOOD_PROBE_MANAGED_DNSTT, pendingProbeManagedDnstt);
            editor.putBoolean(KEY_LAST_GOOD_MISSING_GEO, pendingMissingGeo);
            editor.putString(KEY_LAST_GOOD_PER_APP_PREFS, pendingPerAppPrefs);
            editor.putString(KEY_LAST_GOOD_PER_APP_MODE,
                    pendingPerAppMode != null ? pendingPerAppMode : "off");
            if (pendingPerAppPackages != null && pendingPerAppPackages.length > 0) {
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < pendingPerAppPackages.length; i++) {
                    if (i > 0) sb.append('\n');
                    sb.append(pendingPerAppPackages[i] != null ? pendingPerAppPackages[i] : "");
                }
                editor.putString(KEY_LAST_GOOD_PER_APP_PACKAGES, sb.toString());
            } else {
                editor.remove(KEY_LAST_GOOD_PER_APP_PACKAGES);
            }
            // The cached configuration and its legacy sidecar metadata are replaced together.
            editor.remove(KEY_LAST_GOOD_DNS_TUNNEL_DOMAIN);
            editor.remove(KEY_LAST_GOOD_DNS_TUNNEL_RESOLVERS);
            editor.remove(KEY_LAST_GOOD_DNS_TUNNEL_CERT);
            editor.remove(KEY_LAST_GOOD_DNS_TUNNEL_PORT);
            editor.remove(KEY_LAST_GOOD_DNS_TUNNEL_USE_SYSTEM_RESOLVER);
            editor.apply();
            Log.i(LOG_TAG, "AND-NETRES: persisted last-good config ("
                    + pendingConfigJson.length() + " chars, perAppMode="
                    + pendingPerAppMode + ", packages="
                    + (pendingPerAppPackages == null ? 0 : pendingPerAppPackages.length) + ")");
        } catch (Exception e) {
            if (executingStart.switching()) throw new IllegalStateException("VPN switch failed", e);
            Log.w(LOG_TAG, "AND-NETRES: persistLastGoodConfig threw: " + e.getMessage());
        }
    }

    private static AndroidTunnelPolicy.Preferences readAppPreferences(SharedPreferences prefs)
            throws org.json.JSONException {
        synchronized (VpnRouterService.class) {
            return readAppPreferences(prefs.getAll());
        }
    }

    private static AndroidTunnelPolicy.Preferences readAppPreferences(java.util.Map<String, ?> values)
            throws org.json.JSONException {
        String packages = (String) values.get(EXTRA_PER_APP_PACKAGES);
        return new AndroidTunnelPolicy.Preferences((String) values.get(EXTRA_PER_APP_MODE),
                packages == null ? "[]" : packages);
    }

    private boolean loadLastGoodConfig() {
        try {
            SharedPreferences prefs = getSharedPreferences(PREFS_NAME, MODE_PRIVATE);
            java.util.Map<String, ?> snapshot;
            String json;
            synchronized (VpnRouterService.class) {
                snapshot = prefs.getAll();
                pendingSuperStrict = Boolean.TRUE.equals(snapshot.get(LAST_GOOD_SUPER_STRICT));
                if (pendingSuperStrict != Boolean.TRUE.equals(snapshot.get(SUPER_STRICT))) return false;
                json = (String) snapshot.get(KEY_LAST_GOOD_CONFIG);
                if (json == null || json.isEmpty()) return false;
                executingStart.bindRestore((String) snapshot.get(KEY_LAST_GOOD_REVISION));
            }

            pendingConfigJson = json;
            pendingRestoreSource = (String) snapshot.get(KEY_LAST_GOOD_SOURCE);
            pendingConfigSources = (String) snapshot.get(KEY_LAST_GOOD_SOURCES);
            Boolean probe = (Boolean) snapshot.get(KEY_LAST_GOOD_PROBE_MANAGED_DNSTT);
            pendingProbeManagedDnstt = probe != null && probe;
            pendingMissingGeo = Boolean.TRUE.equals(snapshot.get(KEY_LAST_GOOD_MISSING_GEO));
            String savedMode = (String) snapshot.get(KEY_LAST_GOOD_PER_APP_MODE);
            pendingPerAppMode = savedMode == null ? "off" : savedMode;
            String packed = (String) snapshot.get(KEY_LAST_GOOD_PER_APP_PACKAGES);
            if (packed == null || packed.isEmpty()) {
                pendingPerAppPackages = new String[0];
            } else {
                pendingPerAppPackages = packed.split("\n");
            }
            AndroidTunnelPolicy.Preferences current = readAppPreferences(snapshot);
            if (current.supersedes((String) snapshot.get(KEY_LAST_GOOD_PER_APP_PREFS), pendingPerAppMode)) {
                pendingPerAppMode = current.mode;
                pendingPerAppPackages = current.packages.toArray(new String[0]);
            }
            if (pendingSuperStrict) {
                pendingPerAppMode = "off";
                pendingPerAppPackages = new String[0];
            }
            pendingPerAppPrefs = current.snapshot();
            Log.i(LOG_TAG, "AND-NETRES: loaded last-good config (" + json.length()
                    + " chars, perAppMode=" + pendingPerAppMode
                    + ", packages=" + pendingPerAppPackages.length + ")");
            return true;
        } catch (Exception e) {
            Log.w(LOG_TAG, "AND-NETRES: loadLastGoodConfig threw: " + e.getMessage());
            return false;
        }
    }

    private void acquireConnectWakeLock() {
        try {
            PowerManager pm = (PowerManager) getSystemService(POWER_SERVICE);
            if (pm == null) return;
            if (connectWakeLock != null && connectWakeLock.isHeld()) return;
            connectWakeLock = pm.newWakeLock(
                    PowerManager.PARTIAL_WAKE_LOCK,
                    "VpnRouter:tunnel-init");
            connectWakeLock.setReferenceCounted(false);
            connectWakeLock.acquire(60_000L);
            Log.i(LOG_TAG, "AND-NETRES: acquired connect wake-lock (60s timeout)");
        } catch (Exception e) {
            Log.w(LOG_TAG, "AND-NETRES: acquireConnectWakeLock threw: " + e.getMessage());
        }
    }

    private void releaseConnectWakeLock() {
        try {
            if (connectWakeLock != null && connectWakeLock.isHeld()) {
                connectWakeLock.release();
                Log.i(LOG_TAG, "AND-NETRES: released connect wake-lock");
            }
        } catch (Exception e) {
            Log.w(LOG_TAG, "AND-NETRES: releaseConnectWakeLock threw: " + e.getMessage());
        } finally {
            connectWakeLock = null;
        }
    }

    private void startLibboxService(String tunnelConfig, boolean restore, Runnable verifyBeforeTun) throws Exception {
        VpnRouterPlatformInterface platform = new VpnRouterPlatformInterface(this, session, executingStart,
                pendingPerAppMode, pendingPerAppPackages, restore, verifyBeforeTun);
        commandServer = LibboxRuntime.startChecked(tunnelConfig, platform, true);

        Log.i(LOG_TAG, "libbox service started successfully");
    }

    private android.content.BroadcastReceiver screenStateReceiver;
    private volatile boolean isScreenOn = true;

    private final AndroidStatsSubscription<CommandClient> stats = new AndroidStatsSubscription<>(
            new AndroidStatsSubscription.Client<CommandClient>() {
                public CommandClient create(long generation) throws Exception {
                    CommandClientOptions options = new CommandClientOptions();
                    options.addCommand(Libbox.CommandStatus);
                    options.setStatusInterval(TimeUnit.SECONDS.toNanos(2));
                    return Libbox.newCommandClient(new StatsHandler(generation, tunnelSessionId), options);
                }
                public void connect(CommandClient client) throws Exception { client.connect(); }
                public void disconnect(CommandClient client) throws Exception { client.disconnect(); }
            }, (task, delayMs) -> {
                ScheduledFuture<?> retry = lifecycleExecutor.schedule(() -> {
                    if (wantsStats()) task.run();
                }, delayMs, TimeUnit.MILLISECONDS);
                return () -> retry.cancel(false);
            });

    private boolean wantsStats() {
        return liveService == this && !ended && !stopRequested && isScreenOn && commandServer != null;
    }

    private void startStatsPoller() {
        if (wantsStats()) stats.start();
    }

    private void stopStatsPoller() {
        stats.stop();
    }

    private final class StatsHandler implements CommandClientHandler {
        private final long generation;
        private final String sessionId;
        private long lastSampleAt = -1; // Accessed only on the lifecycle executor.
        StatsHandler(long generation, String sessionId) {
            this.generation = generation;
            this.sessionId = sessionId;
        }

        public void writeStatus(StatusMessage status) {
            if (status == null || !wantsStats()) return;
            long receivedAt = SystemClock.elapsedRealtime();
            // Capture ownership at native callback time, before queuing the sample.
            String stateEvent = serviceStateEvent;
            String command = serviceStateCommand;
            if (stateEvent == null || !stateEvent.equals(serviceStateEvent)) return;
            boolean traffic = status.getTrafficAvailable();
            final long down = status.getDownlinkTotal(), up = status.getUplinkTotal();
            final int connections = status.getConnectionsIn();
            submitLifecycle(() -> {
                if (!wantsStats() || receivedAt <= lastSampleAt || !stats.acceptStatus(generation, receivedAt)) return;
                lastSampleAt = receivedAt;
                if (!traffic) return;
                Intent event = new Intent(ACTION_STATS);
                event.putExtra(UI_COMMAND, command);
                event.putExtra(STATE_EVENT, stateEvent);
                event.putExtra(ACTIVE_SESSION, sessionId);
                event.putExtra(EXTRA_STATS_AT, receivedAt);
                event.putExtra(EXTRA_STATS_DOWN, down);
                event.putExtra(EXTRA_STATS_UP, up);
                event.putExtra(EXTRA_STATS_CONN, connections);
                broadcastTunnelEvent(event);
            });
        }

        public void connected() { }

        public void disconnected(String message) {
            submitLifecycle(() -> {
                if (wantsStats()) stats.disconnected(generation);
            });
        }
        public void setDefaultLogLevel(int level) { }
        public void clearLogs() { }
        public void writeLogs(LogIterator logs) { }
        public void writeGroups(OutboundGroupIterator groups) { }
        public void writeOutbounds(OutboundGroupItemIterator items) { }
        public void initializeClashMode(StringIterator modes, String currentMode) { }
        public void updateClashMode(String mode) { }
        public void writeConnectionEvents(ConnectionEvents events) { }
    }

    private void retireTunnel() {
        AndroidTunnelSession old = session;
        CommandServer server = commandServer;
        detachTunnel();
        closeDetachedTunnel(old, server);
    }

    private void detachTunnel() {
        if (session == null) return;
        if (liveService == this) liveService = null;
        if (pathMonitor != null) pathMonitor.close();
        pathMonitor = null;
        establishedStart = null;
        establishedSuperStrict = false;
        session.retire();
        session = null;
        tunnelSessionId = null;
        commandServer = null;
    }

    private void closeDetachedTunnel(AndroidTunnelSession old, CommandServer server) {
        if (old == null) return;
        stopStatsPoller();
        closeReporter = this;
        // The barrier stays closed until main is idle and every descriptor is closed.
        closing.add(old, SystemClock.elapsedRealtime());
        // stopMain already bounds the wait and its gate survives a failed/partial start.
        if (server != null && !LibboxRuntime.stopMain(server)) {
            Log.w(LOG_TAG, "Waiting for native tunnel shutdown");
        }
        if (closing.closed(LibboxRuntime.isMainIdle())) {
            closeReporter = null;
        } else {
            scheduleCloseCheck();
        }
        releaseConnectWakeLock();
    }

    private AndroidTunnelClose.WaitResult awaitPreviousTunnelClosed(AndroidTunnelStart start) {
        long now = SystemClock.elapsedRealtime();
        try {
            return AndroidTunnelClose.await(
                    SystemClock::elapsedRealtime,
                    millis -> Thread.sleep(millis),
                    VpnRouterService::previousTunnelClosed,
                    () -> start.current() && !ended && !stopRequested,
                    closing.deadlineOr(now + AndroidTunnelClose.START_WAIT_MILLIS),
                    AndroidTunnelClose.POLL_MILLIS);
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
            return AndroidTunnelClose.WaitResult.CANCELLED;
        }
    }

    private static boolean previousTunnelClosed() {
        return LibboxRuntime.isMainIdle() && closing.closed(true);
    }

    private static void scheduleCloseCheck() {
        lifecycleExecutor.schedule(VpnRouterService::checkClosedTunnel,
                CLOSE_CHECK_INTERVAL_MILLIS, TimeUnit.MILLISECONDS);
    }

    private static void checkClosedTunnel() {
        long now = SystemClock.elapsedRealtime();
        VpnRouterService reporter = closeReporter;
        if (closing.closed(LibboxRuntime.isMainIdle())) {
            closeReporter = null;
            if (reporter != null) reporter.publishLateClose();
            return;
        }
        if (reporter != null && closing.expired(now)
                && !closing.stuckPublished() && reporter.publishCloseStuck()) {
            closing.publishedStuck();
        }
        lifecycleExecutor.schedule(VpnRouterService::checkClosedTunnel,
                closing.stuckPublished() ? CLOSE_CHECK_AFTER_STUCK_MILLIS : CLOSE_CHECK_INTERVAL_MILLIS,
                TimeUnit.MILLISECONDS);
    }

    private boolean publishCloseStuck() {
        synchronized (VpnRouterService.class) {
            SharedPreferences prefs = getSharedPreferences(PREFS_NAME, MODE_PRIVATE);
            String state = prefs.getString(KEY_VPN_STATE, null);
            String reason = prefs.getString(KEY_VPN_STATE_REASON, null);
            if (STATE_ERROR.equals(state) && REASON_TUNNEL_CLOSE_STUCK.equals(reason)) return true;
            boolean settled = STATE_DISCONNECTING.equals(state)
                    || (STATE_ERROR.equals(state) && REASON_TUNNEL_CLOSING.equals(reason));
            if (!settled) return false;
            if (!java.util.Objects.equals(prefs.getString(STATE_COMMAND, null),
                    prefs.getString(UI_COMMAND, null))) return false;
            executingUiCommand = prefs.getString(UI_COMMAND, null);
            writeVpnState(STATE_ERROR, REASON_TUNNEL_CLOSE_STUCK);
            broadcastTunnelEvent(new Intent(ACTION_TUNNEL_ERROR)
                    .putExtra(EXTRA_ERROR_MESSAGE, REASON_TUNNEL_CLOSE_STUCK));
            return true;
        }
    }

    private void publishLateClose() {
        synchronized (VpnRouterService.class) {
            SharedPreferences prefs = getSharedPreferences(PREFS_NAME, MODE_PRIVATE);
            String state = prefs.getString(KEY_VPN_STATE, null);
            String reason = prefs.getString(KEY_VPN_STATE_REASON, null);
            boolean closingError = STATE_ERROR.equals(state)
                    && (REASON_TUNNEL_CLOSE_STUCK.equals(reason) || REASON_TUNNEL_CLOSING.equals(reason));
            if (!STATE_DISCONNECTING.equals(state) && !closingError) return;
            // A new command can already be reserved without publishing its own state yet.
            // Complete only the retiring record, without claiming that newer UI request.
            executingUiCommand = prefs.getString(STATE_COMMAND, null);
            writeVpnState(STATE_DISCONNECTED, null);
            broadcastTunnelEvent(new Intent(ACTION_TUNNEL_DOWN));
        }
    }

    private void stopTunnel(boolean requested) {
        stopTunnel(requested, true);
    }

    private void stopTunnel(boolean requested, boolean publishState) {
        if (liveService != null && liveService != this && session == null) return;
        if (!requested && session == null && (serviceStateEvent == null ||
                !serviceStateEvent.equals(getSharedPreferences(PREFS_NAME, MODE_PRIVATE).getString(STATE_EVENT, null)))) return;
        boolean wasLive = session != null;
        String recorded = readVpnState();
        boolean wasActive = STATE_CONNECTING.equals(recorded) || STATE_CONNECTED.equals(recorded);
        setTunnelLive(false);
        boolean announce = publishState && (wasLive || wasActive || requested);
        if (announce && (wasLive || closing.tracking())
                && publishVpnStateIfOwned(serviceStateEvent, STATE_DISCONNECTING, null)) {
            closing.rearm(SystemClock.elapsedRealtime());
            broadcastTunnelEvent(new Intent(ACTION_TUNNEL_STOPPING));
        }
        retireTunnel();
        if (announce && previousTunnelClosed()
                && publishVpnStateIfOwned(serviceStateEvent, STATE_DISCONNECTED, null)) {
            broadcastTunnelEvent(new Intent(ACTION_TUNNEL_DOWN));
        }
    }

    @Override
    public synchronized void onRevoke() {
        if (ended) return;
        ended = true;
        String revoked = java.util.UUID.randomUUID().toString();
        supersedeUiCommand(getSharedPreferences(PREFS_NAME, MODE_PRIVATE), revoked);
        cancelScheduledRestart();
        submitLifecycle(() -> {
            executingUiCommand = revoked;
            writeVpnState(STATE_ERROR, "no-permission");
            stopTunnel(false, false);
            broadcastTunnelEvent(new Intent(ACTION_TUNNEL_ERROR).putExtra(EXTRA_ERROR_MESSAGE, "no-permission"));
        });
        super.onRevoke();
    }

    @Override
    public synchronized void onDestroy() {
        if (attachedService == this) attachedService = null;
        ended = true;
        releaseScreenStateReceiver();
        removeForegroundNotification();
        submitLifecycle(() -> {
            stopTunnel(false);
            quitNetCallbackThread();
        });
        super.onDestroy();
    }

    @Override
    public synchronized void onTaskRemoved(Intent rootIntent) {
        try {
            if (!ended && !stopRequested && commandServer != null && isIgnoringBatteryOptimizations()) {
                String ticket = java.util.UUID.randomUUID().toString();
                getSharedPreferences(PREFS_NAME, MODE_PRIVATE).edit().putString(RESTART_TICKET, ticket).apply();
                Intent restart = new Intent(getApplicationContext(), VpnRouterService.class)
                        .setAction(ACTION_RESTART).putExtra(RESTART_TICKET, ticket);
                PendingIntent pi = PendingIntent.getService(
                        this, 1, restart,
                        RESTART_FLAGS | PendingIntent.FLAG_UPDATE_CURRENT);
                AlarmManager am = (AlarmManager) getSystemService(ALARM_SERVICE);
                if (am != null && pi != null) {
                    am.set(AlarmManager.ELAPSED_REALTIME_WAKEUP,
                            SystemClock.elapsedRealtime() + 1500L, pi);
                    Log.i(LOG_TAG, "AND-NODOZE: onTaskRemoved — tunnel active + "
                            + "battery-exempt; scheduled restart in 1.5s");
                }
            } else if (commandServer != null) {
                Log.w(LOG_TAG, "AND-NODOZE: onTaskRemoved — tunnel active but NOT "
                        + "battery-exempt; cannot safely restart from background. "
                        + "Grant battery exemption for swipe-away recovery.");
            }
        } catch (Exception e) {
            Log.w(LOG_TAG, "AND-NODOZE: onTaskRemoved restart-schedule threw: " + e.getMessage());
        }
        super.onTaskRemoved(rootIntent);
    }

    private void cancelScheduledRestart() {
        getSharedPreferences(PREFS_NAME, MODE_PRIVATE).edit().remove(RESTART_TICKET).apply();
        try {
            Intent restart = new Intent(getApplicationContext(), VpnRouterService.class)
                    .setAction(ACTION_RESTART);
            PendingIntent pi = PendingIntent.getService(
                    this, 1, restart,
                    RESTART_FLAGS | PendingIntent.FLAG_NO_CREATE);
            if (pi != null) {
                AlarmManager am = (AlarmManager) getSystemService(ALARM_SERVICE);
                if (am != null) am.cancel(pi);
                pi.cancel();
                Log.i(LOG_TAG, "AND-NODOZE: cancelled pending swipe-recovery restart "
                        + "(explicit user stop)");
            }
        } catch (Exception e) {
            Log.w(LOG_TAG, "AND-NODOZE: cancelScheduledRestart threw: " + e.getMessage());
        }
    }

    private boolean isIgnoringBatteryOptimizations() {
        try {
            PowerManager pm = (PowerManager) getSystemService(POWER_SERVICE);
            return pm != null && pm.isIgnoringBatteryOptimizations(getPackageName());
        } catch (Exception e) {
            return false;
        }
    }

    private void refreshForegroundStatus() {
        if (!foregroundPosted || ended || attachedService != this) return;
        try {
            NotificationManager manager = (NotificationManager) getSystemService(NOTIFICATION_SERVICE);
            if (manager != null) manager.notify(NOTIFICATION_ID, buildNotification());
        } catch (RuntimeException error) {
            // Losing notification permission must not interrupt a working tunnel.
            Log.w(LOG_TAG, "Status notification unavailable: " + error.getClass().getSimpleName());
        }
    }

    private Notification buildNotification() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            NotificationChannel channel = new NotificationChannel(
                    NOTIFICATION_CHANNEL_ID,
                    notifChannel,
                    NotificationManager.IMPORTANCE_LOW);
            channel.setDescription(notifDescription);
            channel.setShowBadge(false);
            NotificationManager nm = (NotificationManager) getSystemService(NOTIFICATION_SERVICE);
            if (nm != null) nm.createNotificationChannel(channel);
        }

        Intent stopIntent = new Intent(this, VpnRouterService.class).setAction(ACTION_STOP);
        PendingIntent stopPi = PendingIntent.getService(
                this, 0, stopIntent,
                PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);

        // Android requires a foreground notification before the route has been verified.
        // Always consult current ownership again when rendering a delayed state change.
        boolean connected = ownsLiveTunnel() && STATE_CONNECTED.equals(readVpnState());
        NotificationCompat.Builder builder = new NotificationCompat.Builder(this, NOTIFICATION_CHANNEL_ID)
                .setContentTitle("VPNRouter")
                .setContentText(connected ? notifText : notifStarting)
                .setOnlyAlertOnce(true)
                .setSmallIcon(statusIconResource())
                .setOngoing(true)
                .addAction(android.R.drawable.ic_menu_close_clear_cancel, notifDisconnect, stopPi);
        Intent open = getPackageManager().getLaunchIntentForPackage(getPackageName());
        if (open != null) {
            open.addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP | Intent.FLAG_ACTIVITY_CLEAR_TOP);
            builder.setContentIntent(PendingIntent.getActivity(this, 1, open,
                    PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE));
        }
        return builder.build();
    }

    private int statusIconResource() {
        int id = getResources().getIdentifier("ic_stat_vpn", "drawable", getPackageName());
        return id != 0 ? id : android.R.drawable.ic_lock_idle_lock;
    }

    private ParcelFileDescriptor establishTun(TunOptions options, VpnRouterPlatformInterface platform) throws Exception {
        if (VpnService.prepare(this) != null) {
            throw new IllegalStateException("VPN permission not granted");
        }
        AndroidTunnelStart start = platform.start;
        String mode = platform.mode;
        String[] packages = platform.packages;
        Builder builder = new Builder()
                .setSession("Virtual Penguin Network")
                .setMtu(options.getMTU());

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            builder.setMetered(false);
        }

        List<String> inet4Addrs = addPrefixesAsAddresses(builder, options.getInet4Address());
        List<String> inet6Addrs = addPrefixesAsAddresses(builder, options.getInet6Address());

        boolean superStrict = pendingSuperStrict;
        if (superStrict != getSharedPreferences(PREFS_NAME, MODE_PRIVATE).getBoolean(SUPER_STRICT, false)
                || (superStrict && getLockdownStatus() != 3))
            throw new IllegalStateException("VPN lockdown or routing policy changed");
        List<String> inet4Routes = superStrict ? Collections.emptyList() :
                addPrefixesAsRoutes(builder, options.getInet4RouteAddress());
        boolean any4 = !inet4Routes.isEmpty();
        if (!any4) builder.addRoute("0.0.0.0", 0);
        List<String> inet6Routes = superStrict ? Collections.emptyList() :
                addPrefixesAsRoutes(builder, options.getInet6RouteAddress());
        boolean any6 = !inet6Routes.isEmpty();
        if (!any6) builder.addRoute("::", 0);

        Log.i(LOG_TAG, "openTun: mtu=" + options.getMTU());
        Log.i(LOG_TAG, "openTun: inet4 addresses=" + joinPrefixes(inet4Addrs));
        Log.i(LOG_TAG, "openTun: inet6 addresses=" + joinPrefixes(inet6Addrs));
        Log.i(LOG_TAG, "openTun: inet4 routes=" + joinPrefixes(inet4Routes)
                + (any4 ? "" : "; adding fallback 0.0.0.0/0"));
        Log.i(LOG_TAG, "openTun: inet6 routes=" + joinPrefixes(inet6Routes)
                + (any6 ? "" : "; adding fallback ::/0"));

        if (AndroidTunnelPolicy.usesVpnDns(options.getDNSMode().getValue())) {
            StringIterator dnsServers = options.getDNSServerAddress();
            if (dnsServers == null || !dnsServers.hasNext()) {
                throw new IllegalArgumentException("No VPN DNS server was supplied");
            }
            while (dnsServers.hasNext()) builder.addDnsServer(dnsServers.next());
        }

        boolean isInclude = !superStrict && "include".equalsIgnoreCase(mode);
        boolean isExclude = !superStrict && "exclude".equalsIgnoreCase(mode);

        List<String> profileIncludes = superStrict
                ? java.util.Collections.emptyList()
                : packageList(options.getIncludePackage());
        List<String> profileExcludes = superStrict
                ? java.util.Collections.emptyList()
                : packageList(options.getExcludePackage());
        if (!profileIncludes.isEmpty() && !profileExcludes.isEmpty()) {
            throw new IllegalArgumentException("TUN cannot combine included and excluded applications");
        }
        List<String> selected = packages == null
                ? java.util.Collections.emptyList() : java.util.Arrays.asList(packages);
        Map<String, Integer> applied = new TreeMap<>();
        boolean allowlist = isInclude || (!isExclude && !profileIncludes.isEmpty());
        if (allowlist) {
            AndroidTunnelPolicy.requireAllowedPackage(isInclude ? selected : profileIncludes,
                    pkg -> addPackage(builder, pkg, true, applied));
        } else if (!superStrict) {
            Iterable<String> excluded = isExclude ? selected : profileExcludes;
            AndroidTunnelPolicy.applyExcludedPackages(mode, excluded, pkg -> addPackage(builder, pkg, false, applied));
            builder.addDisallowedApplication(getPackageName());
        }

        // Android applies these filters to UIDs. Report packages that inherit the policy
        // from any accepted package, including exclusions inherited from this app.
        Set<Integer> uids = new HashSet<>(applied.values());
        if (!superStrict && !allowlist) uids.add(getApplicationInfo().uid);
        boolean filtered = allowlist || isExclude || !profileExcludes.isEmpty();
        AndroidTunnelPolicy.Owners owners = filtered
                ? new AndroidTunnelPolicy.Owners(allowlist, uids, Build.VERSION.SDK_INT) : null;
        Set<String> effective = new TreeSet<>(applied.keySet());
        for (int uid : uids) {
            String[] group = getPackageManager().getPackagesForUid(uid);
            if (group != null) Collections.addAll(effective, group);
        }
        if (!allowlist && !applied.containsKey(getPackageName())) effective.remove(getPackageName());
        Set<String> shared = new TreeSet<>(effective);
        shared.removeAll(applied.keySet());

        // The profile can supply its own packages when the picker is off. Keep what the
        // builder accepted separate from the picker selection submitted for this session.
        String activeMode = allowlist ? "include" : (isExclude || !effective.isEmpty() ? "exclude" : "off");
        String snapshot = new org.json.JSONObject()
                .put("ActiveMode", activeMode)
                .put("ActivePackages", new org.json.JSONArray(effective))
                .put("SharedUidPackages", new org.json.JSONArray(shared))
                .put("RequestedMode", mode == null ? "off" : mode)
                .put("RequestedPackages", new org.json.JSONArray(selected)).toString();
        requireMainStartPermitted(start);
        if (establishedStart != start) platform.verifyBeforeTun.run();
        ParcelFileDescriptor pfd = platform.restore && establishedStart != start
                ? start.establishRestoredTun(this::isCachedSourceEligible, builder::establish)
                : establishForStart(start, builder::establish);
        if (pfd == null) {
            throw new Exception("VpnService.Builder.establish returned null");
        }
        platform.owners = owners;
        establishedAppPolicy = snapshot;
        return pfd;
    }

    private <T> T establishForStart(AndroidTunnelStart start, java.util.concurrent.Callable<T> establish) throws Exception {
        if (establishedStart == start) return establish.call();
        if (start.switching())
            return start.establishRestoredTun(() -> currentServerSwitch(start) != null, establish);
        return start.establishTun(establish);
    }

    private void requireMainStartPermitted(AndroidTunnelStart start) {
        if (ended || stopRequested || !LibboxRuntime.mainStartPermitted() ||
                (establishedStart != start && !start.current())) throw new IllegalStateException("tunnel-closing");
    }

    private static List<String> addPrefixesAsAddresses(Builder builder, RoutePrefixIterator iter) {
        List<String> applied = new ArrayList<>();
        if (iter == null) return applied;
        while (iter.hasNext()) {
            RoutePrefix p = iter.next();
            if (p == null) continue;
            String addr = p.address();
            if (addr != null && !addr.isEmpty()) {
                builder.addAddress(addr, p.prefix());
                applied.add(addr + "/" + p.prefix());
            }
        }
        return applied;
    }

    private static List<String> addPrefixesAsRoutes(Builder builder, RoutePrefixIterator iter) {
        List<String> applied = new ArrayList<>();
        if (iter == null) return applied;
        while (iter.hasNext()) {
            RoutePrefix p = iter.next();
            if (p == null) continue;
            String addr = p.address();
            if (addr != null && !addr.isEmpty()) {
                builder.addRoute(addr, p.prefix());
                applied.add(addr + "/" + p.prefix());
            }
        }
        return applied;
    }

    private static String joinPrefixes(List<String> items) {
        if (items == null || items.isEmpty()) return "<empty>";
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < items.size(); i++) {
            if (i > 0) sb.append(", ");
            sb.append(items.get(i));
        }
        return sb.toString();
    }

    private static List<String> packageList(StringIterator iter) {
        List<String> packages = new ArrayList<>();
        while (iter != null && iter.hasNext()) packages.add(iter.next());
        return packages;
    }

    private boolean addPackage(Builder builder, String pkg, boolean allow, Map<String, Integer> applied) {
        try {
            // Android 14's VPN builder accepts unknown names. Check again when registering the TUN.
            int uid = getPackageManager().getApplicationInfo(pkg, 0).uid;
            if (allow) builder.addAllowedApplication(pkg);
            else builder.addDisallowedApplication(pkg);
            applied.put(pkg, uid);
            return true;
        } catch (PackageManager.NameNotFoundException e) {
            return false;
        }
    }

    private static final class VpnRouterPlatformInterface extends LibboxRuntime.PlatformDefaults {
        private final VpnRouterService service;
        private final AndroidTunnelSession session;
        private final AndroidTunnelStart start;
        private final String mode;
        private final String[] packages;
        private final boolean restore;
        private final Runnable verifyBeforeTun;
        private volatile AndroidTunnelPolicy.Owners owners;

        private volatile InterfaceUpdateListener defaultListener;
        private volatile Network lastInterfaceNetwork;
        private volatile ConnectivityManager.NetworkCallback defaultCallback;
        private volatile boolean firstUpdateFired = false;

        VpnRouterPlatformInterface(VpnRouterService service, AndroidTunnelSession session, AndroidTunnelStart start,
                                   String mode, String[] packages, boolean restore, Runnable verifyBeforeTun) {
            this.service = service;
            this.session = session;
            this.start = start;
            this.mode = mode;
            this.packages = packages == null ? null : packages.clone();
            this.restore = restore;
            this.verifyBeforeTun = verifyBeforeTun;
        }

        @Override
        public int openTun(TunOptions options) throws Exception {
            ParcelFileDescriptor pfd = session.openTun(() -> {
                service.requireMainStartPermitted(start);
                return service.establishTun(options, this);
            }, ParcelFileDescriptor::getFileDescriptor);
            service.requireMainStartPermitted(start);
            return service.establishForStart(start, pfd::getFd);
        }

        @Override
        public ConnectionOwner findConnectionOwner(int ipProtocol, String sourceAddress, int sourcePort,
                                                   String destinationAddress, int destinationPort) {
            // Never expose the UID or application name to libbox. An empty result
            // cannot satisfy either of the per-app admission rules.
            ConnectionOwner result = new ConnectionOwner();
            result.setUserId(-1);
            AndroidTunnelPolicy.Owners policy = owners;
            if (policy == null || !session.acceptsTraffic()
                    || (ipProtocol != OsConstants.IPPROTO_TCP && ipProtocol != OsConstants.IPPROTO_UDP)) {
                return result;
            }
            try {
                int uid;
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                    ConnectivityManager cm = service.getSystemService(ConnectivityManager.class);
                    if (cm == null) return result;
                    uid = cm.getConnectionOwnerUid(ipProtocol,
                            new InetSocketAddress(InetAddresses.parseNumericAddress(sourceAddress), sourcePort),
                            new InetSocketAddress(InetAddresses.parseNumericAddress(destinationAddress), destinationPort));
                } else {
                    uid = Libbox.findConnectionOwner(ipProtocol, sourceAddress, sourcePort,
                            destinationAddress, destinationPort).getUserId();
                }
                // A lookup can overlap a TUN replacement or retirement.
                if (policy.allows(uid) && session.acceptsTraffic() && policy == owners) {
                    result.setUserName(AndroidTunnelPolicy.APPROVED_OWNER);
                }
            } catch (Exception | LinkageError ignored) {
                // An unavailable owner is not proof that a socket is outside the exclusion list.
            }
            return result;
        }

        @Override
        public boolean usePlatformAutoDetectInterfaceControl() {
            return true;
        }

        @Override
        public void autoDetectInterfaceControl(int fd) throws Exception {
            if (!service.protect(fd)) {
                throw new Exception("VpnService.protect(" + fd + ") failed");
            }
        }

        @Override
        public void clearDNSCache() {
        }

        @SuppressLint("MissingPermission")
        @Override
        public NetworkInterfaceIterator getInterfaces() {
            try {
                ConnectivityManager cm = (ConnectivityManager)
                        service.getSystemService(CONNECTIVITY_SERVICE);
                if (cm == null) return null;

                Network[] networks = cm.getAllNetworks();
                List<NetworkInterface> sysIfaces;
                try {
                    sysIfaces = Collections.list(NetworkInterface.getNetworkInterfaces());
                } catch (Exception e) {
                    sysIfaces = new ArrayList<>();
                }

                List<io.nekohasekai.libbox.NetworkInterface> list = new ArrayList<>();
                for (Network net : networks) {
                    LinkProperties lp = cm.getLinkProperties(net);
                    NetworkCapabilities nc = cm.getNetworkCapabilities(net);
                    if (lp == null || nc == null) continue;

                    String ifName = lp.getInterfaceName();
                    if (ifName == null) continue;

                    NetworkInterface sysIface = null;
                    for (NetworkInterface si : sysIfaces) {
                        if (ifName.equals(si.getName())) { sysIface = si; break; }
                    }
                    if (sysIface == null) continue;

                    io.nekohasekai.libbox.NetworkInterface bi =
                            new io.nekohasekai.libbox.NetworkInterface();
                    bi.setName(ifName);

                    List<String> dnsHosts = new ArrayList<>();
                    if (lp.getDnsServers() != null) {
                        for (java.net.InetAddress a : lp.getDnsServers()) {
                            String h = a.getHostAddress();
                            if (h != null) dnsHosts.add(h);
                        }
                    }
                    bi.setDNSServer(new SimpleStringIterator(dnsHosts));

                    int t;
                    if (nc.hasTransport(NetworkCapabilities.TRANSPORT_WIFI)) {
                        t = Libbox.InterfaceTypeWIFI;
                    } else if (nc.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR)) {
                        t = Libbox.InterfaceTypeCellular;
                    } else if (nc.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET)) {
                        t = Libbox.InterfaceTypeEthernet;
                    } else {
                        t = Libbox.InterfaceTypeOther;
                    }
                    bi.setType(t);
                    bi.setIndex(sysIface.getIndex());
                    try { bi.setMTU(sysIface.getMTU()); } catch (Exception ignored) {}

                    List<String> addrs = new ArrayList<>();
                    for (InterfaceAddress ia : sysIface.getInterfaceAddresses()) {
                        java.net.InetAddress a = ia.getAddress();
                        String host = a.getHostAddress();
                        if (host == null) continue;
                        if (a instanceof Inet6Address) {
                            int pct = host.indexOf('%');
                            if (pct >= 0) host = host.substring(0, pct);
                        }
                        addrs.add(host + "/" + ia.getNetworkPrefixLength());
                    }
                    bi.setAddresses(new SimpleStringIterator(addrs));

                    int flags = 0;
                    if (nc.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)) {
                        flags = OsConstants.IFF_UP | OsConstants.IFF_RUNNING;
                    }
                    try {
                        if (sysIface.isLoopback()) flags |= OsConstants.IFF_LOOPBACK;
                        if (sysIface.isPointToPoint()) flags |= OsConstants.IFF_POINTOPOINT;
                        if (sysIface.supportsMulticast()) flags |= OsConstants.IFF_MULTICAST;
                    } catch (Exception ignored) {}
                    bi.setFlags(flags);

                    bi.setMetered(!nc.hasCapability(NetworkCapabilities.NET_CAPABILITY_NOT_METERED));

                    list.add(bi);
                }
                return new SimpleInterfaceIterator(list);
            } catch (Exception e) {
                Log.w(LOG_TAG, "getInterfaces failed: " + e.getMessage());
                return null;
            }
        }

        @Override
        public LocalDNSTransport localDNSTransport() {
            return null;
        }

        @Override
        public WIFIState readWIFIState() {
            return null;
        }

        @Override
        public boolean includeAllNetworks() { return false; }

        @Override
        public boolean underNetworkExtension() { return false; }

        @Override
        public void startDefaultInterfaceMonitor(InterfaceUpdateListener listener) {
            this.defaultListener = listener;
            ConnectivityManager cm = (ConnectivityManager)
                    service.getSystemService(CONNECTIVITY_SERVICE);
            if (cm == null) {
                Log.w(LOG_TAG, "Phase 6.2: ConnectivityManager unavailable");
                return;
            }

            Handler handler = service.ensureNetCallbackHandler();
            ConnectivityManager.NetworkCallback callback = new ConnectivityManager.NetworkCallback() {
                private void update(Network network) {
                    handler.post(() -> {
                        if (this == defaultCallback) fireUpdate(cm, network);
                    });
                }

                @Override
                public void onAvailable(Network network) { update(network); }

                @Override
                public void onCapabilitiesChanged(Network network, NetworkCapabilities caps) { update(network); }

                @Override
                public void onLinkPropertiesChanged(Network network, LinkProperties properties) { update(network); }

                @Override
                public void onLost(Network network) {
                    handler.post(() -> {
                        if (this != defaultCallback) return;
                        InterfaceUpdateListener l = defaultListener;
                        Network last = lastInterfaceNetwork;
                        if (l == null || service.session != session || (last != null && !last.equals(network))) return;
                        lastInterfaceNetwork = null;
                        AndroidPathMonitor monitor = service.pathMonitor;
                        if (monitor != null && service.session == session) monitor.networkChanged(0);
                        try { l.updateDefaultInterface("", -1, false, false); }
                        catch (Exception e) {
                            Log.w(LOG_TAG, "Default interface loss notification failed");
                        }
                    });
                }
            };
            defaultCallback = callback;

            try {
                // Use the physical network even when this application is inside its own VPN.
                NetworkRequest request = new NetworkRequest.Builder()
                        .addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
                        .addCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN)
                        .addCapability(NetworkCapabilities.NET_CAPABILITY_NOT_RESTRICTED)
                        .build();
                if (Build.VERSION.SDK_INT >= 31) {
                    cm.registerBestMatchingNetworkCallback(request, callback, handler);
                } else if (Build.VERSION.SDK_INT >= 26) {
                    cm.requestNetwork(request, callback, handler);
                } else {
                    cm.requestNetwork(request, callback);
                }
            } catch (Exception e) {
                Log.e(LOG_TAG, "Phase 6.2: registering NetworkCallback failed: " + e.getMessage(), e);
            }

            handler.post(() -> {
                if (callback != defaultCallback || firstUpdateFired || service.session != session) return;
                try {
                    Network active = cm.getActiveNetwork();
                    NetworkCapabilities caps = active == null ? null : cm.getNetworkCapabilities(active);
                    if (caps != null && !caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN))
                        fireUpdate(cm, active);
                } catch (Exception e) {
                    Log.w(LOG_TAG, "Initial network lookup failed");
                }
            });
        }

        private void fireUpdate(ConnectivityManager cm, Network network) {
            InterfaceUpdateListener l = defaultListener;
            AndroidPathMonitor monitor = service.pathMonitor;
            if (l == null || service.session != session) return;
            if (!network.equals(lastInterfaceNetwork)) {
                lastInterfaceNetwork = network;
                if (monitor != null) monitor.networkChanged(0);
            }

            if (firstUpdateFired) {
                try {
                    SharedPreferences prefs = service.getSharedPreferences(
                            PREFS_NAME, Context.MODE_PRIVATE);
                    boolean autoReconnect = prefs.getBoolean(KEY_AUTO_RECONNECT, true);
                    if (!autoReconnect) {
                        Log.i(LOG_TAG, "AND-NETRES: auto-reconnect OFF — "
                                + "skipping default-interface update");
                        return;
                    }
                } catch (Exception ignored) {
                }
            }

            // The same Network can acquire new link properties. A failed
            // interface update must leave the path unverified, too.
            if (monitor != null) monitor.networkChanged(0);
            try {
                LinkProperties lp = cm.getLinkProperties(network);
                if (lp == null) return;
                String name = lp.getInterfaceName();
                if (name == null || name.isEmpty()) return;

                int index = -1;
                for (int attempt = 0; attempt < 10 && index < 0; attempt++) {
                    try {
                        java.net.NetworkInterface ni = java.net.NetworkInterface.getByName(name);
                        if (ni != null) { index = ni.getIndex(); break; }
                    } catch (Exception e) {
                    }
                    try { Thread.sleep(50); } catch (InterruptedException ignored) {}
                }

                if (l != defaultListener || service.session != session) return;
                l.updateDefaultInterface(name, index, false, false);
                if (l != defaultListener || service.session != session || index < 0) return;
                firstUpdateFired = true;
                if (monitor != null) monitor.networkChanged(network.getNetworkHandle());
            } catch (Exception e) {
                Log.w(LOG_TAG, "Phase 6.2: fireUpdate threw: " + e.getMessage());
            }
        }

        @Override
        public void closeDefaultInterfaceMonitor(InterfaceUpdateListener listener) {
            if (defaultCallback != null) {
                try {
                    ConnectivityManager cm = (ConnectivityManager)
                            service.getSystemService(CONNECTIVITY_SERVICE);
                    if (cm != null) cm.unregisterNetworkCallback(defaultCallback);
                } catch (Exception e) {
                    Log.w(LOG_TAG, "Phase 6.2: unregisterNetworkCallback threw: " + e.getMessage());
                }
                defaultCallback = null;
            }
            defaultListener = null;
            lastInterfaceNetwork = null;
            firstUpdateFired = false;
        }

        @Override
        public void sendNotification(io.nekohasekai.libbox.Notification notification) {
            String type = notification != null ? notification.getTypeName() : "null";
            String title = notification != null ? notification.getTitle() : "null";
            Log.i("Libbox", "notification: type=" + type + " title=" + title);
        }

    }

    private static final class SimpleStringIterator implements StringIterator {
        private final Iterator<String> iter;
        private final int total;
        SimpleStringIterator(List<String> list) {
            this.iter = list.iterator();
            this.total = list.size();
        }
        @Override public boolean hasNext() { return iter.hasNext(); }
        @Override public String next() { return iter.next(); }
        @Override public int len() { return total; }
    }

    private static final class SimpleInterfaceIterator implements NetworkInterfaceIterator {
        private final Iterator<io.nekohasekai.libbox.NetworkInterface> iter;
        SimpleInterfaceIterator(List<io.nekohasekai.libbox.NetworkInterface> list) {
            this.iter = list.iterator();
        }
        @Override public boolean hasNext() { return iter.hasNext(); }
        @Override public io.nekohasekai.libbox.NetworkInterface next() { return iter.next(); }
    }
}

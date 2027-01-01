package com.ninitux.vpnrouter;

import java.io.Closeable;
import java.io.FileDescriptor;
import java.io.FileInputStream;
import java.io.IOException;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.FutureTask;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicInteger;

public final class AndroidTunnelLifecycleTest {
    public static void main(String[] args) throws Exception {
        serviceChecksSwitchAndRestoreBeforePublishing();
        tileOpeningAndRestoreUseTheCurrentSelection();
        startupRecoveryMustPreserveSavedProfiles();
        reportsRequireAnExplicitLocalChoice();
        alwaysOnStatusRequiresOwnedNegativeAndRefreshesHome();
        optionalPromptsAndNotificationsFollowTheCurrentSession();
        restoreInvalidatedDuringPreflightCannotClaimOrPublish(true);
        restoreInvalidatedDuringPreflightCannotClaimOrPublish(false);
        replacementDuringPreflightKeepsEstablishedTunnel(false);
        replacementDuringPreflightKeepsEstablishedTunnel(true);
        revokedRestoreCannotClaimAfterPreflight(true);
        revokedRestoreCannotClaimAfterPreflight(false);
        revokedSourceCannotEstablishOrPublish(false);
        revokedSourceCannotEstablishOrPublish(true);
        lateActivationCannotSaveOrPublish();
        switchMustMatchTheOwnerAndPreparedRoute();
        managedDnsttReadinessWaitsForTheNativeResult();
        onlyTheSessionWithAnOpenDescriptorIsReady();
        lateTunWaitsForMainClose();
        statsReconnectOnlyForTheCurrentGeneration();
        javaUncaughtHandlerInstalledOnceWithoutServiceCapture();
    }

    private static void optionalPromptsAndNotificationsFollowTheCurrentSession() throws IOException {
        Path android = Path.of(System.getenv().getOrDefault("GITHUB_WORKSPACE", "."), "VPNRouter.Android");
        String activity = Files.readString(android.resolve("MainActivity.cs"));
        String start = activity.substring(activity.indexOf("protected override void OnCreate("),
                activity.indexOf("internal bool NeedsNotificationPermission()"));
        require(!start.contains("RequestPermissions(") && !start.contains("RequestStatusNotifications("),
                "first launch must not stack a notification request on system consent");
        String permissions = Files.readString(android.resolve("AndroidApp.Permissions.cs"));
        requireOrdered(permissions, "private void RespondToConnectionTip(", "session != MainActivity.ReadTunnelEvent()?.Session",
                "!AndroidStorage.HasConfirmedTunnel()", "!_tips.Dismiss(session, offer)",
                "if (accepted) activity.RequestStatusNotifications();", "if (accepted) OnReliabilityBatteryClicked(",
                "if (accepted) OnReliabilityAlwaysOnClicked(");
        String service = Files.readString(android.resolve("VpnRouterService.java"));
        requireOrdered(service, "private void removeForegroundNotification()", "foregroundPosted = false;",
                "startForeground(NOTIFICATION_ID, buildNotification()", "foregroundPosted = true;",
                "mainHandler.post(this::refreshForegroundStatus);", "private void refreshForegroundStatus()",
                "if (!foregroundPosted || ended || attachedService != this) return;",
                "manager.notify(NOTIFICATION_ID, buildNotification())", "private Notification buildNotification()",
                "ownsLiveTunnel() && STATE_CONNECTED.equals(readVpnState())",
                "setContentText(connected ? notifText : notifStarting)", "getLaunchIntentForPackage(getPackageName())",
                "setContentIntent(PendingIntent.getActivity(");
    }

    private static void reportsRequireAnExplicitLocalChoice() throws IOException {
        Path android = Path.of(System.getenv().getOrDefault("GITHUB_WORKSPACE", "."), "VPNRouter.Android");
        String layout = Files.readString(android.resolve("AndroidApp.axaml.cs"));
        String advanced = Files.readString(android.resolve("AndroidApp.AdvancedShell.cs"));
        String sheet = Files.readString(android.resolve("AndroidApp.QualityReports.cs"));
        String back = Files.readString(android.resolve("AndroidApp.Back.cs"));
        requireOrdered(layout, "_ctaDisconnect,", "_homeNoticeHost,", "BuildQualityReportsRow(advanced: false)",
                "BuildQualityReportsOverlay()", "Localization.MenuSectionDiagnostics",
                "_menuExportDiagItem, qualityReportsItem");
        requireOrdered(advanced, "_advFooterConnectBtn.Click += OnAdvancedAction;",
                "BuildQualityReportsRow(advanced: true)", "qualityReports,", "_advancedNoticeHost,", "_advConnectionRow");
        requireOrdered(advanced, "private void OnAdvancedAction(", "_advAction != CurrentAdvancedAction()",
                "case AndroidFooterAction.Cancel:", "CancelSubscriptionConnect();",
                "case AndroidFooterAction.Start when HasSavedSimpleConfig():",
                "case AndroidFooterAction.Stop:", "OnConnectClicked(sender, e);");
        requireOrdered(back, "if (CloseQualityReportsSheet()) return true;", "CloseAdvancedShell();");
        requireOrdered(sheet, "_reportsActionButton.Click += OnQualityReportsActionClicked;",
                "private void OnQualityReportsActionClicked(", "_qualityReportsOverlay?.IsVisible != true",
                "!AcceptTap(_reportTaps)", "SaveQualityReportsConsent(target)");
        require(sheet.indexOf("SaveQualityReportsConsent(") == sheet.lastIndexOf("SaveQualityReportsConsent("),
                "only the explicit action can change report consent");
        String share = Files.readString(android.resolve("AndroidConfigShare.cs"));
        require(!share.contains("ReportConsent") && !share.contains("QualityReports") &&
                !share.contains("quality_reports_opt_in"), "profile sharing must leave device consent alone");
    }

    private static void startupRecoveryMustPreserveSavedProfiles() throws IOException {
        Path android = Path.of(System.getenv().getOrDefault("GITHUB_WORKSPACE", "."), "VPNRouter.Android");
        String activity = Files.readString(android.resolve("MainActivity.cs"));
        requireOrdered(activity, "static readonly AndroidLaunchRecovery LaunchRecovery = new();",
                "protected override void OnCreate(", "switch (LaunchRecovery.Begin(filesDir))",
                "case AndroidLaunchRecovery.Action.ClearCaches:", "TryClearAndroidCaches();",
                "case AndroidLaunchRecovery.Action.SuggestDiagnostics:", "AndroidStorage.QueueSafeModeBannerForUi();",
                "base.OnCreate(savedInstanceState);", "protected override void OnResume()", "base.OnResume();",
                "LaunchRecovery.MarkResumed();", "AndroidApp.RefreshHomeAutostartOnResume();");
        requireOrdered(activity, "base.OnCreate(savedInstanceState);", "BackRequested += OnBackRequested;",
                "AndroidBackRequestedEventArgs e)", "if (e.Handled) return;", "e.Handled = AndroidApp.TryHandleBack();",
                "protected override void OnDestroy()", "BackRequested -= OnBackRequested;", "base.OnDestroy();");
        String storage = Files.readString(android.resolve("AndroidStorage.cs"));
        String app = Files.readString(android.resolve("AndroidApp.axaml.cs"));
        String recovery = Files.readString(android.resolve("AndroidLaunchRecovery.cs"));
        require(!activity.contains("ResetUserSettings") && !storage.contains("ResetUserSettings") &&
                        !activity.contains("ResetServerSelection(") && !recovery.contains("AndroidStorage."),
                "no startup recovery may reset settings or the user's selection");
        require(!app.contains("LaunchFailureCounter.") && !activity.contains("LaunchFailureCounter."),
                "activity creation and one-shot view attachment must not count starts independently");
        String notifications = Files.readString(android.resolve("AndroidApp.Notifications.cs"));
        require(!notifications.contains("Clear data") && !notifications.contains("Очистить данные") &&
                        notifications.contains("Localization.MenuItemExportDiag"),
                "startup recovery must not instruct users to delete their data");
    }

    private static void alwaysOnStatusRequiresOwnedNegativeAndRefreshesHome() throws IOException {
        Path android = Path.of(System.getenv().getOrDefault("GITHUB_WORKSPACE", "."), "VPNRouter.Android");
        String service = Files.readString(android.resolve("VpnRouterService.java"));
        String probe = service.substring(service.indexOf("private boolean ownsLiveTunnel()"),
                service.indexOf("public static boolean hasRecentTunnelStatus()"));
        requireOrdered(probe, "liveService == this && !ended && !stopRequested && commandServer != null",
                "VpnRouterService service = attachedService;", "service == null || service.ended)",
                "CommandServer server = service.commandServer;", "server != null && service.ownsLiveTunnel()",
                "service.isAlwaysOn();", "if (attachedService != service || service.ended) return 0;",
                "if (alwaysOn) return 1;", "ownedBeforeRead && service.ownsLiveTunnel() && service.commandServer == server ? 2 : 0");

        String activity = Files.readString(android.resolve("MainActivity.cs"));
        requireOrdered(activity, "protected override void OnResume()", "base.OnResume();",
                "AndroidApp.RefreshHomeAutostartOnResume();", "protected override void OnNewIntent(");
        String lifecycle = Files.readString(android.resolve("AndroidApp.VpnLifecycle.cs"));
        requireOrdered(lifecycle, "private void OnIntentChanged(", "UpdateConnectionState(connected, owner);",
                "private void UpdateConnectionState(bool connected, AndroidTunnelEvent owner)", "UpdateConfigSummary();");
        String home = Files.readString(android.resolve("AndroidApp.SimpleHome.cs"));
        requireOrdered(home, "private void UpdateConfigSummary()", "RefreshHomeAutostartStatus();");
        String permissions = Files.readString(android.resolve("AndroidApp.Permissions.cs"));
        requireOrdered(permissions, "internal static void RefreshHomeAutostartOnResume()", "?.RefreshHomeAutostartStatus()",
                "private void RefreshHomeAutostartStatus()", "_autostartCardSubText.Text = AndroidSimpleHomeState.Autostart(sdk,",
                "AndroidSingBoxRuntime.GetAlwaysOnStatus, ReadLegacyAlwaysOnSetting)");
    }

    // The policy and descriptor cases run on the host JVM. Also pin where the Android service
    // uses those guards: moving preflight past teardown would disconnect a working VPN.
    private static void serviceChecksSwitchAndRestoreBeforePublishing() throws IOException {
        Path root = Path.of(System.getenv().getOrDefault("GITHUB_WORKSPACE", "."));
        String source = Files.readString(root.resolve("VPNRouter.Android/VpnRouterService.java"));
        String dispatch = source.substring(source.indexOf("int onStartCommand("),
                source.indexOf("public IBinder onBind("));
        String activity = Files.readString(root.resolve("VPNRouter.Android/MainActivity.cs"));
        // The status probe runs between command reservations. Disposing a LoadClass peer
        // here used to invalidate the monitor cached by the first Connect in this process.
        String runtime = Files.readString(root.resolve("VPNRouter.Core/Platform/Android/AndroidSingBoxRuntime.cs"));
        requireOrdered(runtime, "JniType.GetCachedJniType(", "private static bool QueryService(",
                "var service = ServiceClassReference;", "CallStaticBooleanMethod(service, method)");
        String storage = Files.readString(root.resolve("VPNRouter.Android/AndroidStorage.cs"));
        requireOrdered(storage, "private static T WithCommandPreferences", "AndroidSingBoxRuntime.ServiceClassReference",
                "MonitorEnter(reference)", "action(prefs)", "MonitorExit(reference)");
        requireOrdered(storage, "SelectedSubscriptionRow() =>", "WithCommandPreferences(prefs =>",
                "string? Read(string key) => prefs.GetString(key, null);", "FindFeedRow(GetSubscriptions(), Read)");
        String picker = Files.readString(root.resolve("VPNRouter.Android/AndroidApp.ServerList.cs"));
        requireOrdered(picker, "var selected = AndroidStorage.SelectedSubscriptionRow()?.In(source);",
                "BuildServerRow(source, srv, selected)", "_srvRemoveBtn.IsEnabled = selected != null");
        String row = picker.substring(picker.indexOf("private Control BuildServerRowCore("),
                picker.indexOf("private Border BuildProtocolDisc("));
        requireOrdered(row, "!srv.IsTurnRelay && ReferenceEquals(selected, srv)", "await onTest(srv);",
                "var selectBtn = srv.IsTurnRelay ? null", "if (selectBtn is not null)",
                "ApplyServerSelection(source, srv)", "else", "radioOuter.IsVisible = false;",
                "SmpTurnRelayHopRowHint", "TextWrapping = TextWrapping.Wrap", "Children = { rowContent, hint }",
                "Children = { rowAction, testBtn }");
        require(!row.contains("ShowMenuFeedback("), "TurnRelay row guidance must not overlay navigation");
        String appPicker = Files.readString(root.resolve("VPNRouter.Android/AndroidApp.PerAppFilter.cs"));
        requireOrdered(appPicker, "var savedOutsideScan = _appPickerSelected", ".Except(_appPickerCache.Select",
                ".Concat(savedOutsideScan)", "selectedRows.Add(app)", "BuildAppRow(app)");
        requireOrdered(activity, "() => AndroidStorage.GetActiveServer(command)",
                "BuildConfigJson(entry, singboxLogPath, rules.OnMissingRuleSet,", "if (!AndroidStorage.IsCurrentUiCommand(command)) return;");
        String builder = Files.readString(root.resolve("VPNRouter.Android/AndroidConfigBuilder.cs"));
        require(activity.contains("ExtraColdStartOnly = \"cold_start_only\"")
                && source.contains("EXTRA_COLD_START_ONLY = \"cold_start_only\""), "cold start marker keys differ");
        requireOrdered(activity, "var rules = new AndroidGeoDataPreparation();",
                "await PrepareGeoDataAsync();", "if (!AndroidStorage.IsCurrentUiCommand(command)) return;",
                "BuildConfigJsonFromCustom(rawJson, singboxLogPath, rules.OnMissingRuleSet)",
                "origin.CompletePreparation(ReadTunnelEvent, _ => DispatchTunnelStart(command, configJson, rules, customSource))",
                "await PrepareGeoDataAsync();", "if (!AndroidStorage.IsCurrentUiCommand(command)) return;",
                "BuildConfigJson(entry, singboxLogPath, rules.OnMissingRuleSet, out var source,",
                "origin.CompletePreparation(ReadTunnelEvent, _ => DispatchTunnelStart(command, configJson, rules,",
                "restoreSource, entry.Dnstt is not null, verifiedNetwork, configSources, reportTarget)",
                ".PutExtra(ExtraColdStartOnly, rules.ColdStartOnly)", ".PutExtra(ExtraMissingGeo, rules.MissingGeo)");
        String imported = builder.substring(builder.indexOf("internal static string BuildConfigJsonFromCustom("));
        requireOrdered(imported, "CreateAndroidSettings(\"custom\")",
                "CustomConfigInjector.Inject(rawJson, processNames, settings, onMissingRuleSet)");
        requireOrdered(builder, "private static AppSettings CreateAndroidSettings(",
                "settings.App.BlockAds = AndroidStorage.GetBlockAds();");
        require(builder.contains("resolveRuleSet: null, onMissingRuleSet: onMissingRuleSet)")
                && builder.contains("CustomConfigInjector.Inject(rawJson, processNames, settings, onMissingRuleSet)"),
                "Android builder did not propagate rule-set availability");
        requireOrdered(dispatch, "getBooleanExtra(EXTRA_COLD_START_ONLY, false)", "submitCommand(startId,",
                "if (coldStartOnly && commandServer != null)", "reportFailure(missingGeo ? \"geo-unavailable\" : \"config-invalid\", true);",
                "return;", "startTunnel(() -> prepareTunnelConfig(cfg,", "pendingConfigJson = cfg;");
        require(!dispatch.contains("retireTunnel()"), "service retired the old tunnel during preflight");
        requireOrdered(dispatch, "prefs.contains(KEY_LAST_GOOD_DNS_TUNNEL_DOMAIN)",
                "reportFailure(\"retired-transport\", false);",
                "else if (loadLastGoodConfig())", "startTunnel(() -> prepareTunnelConfig(pendingConfigJson,");
        requireOrdered(activity, "internal void RequestConnect(", "AndroidStorage.HasRetiredSelection()",
                "PresentStartError(Localization.RetiredTransport, command);", "VpnService.Prepare(this)");
        requireOrdered(activity, "private async void StartTunnelService(", "AndroidStorage.HasRetiredSelection()",
                "ShowPreparationError(Localization.RetiredTransport);", "await app.PrepareSubscriptionConnectAsync(command);");

        String preflight = source.substring(source.indexOf("private String prepareTunnelConfig("),
                source.indexOf("private void startTunnel("));
        requireOrdered(preflight, "AndroidTunnelPolicy.prepare(", "reportStartFailure(e, commandServer != null);", "return null;");
        String failure = source.substring(source.indexOf("private void reportFailure("),
                source.indexOf("private void persistLastGoodConfig("));
        requireOrdered(failure, "if (!previousTunnelActive) {", "writeVpnState(STATE_ERROR,", "setTunnelLive(false);",
                "if (!previousTunnelActive) finishCommand(");
        require(!failure.contains("retireTunnel()"), "validation failure retired a working VPN");

        String start = source.substring(source.indexOf("private void startTunnel("),
                source.indexOf("private void reportStartFailure("));
        requireOrdered(start, "start.prepareAndClaim(preflight, permitted, () -> {", "select.run();", "detachTunnel();",
                "if (tunnelConfig == null)", "closeDetachedTunnel(previous, previousServer);", "if (!start.current()) return;",
                "if (!closing.tracking() && !LibboxRuntime.isMainIdle()) {",
                "reportFailure(REASON_TUNNEL_CLOSING, false);",
                "AndroidTunnelClose.WaitResult closeWait = awaitPreviousTunnelClosed(start);",
                "if (closeWait != AndroidTunnelClose.WaitResult.CLOSED) {",
                "if (closeWait == AndroidTunnelClose.WaitResult.TIMED_OUT)",
                "reportFailure(REASON_TUNNEL_CLOSE_STUCK, false);",
                "return;", "if (!start.current()) return;",
                "AndroidTunnelSession attempt = new AndroidTunnelSession();", "session = attempt;",
                "acquireConnectWakeLock();", "if (!start.current(permitted)) return;",
                "if (!verifiedNetworkIsCurrent(verifiedNetwork))", "reportFailure(REASON_VERIFIED_NETWORK_CHANGED, false);",
                "pathMonitor = new AndroidPathMonitor(pairs);", "startLibboxService(tunnelConfig, restore, () -> {",
                "if (!attempt.hasEstablishedTun() && !verifiedNetworkIsCurrent(verifiedNetwork))",
                "verifiedNetworkRejected.set(true);", "throw new IllegalStateException(REASON_VERIFIED_NETWORK_CHANGED);",
                "attempt.requireEstablishedTun();", "if (pendingProbeManagedDnstt && !DnsttReadyProbe.ready(start)) {",
                "retireTunnel();", "reportFailure(\"proxy-unreachable\", false);", "start.commit(permitted, () -> {",
                "if (session != attempt)", "attempt.requireEstablishedTun();",
                "if (pathMonitor != null && !pathMonitor.verified())", "verifiedNetworkRejected.set(true);",
                "persistLastGoodConfig();", "liveService = this;",
                "writeVpnState(STATE_CONNECTED,", "setTunnelLive(true);", "broadcastTunnelEvent(new Intent(ACTION_TUNNEL_UP).putExtra(EXTRA_MISSING_GEO, pendingMissingGeo))");
        requireOrdered(source, "public void onLost(Network network)", "if (this != defaultCallback) return;",
                "service.session != session", "!last.equals(network)", "monitor.networkChanged(0);",
                "l.updateDefaultInterface(\"\", -1, false, false)");
        requireOrdered(source, "private void fireUpdate(ConnectivityManager cm, Network network)",
                "monitor.networkChanged(0);", "if (!autoReconnect)", "monitor.networkChanged(0);",
                "l.updateDefaultInterface(name, index, false, false);",
                "if (l != defaultListener || service.session != session || index < 0) return;",
                "monitor.networkChanged(network.getNetworkHandle());");
        requireOrdered(start, "catch (Exception | LinkageError e)", "retireTunnel();",
                "reportFailure(verifiedNetworkRejected.get() ? REASON_VERIFIED_NETWORK_CHANGED :");
        requireOrdered(source, "private ParcelFileDescriptor establishTun(", "requireMainStartPermitted(start);",
                "if (establishedStart != start) platform.verifyBeforeTun.run();", "establishForStart(start, builder::establish);");
        requireOrdered(source, "public int openTun(TunOptions options)", "session.openTun(() -> {",
                "service.establishTun(options, this)");
        requireOrdered(source, "new HashSet<>(applied.values())", "uids.add(getApplicationInfo().uid)",
                "allowlist || isExclude || !profileExcludes.isEmpty()",
                "new AndroidTunnelPolicy.Owners(allowlist, uids, Build.VERSION.SDK_INT)",
                "establishForStart(start, builder::establish)", "if (pfd == null)", "platform.owners = owners;", "return pfd;");
        requireOrdered(source, "private volatile AndroidTunnelPolicy.Owners owners;", "public ConnectionOwner findConnectionOwner(",
                "result.setUserId(-1);", "policy == null || !session.acceptsTraffic()", "Build.VERSION_CODES.Q",
                "cm.getConnectionOwnerUid(ipProtocol,", "parseNumericAddress(sourceAddress), sourcePort",
                "parseNumericAddress(destinationAddress), destinationPort", "} else {", "Libbox.findConnectionOwner(",
                "policy.allows(uid) && session.acceptsTraffic() && policy == owners",
                "result.setUserName(AndroidTunnelPolicy.APPROVED_OWNER);", "catch (Exception | LinkageError ignored)");
        String probe = start.substring(start.indexOf("class DnsttReadyProbe"));
        requireOrdered(probe, "new Thread(() -> probe.run(start)", "long startedAt = SystemClock.elapsedRealtime()",
                "worker.start();", "start.awaitDnsttReadiness(startedAt, SystemClock::elapsedRealtime,",
                "probe.finished.await(timeout, TimeUnit.MILLISECONDS)", "() -> probe.passed",
                "finally", "probe.complete(false);");
        requireOrdered(probe, "private void run(AndroidTunnelStart start)", "if (finished.getCount() == 0 || !start.current()) return;",
                "Libbox.CommandOutbounds", "Libbox.newCommandClient(", "client.connect();",
                "if (finished.getCount() == 0 || !start.current()) return;", "client.urlTest(\"proxy\");",
                "finished.await();", "finally", "complete(false);", "client.disconnect()");
        requireOrdered(probe, "\"proxy\".equals(item.getTag())", "\"ssh\".equals(item.getType())",
                "item.getURLTestDelay() > 0", "complete(true)");
        require(!probe.contains("external_controller") && !probe.contains("new Socket(")
                && !probe.contains("ServerSocket"), "DNSTT readiness must use the private command server");
        String libbox = Files.readString(root.resolve("VPNRouter.Android/LibboxRuntime.java"));
        require(libbox.contains("options.setCommandServerListenPort(0);"), "Native status socket must remain private");

        requireOrdered(activity, "if (configMode == \"custom\")", "DispatchTunnelStart(command, configJson, rules, customSource)",
                "restoreSource, entry.Dnstt is not null, verifiedNetwork, configSources, reportTarget)",
                ".PutExtra(ExtraProbeManagedDnstt, probeManagedDnstt)");
        requireOrdered(source, "intent.getBooleanExtra(EXTRA_PROBE_MANAGED_DNSTT, false)",
                "pendingProbeManagedDnstt = probeManagedDnstt;",
                "editor.putBoolean(KEY_LAST_GOOD_PROBE_MANAGED_DNSTT, pendingProbeManagedDnstt);",
                "Boolean probe = (Boolean) snapshot.get(KEY_LAST_GOOD_PROBE_MANAGED_DNSTT);",
                "pendingProbeManagedDnstt = probe != null && probe;");

        requireOrdered(source, "String publishedSession = STATE_CONNECTED.equals(state) ? tunnelSessionId : null;",
                ".putString(ACTIVE_SESSION, publishedSession)", ".apply();",
                "serviceStateSession = publishedSession;", "serviceStateEvent = stateEvent;");
        requireOrdered(source, "private void broadcastTunnelEvent(", "event.putExtra(UI_COMMAND, serviceStateCommand);",
                "event.putExtra(STATE_EVENT, serviceStateEvent);", "event.putExtra(ACTIVE_SESSION, serviceStateSession);");
        String stop = source.substring(source.indexOf("private void stopTunnel("),
                source.indexOf("public synchronized void onRevoke("));
        requireOrdered(stop, "STATE_DISCONNECTING", "broadcastTunnelEvent(new Intent(ACTION_TUNNEL_STOPPING))",
                "retireTunnel();", "previousTunnelClosed()", "STATE_DISCONNECTED",
                "broadcastTunnelEvent(new Intent(ACTION_TUNNEL_DOWN))");
        require(!stop.contains("writeVpnState(STATE_ERROR"), "stop published a permanent error before the close deadline");
        String wait = source.substring(source.indexOf("private AndroidTunnelClose.WaitResult awaitPreviousTunnelClosed("),
                source.indexOf("private static boolean previousTunnelClosed("));
        requireOrdered(wait, "AndroidTunnelClose.await(",
                "() -> start.current() && !ended && !stopRequested", "closing.deadlineOr(",
                "AndroidTunnelClose.POLL_MILLIS");
        String closeCheck = source.substring(source.indexOf("private static void checkClosedTunnel("),
                source.indexOf("private boolean publishCloseStuck("));
        requireOrdered(closeCheck, "closing.closed(LibboxRuntime.isMainIdle())", "publishLateClose()",
                "closing.expired(now)", "!closing.stuckPublished()", "publishCloseStuck()",
                "CLOSE_CHECK_AFTER_STUCK_MILLIS");
        requireOrdered(source, "private boolean publishCloseStuck()", "STATE_DISCONNECTING.equals(state)",
                "writeVpnState(STATE_ERROR, REASON_TUNNEL_CLOSE_STUCK)",
                "broadcastTunnelEvent(new Intent(ACTION_TUNNEL_ERROR)");
        requireOrdered(source, "private void publishLateClose()", "REASON_TUNNEL_CLOSE_STUCK.equals(reason)",
                "STATE_DISCONNECTING.equals(state)", "prefs.getString(STATE_COMMAND, null)",
                "writeVpnState(STATE_DISCONNECTED, null)", "broadcastTunnelEvent(new Intent(ACTION_TUNNEL_DOWN))");
        requireOrdered(source, "private boolean publishVpnStateIfOwned(", "prefs.getString(UI_COMMAND, null)",
                "prefs.getString(STATE_EVENT, null)", "writeVpnState(state, reason)");
        String revoke = source.substring(source.indexOf("public synchronized void onRevoke("),
                source.indexOf("public synchronized void onDestroy("));
        require(revoke.contains("stopTunnel(false, false)"), "revoke closure overwrote the permission error");
        String strings = Files.readString(root.resolve("VPNRouter.Android/Localization.cs"));
        require(strings.contains("\"tunnel-close-stuck\""), "stuck-close reason is not localized");
        String closeBarrier = Files.readString(root.resolve("VPNRouter.Android/AndroidTunnelClose.java"));
        require(closeBarrier.contains("REPORT_STUCK_AFTER_MILLIS = 30_000L"),
                "slow native close envelope no longer fits the bounded deadline");
        int requestStart = activity.indexOf("public void RequestDisconnect()");
        String request = activity.substring(requestStart, activity.indexOf("protected override", requestStart));
        require(request.contains("StartService(intent);") && !request.contains("SetIntent("),
                "requesting stop published a result before the service");
        requireOrdered(activity, "case ActionTunnelStopping:", "case ActionTunnelUp:", "case ActionTunnelDown:",
                "SetIntent(AndroidStorage.HasConfirmedTunnel(), owner, refresh: action != ActionTunnelUp);",
                "AndroidApp.RefreshPerAppSelection();", "case ActionTunnelError:");
        requireOrdered(activity, "private void DispatchTunnelStart(", "if (!AndroidStorage.IsCurrentUiCommand(command)) return;",
                ".PutExtra(AndroidStorage.UiCommandKey, command)", "if (!AndroidStorage.IsCurrentUiCommand(command)) return;",
                "AndroidVerifiedNetwork.TryDispatch(verifiedNetwork, ReadAutoPickNetwork",
                "AndroidStorage.TryDispatchPreparedConnect(command, configSources, () =>",
                "StartForegroundService(intent)", "else StartService(intent);",
                "AndroidApp.OnManualConnectDispatched(command, reportTarget);", "RetryVerifiedConnect(command)");
        require(activity.contains("ExtraVerifiedNetwork = \"verified_network\"")
                && source.contains("EXTRA_VERIFIED_NETWORK = \"verified_network\""), "verified network keys differ");
        requireOrdered(dispatch, "intent.getLongExtra(EXTRA_VERIFIED_NETWORK, 0L)", "pendingConfigJson = cfg;", "}, verifiedNetwork);");
        requireOrdered(activity, "case ActionTunnelError:", "reason == ReasonVerifiedNetworkChanged",
                "activity.RetryVerifiedConnect(command, owner.StateEvent);", "PresentTunnelError(context, owner,");
        requireOrdered(activity, "private void RetryVerifiedConnect(", "AndroidStorage.IsCurrentUiCommand(command)",
                "AndroidApp.InvalidateAutoPickNetwork(force: true);", "StartTunnelService(command);");
        requireOrdered(source, "Map<String, Integer> applied = new TreeMap<>();",
                "new HashSet<>(applied.values())", "getPackagesForUid(uid)", "shared.removeAll(applied.keySet())",
                ".put(\"ActivePackages\", new org.json.JSONArray(effective))",
                ".put(\"SharedUidPackages\", new org.json.JSONArray(shared))", "establishedAppPolicy = snapshot;");
        requireOrdered(dispatch, "if (!start.current())", "return;",
                "AndroidTunnelPolicy.Preferences selection = readAppPreferences(prefs);", "sourcePrefs = selection.snapshot();",
                "mode = selection.mode", "packages = selection.packages", "startTunnel(() -> prepareTunnelConfig(cfg,",
                "pendingPerAppPrefs = sourcePrefs;");
        requireOrdered(source, "RESTART_FLAGS = PendingIntent.FLAG_ONE_SHOT | PendingIntent.FLAG_IMMUTABLE",
                "RESTART_FLAGS | PendingIntent.FLAG_UPDATE_CURRENT", "private void cancelScheduledRestart()", "remove(RESTART_TICKET)",
                "RESTART_FLAGS | PendingIntent.FLAG_NO_CREATE");
        requireOrdered(activity, "new AndroidTunnelEvent(intent?.GetStringExtra(AndroidStorage.UiCommandKey)",
                "owner.StateEvent == null || (action == ActionStats ? ReadServiceEvent() : ReadTunnelEvent()) != owner",
                "case ActionTunnelError:", "PresentTunnelError(context, owner,");
        requireOrdered(activity, "void ShowPreparationError(string message) => origin.CompletePreparation(",
                "PresentTunnelError(this, owner, message", "origin.CompletePreparation(ReadTunnelEvent, _ => DispatchTunnelStart(");
        requireOrdered(source, "String stateEvent = serviceStateEvent;", "String command = serviceStateCommand;",
                "event.putExtra(UI_COMMAND, command);", "event.putExtra(STATE_EVENT, stateEvent);", "event.putExtra(ACTIVE_SESSION, sessionId);");
        String tile = Files.readString(root.resolve("VPNRouter.Android/VpnTileService.cs"));
        requireOrdered(tile, "command ??= AndroidStorage.BeginUiCommand();", "intent.PutExtra(AndroidStorage.UiCommandKey, command);",
                "PendingIntent.GetActivity(");
        requireOrdered(activity, "case VPNRouter.Core.Services.TileIntentContract.ReasonConnect:", "intent.GetStringExtra(AndroidStorage.UiCommandKey)",
                "AndroidStorage.IsCurrentUiCommand(command)", "Post(() => RequestConnect(command))");
        requireOrdered(dispatch, "if (!start.current())", "if (commandServer != null)", "hasLiveTunnel()",
                "broadcastTunnelEvent(new Intent(ACTION_TUNNEL_UP))", "else if (loadLastGoodConfig())");
        require(source.contains("synchronized void onTaskRemoved(") && source.contains("synchronized void onRevoke(")
                && source.contains("synchronized int onStartCommand("), "swipe scheduling must serialize with revoke and stop");
        require(activity.contains("private ConnectConsentGate _consentGate = new();"), "fresh launches must start with an empty consent gate");
        requireOrdered(activity, "base.OnCreate(savedInstanceState);", "if (savedInstanceState != null)",
                "_consentGate = _retainedConsentGate ?? new ConnectConsentGate(",
                "savedInstanceState.GetString(AndroidStorage.UiCommandKey), savedInstanceState.GetString(QueuedConsentKey)",
                "_retainedConsentGate = _consentGate;", "Instance = this;");
        requireOrdered(activity, "protected override void OnSaveInstanceState(", "var (owner, pending) = _consentGate.Requests;",
                "outState.PutString(AndroidStorage.UiCommandKey, owner);", "outState.PutString(QueuedConsentKey, pending);");
        String resume = activity.substring(activity.indexOf("protected override void OnResume()"),
                activity.indexOf("protected override void OnNewIntent("));
        requireOrdered(resume, "base.OnResume();", "_consentGate.ClaimPending(ReferenceEquals(Instance, this) && !IsFinishing,",
                "AndroidStorage.IsCurrentUiCommand) is { } pending)", "RequestConnect(pending);");
        String result = activity.substring(activity.indexOf("protected override void OnActivityResult("),
                activity.indexOf("private static string? _pendingExportContent;"));
        requireOrdered(result, "if (requestCode != RequestVpnConsent)", "if (!ReferenceEquals(Instance, this)) return;",
                "var command = _consentGate.ResolveResult(AndroidStorage.IsCurrentUiCommand);",
                "if (command is null || !AndroidStorage.IsCurrentUiCommand(command)) return;", "resultCode == Result.Ok",
                "StartTunnelService(command);", "else if (resultCode == Result.Canceled)",
                "ReadTunnelEvent() is { } owner && owner.OwnsCommand(command)",
                "AndroidVpnPermissionCancelled", "consentCancelled: true);",
                "else", "PresentStartError(Localization.TunnelError(\"no-permission\"), command);");
        requireOrdered(activity, "private static void PresentTunnelError(", "AndroidApp.OnManualConnectInterrupted(owner.Command);",
                "AndroidStorage.FinishServerSwitch(owner.Command);", "SetIntent(true, owner);",
                "SetIntent(false, owner, refresh: true);", "if (ReadTunnelEvent() != owner) return;",
                "ConnectionNoticeReported?.Invoke(new(owner, message, consentCancelled));");
        require(!result.contains("RequestConnect(") && !resume.contains("Post(() => RequestConnect("),
                "consent retry must be claimed and started on the resumed activity");
        String free = Files.readString(root.resolve("VPNRouter.Android/AndroidApp.FreeConfigs.cs"));
        requireOrdered(free, "private void OnFreeConfigsUseClicked(", "MainActivity.Instance?.ConfirmProfileChange(",
                "!ReferenceEquals(_fcSelectedEntry, entry)", "rawUri != entry.RawUri", "!AndroidPublicServers.CanConnect(entry)",
                "var command = ReserveConnectCommand();", "AndroidStorage.SelectSingleServer(", "RefreshConfigModeUiFromStorage();",
                "RequestConnect(command);");
        String simple = Files.readString(root.resolve("VPNRouter.Android/AndroidApp.VpnLifecycle.cs"));
        requireOrdered(simple, "private void CancelSubscriptionConnect()", "!AndroidStorage.IsCurrentUiCommand(command)",
                "if (!AcceptTap(_vpnTaps)) return;", "MainActivity.Instance?.RequestDisconnect();",
                "private async void OnConnectClicked(", "if (sender != null && !AcceptTap(_vpnTaps)) return;",
                "if (MainActivity.IntendedConnected)", "activity.RequestDisconnect();");
        String connect = simple.substring(simple.indexOf("private async void OnConnectClicked("),
                simple.indexOf("private void OnIntentChanged("));
        requireOrdered(connect, "if (LoadingSubscription) return;",
                "var homeEditor = _advShellOverlay?.IsVisible != true && _inputCard?.IsVisible == true;",
                "if (homeEditor) BindSimpleInput(preserveEdit: true);",
                "var input = homeEditor ?", ": AndroidStorage.SavedServerInput();",
                "var edited = homeEditor && AndroidSubscriptionRefresh.HasServerInputEdit(input, AndroidStorage.SavedServerInput())",
                "AndroidStorage.SubscriptionToRefresh(input)", "await ConnectSubscriptionAsync(subscriptionUrl);",
                "if (edited)", "command = ReserveConnectCommand();", "!TrySaveServerInput(command)",
                "activity.RequestConnect(command, manual: sender != null);");
        requireOrdered(activity, "internal void RequestConnect(string? reserved, bool manual = false)",
                "if (manual) AndroidApp.OnManualConnectRequested(command);", "VpnService.Prepare(this)");
        requireOrdered(activity, "private static void PresentTunnelError(", "AndroidApp.OnManualConnectInterrupted(owner.Command);",
                "SetIntent(true, owner);");
        requireOrdered(activity, "private void RetryVerifiedConnect(", "AndroidApp.OnManualConnectInterrupted(command);",
                "StartTunnelService(command);");
        requireOrdered(activity, "await app.PrepareSubscriptionConnectAsync(command);",
                "verifiedNetwork = network;", "return error;",
                "await AndroidSubscriptionRefresh.PrepareAndResolveAsync(PrepareSubscriptionAsync,",
                "() => AndroidStorage.IsCurrentUiCommand(command)", "() => AndroidStorage.GetActiveServer(command)",
                "if (resolved is null) return;", "BuildConfigJson(entry, singboxLogPath, rules.OnMissingRuleSet,",
                "restoreSource, entry.Dnstt is not null, verifiedNetwork, configSources, reportTarget)");
        String refresh = Files.readString(root.resolve("VPNRouter.Android/AndroidSubscriptionRefresh.cs"));
        requireOrdered(refresh, "Task<VlessServerEntry?> PrepareAndResolveAsync(", "var error = await prepare();",
                "if (!current()) return null;", "if (error != null)", "rejected(error);", "return null;", "var row = resolve();");
        requireOrdered(simple, "PrepareSubscriptionConnectAsync(string command)", "await RefreshStoredSubscriptionAsync(",
                "catch (Exception ex) when (ex is UnsupportedSubscriptionChainException or UnsupportedServerOptionException)",
                "return (ex.Message, null);");
        requireOrdered(simple, "private string? ReserveConnectCommand()", "AndroidStorage.BeginUiCommand();",
                "if (command == null) ShowMenuFeedback(Localization.TunnelError(\"command-unavailable\"));", "return command;");
        String external = Files.readString(root.resolve("VPNRouter.Android/VpnControlReceiver.cs"));
        require(external.contains("SvcActionStart = \"com.ninitux.vpnrouter.TILE_START\""), "external restore requires an unticketed action");
        requireOrdered(external, "case ActExtToggle:", "TileClickPlanner.Plan(AndroidStorage.ResolveVpnState().State,",
                "if (toggle == TileClickAction.Ignore) return;", "start = toggle == TileClickAction.StartVpn;");
        String qr = Files.readString(root.resolve("VPNRouter.Android/AndroidApp.QrScanApply.cs"));
        String home = Files.readString(root.resolve("VPNRouter.Android/AndroidApp.axaml.cs"));
        String scanHome = home.substring(home.indexOf("private void OnSimpleQrScanClicked("),
                home.indexOf("private static void HideAndroidSoftKeyboard()"));
        requireOrdered(scanHome, "var before = input.Text;", "MainActivity.PendingQrScanCallback =",
                "input.Text != before", "revision != AndroidStorage.SubscriptionImportRevision",
                "saved != AndroidStorage.SavedServerInput()", "AndroidQuickAdd.Parse(text, out error)",
                "input.Text = text!.Trim();");
        require(!scanHome.contains("ReserveConnectCommand(") && !scanHome.contains("RequestConnect(")
                && !scanHome.contains("ConnectSubscriptionAsync(") && !scanHome.contains("TrySaveServerInput(")
                && !scanHome.contains("SelectSingleServer("), "Home scans require a separate Connect tap");
        requireOrdered(qr, "if (_loadingSubscription?.Url == url && LoadingSubscription) return;",
                "var command = ReserveConnectCommand();", "if (command == null || !AndroidStorage.IsCurrentUiCommand(command)) return;",
                "_loadingSubscription = (url, command, fromInput);", "await RefreshStoredSubscriptionAsync(",
                "if (!WantsSubscription(command)) return;", "finally", "if (_loadingSubscription?.Command == command)",
                "if (!AndroidStorage.IsCurrentUiCommand(command)) return;", "RequestConnect(command);");
        String subscriptions = Files.readString(root.resolve("VPNRouter.Android/AndroidApp.SubscribePage.cs"));
        requireOrdered(subscriptions, "private void OnDeleteSubClicked(", "var id = sub.Id;", "var url = sub.Url;",
                "MainActivity.Instance?.ConfirmProfileChange(", "feeds.RemoveAll(s => s.Id == id && s.Url == url)");
        requireOrdered(activity, "internal void ConfirmProfileChange(", "var revision = AndroidStorage.SubscriptionImportRevision;",
                "Enabled = false", "SetNegativeButton(cancelLabel ?? Localization.SmpCtaCancel", "button.Click +=",
                "!button.Enabled", "!dialog.IsShowing", "!ReferenceEquals(_profileConfirmation, dialog)",
                "button.Enabled = false;", "dialog.Dismiss();", "ReferenceEquals(Instance, this)",
                "revision == AndroidStorage.SubscriptionImportRevision", "confirm();", "dialog.Show();",
                "button.Enabled = true;", "ViewConfiguration.DoubleTapTimeout", "protected override void OnDestroy()",
                "_profileConfirmation?.Dismiss();");
        String scanForm = subscriptions.substring(subscriptions.indexOf("private void OnSubscribeQrScanClicked("),
                subscriptions.indexOf("private async void OnSubsAddClicked("));
        requireOrdered(scanForm, "var before = input.Text;", "MainActivity.PendingQrScanCallback =",
                "input.Text != before", "revision != AndroidStorage.SubscriptionImportRevision",
                "AndroidSubscriptionRefresh.IsSubscriptionUrl(url)", "input.Text = url;",
                "activity.RequestQrCodeScan(subscriptionOnly: true);");
        requireOrdered(activity, "_qrSubscriptionOnly = subscriptionOnly;", "private void LaunchQrScanner()",
                "if (PendingQrScanCallback == null) return;", "AndroidQrScanSubscription", "AndroidQrScanAny",
                "method.Invoke(null, this, prompt);");
        requireOrdered(Files.readString(root.resolve("VPNRouter.Android/QrScanLauncher.java")),
                "launch(Activity activity, String prompt)", "integrator.setPrompt(prompt);", "integrator.initiateScan();");
        requireOrdered(Files.readString(root.resolve("VPNRouter.Android/Resources/layout/zxing_barcode_scanner.xml")),
                "zxing_barcode_surface", "zxing_viewfinder_view", "fitsSystemWindows=\"true\"",
                "zxing_status_view", "layout_marginBottom=", "android:textColor=");
        requireOrdered(subscriptions, "private void DiscardSubscriptionDraft(", "if (!draft.Changed) Close();",
                "CoreStrings.AndroidDraftDiscardBody, CoreStrings.AndroidDiscardEdits, Close, CoreStrings.AndroidKeepEditing);");
        requireOrdered(picker, "private void OnSrvRemoveClicked()", "IsManualServerList(sub) ? Strings.AndroidRemoveManualRow",
                "Strings.AndroidRemoveRowWarning", "ConfirmProfileChange(");
        require(!scanForm.contains("ReserveConnectCommand(") && !scanForm.contains("ApplyScannedTextAsync(")
                && !scanForm.contains("RequestConnect(") && !scanForm.contains("SaveSubscriptionEdits("),
                "A scan on the subscription form only fills the field");
        requireOrdered(subscriptions, "private async void OnSubsAddClicked(", "if (!SaveSubscriptionEdits(",
                "_subsNewUrl.Text = string.Empty;", "await RefreshOneAsync(entry);",
                "AndroidStorage.SaveSubscriptionRefresh(", "selectionWithdrawn: selectingCommand != null && !WantsSubscription(");
        requireOrdered(picker, "private void OnSrvAddClicked()", "if (!SaveSubscriptionEdits(",
                "_srvVlessUriInput.Text = string.Empty;");
        simpleHomeShowsActiveAndSavedPerAppPolicy(root);
    }

    private static void tileOpeningAndRestoreUseTheCurrentSelection() throws IOException {
        Path android = Path.of(System.getenv().getOrDefault("GITHUB_WORKSPACE", "."), "VPNRouter.Android");
        String tile = Files.readString(android.resolve("VpnTileService.cs"));
        requireOrdered(tile, "AndroidStorage.HasRestorableTunnel()", "TileClickPlanner.Plan(resolved.State, permissionGranted, hasSavedConfig)",
                "action is not (TileClickAction.StopVpn or TileClickAction.Ignore) && AndroidStorage.HasRetiredSelection()",
                "action = TileClickAction.OpenAppForSetup;", "case TileClickAction.StopVpn:", "StopVpn();",
                "case TileClickAction.OpenAppForPermission:", "OpenApp(TileIntentContract.ReasonPermission);",
                "case TileClickAction.OpenAppForSetup:", "OpenApp(TileIntentContract.ReasonSetup);");
        requireOrdered(tile, "AndroidStorage.TryDispatchTileStart(command =>", "SetAction(ActionStart)",
                ".PutExtra(AndroidStorage.UiCommandKey, command)", "StartForegroundService(intent)",
                "OpenApp(TileIntentContract.ReasonConnect, command)", "if (!allowed) OpenApp(TileIntentContract.ReasonSetup);");
        String application = Files.readString(android.resolve("MainApplication.cs"));
        requireOrdered(application, "public override void OnCreate()", "AndroidStorage.RegisterRestoreSourceCheck();");
        String activity = Files.readString(android.resolve("MainActivity.cs"));
        String open = activity.substring(activity.indexOf("private void HandleTileIntent("),
                activity.indexOf("private bool IsVpnTransportActive()"));
        requireOrdered(open, "Post(() => RequestConnect(command))", "case VPNRouter.Core.Services.TileIntentContract.ReasonSetup:",
                "AndroidStorage.HasRetiredSelection() ? Localization.RetiredTransport : Localization.TileSetupNeeded", "Toast.MakeText");
        require(!open.substring(open.indexOf("TileIntentContract.ReasonSetup:")).contains("RequestConnect("),
                "opening setup must not request consent or connect");
        String storage = Files.readString(android.resolve("AndroidStorage.cs"));
        requireOrdered(storage, "AndroidSubscriptionRefresh.HasRetiredSelection(GetServers(), GetSubscriptions(),",
                "TryDispatchTileStart(", "WithCommandPreferences(prefs =>", "ReadSimpleHomeSources().TryStartFromTile(",
                "() => CanRestore(prefs), ReserveUiCommand, dispatch, verify");
        requireOrdered(storage, "RegisterRestoreSourceCheck()", "\"restoreSourceCheck\", \"Ljava/util/concurrent/Callable;\"",
                "SetStaticObjectField(service, field, RestoreSourceCheck.PeerReference)", "CurrentRestoreSource(");
        requireOrdered(storage, "TryDispatchPreparedConnect(string command, string sources, Action dispatch)",
                "WithCommandPreferences(prefs =>", "AndroidSubscriptionRefresh.SavePreparedConnect(command, sources,",
                "dispatch();");
        requireOrdered(storage, "ResetServerSelection() => WithCommandPreferences(prefs =>",
                "AndroidSubscriptionRefresh.ResetServerSelection(GetServers()", "changes => CommitStrings(prefs, changes)");
        String menu = Files.readString(android.resolve("AndroidApp.PerAppFilter.cs"));
        requireOrdered(menu, "private void OnMenuResetSettingsClicked(", "MainActivity.Instance?.ConfirmProfileChange(",
                "Localization.MenuItemResetConfirm", "AndroidStorage.ResetServerSelection();",
                "ShowMenuFeedback(Localization.MenuItemResetDone);");
        String service = Files.readString(android.resolve("VpnRouterService.java"));
        requireOrdered(service, "String ACTION_TILE_START = \"com.ninitux.vpnrouter.TILE_START\"", "String action = intent != null ? intent.getAction() : null;",
                "boolean explicitRestore = ACTION_TILE_START.equals(action);", "boolean tileStart = explicitRestore && uiCommand != null;",
                "if (scheduledRestart &&", "else if (loadLastGoodConfig())", "pendingPerAppPackages), () -> { }, tileStart, true);");
        requireOrdered(service, "private boolean isCachedSourceEligible()", "pendingConfigJson.equals(prefs.getString(KEY_LAST_GOOD_CONFIG, null))",
                "prefs.getString(KEY_LAST_GOOD_SOURCE, null)", "isSourceCurrent(pendingRestoreSource)",
                "check = restoreSourceCheck", "source.equals(check.call())");
        requireOrdered(service, "private void persistLastGoodConfig()", "isSourceCurrent(pendingRestoreSource)",
                "editor.putString(KEY_LAST_GOOD_CONFIG, pendingConfigJson)", "editor.putString(KEY_LAST_GOOD_SOURCE, pendingRestoreSource)");
        requireOrdered(service, "private void finishSupersededStart(", "STATE_CONNECTING.equals(prefs.getString(KEY_VPN_STATE, null))",
                "start.command.equals(prefs.getString(STATE_COMMAND, null))", "writeVpnState(STATE_DISCONNECTED, null)");
        requireOrdered(service, "private ParcelFileDescriptor establishTun(", "requireMainStartPermitted(start);",
                "restore && establishedStart != start", "start.establishRestoredTun(this::isCachedSourceEligible, builder::establish)",
                "establishForStart(start, builder::establish)", "establishedAppPolicy = snapshot;",
                "if (establishedStart == start) return establish.call();", "return start.establishTun(establish);");
        requireOrdered(service, "private boolean loadLastGoodConfig()", "synchronized (VpnRouterService.class)",
                "snapshot = prefs.getAll();", "executingStart.bindRestore((String) snapshot.get(KEY_LAST_GOOD_REVISION));",
                "pendingConfigJson = json;", "pendingConfigSources = (String) snapshot.get(KEY_LAST_GOOD_SOURCES);");
        requireOrdered(service, "private void persistLastGoodConfig()", "editor.putString(KEY_LAST_GOOD_CONFIG, pendingConfigJson);",
                "editor.putString(KEY_LAST_GOOD_SOURCES, pendingConfigSources);",
                "editor.putString(KEY_LAST_GOOD_REVISION, java.util.UUID.randomUUID().toString());", "editor.apply();");
        requireOrdered(service, "public int openTun(TunOptions options)", "session.openTun(() ->",
                "service.establishTun(options, this);",
                "return service.establishForStart(start, pfd::getFd);");
    }

    private static void simpleHomeShowsActiveAndSavedPerAppPolicy(Path root) throws IOException {
        String appPicker = Files.readString(root.resolve("VPNRouter.Android/AndroidApp.PerAppFilter.cs"));
        requireOrdered(appPicker, "internal static void RefreshPerAppSelection", "UpdatePerAppSummary()");
        String layout = Files.readString(root.resolve("VPNRouter.Android/AndroidApp.axaml.cs"));
        requireOrdered(layout, "var connection = BuildHomeConnectionCard();",
                "Children = { inputCard, connection, BuildConnectionTip(), assistant, secondary }");
        String home = Files.readString(root.resolve("VPNRouter.Android/AndroidApp.SimpleHome.cs"));
        requireOrdered(home, "Children = { _homeSourceButton, autoPick.Button, pickerDivider, _homePicker, divider, BuildHomeRouting() }",
                "private Control BuildHomeRouting()", "_homeRoutingSummary = HomeText(",
                "_homeRoutingHint, _homeRoutingSummary, _homeAppRules");
        requireOrdered(home, "private static TextBlock HomeText", "TextWrapping = TextWrapping.Wrap");

        String summary = home.substring(home.indexOf("private void UpdatePerAppSummary("),
                home.indexOf("private void UpdateConfigSummary("));
        requireOrdered(summary, "AndroidStorage.GetPerAppMode()", "AndroidStorage.GetActivePerAppPolicy()",
                "AndroidStorage.GetPerAppPackages()", "Strings.PerAppPolicySummary(active, savedMode, packages)",
                "AppListLoader.FindSharedUidPackages(_appPickerMode,",
                "_appPickerModeHint.Text =", "PerAppFilterMode.IsSplit(savedMode)",
                "_homeRoutingSummary!.Text = policy;", "_homeRoutingSummary.IsVisible = AndroidSimpleHomeState.ShowRoutingSummary(",
                "active is not null, savedMode, packages.Count, strict)");
        require(!summary.contains("AndroidStorage.SetPerApp"), "rendering Home must not change the saved app filter");

        String advanced = Files.readString(root.resolve("VPNRouter.Android/AndroidApp.AdvancedShell.cs"));
        String close = advanced.substring(advanced.indexOf("private void CloseAdvancedShell("),
                advanced.indexOf("private void SelectAdvancedTab("));
        require(close.contains("UpdateConfigSummary();") && !close.contains("GetRoutingMode()"),
                "leaving Advanced must read the app filter independently of network routing");
        String update = home.substring(home.indexOf("private void UpdateConfigSummary("),
                home.indexOf("private void RefreshHomeConnectEnabled("));
        require(update.contains("UpdatePerAppSummary();") && update.contains("RefreshHomeHero();"),
                "source changes must refresh the Home routing summary and hero");
        requireOrdered(layout, "private StackPanel BuildSimpleStatusCard()", "Emblem = LoadMascot(onLightGround: true)");
        requireOrdered(layout, "_ctaConnecting = new Avalonia.Controls.Button", "IsEnabled = false",
                "Focusable = false", "IsHitTestVisible = false");
        requireOrdered(home, "private RadioButton HomeSegment(", "RadioButton.CornerRadiusProperty",
                "private Border HomeSegments(", "Border.CornerRadiusProperty");
        String assistant = Files.readString(root.resolve("VPNRouter.Android/AndroidApp.SimpleAssistant.cs"));
        requireOrdered(assistant, "private void PreviewHomeAssistantRequest()", "RefreshHomeAssistantEligibility(sources);",
                "if (_homeAssistantOverlay?.IsVisible != true) return;", "AndroidSimpleHomeState.AssistantAction(goal)",
                "case AndroidAssistantAction.Unsupported:", "if (sources.AssistantSubscription", "ConfirmHomeAssistant(Strings.AndroidAssistantSendNotice",
                "SendHomeAssistantRequestAsync(current, goal)");
        requireOrdered(assistant, "_homeLayout!.Classes.Add", "_homeLayout.IsEnabled = false",
                "_homeLayout!.IsEnabled = true", "_homeLayout.Classes.Remove");
        requireOrdered(assistant, "_homeAssistantSend = HomeGhostButton(Strings.AssistantPlan)",
                "InnerRightContent = _homeAssistantSend", "_homeAssistantNotice.IsVisible = false",
                "Children = { _homeAssistantGoal, _homeAssistantNotice }");
        requireOrdered(assistant, "ConfirmHomeAssistant(Strings.AndroidAssistantExportNotice",
                "ExportAndShareDiagnostics();", "new AndroidActionPair(_homeAssistantDecline, _homeAssistantAccept)",
                "_homeAssistantGoal.PlaceholderText = Strings.AssistantGoalExample;");
        requireOrdered(Files.readString(root.resolve("VPNRouter.Android/AndroidApp.Notifications.cs")),
                "private void OnMenuExportDiagClicked(", "ConfirmProfileChange(Localization.MenuItemExportDiag",
                "Strings.AndroidAssistantExportNotice", "Strings.AndroidAssistantChooseShare, ExportAndShareDiagnostics",
                "private async void ExportAndShareDiagnostics()", "if (_exportingDiagnostics) return;",
                "AndroidDiagnosticsExporter.Export(", "ShareDiagnosticsZip(result.ZipPath, name);");
        requireOrdered(assistant, "private bool HandleHomeAssistantBack()", "if (_imeVisible)",
                "HideAndroidSoftKeyboard();", "else if (_homeAssistantApproved != null)", "CancelHomeAssistantDecision();");
        requireOrdered(assistant, "private void ConfirmHomeAssistant", "SetHomeAssistantStatus(string.Empty);",
                "_homeAssistantApproved = approved;",
                "HideAndroidSoftKeyboard();", "RevealHomeAssistantDecision();",
                "private void RevealHomeAssistantDecision()", "_homeAssistantConfirmation!.Focus();",
                "_homeAssistantScroller!.Offset = default;");
        requireOrdered(assistant, "private void RefreshHomeAssistantSend()", "_homeAssistantNotice.IsVisible = notice != null;",
                "_homeAssistantSettings!.IsVisible = !deciding && !diagnostics;");
        assistantDraftStaysWithTheOwningFeed(root, assistant);
    }

    private static void assistantDraftStaysWithTheOwningFeed(Path root, String assistant) throws IOException {
        requireOrdered(assistant, "_homeAssistantClose.Click += (_, _) => CloseHomeAssistant();",
                "e.PhysicalKey != PhysicalKey.Escape || !HandleHomeAssistantBack()");
        String open = assistant.substring(assistant.indexOf("private void OpenHomeAssistant()"),
                assistant.indexOf("private bool HandleHomeAssistantBack()"));
        requireOrdered(open, "RefreshHomeAssistantEligibility(AndroidStorage.ReadSimpleHomeSources());",
                "if (_homeAssistantEntry?.IsVisible != true) return;", "_homeAssistantOverlay.IsVisible = true;");
        require(!open.contains(".Text =") && !open.contains("ClearHomeAssistantDraft()"),
                "Opening the same subscription must preserve the draft");
        requireOrdered(assistant, "private bool HandleHomeAssistantBack()", "else\n            CloseHomeAssistant();",
                "private bool CloseHomeAssistant(", "if (_homeAssistantDraftOwner == null) ClearHomeAssistantDraft();",
                "private void RefreshHomeAssistantEligibility(", "owner != _homeAssistantDraftOwner",
                "CloseHomeAssistant(restoreFocus: false);", "_homeAssistantDraftOwner = owner;", "ClearHomeAssistantDraft();",
                "private void ClearHomeAssistantDraft()", "composer.IsUndoEnabled = false;", "composer.Text = string.Empty;",
                "composer.IsUndoEnabled = true;");
        requireOrdered(assistant, "BindToken(TextBox.PlaceholderForegroundProperty, \"TextSecondaryBrush\")",
                "_homeAssistantGoal.Classes.Add(\"assistant-goal\");");
        String styles = Files.readString(root.resolve("VPNRouter.Android/AndroidApp.axaml"));
        requireOrdered(styles, "TextBox.assistant-goal /template/ TextBlock#PART_Placeholder",
                "<Setter Property=\"Opacity\" Value=\"1\"/>");
    }

    private static void requireOrdered(String source, String... steps) {
        int offset = 0;
        for (String step : steps) {
            int found = source.indexOf(step, offset);
            require(found >= offset, "Missing or misplaced service step: " + step);
            offset = found + step.length();
        }
    }

    private static void managedDnsttReadinessWaitsForTheNativeResult() throws InterruptedException {
        Object monitor = new Object();
        java.util.Map<String, String> prefs = new java.util.HashMap<>();
        prefs.put(AndroidTunnelStart.COMMAND, "A");
        AndroidTunnelStart start = new AndroidTunnelStart(monitor, prefs::get, () -> true, "A", true);
        long[] now = {0L};

        require(start.awaitDnsttReadiness(0L, () -> now[0], timeout -> {
            now[0] += timeout;
            return now[0] >= 13_000L;
        }, () -> true), "native success beyond the old 12-second limit must be accepted");
        require(now[0] == 13_000L, "test must deliver the result at 13 seconds");

        now[0] = 0L;
        require(!start.awaitDnsttReadiness(0L, () -> now[0], timeout -> {
            now[0] += timeout;
            return false;
        }, () -> true), "a probe with no result must time out");
        require(now[0] == 25_000L, "readiness must retain a bounded deadline");

        now[0] = 0L;
        require(!start.awaitDnsttReadiness(0L, () -> now[0], timeout -> {
            now[0] += timeout;
            synchronized (monitor) { prefs.put(AndroidTunnelStart.SUPERSEDED, "A"); }
            return true;
        }, () -> true), "superseded launch must reject a simultaneous successful probe");
        require(now[0] <= 100L, "cancellation must be observed within one poll");
    }

    private static void restoreInvalidatedDuringPreflightCannotClaimOrPublish(boolean reserved) throws Exception {
        Object monitor = new Object();
        String command = reserved ? "explicit-restore" : null;
        AndroidTunnelStart start = new AndroidTunnelStart(monitor, key -> AndroidTunnelStart.COMMAND.equals(key) ? command : null,
                () -> true, command, reserved);
        AtomicInteger activations = new AtomicInteger();
        boolean[] supported = {true};
        AndroidTunnelStart.Available currentSelection = () -> {
            require(Thread.holdsLock(monitor), "restore must check its source inside the command transaction");
            return supported[0];
        };

        require(start.prepareAndClaim(() -> {
            synchronized (monitor) { supported[0] = false; }
            return "supported-last-good";
        }, currentSelection, activations::incrementAndGet) == null, "a retired current profile claimed the old working route");
        require(!start.commit(currentSelection, activations::incrementAndGet), "retirement must block a late activation");
        require(activations.get() == 0, "invalidation must prevent both claim and activation");
        synchronized (monitor) { supported[0] = true; }
        require("supported-last-good".equals(start.prepareAndClaim(() -> "supported-last-good", currentSelection,
                activations::incrementAndGet)), "a supported current profile could not claim last-good");
        require(start.commit(currentSelection, activations::incrementAndGet) && activations.get() == 2,
                "an eligible restore did not publish activation");

        synchronized (monitor) { supported[0] = false; }
        try {
            start.establishRestoredTun(currentSelection, activations::incrementAndGet);
            throw new AssertionError("an ineligible restore opened the old TUN");
        } catch (IllegalStateException e) {
            require("no-config".equals(e.getMessage()), "TUN establishment reported the wrong rejection");
        }
        require(activations.get() == 2, "the refused restore invoked the TUN builder");

        synchronized (monitor) { supported[0] = true; }
        require(start.establishRestoredTun(currentSelection, () -> {
            require(Thread.holdsLock(monitor), "the TUN builder must run in the same transaction as selection admission");
            return activations.incrementAndGet();
        }) == 3, "an eligible source did not establish its TUN");
    }

    private static void revokedRestoreCannotClaimAfterPreflight(boolean reserved) throws Exception {
        Object monitor = new Object();
        java.util.Map<String, String> prefs = new java.util.HashMap<>();
        String command = reserved ? "restore" : null;
        if (reserved) prefs.put(AndroidTunnelStart.COMMAND, command);
        prefs.put(AndroidTunnelStart.LAST_GOOD_CONFIG, "old");
        String revision = reserved ? "old-revision" : null;
        if (revision != null) prefs.put(AndroidTunnelStart.LAST_GOOD_REVISION, revision);
        AndroidTunnelStart start = new AndroidTunnelStart(monitor, prefs::get, () -> true, command, reserved);
        start.bindRestore(revision);
        AtomicInteger claims = new AtomicInteger();
        CountDownLatch checking = new CountDownLatch(1);
        CountDownLatch release = new CountDownLatch(1);
        FutureTask<String> result = new FutureTask<>(() -> start.prepareAndClaim(() -> {
            require(!Thread.holdsLock(monitor), "restore preflight held the refresh monitor");
            checking.countDown();
            await(release);
            return "old";
        }, claims::incrementAndGet));
        new Thread(result).start();
        await(checking);
        synchronized (monitor) {
            prefs.remove(AndroidTunnelStart.LAST_GOOD_CONFIG);
            prefs.remove(AndroidTunnelStart.LAST_GOOD_REVISION);
        }
        release.countDown();
        require(result.get(3, TimeUnit.SECONDS) == null && claims.get() == 0,
                "revoked restore claimed an already loaded config");
        require(!start.commit(claims::incrementAndGet), "revoked restore republished its config");

        synchronized (monitor) {
            prefs.put(AndroidTunnelStart.LAST_GOOD_CONFIG, "new");
            prefs.put(AndroidTunnelStart.LAST_GOOD_REVISION, "new-revision");
        }
        require(!start.current(), "a replacement last-good snapshot revived a revoked attempt");
        AndroidTunnelStart fresh = new AndroidTunnelStart(monitor, prefs::get, () -> true, command, reserved);
        fresh.bindRestore("new-revision");
        require(fresh.commit(claims::incrementAndGet) && claims.get() == 1, "new snapshot cannot restore");
    }

    private static void revokedSourceCannotEstablishOrPublish(boolean restore) throws Exception {
        Object monitor = new Object();
        java.util.Map<String, String> prefs = new java.util.HashMap<>();
        prefs.put(AndroidTunnelStart.COMMAND, "connect");
        AndroidTunnelStart start = new AndroidTunnelStart(monitor, prefs::get, () -> true, "connect", true);
        if (restore) {
            prefs.put(AndroidTunnelStart.LAST_GOOD_CONFIG, "old");
            prefs.put(AndroidTunnelStart.LAST_GOOD_REVISION, "old-revision");
            start.bindRestore("old-revision");
        }
        AtomicInteger calls = new AtomicInteger();
        require("candidate".equals(start.prepareAndClaim(() -> "candidate", () -> { })), "preflight did not claim");
        CountDownLatch beforeEstablish = new CountDownLatch(1);
        CountDownLatch release = new CountDownLatch(1);
        FutureTask<Boolean> result = new FutureTask<>(() -> {
            beforeEstablish.countDown();
            await(release);
            try {
                start.establishTun(calls::incrementAndGet);
            } catch (IllegalStateException e) {
                return "tunnel-closing".equals(e.getMessage());
            }
            return false;
        });
        new Thread(result).start();
        await(beforeEstablish);
        synchronized (monitor) {
            if (restore) prefs.remove(AndroidTunnelStart.LAST_GOOD_CONFIG);
            else prefs.put(AndroidTunnelStart.SUPERSEDED, "connect");
        }
        release.countDown();
        require(result.get(3, TimeUnit.SECONDS) && calls.get() == 0, "revocation reached TUN establishment");
        require(!start.commit(calls::incrementAndGet) && calls.get() == 0, "revocation reached last-good commit");
    }

    private static void switchMustMatchTheOwnerAndPreparedRoute() {
        java.util.Map<String, String> prefs = new java.util.HashMap<>();
        prefs.put(AndroidTunnelStart.COMMAND, "new");
        AndroidTunnelStart start = new AndroidTunnelStart(new Object(), prefs::get, () -> true, "new", true);
        start.bindSwitch("route-b");
        AtomicInteger changes = new AtomicInteger();
        require(start.prepareAndClaim(() -> "config", () -> start.acceptsSwitch("old", "route-b"),
                changes::incrementAndGet) == null, "a stale switch displaced the live session");
        require(!start.commit(() -> start.acceptsSwitch("new", "route-c"), changes::incrementAndGet),
                "a different route acquired the prepared selection");
        require(start.commit(() -> start.acceptsSwitch("new", "route-b"), changes::incrementAndGet),
                "current switch could not publish");
        prefs.put(AndroidTunnelStart.COMMAND, "later");
        require(!start.acceptsSwitch("new", "route-b") && changes.get() == 1,
                "late switch still owned the selection");
    }

    private static void lateActivationCannotSaveOrPublish() throws Exception {
        Object monitor = new Object();
        java.util.Map<String, String> prefs = new java.util.HashMap<>();
        prefs.put(AndroidTunnelStart.COMMAND, "A");
        prefs.put("last-good", "fixture-live");
        AndroidTunnelStart start = new AndroidTunnelStart(monitor, prefs::get, () -> true, "A", true);
        CountDownLatch activating = new CountDownLatch(1);
        CountDownLatch ready = new CountDownLatch(1);
        FutureTask<Boolean> late = new FutureTask<>(() -> {
            String profile = start.prepareAndClaim(() -> "fixture-A", () -> {
                require(Thread.holdsLock(monitor), "replacement was claimed outside the selection transaction");
            });
            require(profile != null, "current start failed preflight");
            activating.countDown();
            await(ready);
            return start.commit(() -> prefs.put("last-good", profile));
        });
        new Thread(late).start();
        await(activating);
        synchronized (monitor) { prefs.put(AndroidTunnelStart.SUPERSEDED, "A"); }
        ready.countDown();
        require(!late.get(3, TimeUnit.SECONDS), "late activation published after import");
        require("fixture-live".equals(prefs.get("last-good")), "late activation replaced last-good");
    }

    private static void replacementDuringPreflightKeepsEstablishedTunnel(boolean newerCommand) throws Exception {
        Object monitor = new Object();
        java.util.Map<String, String> prefs = new java.util.HashMap<>();
        prefs.put(AndroidTunnelStart.COMMAND, "A");
        AndroidTunnelStart start = new AndroidTunnelStart(monitor, prefs::get, () -> true, "A", true);
        AndroidTunnelSession live = new AndroidTunnelSession();
        Path fixture = Files.createTempFile("vpn-preflight", ".test");
        try (FileInputStream descriptor = new FileInputStream(fixture.toFile())) {
            live.openTun(() -> descriptor, FileInputStream::getFD);
            CountDownLatch checking = new CountDownLatch(1);
            CountDownLatch release = new CountDownLatch(1);
            FutureTask<String> prepared = new FutureTask<>(() -> start.prepareAndClaim(() -> {
                require(!Thread.holdsLock(monitor), "preflight blocked profile changes");
                checking.countDown();
                await(release);
                return "{\"inbounds\":[{\"type\":\"tun\"}]}";
            }, live::retire));
            new Thread(prepared).start();
            await(checking);
            synchronized (monitor) {
                if (newerCommand) prefs.put(AndroidTunnelStart.COMMAND, "B");
                else prefs.put(AndroidTunnelStart.SUPERSEDED, "A");
            }
            release.countDown();
            require(prepared.get(3, TimeUnit.SECONDS) == null, "cancelled config reached native activation");
            live.requireEstablishedTun();
            require(!start.commit(() -> { throw new AssertionError("stale last-good or error published"); }),
                    "superseded command can publish");
            synchronized (monitor) { prefs.put(AndroidTunnelStart.COMMAND, "C"); }
            AndroidTunnelStart next = new AndroidTunnelStart(monitor, prefs::get, () -> true, "C", true);
            require("fixture-C".equals(next.prepareAndClaim(() -> "fixture-C", live::retire)),
                    "replacement blocked after supersession");
            requireNotReady(live);
            require(live.releaseIfClosed(true), "fixture descriptor did not close");
        } finally {
            Files.deleteIfExists(fixture);
        }
    }

    private static void onlyTheSessionWithAnOpenDescriptorIsReady() throws Exception {
        AndroidTunnelSession active = new AndroidTunnelSession();
        AndroidTunnelSession restore = new AndroidTunnelSession();
        Path fixture = Files.createTempFile("tunnel-session", ".test");
        try (FileInputStream stream = new FileInputStream(fixture.toFile())) {
            requireNotReady(active);
            active.openTun(() -> {
                require(!active.acceptsTraffic(), "opening TUN accepted a flow");
                return stream;
            }, FileInputStream::getFD);
            active.requireEstablishedTun();
            require(active.acceptsTraffic(), "active TUN rejected a flow");
            requireNotReady(restore);
            try {
                restore.openTun(() -> { throw new IOException("establish failed"); }, FileInputStream::getFD);
                throw new AssertionError("failed establish returned a descriptor");
            } catch (IOException expected) { }
            requireNotReady(restore);
            try {
                restore.openTun(() -> null, FileInputStream::getFD);
                throw new AssertionError("null descriptor accepted");
            } catch (IllegalStateException expected) { }
            requireNotReady(restore);
            try {
                restore.openTun(() -> (Closeable) () -> { }, ignored -> new FileDescriptor());
                throw new AssertionError("invalid descriptor accepted");
            } catch (IllegalStateException expected) { }
            requireNotReady(restore);
            active.requireEstablishedTun();
            try (FileInputStream reopened = new FileInputStream(fixture.toFile())) {
                restore.openTun(() -> reopened, FileInputStream::getFD);
                restore.requireEstablishedTun();
                restore.retire();
                require(reopened.getFD().valid(), "retiring the session prematurely closed its descriptor");
                requireNotReady(restore);
                require(restore.releaseIfClosed(true), "restored descriptor cleanup failed");
            }
        } finally {
            Files.deleteIfExists(fixture);
        }
        requireNotReady(active); // The object is still owned, but its OS descriptor is closed.
        active.retire();
        require(active.releaseIfClosed(true), "descriptor cleanup failed");
    }

    private static void requireNotReady(AndroidTunnelSession session) {
        require(!session.acceptsTraffic(), "closed or retired TUN accepted a flow");
        try {
            session.requireEstablishedTun();
            throw new AssertionError("session without a live TUN accepted as connected");
        } catch (IllegalStateException expected) { }
    }

    private static void lateTunWaitsForMainClose() throws Exception {
        AndroidTunnelSession session = new AndroidTunnelSession();
        AtomicInteger descriptorsClosed = new AtomicInteger();
        CountDownLatch establishing = new CountDownLatch(1);
        CountDownLatch release = new CountDownLatch(1);
        FutureTask<Boolean> callback = new FutureTask<>(() -> {
            try {
                session.openTun(() -> {
                    establishing.countDown();
                    await(release);
                    return (Closeable) descriptorsClosed::incrementAndGet;
                }, ignored -> { throw new AssertionError("retired descriptor accepted"); });
                return false;
            } catch (IllegalStateException retired) {
                return true;
            }
        });
        new Thread(callback).start();
        await(establishing);
        requireNotReady(session);
        session.retire();
        require(!session.releaseIfClosed(true), "replacement passed an in-flight openTun");
        release.countDown();
        require(callback.get(3, TimeUnit.SECONDS), "retired engine received a descriptor");
        requireNotReady(session);
        require(!session.releaseIfClosed(false) && descriptorsClosed.get() == 0, "descriptor closed before main");
        require(session.releaseIfClosed(true) && descriptorsClosed.get() == 1, "late descriptor leaked");
        require(session.releaseIfClosed(true) && descriptorsClosed.get() == 1, "descriptor closed twice");
        try {
            session.openTun(() -> { throw new AssertionError("retired session established a TUN"); }, ignored -> null);
            throw new AssertionError("stale openTun accepted");
        } catch (IllegalStateException expected) { }
    }

    private static void statsReconnectOnlyForTheCurrentGeneration() {
        class Fixture implements AndroidStatsSubscription.Client<Long>, AndroidStatsSubscription.Timer {
            long generation, delay;
            int starts, disconnects, retries, cancellations;
            boolean fail = true;
            Runnable retry;
            public Long create(long id) { starts++; generation = id; return id; }
            public void connect(Long id) throws Exception { if (fail) throw new Exception("test fixture"); }
            public void disconnect(Long id) { disconnects++; }
            public Runnable schedule(Runnable task, long delayMs) {
                retry = task;
                delay = delayMs;
                retries++;
                return () -> cancellations++;
            }
        }
        Fixture f = new Fixture();
        AndroidStatsSubscription<Long> stats = new AndroidStatsSubscription<>(f, f);
        stats.start();
        long first = f.generation;
        require(f.starts == 1 && f.disconnects == 1 && f.delay == 1000, "failed connect cleanup/retry");
        for (long delay : new long[]{2000, 4000, 8000, 16000, 30000, 30000}) {
            f.retry.run();
            require(f.delay == delay && f.disconnects == f.starts, "retry backoff");
        }
        f.fail = false;
        f.retry.run();
        long connected = f.generation;
        require(!stats.acceptStatus(first, 200) && !stats.disconnected(first), "old callback affected new client");
        require(!stats.hasRecentStatus(200), "connect alone reported healthy");
        require(stats.acceptStatus(connected, 200) && stats.hasRecentStatus(201), "current stats dropped");
        require(!stats.hasRecentStatus(20200), "stale status reported healthy");
        require(stats.disconnected(connected) && f.delay == 1000, "stream loss did not reconnect");
        require(!stats.hasRecentStatus(201), "disconnected stream still reported healthy");
        int retries = f.retries;
        require(!stats.disconnected(connected) && f.retries == retries, "duplicate retry");
        Runnable staleRetry = f.retry;
        stats.stop(); // screen off or tunnel stop
        int starts = f.starts;
        staleRetry.run();
        require(f.starts == starts && f.cancellations == 1, "retry survived stop");
        stats.start(); // screen on or replacement
        staleRetry.run();
        stats.start();
        require(f.starts == starts + 1 && stats.acceptStatus(f.generation, 300), "duplicate client after resume");
        stats.stop();
        require(!stats.acceptStatus(f.generation, 400) && !stats.hasRecentStatus(400)
                && f.disconnects == f.starts, "stats survived stop");
    }

    private static void javaUncaughtHandlerInstalledOnceWithoutServiceCapture() throws IOException {
        Path android = Path.of(System.getenv().getOrDefault("GITHUB_WORKSPACE", "."), "VPNRouter.Android");
        String service = Files.readString(android.resolve("VpnRouterService.java"));
        String install = service.substring(service.indexOf("private void installJavaUncaughtHandler()"),
                service.indexOf("private void initScreenStateReceiver()"));
        requireOrdered(install,
                "getApplicationContext()",
                "crashFilesDir = dir;",
                "if (!JAVA_CRASH_HANDLER_INSTALLED.compareAndSet(false, true))",
                "new JavaCrashHandler(previous)",
                "private static final class JavaCrashHandler implements Thread.UncaughtExceptionHandler",
                "writeJavaCrashReport(crashFilesDir, thread, throwable);");
        require(!install.contains("new Thread.UncaughtExceptionHandler()"),
                "uncaught handler must be a static class so it never captures VpnRouterService.this");
        require(service.contains("private static void writeJavaCrashReport(File filesDir, Thread thread, Throwable throwable)"),
                "writeJavaCrashReport must be static and avoid holding a service reference");
    }

    private static void await(CountDownLatch latch) {
        try {
            require(latch.await(3, TimeUnit.SECONDS), "fixture timed out");
        } catch (InterruptedException e) {
            throw new AssertionError(e);
        }
    }

    private static void require(boolean condition, String error) {
        if (!condition) throw new AssertionError(error);
    }
}

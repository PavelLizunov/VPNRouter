using System;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net;
using Android.OS;
using Android.Views;
using Avalonia;
using Avalonia.Android;
using VPNRouter.Core.Services;

namespace VPNRouter.Android;

[Activity(
    Label = "VPNRouter",
    MainLauncher = true,
    Theme = "@style/Theme.AppCompat.Light.NoActionBar",
    LaunchMode = LaunchMode.SingleTask,
    WindowSoftInputMode = SoftInput.StateHidden | SoftInput.AdjustResize,
    ConfigurationChanges =
        ConfigChanges.ScreenSize |
        ConfigChanges.SmallestScreenSize |
        ConfigChanges.KeyboardHidden |
        ConfigChanges.Keyboard |
        ConfigChanges.ScreenLayout |
        ConfigChanges.UiMode |
        ConfigChanges.FontScale |
        ConfigChanges.Locale |
        ConfigChanges.Navigation |
        ConfigChanges.Orientation |
        ConfigChanges.Density)]
public class MainActivity : AvaloniaMainActivity, ISharedPreferencesOnSharedPreferenceChangeListener
{
    private const int RequestVpnConsent = 0xBEEF;

    private const int RequestExportConfig = 0xC01E;
    private const int RequestImportConfig = 0xC01F;

    public static Thickness CurrentSafeArea { get; private set; }
    public static event Action<Thickness>? SafeAreaChanged;

    /// <summary>Height of the on-screen keyboard in dp (0 when it is hidden). With the enforced edge-to-edge windows of
    /// Android 15 and newer the window no longer shrinks for the keyboard, so the app has to make room itself.</summary>
    public static double CurrentImeBottom { get; private set; }
    public static bool CurrentImeVisible { get; private set; }
    public static event Action<double, bool>? ImeChanged;

    private const int RequestCodeCameraQr = 0x4711;
    private const int RequestCodePostNotifications = 0x4712;

    private const int RequestCodeQrScan = 0x0000C0DE;

    private const string ActionStart = "com.ninitux.vpnrouter.START";
    private const string ActionStop = "com.ninitux.vpnrouter.STOP";
    private const string ExtraConfigJson = "config_json";
    private const string ExtraColdStartOnly = "cold_start_only";
    private const string ExtraMissingGeo = "missing_geo";
    private const string ExtraProbeManagedDnstt = "probe_managed_dnstt";
    private const string ExtraVerifiedNetwork = "verified_network";
    private const string ReasonVerifiedNetworkChanged = "verified-network-changed";
    private const string ExtraNotifText = "notif_text";
    private const string ExtraNotifDisconnect = "notif_disconnect";

    internal static void SetNotificationLabels(Intent intent)
    {
        intent.PutExtra(ExtraNotifText, Core.Localization.Strings.AndroidNoticeLive)
            .PutExtra(ExtraNotifDisconnect, Localization.NotifDisconnect)
            .PutExtra("notif_starting", Core.Localization.Strings.AndroidNoticeStarting)
            .PutExtra("notif_channel", Core.Localization.Strings.AndroidNoticeChannel)
            .PutExtra("notif_description", Core.Localization.Strings.AndroidNoticeChannelDetail);
    }
    private const string ActionTunnelUp = "com.ninitux.vpnrouter.TUNNEL_UP";
    private const string ActionTunnelStopping = "com.ninitux.vpnrouter.TUNNEL_STOPPING";
    private const string ActionTunnelDown = "com.ninitux.vpnrouter.TUNNEL_DOWN";
    private const string ActionTunnelError = "com.ninitux.vpnrouter.TUNNEL_ERROR";
    private const string ExtraErrorMessage = "error_message";
    private const string ActionStats = "com.ninitux.vpnrouter.STATS";
    private const string ExtraStatsDown = "stats_down_total";
    private const string ExtraStatsUp = "stats_up_total";
    private const string ExtraStatsConn = "stats_conn";

    private TunnelStateReceiver? _tunnelReceiver;

    public static MainActivity? Instance { get; private set; }

    private bool IsDebuggable()
    {
        try
        {
            var appInfo = ApplicationInfo;
            if (appInfo is null) return false;
            return (appInfo.Flags & global::Android.Content.PM.ApplicationInfoFlags.Debuggable) != 0;
        }
        catch
        {
            return false;
        }
    }

    internal static event Action<AndroidTunnelEvent, bool>? IntentChanged;
    internal static event Action<AndroidTunnelEvent>? ConnectPreparing;
    internal static event Action<AndroidTunnelEvent, string>? TunnelErrorReported;
    internal static event Action<AndroidTunnelEvent, long, long, long, int>? StatsReported;
    private const string ActiveSessionKey = "vpn_active_tunnel_session";
    private static AndroidTunnelEvent? _intentOwner;
    private static string? _connectingCommand;
    // A pending command survives activity recreation. Its one retry must survive too.
    private static string? _networkRetriedCommand;
    private static string? _networkRetryEvent;
    internal static bool IsPreparing(AndroidTunnelEvent owner) => owner.OwnsCommand(_connectingCommand);
    private ISharedPreferences? _statePreferences;

    internal static AndroidTunnelEvent? ReadTunnelEvent() => ReadTunnelEvent(false);
    internal static AndroidTunnelEvent? ReadServiceEvent() => ReadTunnelEvent(true);

    private static AndroidTunnelEvent? ReadTunnelEvent(bool published)
    {
        try
        {
            var prefs = global::Android.App.Application.Context.GetSharedPreferences("vpnrouter_settings", FileCreationMode.Private);
            if (prefs == null) return null;
            // Fresh revisions bound the session read, so the three fields belong to one snapshot.
            var commandKey = published ? "vpn_state_command" : AndroidStorage.UiCommandKey;
            var command = prefs.GetString(commandKey, null);
            var state = prefs.GetString(AndroidStorage.StateEventKey, null);
            var session = prefs.GetString(ActiveSessionKey, null);
            var superseded = !published && command != null && command == prefs.GetString(AndroidSubscriptionRefresh.SupersededSelection, null);
            return state == prefs.GetString(AndroidStorage.StateEventKey, null) &&
                command == prefs.GetString(commandKey, null)
                ? new AndroidTunnelEvent(command, state, session, superseded) : null;
        }
        catch (Java.Lang.RuntimeException) { return null; }
    }

    private static bool _intendedConnected;
    public static bool IntendedConnected => _intendedConnected;

    internal static readonly AndroidLaunchRecovery LaunchRecovery = new();

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        try
        {
            var filesDir = FilesDir?.AbsolutePath;
            if (!string.IsNullOrEmpty(filesDir))
            {
                VPNRouter.Core.AppPaths.OverrideDataDir(filesDir);
                VPNRouter.Core.AppPaths.EnsureDirectories();
                VPNRouter.Core.Services.CrashReporter.Install();
            }
        }
        catch (Exception ex)
        {
            try
            {
                global::Android.Util.Log.Warn("VpnRouter.CrashHook",
                    $"CrashReporter install failed: {ex.GetType().Name}: {ex.Message}");
            }
            catch { }
        }

        try { AndroidStorage.PruneSubServerDuplicatesOnce(); }
        catch (Exception ex)
        {
            try
            {
                global::Android.Util.Log.Warn("VpnRouter.Storage",
                    $"PruneSubServerDuplicatesOnce raised: {ex.GetType().Name}: {ex.Message}");
            }
            catch { }
        }

        try { AndroidStorage.PruneKnownPlaceholdersOnce(); }
        catch (Exception ex)
        {
            try
            {
                global::Android.Util.Log.Warn("VpnRouter.Storage",
                    $"PruneKnownPlaceholdersOnce raised: {ex.GetType().Name}: {ex.Message}");
            }
            catch { }
        }

        try
        {
            var filesDir = FilesDir?.AbsolutePath;
            if (!string.IsNullOrEmpty(filesDir))
            {
                switch (LaunchRecovery.Begin(filesDir))
                {
                    case AndroidLaunchRecovery.Action.ClearCaches:
                        global::Android.Util.Log.Warn("VpnRouter.SelfRepair", "Repeated startup failures, clearing transient caches");
                        TryClearAndroidCaches();
                        break;
                    case AndroidLaunchRecovery.Action.SuggestDiagnostics:
                        global::Android.Util.Log.Warn("VpnRouter.SelfRepair", "Repeated startup failures, suggesting diagnostics");
                        AndroidStorage.QueueSafeModeBannerForUi();
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            try
            {
                global::Android.Util.Log.Warn("VpnRouter.SelfRepair",
                    $"launch-counter early init failed: {ex.GetType().Name}");
            }
            catch { }
        }

        SetupWindowInsetsAndEdgeToEdge();

        base.OnCreate(savedInstanceState);
        BackRequested += OnBackRequested;
        // A result may have advanced the live gate since Android last saved the Bundle.
        if (savedInstanceState != null)
            _consentGate = _retainedConsentGate ?? new ConnectConsentGate(
                savedInstanceState.GetString(AndroidStorage.UiCommandKey), savedInstanceState.GetString(QueuedConsentKey));
        _retainedConsentGate = _consentGate;
        Instance = this;
        StartAutoPickNetworkObserver();
        _statePreferences = GetSharedPreferences("vpnrouter_settings", FileCreationMode.Private);
        _statePreferences?.RegisterOnSharedPreferenceChangeListener(this);
#if VPNROUTER_TESTHOOK
        global::Android.Util.Log.Warn("VpnRouterTest",
            "TEST HOOK BUILD: an exported adb test receiver is present; never distribute this APK");
#endif
        HandleTileIntent(Intent);

        _tunnelReceiver = new TunnelStateReceiver();
        var filter = new IntentFilter();
        filter.AddAction(ActionTunnelUp);
        filter.AddAction(ActionTunnelDown);
        filter.AddAction(ActionTunnelStopping);
        filter.AddAction(ActionTunnelError);
        filter.AddAction(ActionStats);
        if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu)
        {
            RegisterReceiver(_tunnelReceiver, filter, ReceiverFlags.NotExported);
        }
        else
        {
            RegisterReceiver(_tunnelReceiver, filter, PackageName + ".permission.TUNNEL_STATUS", null);
        }

        try
        {
            var cacheDir = CacheDir;
            if (cacheDir is not null && System.IO.Directory.Exists(cacheDir.AbsolutePath))
            {
                foreach (var f in System.IO.Directory.GetFiles(cacheDir.AbsolutePath, "qr_scan_*.jpg"))
                {
                    try { System.IO.File.Delete(f); } catch { }
                }
            }
        }
        catch (System.Exception ex)
        {
            global::Android.Util.Log.Warn("VpnRouter",
                $"Bug-AND-011/Medium-3: QR temp sweep threw: {ex.GetType().Name}: {ex.Message}");
        }
    }

    internal bool NeedsNotificationPermission() =>
        OperatingSystem.IsAndroidVersionAtLeast(33) &&
        AndroidX.Core.Content.ContextCompat.CheckSelfPermission(
            this, global::Android.Manifest.Permission.PostNotifications) != Permission.Granted;

    // The voluntary Home action is separate from launch and from Android's VPN consent.
    internal void RequestStatusNotifications()
    {
        if (!ReferenceEquals(Instance, this) || IsFinishing || IsDestroyed || IsActivityPaused ||
            !NeedsNotificationPermission() || PendingQrScanCallback != null || _profileConfirmation != null) return;
        AndroidX.Core.App.ActivityCompat.RequestPermissions(this,
            new[] { global::Android.Manifest.Permission.PostNotifications }, RequestCodePostNotifications);
    }

    private void SetupWindowInsetsAndEdgeToEdge()
    {
        try
        {
            if (Window is null) return;

            if (Build.VERSION.SdkInt >= BuildVersionCodes.Lollipop)
            {
                Window.ClearFlags(WindowManagerFlags.TranslucentStatus | WindowManagerFlags.TranslucentNavigation);
                Window.AddFlags(WindowManagerFlags.DrawsSystemBarBackgrounds);
                Window.SetStatusBarColor(global::Android.Graphics.Color.Transparent);
                Window.SetNavigationBarColor(global::Android.Graphics.Color.Transparent);
            }

            if (Build.VERSION.SdkInt >= BuildVersionCodes.P)
            {
                Window.Attributes!.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.ShortEdges;
            }

            var decor = Window.DecorView;
            if (decor != null)
            {
                AndroidX.Core.View.ViewCompat.SetOnApplyWindowInsetsListener(decor, new InsetsListener(this));
                if (decor.ViewTreeObserver is { } observer)
                    observer.GlobalLayout += (_, _) => ReportImeInset();
                SetSystemBarsAppearance(AndroidStorage.GetTheme() == "dark");
            }
        }
        catch (Exception ex)
        {
            try
            {
                global::Android.Util.Log.Warn("VpnRouter.Insets",
                    $"SetupWindowInsetsAndEdgeToEdge failed: {ex.GetType().Name}: {ex.Message}");
            }
            catch { }
        }
    }

    public void SetSystemBarsAppearance(bool isDark)
    {
        try
        {
            if (Window is null) return;
            var controller = AndroidX.Core.View.WindowCompat.GetInsetsController(Window, Window.DecorView);
            if (controller != null)
            {
                controller.AppearanceLightStatusBars = !isDark;
                controller.AppearanceLightNavigationBars = !isDark;
            }
        }
        catch (Exception ex)
        {
            try
            {
                global::Android.Util.Log.Warn("VpnRouter.Insets",
                    $"SetSystemBarsAppearance failed: {ex.GetType().Name}: {ex.Message}");
            }
            catch { }
        }
    }

    private void ReportImeInset()
    {
        try
        {
            var decor = Window?.DecorView;
            if (decor is null) return;
            var root = AndroidX.Core.View.ViewCompat.GetRootWindowInsets(decor);
            var density = Resources?.DisplayMetrics?.Density ?? 1.0f;
            if (density <= 0.001f) density = 1.0f;
            var imePx = root is null ? 0 : root.GetInsets(AndroidX.Core.View.WindowInsetsCompat.Type.Ime()).Bottom;
            var ime = ImeOverlapPx(decor, imePx) / (double)density;
            var visible = imePx > 0;
            if (Math.Abs(ime - CurrentImeBottom) < 0.5 && visible == CurrentImeVisible) return;
            CurrentImeBottom = ime;
            CurrentImeVisible = visible;
            ImeChanged?.Invoke(ime, visible);
        }
        catch (Exception ex)
        {
            try { global::Android.Util.Log.Warn("VpnRouter.Insets", $"ReportImeInset failed: {ex.GetType().Name}: {ex.Message}"); }
            catch { }
        }
    }

    // Below Android 15 the system shrinks the window for AdjustResize, so only the part of the keyboard that still
    // covers the content view is the app's business; with enforced edge-to-edge the whole keyboard height is.
    private int ImeOverlapPx(global::Android.Views.View decor, int imePx)
    {
        if (imePx <= 0) return 0;
        var content = FindViewById(global::Android.Resource.Id.Content);
        if (content is null) return imePx;
        var decorLoc = new int[2];
        var contentLoc = new int[2];
        decor.GetLocationOnScreen(decorLoc);
        content.GetLocationOnScreen(contentLoc);
        var keyboardTop = decorLoc[1] + decor.Height - imePx;
        var contentBottom = contentLoc[1] + content.Height;
        return Math.Max(0, contentBottom - keyboardTop);
    }

    private sealed class InsetsListener : Java.Lang.Object, AndroidX.Core.View.IOnApplyWindowInsetsListener
    {
        private readonly MainActivity _activity;
        public InsetsListener(MainActivity activity) => _activity = activity;

        public AndroidX.Core.View.WindowInsetsCompat OnApplyWindowInsets(
            global::Android.Views.View v,
            AndroidX.Core.View.WindowInsetsCompat insets)
        {
            try
            {
                var combined = insets.GetInsets(
                    AndroidX.Core.View.WindowInsetsCompat.Type.SystemBars() |
                    AndroidX.Core.View.WindowInsetsCompat.Type.DisplayCutout());

                var density = _activity.Resources?.DisplayMetrics?.Density ?? 1.0f;
                if (density <= 0.001f) density = 1.0f;

                var safeArea = new Thickness(
                    combined.Left / density,
                    combined.Top / density,
                    combined.Right / density,
                    combined.Bottom / density);

                if (CurrentSafeArea != safeArea)
                {
                    CurrentSafeArea = safeArea;
                    SafeAreaChanged?.Invoke(safeArea);
                }
                _activity.ReportImeInset();
            }
            catch (Exception ex)
            {
                try
                {
                    global::Android.Util.Log.Warn("VpnRouter.Insets",
                        $"OnApplyWindowInsets calculation failed: {ex.GetType().Name}: {ex.Message}");
                }
                catch { }
            }

            return insets;
        }
    }

    // Avalonia raises this for legacy Back and the AndroidX dispatcher on Android 13+.
    // Leave an unhandled request at Home to the system.
    private static void OnBackRequested(object? sender, AndroidBackRequestedEventArgs e)
    {
        if (e.Handled) return;
        try
        {
            e.Handled = AndroidApp.TryHandleBack();
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("VpnRouter", $"back handling failed: {ex.GetType().Name}");
        }
    }

    private AlertDialog? _profileConfirmation;

    // Use a separate modal action. The first press may still be followed by
    // another touch at the same position while the new window is appearing.
    internal void ConfirmProfileChange(string title, string message, string label, Action confirm)
    {
        if (!ReferenceEquals(Instance, this) || IsFinishing || IsDestroyed || _profileConfirmation != null) return;
        var revision = AndroidStorage.SubscriptionImportRevision;
        var builder = new AlertDialog.Builder(this);
        var context = builder.Context ?? this;
        var density = context.Resources?.DisplayMetrics?.Density ?? 1f;
        int Dp(int value) => (int)Math.Ceiling(value * density);

        // The native title is line-limited and the native pair of actions
        // can scroll independently. Keep Cancel in the fixed action area.
        var body = new global::Android.Widget.LinearLayout(context)
        {
            Orientation = global::Android.Widget.Orientation.Vertical,
        };
        body.SetPadding(Dp(20), Dp(16), Dp(20), Dp(8));
        var heading = new global::Android.Widget.TextView(context) { Text = title, TextSize = 20 };
        heading.SetTypeface(heading.Typeface, global::Android.Graphics.TypefaceStyle.Bold);
        if (OperatingSystem.IsAndroidVersionAtLeast(28)) heading.AccessibilityHeading = true;
        var details = new global::Android.Widget.TextView(context) { Text = message, TextSize = 16 };
        details.SetPadding(0, Dp(12), 0, Dp(16));
        var button = new global::Android.Widget.Button(context) { Text = label, Enabled = false };
        button.SetAllCaps(false);
        button.SetSingleLine(false);
        button.SetMinimumHeight(Dp(48));
        body.AddView(heading);
        body.AddView(details);
        body.AddView(button);
        var scroll = new global::Android.Widget.ScrollView(context);
        scroll.AddView(body);
        var dialog = builder.SetView(scroll)
            ?.SetNegativeButton(Localization.SmpCtaCancel, (_, _) => { })
            ?.Create();
        if (dialog == null) return;
        button.Click += (_, _) =>
        {
            if (!button.Enabled || !dialog.IsShowing || !ReferenceEquals(_profileConfirmation, dialog)) return;
            button.Enabled = false;
            dialog.Dismiss();
            if (ReferenceEquals(Instance, this) && !IsFinishing && !IsDestroyed &&
                revision == AndroidStorage.SubscriptionImportRevision)
                confirm();
        };
        dialog.DismissEvent += (_, _) =>
        {
            if (ReferenceEquals(_profileConfirmation, dialog)) _profileConfirmation = null;
        };
        try { dialog.Show(); }
        catch (global::Java.Lang.RuntimeException ex)
        {
            global::Android.Util.Log.Warn("VpnRouter", $"Cannot show profile confirmation ({ex.GetType().Name})");
            return;
        }
        _profileConfirmation = dialog;
        button.PostDelayed(() =>
        {
            if (ReferenceEquals(_profileConfirmation, dialog) && dialog.IsShowing)
                button.Enabled = true;
        }, ViewConfiguration.DoubleTapTimeout);
    }

    protected override void OnDestroy()
    {
        AndroidApp.OnManualConnectCanceled();
        BackRequested -= OnBackRequested;
        _profileConfirmation?.Dismiss();
        _profileConfirmation = null;
        StopAutoPickNetworkObserver();
        _statePreferences?.UnregisterOnSharedPreferenceChangeListener(this);
        _statePreferences = null;
        if (_tunnelReceiver is not null)
        {
            try { UnregisterReceiver(_tunnelReceiver); } catch { }
            _tunnelReceiver = null;
        }
        if (ReferenceEquals(Instance, this))
            Instance = null;
        base.OnDestroy();
    }

    public void OnSharedPreferenceChanged(ISharedPreferences? prefs, string? key)
    {
        if (key != null && key != AndroidSubscriptionRefresh.SupersededSelection &&
            key != AndroidStorage.UiCommandKey && key != AndroidStorage.StateEventKey) return;
        if (ReadTunnelEvent() is not { } observed ||
            !observed.NeedsReconciliation(_connectingCommand ?? _intentOwner?.Command)) return;
        // A profile transaction can notify inline on the UI thread. Leave the shared class monitor
        // before querying the engine, and recheck both owners if a newer Connect has painted meanwhile.
        new Handler(Looper.MainLooper!).Post(() =>
        {
            if (ReferenceEquals(Instance, this)) ReconcileSuperseded(observed);
        });
    }

    private static bool ReconcileSuperseded(AndroidTunnelEvent observed) => observed.ReconcileIfCurrent(
        ReadTunnelEvent, _connectingCommand ?? _intentOwner?.Command,
        () => SetIntent(AndroidStorage.HasConfirmedTunnel(), observed, refresh: true));

    private static volatile bool _isActivityPaused;
    public static bool IsActivityPaused => _isActivityPaused;

    protected override void OnPause()
    {
        _isActivityPaused = true;
        base.OnPause();
    }

    public override void OnConfigurationChanged(global::Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        AndroidApp.RefreshTextScale();
    }

    protected override void OnResume()
    {
        _isActivityPaused = false;
        base.OnResume();
        AndroidApp.RefreshTextScale();
        LaunchRecovery.MarkResumed();
        AndroidApp.RefreshHomeAutostartOnResume();
        if (_consentGate.ClaimPending(ReferenceEquals(Instance, this) && !IsFinishing, AndroidStorage.IsCurrentUiCommand) is { } pending)
            RequestConnect(pending);
        AndroidApp.RefreshPerAppSelection();
        try
        {
            if (ReadTunnelEvent() is not { } owner) return;
            if (ReconcileSuperseded(owner)) return;
            if (IsPreparing(owner))
            {
                // The service may have announced completion between activity instances.
                var state = AndroidStorage.ResolveVpnState();
                if (ReadServiceEvent() != owner || state.State == VpnConnectionState.Connecting) return;
                if (state.State == VpnConnectionState.Error && state.Reason == ReasonVerifiedNetworkChanged &&
                    owner.Command is { } command)
                    RetryVerifiedConnect(command, owner.StateEvent);
                else if (state.State == VpnConnectionState.Error)
                    PresentTunnelError(this, owner, Localization.TunnelError(state.Reason), false);
                else SetIntent(AndroidStorage.HasConfirmedTunnel(), owner, refresh: true);
                return;
            }
            var resolved = AndroidStorage.ResolveVpnState();
            if (resolved.State == VpnConnectionState.Disconnecting ||
                (resolved.State == VpnConnectionState.Disconnected && _intentOwner != owner))
            {
                SetIntent(false, owner, refresh: true);
                return;
            }
            var live = VPNRouter.Core.Platform.Android.AndroidSingBoxRuntime.HasLiveTunnel();
            var vpnActive = IsVpnTransportActive();
            if (VPNRouter.Core.Services.TunnelStateResync.TryResolveOnResume(
                    IntendedConnected, live, vpnActive, out var corrected))
            {
                global::Android.Util.Log.Info("VpnRouter",
                    $"resume re-sync: card showed Connected={IntendedConnected} but tunnel is "
                    + $"down (tunnel_live={live}, vpnActive={vpnActive}) — correcting card to "
                    + $"connected={corrected}");
                SetIntent(corrected, owner);
            }
            else if (VPNRouter.Core.Services.TunnelStateResync.TryPromoteOnResume(
                         IntendedConnected, AndroidStorage.ResolveVpnState(), live, vpnActive))
            {
                global::Android.Util.Log.Info("VpnRouter",
                    "resume re-sync: the service reports a live tunnel that the card did not know about "
                    + "(started outside the app, for example from the quick-settings tile) — showing Connected");
                SetIntent(true, owner);
            }
            else if (IntendedConnected && AndroidStorage.HasConfirmedTunnel())
                SetIntent(true, owner);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("VpnRouter",
                $"resume re-sync threw: {ex.GetType().Name}: {ex.Message}");
        }
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        HandleTileIntent(intent);
    }

    /// <summary>
    /// The quick-settings tile could not act from the shade: it asks the app to show the system VPN consent dialog
    /// and connect, or to tell the user that nothing is set up yet. The intent is consumed so that a rotation does
    /// not repeat it.
    /// </summary>
    private void HandleTileIntent(Intent? intent)
    {
        if (intent?.Action != VPNRouter.Core.Services.TileIntentContract.ActionOpenFromTile)
            return;

        var reason = intent.GetStringExtra(VPNRouter.Core.Services.TileIntentContract.ExtraReason);
        intent.SetAction(null);
        global::Android.Util.Log.Info("VpnRouter", $"opened from the quick-settings tile (reason={reason})");

        switch (reason)
        {
            case VPNRouter.Core.Services.TileIntentContract.ReasonPermission:
            case VPNRouter.Core.Services.TileIntentContract.ReasonConnect:
                var command = intent.GetStringExtra(AndroidStorage.UiCommandKey);
                if (command != null && AndroidStorage.IsCurrentUiCommand(command))
                    new Handler(Looper.MainLooper!).Post(() => RequestConnect(command));
                break;
            case VPNRouter.Core.Services.TileIntentContract.ReasonSetup:
                var message = AndroidStorage.HasRetiredSelection() ? Localization.RetiredTransport : Localization.TileSetupNeeded;
                global::Android.Widget.Toast.MakeText(this, message, global::Android.Widget.ToastLength.Long)?.Show();
                break;
        }
    }

    private bool IsVpnTransportActive() => IsVpnTransportActive(this);

    private static long _autoPickNetworkGeneration;
    private static readonly object AutoPickNetworkGate = new();

    private static void AdvanceAutoPickNetwork()
    {
        lock (AutoPickNetworkGate)
        {
            ProviderAutoHints.Shared.NetworkChanged();
            Interlocked.Increment(ref _autoPickNetworkGeneration);
        }
    }

    internal static bool TryPublishAutoPick(Func<bool> isCurrent, Action publish)
    {
        lock (AutoPickNetworkGate)
        {
            if (!isCurrent()) return false;
            publish();
            return true;
        }
    }
    private AutoPickNetworkObserver? _autoPickNetworkObserver;

    private void StartAutoPickNetworkObserver()
    {
        if (GetSystemService(ConnectivityService) is not ConnectivityManager manager) return;
        var observer = new AutoPickNetworkObserver();
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(24)) manager.RegisterDefaultNetworkCallback(observer);
            else manager.RegisterNetworkCallback(new NetworkRequest.Builder().AddCapability(NetCapability.Internet)
                .AddCapability(NetCapability.NotVpn).Build(), observer);
            _autoPickNetworkObserver = observer;
            AdvanceAutoPickNetwork();
            ProviderAutoHints.Shared.MatchesUplink = IsSubscriptionUplink;
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("VpnRouter", $"Could not observe network changes ({ex.GetType().Name})");
        }
    }

    private void StopAutoPickNetworkObserver()
    {
        if (_autoPickNetworkObserver is not { } observer) return;
        _autoPickNetworkObserver = null;
        ProviderAutoHints.Shared.MatchesUplink = null;
        AdvanceAutoPickNetwork();
        try { (GetSystemService(ConnectivityService) as ConnectivityManager)?.UnregisterNetworkCallback(observer); }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("VpnRouter", $"Could not remove network observer ({ex.GetType().Name})");
        }
    }

    private static bool IsSubscriptionUplink(System.Net.IPAddress address)
    {
        if (Instance?.GetSystemService(ConnectivityService) is not ConnectivityManager manager ||
            manager.ActiveNetwork is not { } active ||
            manager.GetNetworkCapabilities(active)?.HasCapability(NetCapability.NotVpn) != true) return false;
        var bytes = address.GetAddressBytes();
        return manager.GetLinkProperties(active)?.LinkAddresses?.Any(link =>
            link.Address?.GetAddress()?.SequenceEqual(bytes) == true) == true;
    }

    internal static AndroidVerifiedNetwork? ReadAutoPickNetwork()
    {
        try
        {
            var activity = Instance;
            var generation = Interlocked.Read(ref _autoPickNetworkGeneration);
            if (activity?._autoPickNetworkObserver == null ||
                activity.GetSystemService(ConnectivityService) is not ConnectivityManager manager ||
                manager.ActiveNetwork is not { } active || generation != Interlocked.Read(ref _autoPickNetworkGeneration))
                return null;
            return new(active.NetworkHandle, generation);
        }
        catch (Exception) { return null; }
    }

    private sealed class AutoPickNetworkObserver : ConnectivityManager.NetworkCallback
    {
        public override void OnAvailable(Network network) => Changed();
        public override void OnLost(Network network) => Changed();
        public override void OnLinkPropertiesChanged(Network network, LinkProperties linkProperties) => Changed();

        private static void Changed()
        {
            AdvanceAutoPickNetwork();
            Avalonia.Threading.Dispatcher.UIThread.Post(() => AndroidApp.InvalidateAutoPickNetwork());
        }
    }

    internal static bool IsVpnTransportActive(Context? ctx)
    {
        try
        {
            if (ctx?.GetSystemService(ConnectivityService) is not ConnectivityManager cm)
                return true;
            var networks = cm.GetAllNetworks();
            if (networks is null) return true;
            foreach (var n in networks)
            {
                var caps = cm.GetNetworkCapabilities(n);
                if (caps is not null && caps.HasTransport(TransportType.Vpn))
                    return true;
            }
            return false;
        }
        catch
        {
            return true;
        }
    }

    private sealed class TunnelStateReceiver : global::Android.Content.BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent)
        {
            var action = intent?.Action;
            if (string.IsNullOrEmpty(action)) return;

            var owner = new AndroidTunnelEvent(intent?.GetStringExtra(AndroidStorage.UiCommandKey),
                intent?.GetStringExtra(AndroidStorage.StateEventKey), intent?.GetStringExtra(ActiveSessionKey));
            if (owner.StateEvent == null || (action == ActionStats ? ReadServiceEvent() : ReadTunnelEvent()) != owner) return;
            switch (action)
            {
                case ActionTunnelStopping:
                case ActionTunnelUp:
                case ActionTunnelDown:
                    // An older broadcast may arrive after a newer transition. Read the service's current state.
                    var state = AndroidStorage.ResolveVpnState().State;
                    if (state != VPNRouter.Core.Services.VpnConnectionState.Connecting)
                        SetIntent(AndroidStorage.HasConfirmedTunnel(), owner, refresh: action != ActionTunnelUp);
                    AndroidApp.RefreshPerAppSelection();
                    if (action == ActionTunnelUp && context != null && intent?.GetBooleanExtra(ExtraMissingGeo, false) == true &&
                        state == VpnConnectionState.Connected && ReadTunnelEvent() == owner)
                        global::Android.Widget.Toast.MakeText(context, Localization.GeoBypassUnavailableWarning,
                            global::Android.Widget.ToastLength.Long)?.Show();
                    break;
                case ActionTunnelError:
                    var reason = intent?.GetStringExtra(ExtraErrorMessage);
                    var previousActive = intent?.GetBooleanExtra("previous_tunnel_active", false) == true;
                    if (reason == ReasonVerifiedNetworkChanged && !previousActive && IsPreparing(owner) &&
                        owner.Command is { } command && Instance is { } activity)
                    {
                        activity.RetryVerifiedConnect(command, owner.StateEvent);
                        break;
                    }
                    PresentTunnelError(context, owner, Localization.TunnelError(reason), previousActive);
                    break;
                case ActionStats:
                    if (_isActivityPaused) break;
                    try
                    {
                        long d = intent?.GetLongExtra(ExtraStatsDown, 0L) ?? 0L;
                        long u = intent?.GetLongExtra(ExtraStatsUp, 0L) ?? 0L;
                        int c = intent?.GetIntExtra(ExtraStatsConn, 0) ?? 0;
                        long sampleMs = intent?.GetLongExtra("stats_at_elapsed_ms", -1) ?? -1;
                        StatsReported?.Invoke(owner, sampleMs, d, u, c);
                    }
                    catch (Exception ex)
                    {
                        global::Android.Util.Log.Warn("VpnRouter", $"P1: StatsReported handler threw: {ex.Message}");
                    }
                    break;
            }
        }
    }

    private static void PresentTunnelError(Context? context, AndroidTunnelEvent owner, string message,
        bool previousActive, bool consentCancelled = false)
    {
        if (owner.SelectionSuperseded || ReadTunnelEvent() != owner) return;
        AndroidApp.OnManualConnectInterrupted(owner.Command);
        AndroidStorage.FinishServerSwitch(owner.Command);
        if (AndroidStorage.HasConfirmedTunnel() || (previousActive && owner.Session != null &&
            VPNRouter.Core.Platform.Android.AndroidSingBoxRuntime.HasLiveTunnel()))
        {
            SetIntent(true, owner);
            AndroidApp.RefreshPerAppSelection();
            if ((previousActive || consentCancelled) && context is not null && ReadTunnelEvent() == owner)
            {
                var notice = consentCancelled ? Core.Localization.Strings.AndroidVpnPermissionKept : message;
                var summary = consentCancelled ? Localization.PreviousTunnelActive + " " + notice :
                    notice + " " + Localization.PreviousTunnelActive;
                global::Android.Widget.Toast.MakeText(context, summary,
                    global::Android.Widget.ToastLength.Long)?.Show();
            }
            return;
        }
        SetIntent(false, owner, refresh: true);
        AndroidApp.RefreshPerAppSelection();
        if (consentCancelled)
        {
            // The system dialog completed without granting permission. No tunnel was
            // started. Keep the saved choice and leave the next attempt to the user.
            if (context is not null && ReadTunnelEvent() == owner)
                global::Android.Widget.Toast.MakeText(context, message, global::Android.Widget.ToastLength.Long)?.Show();
            return;
        }
        try { TunnelErrorReported?.Invoke(owner, message); }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("VpnRouter", $"Tunnel error handler failed ({ex.GetType().Name})");
        }
    }

    private void PresentStartError(string message, string? command = null)
    {
        if (command == null)
        {
            global::Android.Widget.Toast.MakeText(this, message, global::Android.Widget.ToastLength.Long)?.Show();
            return;
        }
        if (ReadTunnelEvent() is { } owner && owner.OwnsCommand(command))
            PresentTunnelError(this, owner, message, VPNRouter.Core.Platform.Android.AndroidSingBoxRuntime.HasLiveTunnel());
    }

    private static ConnectConsentGate? _retainedConsentGate;
    private ConnectConsentGate _consentGate = new();

    private const string QueuedConsentKey = "queued_vpn_consent_command";

    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        var (owner, pending) = _consentGate.Requests;
        outState.PutString(AndroidStorage.UiCommandKey, owner);
        outState.PutString(QueuedConsentKey, pending);
    }

    public void RequestConnect() => RequestConnect(null);

    internal void RequestConnect(string? reserved, bool manual = false)
    {
        if (!ReferenceEquals(Instance, this)) return;
        if (reserved != null && !AndroidStorage.IsCurrentUiCommand(reserved)) return;
        var (owner, pending) = _consentGate.Requests;
        if (reserved == null && (AndroidStorage.IsCurrentUiCommand(owner) || AndroidStorage.IsCurrentUiCommand(pending) ||
            (ReadTunnelEvent() is { } current && IsPreparing(current))))
            return; // A second tap belongs to the outstanding request.
        var command = reserved ?? AndroidStorage.BeginUiCommand();
        if (command == null)
        {
            PresentStartError(Localization.TunnelError("command-unavailable"));
            return;
        }
        if (ReadTunnelEvent() is not { } requested || !requested.OwnsCommand(command)) return;
        if (AndroidStorage.HasRetiredSelection() && !AndroidStorage.IsServerSwitch(command))
        {
            PresentStartError(Localization.RetiredTransport, command);
            return;
        }
        if (!AndroidStorage.IsCurrentUiCommand(command)) return;
        _connectingCommand = command;
        if (manual) AndroidApp.OnManualConnectRequested(command);
        ConnectPreparing?.Invoke(requested);
        if (!_consentGate.OpenOrQueue(command)) return;

        try
        {
            var permission = VpnService.Prepare(this);
            if (permission != null)
            {
                StartActivityForResult(permission, RequestVpnConsent);
                return;
            }
            _consentGate.Close();
            if (AndroidStorage.IsCurrentUiCommand(command)) StartTunnelService(command);
        }
        catch
        {
            _consentGate.Close();
            PresentStartError(Localization.TunnelError("no-permission"), command);
        }
    }

    public void RequestDisconnect()
    {
        AndroidApp.OnManualConnectCanceled();
        global::Android.Util.Log.Info("VpnRouter", "Phase 1.D: Disconnect requested by UI");
        var intent = new Intent()
            .SetClassName(PackageName!, "com.ninitux.vpnrouter.VpnRouterService")
            .SetAction(ActionStop)
            .PutExtra(AndroidStorage.UiCommandKey, AndroidStorage.BeginUiCommand());
        StartService(intent);
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);

        if (requestCode == RequestExportConfig)
        {
            HandleExportResult(resultCode, data);
            return;
        }
        if (requestCode == RequestImportConfig)
        {
            HandleImportResult(resultCode, data);
            return;
        }

        if (requestCode == RequestCodeQrScan)
        {
            HandleQrScanResult(resultCode, data);
            return;
        }

        if (requestCode != RequestVpnConsent)
        {
            return;
        }

        if (!ReferenceEquals(Instance, this)) return;
        var command = _consentGate.ResolveResult(AndroidStorage.IsCurrentUiCommand);
        if (command is null || !AndroidStorage.IsCurrentUiCommand(command)) return;

        if (resultCode == Result.Ok)
        {
            global::Android.Util.Log.Info("VpnRouter", "Phase 1.D: consent granted");
            StartTunnelService(command);
        }
        else if (resultCode == Result.Canceled)
        {
            if (ReadTunnelEvent() is { } owner && owner.OwnsCommand(command))
                PresentTunnelError(this, owner, Core.Localization.Strings.AndroidVpnPermissionCancelled,
                    VPNRouter.Core.Platform.Android.AndroidSingBoxRuntime.HasLiveTunnel(), consentCancelled: true);
        }
        else
        {
            global::Android.Util.Log.Warn("VpnRouter",
                $"Phase 1.D: consent denied (resultCode={resultCode})");
            PresentStartError(Localization.TunnelError("no-permission"), command);
        }
    }

    private static string? _pendingExportContent;

    public static Action<bool, string?>? PendingExportCallback;

    public static Action<bool, string?>? PendingImportCallback;

    public void RequestExportConfigShare(string content, string suggestedName)
    {
        _pendingExportContent = content;
        try
        {
            var intent = new Intent(Intent.ActionCreateDocument);
            intent.SetType("application/json");
            intent.AddCategory(Intent.CategoryOpenable);
            intent.PutExtra(Intent.ExtraTitle, suggestedName);
            StartActivityForResult(intent, RequestExportConfig);
        }
        catch (Exception ex)
        {
            _pendingExportContent = null;
            PendingExportCallback?.Invoke(false, $"{ex.GetType().Name}: {ex.Message}");
            PendingExportCallback = null;
        }
    }

    public void RequestImportConfigShare()
    {
        try
        {
            var intent = new Intent(Intent.ActionOpenDocument);
            intent.SetType("application/json");
            intent.AddCategory(Intent.CategoryOpenable);
            StartActivityForResult(intent, RequestImportConfig);
        }
        catch (Exception ex)
        {
            PendingImportCallback?.Invoke(false, $"{ex.GetType().Name}: {ex.Message}");
            PendingImportCallback = null;
        }
    }

    private void HandleExportResult(Result resultCode, Intent? data)
    {
        var pendingJson = _pendingExportContent;
        _pendingExportContent = null;
        var callback = PendingExportCallback;
        PendingExportCallback = null;

        if (resultCode != Result.Ok || data?.Data is null)
        {
            callback?.Invoke(false, "cancelled");
            return;
        }
        if (string.IsNullOrEmpty(pendingJson))
        {
            callback?.Invoke(false, "no pending content");
            return;
        }

        _ = System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                using var stream = ContentResolver!.OpenOutputStream(data.Data);
                if (stream is null)
                {
                    callback?.Invoke(false, "openOutputStream returned null");
                    return;
                }
                var bytes = System.Text.Encoding.UTF8.GetBytes(pendingJson);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
                callback?.Invoke(true, data.Data.ToString());
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Error("VpnRouter.ConfigShare",
                    $"export write failed: {ex.GetType().Name}: {ex.Message}");
                callback?.Invoke(false, $"{ex.GetType().Name}: {ex.Message}");
            }
        });
    }

    private void HandleImportResult(Result resultCode, Intent? data)
    {
        var callback = PendingImportCallback;
        PendingImportCallback = null;

        if (resultCode != Result.Ok || data?.Data is null)
        {
            callback?.Invoke(false, "cancelled");
            return;
        }

        _ = System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                using var stream = ContentResolver!.OpenInputStream(data.Data);
                if (stream is null)
                {
                    callback?.Invoke(false, "openInputStream returned null");
                    return;
                }
                using var sr = new System.IO.StreamReader(stream, System.Text.Encoding.UTF8);
                var content = sr.ReadToEnd();
                callback?.Invoke(true, content);
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Error("VpnRouter.ConfigShare",
                    $"import read failed: {ex.GetType().Name}: {ex.Message}");
                callback?.Invoke(false, $"{ex.GetType().Name}: {ex.Message}");
            }
        });
    }

    public static Action<bool, string?>? PendingQrScanCallback;
    private static bool _qrSubscriptionOnly;

    public void RequestQrCodeScan(bool subscriptionOnly = false)
    {
        _qrSubscriptionOnly = subscriptionOnly;
        try
        {
            var granted = AndroidX.Core.Content.ContextCompat.CheckSelfPermission(
                this, global::Android.Manifest.Permission.Camera) == Permission.Granted;
            if (granted)
            {
                LaunchQrScanner();
                return;
            }
            AndroidX.Core.App.ActivityCompat.RequestPermissions(
                this,
                new[] { global::Android.Manifest.Permission.Camera },
                RequestCodeCameraQr);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Error("VpnRouter.QrScan",
                $"RequestQrCodeScan failed: {ex.GetType().Name}");
            var cb = PendingQrScanCallback;
            PendingQrScanCallback = null;
            cb?.Invoke(false, "camera_unavailable");
        }
    }

    private void LaunchQrScanner()
    {
        if (PendingQrScanCallback == null) return;
        try
        {
            var cls = Java.Lang.Class.ForName("com.ninitux.vpnrouter.QrScanLauncher");
            var activityCls = Java.Lang.Class.ForName("android.app.Activity");
            var method = cls.GetMethod("launch", activityCls, Java.Lang.Class.ForName("java.lang.String"));
            using var prompt = new Java.Lang.String(_qrSubscriptionOnly
                ? Core.Localization.Strings.AndroidQrScanSubscription : Core.Localization.Strings.AndroidQrScanAny);
            method.Invoke(null, this, prompt);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Error("VpnRouter.QrScan",
                $"LaunchQrScanner failed: {ex.GetType().Name}");
            var cb = PendingQrScanCallback;
            PendingQrScanCallback = null;
            cb?.Invoke(false, "camera_unavailable");
        }
    }

    public override void OnRequestPermissionsResult(
        int requestCode,
        string[] permissions,
        [global::Android.Runtime.GeneratedEnum] Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode == RequestCodePostNotifications)
        {
            if (grantResults.Length > 0 && grantResults[0] != Permission.Granted)
                global::Android.Widget.Toast.MakeText(this, Core.Localization.Strings.AndroidNotificationDeclined,
                    global::Android.Widget.ToastLength.Long)?.Show();
            return;
        }
        if (requestCode != RequestCodeCameraQr) return;

        if (grantResults.Length > 0 && grantResults[0] == Permission.Granted)
        {
            LaunchQrScanner();
        }
        else
        {
            var cb = PendingQrScanCallback;
            PendingQrScanCallback = null;
            cb?.Invoke(false, "permission_denied");
        }
    }

    private void HandleQrScanResult(Result resultCode, Intent? data)
    {
        var cb = PendingQrScanCallback;
        PendingQrScanCallback = null;

        try
        {
            var cls = Java.Lang.Class.ForName("com.ninitux.vpnrouter.QrScanLauncher");
            var intCls = Java.Lang.Integer.Type;
            var intentCls = Java.Lang.Class.ForName("android.content.Intent");
            var method = cls.GetMethod("parseResult", intCls, intCls, intentCls);
            var result = method.Invoke(null,
                Java.Lang.Integer.ValueOf(RequestCodeQrScan),
                Java.Lang.Integer.ValueOf((int)resultCode),
                data);
            var text = result?.ToString();

            if (text is null)
            {
                cb?.Invoke(false, "not_recognized");
                return;
            }
            if (text.Length == 0)
            {
                cb?.Invoke(false, "cancelled");
                return;
            }
            cb?.Invoke(true, text);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Error("VpnRouter.QrScan",
                $"HandleQrScanResult failed: {ex.GetType().Name}");
            cb?.Invoke(false, "decode_error");
        }
    }

    private async void StartTunnelService(string command)
    {
        if (ReadTunnelEvent() is not { } origin || !origin.OwnsCommand(command)) return;
        void ShowPreparationError(string message) => origin.CompletePreparation(ReadTunnelEvent, owner =>
            PresentTunnelError(this, owner, message, VPNRouter.Core.Platform.Android.AndroidSingBoxRuntime.HasLiveTunnel()));
        string? singboxLogPath = null;
        try
        {
            var filesDir = FilesDir;
            if (filesDir is not null)
            {
                singboxLogPath = System.IO.Path.Combine(filesDir.AbsolutePath, "singbox.log");
                global::Android.Util.Log.Info("VpnRouter",
                    $"Bug-AND-011: sing-box log.output → {singboxLogPath} (private sandbox)");
            }
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("VpnRouter",
                $"Bug-AND-011: FilesDir failed — {ex.GetType().Name}: {ex.Message}");
        }

        var switching = AndroidStorage.IsServerSwitch(command);
        var configMode = switching ? "subscribe" : AndroidStorage.GetConfigMode();
        if (AndroidStorage.HasRetiredSelection() && !switching)
        {
            ShowPreparationError(Localization.RetiredTransport);
            return;
        }
        global::Android.Util.Log.Info("VpnRouter",
            $"AND-CC: ConfigMode={configMode}");

        // The service knows whether this queued request will replace an active tunnel.
        var rules = new AndroidGeoDataPreparation();
        Task PrepareGeoDataAsync() => System.Threading.Tasks.Task.Run(() =>
            AndroidStorage.IsCurrentUiCommand(command)
                ? AndroidGeoDataPreparation.PrepareAsync(AndroidStorage.GetBypassRussianTraffic(),
                    AndroidStorage.GetSuperStrictMode(), ct => new GeoDataDownloader().EnsureGeoFilesAsync(ct))
                : Task.CompletedTask);

        string configJson;
        if (configMode == "custom")
        {
            var rawJson = AndroidStorage.ReadCustomPreparation(command);
            if (string.IsNullOrWhiteSpace(rawJson))
            {
                global::Android.Util.Log.Error("VpnRouter",
                    "AND-CC: ConfigMode=custom but custom_config_json is empty");
                ShowPreparationError(Localization.TunnelError("config-invalid"));
                return;
            }

            try
            {
                await PrepareGeoDataAsync();
                if (!AndroidStorage.IsCurrentUiCommand(command)) return;
                configJson = await System.Threading.Tasks.Task.Run(
                    () => AndroidConfigBuilder.BuildConfigJsonFromCustom(rawJson, singboxLogPath, rules.OnMissingRuleSet));
                if (!AndroidStorage.IsCurrentUiCommand(command)) return;
                global::Android.Util.Log.Info("VpnRouter",
                    $"AND-CC: custom JSON injected ({rawJson.Length} → {configJson.Length} chars)");
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Error("VpnRouter",
                    $"AND-CC: BuildConfigJsonFromCustom failed ({ex.GetType().Name})");
                ShowPreparationError(Localization.TunnelError("config-invalid"));
                return;
            }

            // The config dump contains credentials (UUID, Reality keys): debug builds only.
            if (IsDebuggable() && singboxLogPath is not null)
            {
                try
                {
                    var configDumpPath = System.IO.Path.Combine(
                        System.IO.Path.GetDirectoryName(singboxLogPath)!,
                        "config-dump.json");
                    System.IO.File.WriteAllText(configDumpPath, configJson);
                }
                catch (Exception dumpEx)
                {
                    global::Android.Util.Log.Warn("VpnRouter",
                        $"AND-CC: config dump failed — {dumpEx.GetType().Name}: {dumpEx.Message}");
                }
            }

            var customSource = AndroidSubscriptionRefresh.CustomRestoreSource(rawJson);
            origin.CompletePreparation(ReadTunnelEvent, _ => DispatchTunnelStart(command, configJson, rules, customSource));
            return;
        }

        VPNRouter.Core.Models.VlessServerEntry entry;
        AndroidVerifiedNetwork? verifiedNetwork = null;
        try
        {
            string? testUri = null;
            if (IsDebuggable())
            {
                try
                {
                    var filesDir = FilesDir;
                    if (filesDir is not null)
                    {
                        var path = System.IO.Path.Combine(filesDir.AbsolutePath, "test-uri.txt");
                        if (System.IO.File.Exists(path))
                        {
                            testUri = System.IO.File.ReadAllText(path).Trim();
                            global::Android.Util.Log.Info("VpnRouter",
                                $"Bug-AND-011: test-uri.txt override active (debug build, {testUri.Length} chars)");
                        }
                    }
                }
                catch (Exception ex)
                {
                    global::Android.Util.Log.Warn("VpnRouter",
                        $"Bug-AND-011: test-uri.txt read failed — {ex.GetType().Name}: {ex.Message}");
                }
            }

            if (!string.IsNullOrEmpty(testUri))
            {
                if (AndroidSubscriptionRefresh.IsRetiredUri(testUri))
                    throw new AndroidSubscriptionRefresh.RetiredTransportException();
                entry = VPNRouter.Core.Services.ServerUriParser.Parse(testUri);
            }
            else
            {
                async Task<string?> PrepareSubscriptionAsync()
                {
                    if (!switching && !IntendedConnected && !VPNRouter.Core.Platform.Android.AndroidSingBoxRuntime.HasLiveTunnel() &&
                        Avalonia.Application.Current is AndroidApp app)
                    {
                        var (error, network) = await app.PrepareSubscriptionConnectAsync(command);
                        verifiedNetwork = network;
                        return error;
                    }
                    return null;
                }
                var resolved = await AndroidSubscriptionRefresh.PrepareAndResolveAsync(PrepareSubscriptionAsync,
                    () => AndroidStorage.IsCurrentUiCommand(command), () => AndroidStorage.GetActiveServer(command),
                    error => ShowPreparationError(error ?? Localization.AndroidErrorNoServerConfigured));
                if (resolved is null) return;
                entry = resolved;
            }
        }
        catch (AndroidSubscriptionRefresh.RetiredTransportException)
        {
            ShowPreparationError(Localization.RetiredTransport);
            return;
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Error("VpnRouter",
                $"Failed to resolve VPN server ({ex.GetType().Name})");
            ShowPreparationError(Localization.TunnelError("config-invalid"));
            return;
        }

        var label = string.IsNullOrEmpty(entry.Name) ? entry.Server : entry.Name;
        global::Android.Util.Log.Info("VpnRouter",
            $"Phase 1.H: using server {label} ({entry.Server}:{entry.Port})");

        ConnectionReportTarget? reportTarget = null;
        Action<ConnectionReportTarget?>? captureTarget = AndroidApp.ShouldCaptureReportTarget(command)
            ? target => reportTarget = target : null;
        string configSources = string.Empty;
        string? restoreSource;
        try
        {
            await PrepareGeoDataAsync();
            if (!AndroidStorage.IsCurrentUiCommand(command)) return;
            (configJson, restoreSource) = await System.Threading.Tasks.Task.Run(() =>
            {
                var json = AndroidConfigBuilder.BuildConfigJson(entry, singboxLogPath, rules.OnMissingRuleSet, out var source,
                    sources => configSources = sources, captureTarget, command);
                return (json, source);
            });
            if (!AndroidStorage.IsCurrentUiCommand(command)) return;
            // The config dump contains credentials (UUID, Reality keys): debug builds only.
            if (IsDebuggable() && singboxLogPath is not null)
            {
                try
                {
                    var configDumpPath = System.IO.Path.Combine(
                        System.IO.Path.GetDirectoryName(singboxLogPath)!,
                        "config-dump.json");
                    System.IO.File.WriteAllText(configDumpPath, configJson);
                    global::Android.Util.Log.Info("VpnRouter",
                        $"Phase 6.2 debug: config dumped to {configDumpPath} ({configJson.Length} chars)");
                }
                catch (Exception dumpEx)
                {
                    global::Android.Util.Log.Warn("VpnRouter",
                        $"Phase 6.2 debug: config dump failed — {dumpEx.GetType().Name}: {dumpEx.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Error("VpnRouter",
                $"Failed to generate VPN profile ({ex.GetType().Name})");
            ShowPreparationError(Localization.TunnelError("config-invalid"));
            return;
        }

        origin.CompletePreparation(ReadTunnelEvent, _ => DispatchTunnelStart(command, configJson, rules,
            restoreSource, entry.Dnstt is not null, verifiedNetwork, configSources, reportTarget));
    }

    private void RetryVerifiedConnect(string command, string? serviceEvent = null)
    {
        if (!AndroidStorage.IsCurrentUiCommand(command)) return;
        // A local verification may finish on the old activity after recreation.
        // Keep the retry budget with the command, and never leave it preparing.
        if (!ReferenceEquals(Instance, this))
        {
            if (Instance is { } current) current.RetryVerifiedConnect(command, serviceEvent);
            else PresentStartError(Localization.TunnelError(ReasonVerifiedNetworkChanged), command);
            return;
        }
        AndroidApp.OnManualConnectInterrupted(command);
        if (_networkRetriedCommand == command)
        {
            if (serviceEvent != null && serviceEvent == _networkRetryEvent) return;
            PresentStartError(Localization.TunnelError(ReasonVerifiedNetworkChanged), command);
            return;
        }
        _networkRetriedCommand = command;
        _networkRetryEvent = serviceEvent;
        AndroidApp.InvalidateAutoPickNetwork(force: true);
        StartTunnelService(command);
    }

    private void DispatchTunnelStart(string command, string configJson, AndroidGeoDataPreparation rules, string? restoreSource,
        bool probeManagedDnstt = false, AndroidVerifiedNetwork? verifiedNetwork = null, string configSources = "",
        ConnectionReportTarget? reportTarget = null)
    {
        if (!AndroidStorage.IsCurrentUiCommand(command)) return;

        if (AndroidStorage.RequiresTileVerification(command) && verifiedNetwork is not { Handle: > 0 })
        {
            PresentStartError(Localization.TunnelError(ReasonVerifiedNetworkChanged), command);
            return;
        }

        var intent = new Intent()
            .SetClassName(PackageName!, "com.ninitux.vpnrouter.VpnRouterService")
            .SetAction(ActionStart)
            .PutExtra(ExtraConfigJson, configJson)
            .PutExtra(AndroidSubscriptionRefresh.RestoreSourceExtra, restoreSource)
            .PutExtra(ExtraColdStartOnly, rules.ColdStartOnly)
            .PutExtra(ExtraMissingGeo, rules.MissingGeo)
            .PutExtra("server_switch", AndroidStorage.IsServerSwitch(command))
            .PutExtra(AndroidStorage.KeySuperStrictMode, AndroidStorage.GetSuperStrictMode())
            .PutExtra(ExtraProbeManagedDnstt, probeManagedDnstt)
            .PutExtra(AndroidStorage.UiCommandKey, command);
        SetNotificationLabels(intent);
        if (verifiedNetwork is { } verified) intent.PutExtra(ExtraVerifiedNetwork, verified.Handle);

        try
        {
            if (!AndroidStorage.IsCurrentUiCommand(command)) return;
            if (!AndroidVerifiedNetwork.TryDispatch(verifiedNetwork, ReadAutoPickNetwork, () =>
            {
                AndroidStorage.TryDispatchPreparedConnect(command, configSources, () =>
                {
                    if (Build.VERSION.SdkInt >= BuildVersionCodes.O) StartForegroundService(intent);
                    else StartService(intent);
                    AndroidApp.OnManualConnectDispatched(command, reportTarget);
                });
            })) RetryVerifiedConnect(command);
        }
        catch (InvalidOperationException ex)
        {
            global::Android.Util.Log.Warn("VpnRouter", $"Prepared VPN could not be saved ({ex.GetType().Name})");
            PresentStartError(Localization.TunnelError("config-invalid"), command);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("VpnRouter", $"Service start failed ({ex.GetType().Name})");
            PresentStartError(Localization.TunnelError("foreground-start-blocked"), command);
        }
    }

    private static void SetIntent(bool connected, AndroidTunnelEvent owner, bool refresh = false)
    {
        if (ReadTunnelEvent() != owner) return;
        bool preparing = _connectingCommand != null;
        _connectingCommand = null;
        if (_intendedConnected == connected && _intentOwner == owner && !refresh && !preparing) return;
        _intendedConnected = connected;
        _intentOwner = owner;
        try { IntentChanged?.Invoke(owner, connected); }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("VpnRouter",
                $"Phase 1.D: IntentChanged handler raised: {ex}");
        }
    }

    private void TryClearAndroidCaches()
    {
        try
        {
            var cacheDir = VPNRouter.Core.AppPaths.CacheDir;
            if (System.IO.Directory.Exists(cacheDir))
            {
                foreach (var name in new[] { "free_configs.json", "pool.json", "remote_versions.json", "server_health.json" })
                {
                    try { System.IO.File.Delete(System.IO.Path.Combine(cacheDir, name)); }
                    catch (Exception ex)
                    {
                        global::Android.Util.Log.Warn("VpnRouter.SelfRepair",
                            $"could not delete {name}: {ex.GetType().Name}");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("VpnRouter.SelfRepair",
                $"cache cleanup failed: {ex.GetType().Name}");
        }

        try
        {
            var ext = GetExternalFilesDir(null);
            if (ext != null)
            {
                foreach (var name in new[] { "singbox.log", "config-dump.json" })
                {
                    var path = System.IO.Path.Combine(ext.AbsolutePath, name);
                    try { if (System.IO.File.Exists(path)) System.IO.File.Delete(path); }
                    catch { }
                }
            }
        }
        catch { }
    }
}

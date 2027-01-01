using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Platform;
using VPNRouter.Core.Services;
using VPNRouter.Core.Services.FreeConfigs;
using VPNRouter.App.Localization;
using VPNRouter.App.ViewModels.FreeConfigs;

namespace VPNRouter.App.ViewModels;

public partial class MainWindowViewModel : ViewModelBase, IDisposable
{
    private const int ServiceReleaseRetryDelayMs = 2000;

    private readonly VpnEngine _engine;
    private readonly CancellationTokenSource _disposeCts = new();
    private bool _disposed;
#if PLATFORM_WINDOWS
    private ZapretManager? _zapret;
    private TgProxyManager? _tgProxy;
    private readonly object _tgProxyStateGate = new();
    private readonly SemaphoreSlim _tgProxyTransitionGate = new(1, 1);
    private readonly CancellationTokenSource _tgProxyLifetimeCts = new();
    private Task? _tgProxyPostStartRecheckTask;
#endif
    private readonly ILogger _logger;
    private readonly IDisposable? _ownedLogger;
    private readonly ISettingsStore _settingsStore;
    private AppSettings _settings;
    private bool _isLoadingUI;
    private bool _appsLoaded;
    private System.Threading.Timer? _subRefreshTimer;
    private CancellationTokenSource? _subRefreshCts;
    private const int SubRefreshIntervalMs = 3600_000;

    private DateTime _lastSuccessfulConnectAt = DateTime.MinValue;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FooterStatus))]
    [NotifyPropertyChangedFor(nameof(FooterSummary))]
    private string _statusText = Strings.NotConnected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTrueSplitStatusVisible))]
    [NotifyPropertyChangedFor(nameof(IsTrueSplitRetryVisible))]
    private bool _isTrueSplitActive;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTrueSplitStatusVisible))]
    [NotifyPropertyChangedFor(nameof(IsTrueSplitRetryVisible))]
    private string _trueSplitStatusText = Strings.TrueSplitNotApplicable;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTrueSplitStatusVisible))]
    [NotifyPropertyChangedFor(nameof(IsTrueSplitRetryVisible))]
    private bool _isTrueSplitProblem;
    public bool IsTrueSplitStatusVisible =>
        IsConnected && IsSplitTunnel && IsRoutingAppsModeExclude && (!IsTrueSplitActive || IsTrueSplitProblem);
    public bool IsTrueSplitRetryVisible => IsTrueSplitStatusVisible && IsTrueSplitProblem && _engine.IsRunning;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SmpConnectButtonText))]
    [NotifyPropertyChangedFor(nameof(SmpConnectButtonBrush))]
    [NotifyPropertyChangedFor(nameof(SmpActiveServerLine))]
    [NotifyPropertyChangedFor(nameof(SmpHeroTitle))]
    [NotifyPropertyChangedFor(nameof(SimpleStatusIsOn))]
    [NotifyPropertyChangedFor(nameof(SimpleStatusIsOff))]
    [NotifyPropertyChangedFor(nameof(SimpleStatusTitle))]
    [NotifyPropertyChangedFor(nameof(SimpleStatusDescription))]
    [NotifyPropertyChangedFor(nameof(SimpleCtaText))]
    [NotifyPropertyChangedFor(nameof(SimpleCtaIsConnected))]
    [NotifyPropertyChangedFor(nameof(SimpleCtaIsDisconnected))]
    [NotifyPropertyChangedFor(nameof(SimpleActiveOutboundLine))]
    [NotifyPropertyChangedFor(nameof(SimpleActiveOutboundIsSuspect))]
    [NotifyPropertyChangedFor(nameof(SimpleActiveOutboundNormalVisible))]
    [NotifyPropertyChangedFor(nameof(SimpleActiveOutboundSuspectVisible))]
    [NotifyPropertyChangedFor(nameof(IsTrueSplitStatusVisible))]
    [NotifyPropertyChangedFor(nameof(IsTrueSplitRetryVisible))]
    [NotifyPropertyChangedFor(nameof(CanApplyAppChanges))]
    [NotifyPropertyChangedFor(nameof(CanResolveVpnConflict))]
    private bool _isConnected;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SimpleStatusIsOn))]
    [NotifyPropertyChangedFor(nameof(SimpleStatusIsWarn))]
    [NotifyPropertyChangedFor(nameof(SimpleStatusIsOff))]
    [NotifyPropertyChangedFor(nameof(SimpleStatusTitle))]
    [NotifyPropertyChangedFor(nameof(SimpleStatusDescription))]
    [NotifyPropertyChangedFor(nameof(SimpleCtaText))]
    [NotifyPropertyChangedFor(nameof(SimpleCtaIsConnecting))]
    [NotifyPropertyChangedFor(nameof(SimpleCtaIsConnected))]
    [NotifyPropertyChangedFor(nameof(SimpleCtaIsDisconnected))]
    [NotifyPropertyChangedFor(nameof(SimpleActiveOutboundLine))]
    [NotifyPropertyChangedFor(nameof(SimpleActiveOutboundIsSuspect))]
    [NotifyPropertyChangedFor(nameof(SimpleActiveOutboundNormalVisible))]
    [NotifyPropertyChangedFor(nameof(SimpleActiveOutboundSuspectVisible))]
    [NotifyPropertyChangedFor(nameof(CanApplyAppChanges))]
    [NotifyPropertyChangedFor(nameof(CanToggleConnection))]
    [NotifyPropertyChangedFor(nameof(CanResolveVpnConflict))]
    private bool _isConnecting;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FooterConnectionText))]
    private string _connectButtonText = Strings.StartVPN;
    [ObservableProperty] private bool _isRussian;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdateWarning))]
    private string _updateWarningText = string.Empty;

    public bool HasUpdateWarning => !string.IsNullOrWhiteSpace(UpdateWarningText);

    [RelayCommand]
    private void DismissUpdateWarning() => UpdateWarningText = string.Empty;

    // An empty string is a notice without a backup. Null means no notice.
    private string? _settingsRecoveryFile;
    public string SettingsRecoveryNoticeText => _settingsRecoveryFile == null
        ? string.Empty : Core.Localization.Strings.SettingsRecoverySummary(_settingsRecoveryFile);
    public bool HasSettingsRecoveryNotice => _settingsRecoveryFile != null;

    [RelayCommand]
    private void DismissSettingsRecoveryNotice()
    {
        _settingsRecoveryFile = null;
        OnPropertyChanged(nameof(SettingsRecoveryNoticeText));
        OnPropertyChanged(nameof(HasSettingsRecoveryNotice));
    }

    private int _prunedServerCount;
    private bool _hadRemainingServers;
    public string PlaceholderPruneNoticeText => !HasPlaceholderPruneNotice ? string.Empty
        : _hadRemainingServers ? string.Format(Strings.PlaceholderPruneBanner, _prunedServerCount)
        : Strings.PlaceholderPruneBannerAllGone;
    public bool HasPlaceholderPruneNotice => _prunedServerCount > 0;

    [RelayCommand]
    private void DismissPlaceholderPruneNotice()
    {
        _prunedServerCount = 0;
        OnPropertyChanged(nameof(PlaceholderPruneNoticeText));
        OnPropertyChanged(nameof(HasPlaceholderPruneNotice));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasConflictingVpnWarning))]
    private string _conflictingVpnWarningText = string.Empty;

    public bool HasConflictingVpnWarning =>
        !string.IsNullOrWhiteSpace(ConflictingVpnWarningText);

    [RelayCommand]
    private void DismissConflictingVpnWarning() =>
        ConflictingVpnWarningText = string.Empty;

    private void ConsumeSettingsRecoveryNotice()
    {
        var recovery = _settingsStore.ConsumeRecoveryNotice();
        if (string.IsNullOrWhiteSpace(recovery)) return;

        _settingsRecoveryFile = Core.Localization.Strings.SettingsRecoveryFile(recovery);
    }

    private void ConsumePlaceholderPruneNotice()
    {
        var consumed = _settingsStore.ConsumePlaceholderPruneNotice(_settings);
        if (consumed.Count == 0) return;

        _prunedServerCount = consumed.Count;
        _hadRemainingServers =
            (_settings.Vless.GetEffectiveServers().Count > 0) ||
            (_settings.App.Subscriptions?.Any(s => s.Servers?.Count > 0) == true);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UiModeToggleText))]
    [NotifyPropertyChangedFor(nameof(UiModeToggleTooltip))]
    private bool _isSimpleMode;

    public string UiModeToggleText   => IsSimpleMode ? Strings.SmpAdvancedLink : Strings.SmpToggleToSimple;
    public string UiModeToggleTooltip => Strings.SmpToggleTooltip;

    public bool IsLinuxPlatform   => OperatingSystem.IsLinux();
    public bool IsWindowsPlatform => OperatingSystem.IsWindows();

    public bool IsDnsLeakLockdownAvailable => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
    public bool IsToolsAvailable => Internals.ToolTabAvailability.ToolsTabVisible(
        IsZapretAvailable, IsTgProxyAvailable);
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsServerListMode))]
    [NotifyPropertyChangedFor(nameof(SimpleConfigModeSummary))]
    private bool _isVlessMode = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsServerListMode))]
    [NotifyPropertyChangedFor(nameof(SimpleConfigModeSummary))]
    private bool _isSubscribeMode = false;

    public bool IsServerListMode => IsVlessMode || IsSubscribeMode;

    partial void OnSelectedTabIndexChanged(int value)
    {
        if (_isLoadingUI || _isReconnecting) return;
        _logger.Information(
            "[VM] OnSelectedTabIndexChanged tab={Tab} (was IsVlessMode={V}, IsSubscribeMode={S}, ServerModeIndex={I})",
            value, IsVlessMode, IsSubscribeMode, SelectedServerModeIndex);
        if (value == 0)
        {
            IsSubscribeMode = false;
            var desiredSubTab = PreferredServerTab();
            IsVlessMode = desiredSubTab == 0;
            if (SelectedServerModeIndex != desiredSubTab)
            {
                _logger.Information(
                    "[VM] OnSelectedTabIndexChanged: aligning sub-tab {From}->{To} (manual={M}, custom={C})",
                    SelectedServerModeIndex, desiredSubTab, Servers.Count, CustomConfigs.Count);
                SelectedServerModeIndex = desiredSubTab;
            }
        }
        else if (value == 1)
        {
            IsSubscribeMode = true;
            IsVlessMode = false;
        }
        else if (value == 4)
        {
            if (!IsZapretProbing && !Zapret2Vm.IsZapretProbing && !IsResolvingZapretConflict)
                RefreshZapretConflictBanner();
        }
        else if (value == 5)
        {
            try { FreeConfigsVm?.EnsureCacheLoaded(); }
            catch (Exception ex)
            {
                _logger.Warning(ex, "[VM] FreeConfigs lazy-load failed");
            }
        }
    }
    [ObservableProperty] private string _subscriptionUrl = string.Empty;

    public ObservableCollection<SubscriptionViewModel> Subscriptions { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBadComboWarningVisible))]
    private bool _bypassRussianTraffic = true;

    private static partial class CompiledPatterns
    {
        [System.Text.RegularExpressions.GeneratedRegex(@"^[a-z0-9.-]+\.[a-z]{2,}$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
        internal static partial System.Text.RegularExpressions.Regex Domain();

        [System.Text.RegularExpressions.GeneratedRegex(@"^\.?[a-z0-9.-]+\.[a-z]{2,}$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
        internal static partial System.Text.RegularExpressions.Regex DomainSuffix();

        [System.Text.RegularExpressions.GeneratedRegex(@"^[a-z0-9.\-]+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
        internal static partial System.Text.RegularExpressions.Regex DomainKeyword();

        [System.Text.RegularExpressions.GeneratedRegex(@"^(\d{1,3}\.){3}\d{1,3}/\d{1,2}$|^[0-9a-f:]+/\d{1,3}$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
        internal static partial System.Text.RegularExpressions.Regex IpCidr();

        [System.Text.RegularExpressions.GeneratedRegex(@"^\d{1,5}(\s*,\s*\d{1,5})*$")]
        internal static partial System.Text.RegularExpressions.Regex Port();

        [System.Text.RegularExpressions.GeneratedRegex(@"^[\w.\-]+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
        internal static partial System.Text.RegularExpressions.Regex ProcessName();

        [System.Text.RegularExpressions.GeneratedRegex(@"^([A-Z]:\\|/).+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
        internal static partial System.Text.RegularExpressions.Regex ProcessPath();

        [System.Text.RegularExpressions.GeneratedRegex(@"(\w+)=(\S+)")]
        internal static partial System.Text.RegularExpressions.Regex StatsPair();

        internal static System.Text.RegularExpressions.Regex? TryGetRuleValidator(string type) => type switch
        {
            "domain"         => Domain(),
            "domain_suffix"  => DomainSuffix(),
            "domain_keyword" => DomainKeyword(),
            "ip_cidr"        => IpCidr(),
            "port"           => Port(),
            "process_name"   => ProcessName(),
            "process_path"   => ProcessPath(),
            _                => null
        };
    }

    private string ResolveValuePlaceholder(string type) => type switch
    {
        "domain"         => "mail.example.com",
        "domain_suffix"  => ".corp.example",
        "domain_keyword" => "doubleclick",
        "ip_cidr"        => "10.0.0.0/8",
        "port"           => "443  or  80, 443",
        "port_range"     => "1000-2000",
        "network"        => "tcp",
        "process_name"   => System.OperatingSystem.IsWindows() ? "chrome.exe" : "chrome",
        "process_path"   => System.OperatingSystem.IsWindows()
            ? "C:\\Program Files\\app\\app.exe"
            : System.OperatingSystem.IsMacOS()
                ? "/Applications/App.app/Contents/MacOS/App"
                : "/usr/bin/app",
        "geosite"        => "cn",
        "geoip"          => "cn",
        _                => string.Empty,
    };

    partial void OnConnectionIntentIndexChanged(int value)
    {
        if (_isLoadingUI) return;
        if (value < 0 || value >= ConnectionIntentChoices.Count) return;
        if (!TryWriteOption(s => s.App.ConnectionIntent = IntentFromIndex(value), () => ConnectionIntentIndex == value))
        {
            if (ConnectionIntentIndex != value) return;
            RestoreControl(() => ConnectionIntentIndex = IntentToIndex(_settings.App.ConnectionIntent),
                nameof(ConnectionIntentIndex));
            StatusText = SafeMode.Enabled ? Strings.NetworkSaveSkipped : Strings.SourceIntentFailure;
            return;
        }
        _autoPickResult = null;
        RaiseSimpleHomeProps();
    }

    private static string IntentFromIndex(int value) => value switch
    {
        1 => VPNRouter.Core.Models.ConnectionIntent.Gaming,
        2 => VPNRouter.Core.Models.ConnectionIntent.Privacy,
        3 => VPNRouter.Core.Models.ConnectionIntent.Compatibility,
        _ => VPNRouter.Core.Models.ConnectionIntent.General
    };

    private static int IntentToIndex(string? value) => VPNRouter.Core.Models.ConnectionIntent.Normalize(value) switch
    {
        VPNRouter.Core.Models.ConnectionIntent.Gaming => 1,
        VPNRouter.Core.Models.ConnectionIntent.Privacy => 2,
        VPNRouter.Core.Models.ConnectionIntent.Compatibility => 3,
        _ => 0
    };

    public IReadOnlyList<string> AvailableRuleTypes { get; }
        = new[]
        {
            "domain", "domain_suffix", "domain_keyword", "domain_regex",
            "ip_cidr", "port", "port_range", "network",
            "process_name", "process_path", "geosite", "geoip",
        };

    [ObservableProperty] private bool _strictMode = false;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DnsPreferenceSummary))]
    private bool _superStrictMode = false;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TunMtuWarning))]
    private int _tunMtu = TunSettings.DefaultMtu;
    public string TunMtuWarning => TunMtu < 1332
        ? Strings.MtuWarningLow
        : TunMtu > TunSettings.DefaultMtu
            ? Strings.MtuWarningHigh
            : string.Empty;
    [ObservableProperty] private bool _isMtuAutoTuneRunning;
    [ObservableProperty] private string _mtuAutoTuneStatus = string.Empty;
    [ObservableProperty] private bool _forceIpv4Only = true;
    [ObservableProperty] private bool _flushDnsOnStart = true;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DnsPreferenceSummary))]
    private bool _strictDns = false;
    [ObservableProperty] private bool _blockAds = false;
    [ObservableProperty] private bool _autoSelectBestServer = false;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConnectionIntentStatusText))]
    private int _connectionIntentIndex;
    // Keep the item identities stable when the UI language changes.
    public IReadOnlyList<ConnectionIntentChoice> ConnectionIntentChoices { get; } =
    [
        new("Sites and messaging", "Сайты и мессенджеры"),
        new("Games and calls", "Игры и звонки"),
        new("Prioritize privacy", "Приоритет приватности"),
        new("Prioritize compatibility", "Приоритет совместимости"),
    ];
    public string ConnectionIntentStatusText => ConnectionIntentIndex switch
    {
        1 => IsRussian ? "Авто: игры и звонки" : "Auto: games and calls",
        2 => IsRussian ? "Авто: приватность" : "Auto: privacy",
        3 => IsRussian ? "Авто: совместимость" : "Auto: compatibility",
        _ => IsRussian ? "Авто: обычный режим" : "Auto: general"
    };
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBadComboWarningVisible))]
    [NotifyPropertyChangedFor(nameof(DnsPreferenceSummary))]
    private bool _isDnsLeakLockdownEnabled = true;

    public bool IsBadComboWarningVisible => false;

    public string LblBadComboWarningTitle =>
        IsRussian
            ? "Несовместимые настройки могут ломать интернет"
            : "Incompatible settings may break the internet";

    public string LblBadComboWarningBody =>
        IsRussian
            ? "«Блокировать DNS вне VPN» + «Российский трафик через реальный IP» — RU-домены не будут резолвиться. Отключите одну."
            : "\"Block DNS outside VPN\" + \"Russian traffic via real IP\" conflict — RU domains won't resolve. Disable one.";

    public string LblBadComboDisableLockdown =>
        IsRussian
            ? "Отключить DNS-lockdown"
            : "Disable DNS lockdown";

    public string LblBadComboDisableRuBypass =>
        IsRussian
            ? "Отключить RU-bypass"
            : "Disable RU bypass";

    [RelayCommand]
    private void DisableBadComboLockdown() => IsDnsLeakLockdownEnabled = false;

    [RelayCommand]
    private void DisableBadComboRuBypass() => BypassRussianTraffic = false;

    public bool CanToggleConnection => !IsConnecting && !IsApplying;
    public bool CanResolveVpnConflict => CanToggleConnection && !IsConnected;
    internal string TrayConnectionLabel => !CanToggleConnection ? Strings.TrayBusy
        : IsConnected ? Strings.TrayStop : NeedsInitialSetup ? Strings.TraySetup
        : $"{Strings.TrayStart} · {SimpleConfigModeSummary}";
    internal string TrayQuitLabel => IsConnected && !IsServiceManagedVpn
        ? Strings.TrayExitAndStop : Strings.TrayExitClient;

    public string LblLegendWorking  => IsRussian ? "работает"     : "working";
    public string LblLegendPartial  => IsRussian ? "частично"     : "partial";
    public string LblLegendFailed   => IsRussian ? "не работает"  : "failed";
    public string LblLegendUntested => IsRussian ? "не проверена" : "untested";
    public string LblLegendStale    => IsRussian ? "устарело"     : "stale";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsServersTabSelected))]
    [NotifyPropertyChangedFor(nameof(IsSubscribeTabSelected))]
    [NotifyPropertyChangedFor(nameof(IsNetworkTabSelected))]
    [NotifyPropertyChangedFor(nameof(IsAppsTabSelected))]
    [NotifyPropertyChangedFor(nameof(IsToolsTabSelected))]
    [NotifyPropertyChangedFor(nameof(IsFreeConfigsTabSelected))]
    [NotifyPropertyChangedFor(nameof(OfferSetupInFooter))]
    [NotifyPropertyChangedFor(nameof(ShowFooterConnection))]
    private int _selectedTabIndex;

    public bool IsServersTabSelected => SelectedTabIndex == 0;
    public bool IsSubscribeTabSelected => SelectedTabIndex == 1;
    public bool IsNetworkTabSelected => SelectedTabIndex == 2;
    public bool IsAppsTabSelected => SelectedTabIndex == 3;
    public bool IsToolsTabSelected => SelectedTabIndex == 4;
    public bool IsFreeConfigsTabSelected => SelectedTabIndex == 5;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVlessMode))]
    private int _selectedServerModeIndex;

    partial void OnSelectedServerModeIndexChanged(int value)
    {
        if (_isLoadingUI) return;
        _logger.Information(
            "[VM] OnSelectedServerModeIndexChanged value={V} (was IsVlessMode={IV}, IsSubscribeMode={IS})",
            value, IsVlessMode, IsSubscribeMode);
        IsVlessMode = value == 0;
    }

    [ObservableProperty] private string _readModeDirectHeader = string.Empty;
    [ObservableProperty] private string _readModeProxyHeader  = string.Empty;
    [ObservableProperty] private string _readModeBlockHeader  = string.Empty;

    private void RebuildReadModeGroups()
    {
        ReadModeDirectRules.Clear();
        ReadModeProxyRules.Clear();
        ReadModeBlockRules.Clear();

        foreach (var vm in CustomRulesList)
        {
            switch (vm.Action)
            {
                case "direct": ReadModeDirectRules.Add(vm); break;
                case "proxy":  ReadModeProxyRules.Add(vm);  break;
                case "block":  ReadModeBlockRules.Add(vm);  break;
            }
        }

        ReadModeDirectHeader = $"— direct ({ReadModeDirectRules.Count}) —";
        ReadModeProxyHeader  = $"— proxy ({ReadModeProxyRules.Count}) —";
        ReadModeBlockHeader  = $"— block ({ReadModeBlockRules.Count}) —";
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSettingsRoutingSelected))]
    [NotifyPropertyChangedFor(nameof(IsSettingsRulesSelected))]
    [NotifyPropertyChangedFor(nameof(IsSettingsLeakSelected))]
    [NotifyPropertyChangedFor(nameof(IsSettingsContentSelected))]
    [NotifyPropertyChangedFor(nameof(IsSettingsUpdatesSelected))]
    [NotifyPropertyChangedFor(nameof(IsSettingsAutostartSelected))]
    private int _selectedSettingsIndex;

    public bool IsSettingsRoutingSelected   => SelectedSettingsIndex == 0;
    public bool IsSettingsRulesSelected     => SelectedSettingsIndex == 1;
    public bool IsSettingsLeakSelected      => SelectedSettingsIndex == 2;
    public bool IsSettingsContentSelected   => SelectedSettingsIndex == 3;
    public bool IsSettingsUpdatesSelected   => SelectedSettingsIndex == 4;
    public bool IsSettingsAutostartSelected => SelectedSettingsIndex == 5;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsZapretToolSelected))]
    [NotifyPropertyChangedFor(nameof(IsZapret2ToolSelected))]
    [NotifyPropertyChangedFor(nameof(IsTgProxyToolSelected))]
    private int _selectedToolIndex = Internals.ToolTabAvailability.DefaultToolIndex(
        OperatingSystem.IsWindows(),
        OperatingSystem.IsWindows());

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedActiveAppGroup))]
    private AppGroupViewModel? _selectedAppGroup;

    [ObservableProperty] private string _vlessUri = string.Empty;

    public ObservableCollection<ServerViewModel> Servers { get; } = new();
    public ObservableCollection<CustomConfigViewModel> CustomConfigs { get; } = new();
    public ObservableCollection<ServerViewModel> SubscriptionServers { get; } = new();
    [ObservableProperty] private ServerViewModel? _selectedSubscriptionServer;
    public ObservableCollection<AppGroupViewModel> AppGroups { get; } = new();
    public ObservableCollection<AppGroupViewModel> BypassAppGroups { get; } = new();

    [ObservableProperty] private ServerViewModel? _selectedServer;
    [ObservableProperty] private CustomConfigViewModel? _selectedCustomConfig;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedActiveAppGroup))]
    private AppGroupViewModel? _selectedBypassAppGroup;

    public UpdateNotificationViewModel UpdateVm { get; }
    public ServiceViewModel ServiceVm { get; }
    public FreeConfigsPageViewModel FreeConfigsVm { get; private set; } = null!;
    public Zapret2ViewModel Zapret2Vm { get; }

    public MainWindowViewModel() : this(null) { }

    public MainWindowViewModel(ISettingsStore? settingsStore) : this(settingsStore, null) { }

    internal MainWindowViewModel(ISettingsStore? settingsStore, ILogger? logger,
        VPNRouter.Core.Services.UpdateSources.IUpdateSource? updateSource = null, Action<int>? exitApplication = null,
        ConnectionRollbackHistory? rollbackHistory = null, ConnectionReports? connectionReports = null,
        BackgroundProbes? backgroundProbes = null)
    {
        _settingsStore = settingsStore ?? RealSettingsStore.Instance;
        _rollbackHistory = rollbackHistory ?? new ConnectionRollbackHistory();

        if (logger != null)
        {
            _logger = logger;
        }
        else if (Serilog.Log.Logger != null &&
                 !string.Equals(Serilog.Log.Logger.GetType().Name, "SilentLogger", StringComparison.Ordinal))
        {
            _logger = Serilog.Log.Logger;
        }
        else
        {
            var created = new LoggerConfiguration()
                .WriteTo.File(
                    Path.Combine(AppPaths.LogsDir, "vpnrouter.log"),
                    rollingInterval: RollingInterval.Day,
                    fileSizeLimitBytes: 50L * 1024 * 1024,
                    rollOnFileSizeLimit: true,
                    retainedFileCountLimit: 7)
                .WriteTo.Console()
                .CreateLogger();
            _logger = created;
            _ownedLogger = created;
        }

        TcpTlsProbe.Logger = _logger;

        if (!string.IsNullOrWhiteSpace(Program.PendingUpdateWarning))
        {
            UpdateWarningText = Program.PendingUpdateWarning!;
            Program.PendingUpdateWarning = null;
        }

        var startBackgroundServices =
            !AppContext.TryGetSwitch(
                "VPNRouter.Tests.DisableBackgroundServices",
                out var backgroundServicesDisabled) ||
            !backgroundServicesDisabled;

        AppPaths.EnsureDirectories();
        var realStore = ReferenceEquals(_settingsStore, RealSettingsStore.Instance);
        ClearReportsMarker = realStore ? ConnectionReportConsent.ClearForCurrentUser : static () => true;
        _connectionReports = connectionReports ?? (realStore ? CreateConnectionReports() : null);
        ClearBackgroundProbesMarker = realStore ? BackgroundProbeConsent.ClearForCurrentUser : static () => true;
        _backgroundProbes = backgroundProbes ?? (realStore ? CreateBackgroundProbes(startBackgroundServices) : null);
        DeployBundledProfiles();

        _engine = PlatformServices.CreateVpnEngine(_logger);
        _engine.LaunchJournal = RejectionJournal;
        _engine.StatusChanged += OnEngineStatus;
        _engine.SuperStrictStateChanged += OnEngineSuperStrictStateChanged;
        _engine.Connected += OnEngineConnected;
        _engine.StillWantsAutomaticExit = preference => !_disposed && SimpleServerPreference == preference;
        _engine.CanUseAutomaticExit = CanUseAutomaticExit;
        _engine.RefreshAutomaticExitFeeds = RefreshAutomaticExitFeedsAsync;
        _engine.AutomaticExitChanged += OnAutomaticExitChanged;
        _engine.AutomaticExitRestored += OnAutomaticExitRestored;
        _engine.AutomaticExitRejected += OnAutomaticExitRejected;
        if (OperatingSystem.IsWindows()) _engine.ExitCheckUnverified += OnExitCheckUnverified;
        RetryExitCheckCommand.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(RetryExitCheckCommand.IsRunning)) OnPropertyChanged(nameof(ExitRetryLabel));
        };
        _engine.AutoFailoverTriggered += OnAutoFailoverMessage;
        _engine.TrueSplitEngagedChanged += OnTrueSplitEngagedChanged;
        _engine.TrueSplitStateChanged += OnTrueSplitStateChanged;

        _settings = _settingsStore.Load(AppPaths.ConfigYamlPath);

        WireServersOrphanTracking();

        UpdateVm = new UpdateNotificationViewModel(_settings.Update, _logger, updateSource, exitApplication, _rollbackHistory);
        UpdateVm.CurrentSettings = () => _settings.Update;
        UpdateVm.ReserveRestart = ReserveRestart;
        UpdateVm.RunLocalDiagnostics = ExportDiagnosticsAsync;
        UpdateVm.MatchesRollbackConfig = fingerprint => !IsConnected && !IsConnecting &&
            !_engine.HasActiveTunnel && ConnectionRollbackHistory.ComputeConfigFingerprint(_settings) == fingerprint;
        UpdateVm.ActiveConfigIncompatibility = version => RollbackConfigCompatibility.CheckActiveConfig(_settings, version);
        RefreshRollbackAssistance();
        ServiceVm = new ServiceViewModel(_logger);
        FreeConfigsVm = new FreeConfigsPageViewModel(_logger, ApplyPublicSelectionAsync, () => _settings, _settingsStore);
        Zapret2Vm = new Zapret2ViewModel(this, _logger);

        ServiceVm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ServiceViewModel.IsInstalled)
                               or nameof(ServiceViewModel.IsRunning))
            {
                OnPropertyChanged(nameof(SmpAutostartChecked));
            }
            if (e.PropertyName == nameof(ServiceViewModel.IsInstalled))
            {
                OnPropertyChanged(nameof(LblAutostartVpnStatus));
                OnPropertyChanged(nameof(LblAutostartZapretStatus));
                OnPropertyChanged(nameof(LblAutostartTgProxyStatus));
                OnPropertyChanged(nameof(IsAutostartVpnStatusGood));
                OnPropertyChanged(nameof(IsAutostartVpnStatusWarn));
                OnPropertyChanged(nameof(IsAutostartVpnStatusBad));
                OnPropertyChanged(nameof(IsAutostartZapretStatusGood));
                OnPropertyChanged(nameof(IsAutostartZapretStatusWarn));
                OnPropertyChanged(nameof(IsAutostartZapretStatusBad));
                OnPropertyChanged(nameof(IsAutostartTgProxyStatusGood));
                OnPropertyChanged(nameof(IsAutostartTgProxyStatusWarn));
                OnPropertyChanged(nameof(IsAutostartTgProxyStatusBad));
            }
        };

        LoadSettingsIntoUI();

        // No bindings exist during the first load. Observe subsequent changes only.
        WireSimpleHomeNotifications();
        WireOsThemeFollow();

        if (startBackgroundServices)
        {
            WatchAutoPickNetwork();
            DetectServiceManagedVpn();
            RestoreDisconnectedGuard();

            _ = UpdateVm.CheckOnStartupAsync();

            StartRuntimeStatusPolling();

            _ = BootstrapAutostartAsync();

            ScheduleMtuMeasurement(TimeSpan.FromSeconds(2));

            if (_backgroundProbes?.Enabled == true)
            {
                _backgroundProbes.StartIfEnabled();
            }
        }

        ConsumeSettingsRecoveryNotice();
        ConsumePlaceholderPruneNotice();
    }

    public event Action<ServerViewModel?>? ActiveServerChanged;

    private bool _displayExternalTunnel;
    private AcceptedTunnelInfo? DisplayedTunnel => IsConnected && !_displayExternalTunnel ? _engine.AcceptedTunnel : null;

    private TunnelServerLabel? DisplayedServer(AcceptedTunnelInfo tunnel)
    {
        if (!tunnel.UsesAutoGroup) return tunnel.Server;
        return ReferenceEquals(_statsTunnel, tunnel) ? tunnel.FindMember(_observedMemberTag) : null;
    }

    private (string? name, string? ip) DeriveConnectedServerLabel()
    {
        if (DisplayedTunnel is { } tunnel) return AcceptedServerLabel(tunnel);
        return IsConnected ? (null, null) : EditorServerLabel();
    }

    private (string? name, string? ip) AcceptedServerLabel(AcceptedTunnelInfo tunnel)
    {
        var server = DisplayedServer(tunnel);
        return server == null ? (Strings.AutoSelectStatusLabel, null) : (server.Name, server.Address);
    }

    private (string? name, string? ip) EditorServerLabel()
    {
        var mode = _settings.App.ConfigMode ?? "generated";
        if (mode.Equals("custom", StringComparison.OrdinalIgnoreCase))
            return ((CustomConfigs.FirstOrDefault(c => c.IsActive) ?? SelectedCustomConfig ?? CustomConfigs.FirstOrDefault())?.Name, null);
        var row = EditorServerRow(mode);
        return (row?.DisplayName, row?.Server);
    }

    private ServerViewModel? EditorServerRow(string mode)
    {
        if (mode.Equals("custom", StringComparison.OrdinalIgnoreCase)) return null;
        if (!mode.Equals("subscribe", StringComparison.OrdinalIgnoreCase))
            return SelectedServer ?? Servers.FirstOrDefault();
        return SelectedSubscriptionServer ?? (SimpleServerPreference == null ? SubscriptionServers.FirstOrDefault() : null);
    }

    private string FormatRelativeTime(DateTime utcWhen)
    {
        var delta = DateTime.UtcNow - utcWhen;
        if (delta < TimeSpan.FromMinutes(1)) return Strings.RelativeTimeJustNow;
        if (delta < TimeSpan.FromHours(1))
        {
            var m = Math.Max(1, (int)delta.TotalMinutes);
            return Strings.RelativeTimeMinutes(m);
        }
        if (delta < TimeSpan.FromDays(1))
        {
            var h = Math.Max(1, (int)delta.TotalHours);
            return Strings.RelativeTimeHours(h);
        }
        if (delta < TimeSpan.FromDays(30))
        {
            var d = Math.Max(1, (int)delta.TotalDays);
            return Strings.RelativeTimeDays(d);
        }
        return Strings.RelativeTimeLongAgo;
    }

    internal Action<ProcessStartInfo> LaunchFolder { get; set; } = info =>
    {
        using var process = Process.Start(info);
    };

    private void OpenFolderInExplorer(string path)
    {
        try
        {
            if (Directory.Exists(path))
                LaunchFolder(Services.FileManagerHelper.BuildOpenDirectoryStartInfo(path));
        }
        catch (Exception ex)
        {
            Serilog.Log.Logger.Debug(ex, "[VM] OpenFolderInExplorer failed: {Path}", path);
        }
    }

    private static void OpenUrl(string url)
    {
        try
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                Process.Start(new ProcessStartInfo { FileName = uri.AbsoluteUri, UseShellExecute = true });
            }
            else
            {
                Serilog.Log.Logger.Warning("[VM] OpenUrl blocked non-http(s) URL: {Url}", CanaryPolicy.RedactUrl(url));
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Logger.Debug(ex, "[VM] OpenUrl failed: {Url}", CanaryPolicy.RedactUrl(url));
        }
    }

    private void CopyToClipboard(string text)
    {
        try
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.MainWindow?.Clipboard?.SetTextAsync(text);
            }
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "[VM] CopyToClipboard failed (text length: {Len})", text?.Length ?? 0);
        }
    }

    private static string ParseStatsShort(string statsLine)
    {
        string? active = null, total = null, up = null, down = null;
        foreach (System.Text.RegularExpressions.Match m in CompiledPatterns.StatsPair().Matches(statsLine))
        {
            switch (m.Groups[1].Value)
            {
                case "active": active = m.Groups[2].Value; break;
                case "total":  total  = m.Groups[2].Value; break;
                case "up":     up     = m.Groups[2].Value; break;
                case "down":   down   = m.Groups[2].Value; break;
            }
        }

        var sb = new System.Text.StringBuilder();
        if (active != null) sb.Append($"{Strings.TgProxyStatsActive}: {active}");
        if (total != null) sb.Append($" | {Strings.TgProxyStatsTotal}: {total}");
        if (up != null) sb.Append($" | \u2191{up}");
        if (down != null) sb.Append($" \u2193{down}");
        return sb.ToString();
    }

    internal Action RequestDesktopShutdown { get; set; } = () =>
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
    };

    [RelayCommand]
    private void Quit()
    {
        if (TryPrepareQuit()) RequestDesktopShutdown();
    }

    internal bool IsShutdownPrepared => _disposed;

    internal bool TryPrepareQuit()
    {
        if (_disposed) return true;

        Action<bool>? finishProbes = null;
        var prepared = false;
        try
        {
            try
            {
                finishProbes = _backgroundProbes?.SuspendForQuit();
            }
            catch (InvalidOperationException ex)
            {
                _logger.Warning(ex, "[VM] Quit deferred while background probes stop");
                StatusText = ex.Message;
                return false;
            }

            if (!TryReleaseZapretForShutdown()) return false;
            try { _engine.StopOwnedSession(); }
            catch (InvalidOperationException)
            {
                ShowUnconfirmedStop();
                return false;
            }

            StopSubRefreshTimer();

#if PLATFORM_WINDOWS
            try { _tgProxy?.Stop(); }
            catch (Exception ex) { _logger.Debug(ex, "[VM] Quit: _tgProxy.Stop failed"); }
#endif

            SaveSettings();

            Dispose();
            prepared = true;
            return true;
        }
        finally
        {
            finishProbes?.Invoke(prepared);
        }
    }

    internal bool IsRestartReserved => _restartReserved;
    internal bool IsDisposed => _disposed;
    internal bool IsLoadingUI => _isLoadingUI;
    internal void SaveSettingsFromChild() => SaveSettings();
    internal string FormatRelativeTimeForChild(DateTime utcWhen) => FormatRelativeTime(utcWhen);
    internal void OpenFolderForChild(string path) => OpenFolderInExplorer(path);
    internal void OpenUrlForChild(string url) => OpenUrl(url);

    private volatile bool _restartReserved;

    private Action<bool> ReserveRestart()
    {
        if (_disposed || !IsZapretMagicButtonEnabled || !Zapret2Vm.IsZapretMagicButtonEnabled)
            throw new InvalidOperationException(Core.Localization.Strings.ZapretRestartPending);
        _restartReserved = true;
        Action<bool>? finishProbes = null;
        Action? restore = null;
        Action? restoreV2 = null;
        try
        {
            finishProbes = _backgroundProbes?.SuspendForRestart();
#if PLATFORM_WINDOWS
            restore = _zapret?.SuspendOwnedStrategy();
            restoreV2 = Zapret2Vm.SuspendOwnedStrategy();
#endif
            _engine.StopOwnedSession();
            OnPropertyChanged(nameof(IsZapretMagicButtonEnabled));
            Zapret2Vm.NotifyRestartReservedChanged();
        }
        catch
        {
            try
            {
                restore?.Invoke();
                restoreV2?.Invoke();
            }
            finally
            {
                _restartReserved = false;
                finishProbes?.Invoke(false);
                OnPropertyChanged(nameof(IsZapretMagicButtonEnabled));
                Zapret2Vm.NotifyRestartReservedChanged();
            }
            throw;
        }
        return committed =>
        {
            try
            {
                if (!committed)
                {
                    restore?.Invoke();
                    restoreV2?.Invoke();
                }
            }
            catch (Exception ex)
            {
                ZapretEnabled = IsZapretRunning();
                ZapretStatus = ex.Message;
#if PLATFORM_WINDOWS
                Zapret2Vm.RefreshAfterFailedRestore(ex.Message);
#endif
                throw;
            }
            finally
            {
                _restartReserved = false;
                finishProbes?.Invoke(committed);
                OnPropertyChanged(nameof(IsZapretMagicButtonEnabled));
                Zapret2Vm.NotifyRestartReservedChanged();
            }
        };
    }

    private bool TryReleaseZapretForShutdown()
    {
        if (_restartReserved || IsZapretDownloading || Zapret2Vm.IsZapretDownloading)
        {
            StatusText = ZapretStatus = Core.Localization.Strings.ZapretRestartPending;
            return false;
        }
#if PLATFORM_WINDOWS
        bool v1Released = false;
        if (_zapretProbeCts != null)
        {
            _zapretProbeCts.Cancel();
        }
        else if (_zapret == null || _zapret.TryDispose())
        {
            if (_zapret != null) _zapret.ImmediateExitDetected -= OnZapretImmediateExit;
            _zapret = null;
            v1Released = true;
        }

        bool v2Released = Zapret2Vm.TryReleaseForShutdown();
        if (v1Released && v2Released) return true;

        ZapretStatus = StatusText = Core.Localization.Strings.ZapretQuitPending;
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            Services.WindowForegroundHelper.BringToFront(desktop.MainWindow);
        return false;
#else
        return true;
#endif
    }

    public void Dispose()
    {
        if (_disposed) return;
        if (!TryReleaseZapretForShutdown())
            throw new InvalidOperationException(Core.Localization.Strings.ZapretQuitPending);
        RetryExitCheckCommand.Cancel();
        _engine.DisposeOwnedSession();
        _disposed = true;
        try { _disposeCts.Cancel(); }
        catch (Exception ex) { _logger.Debug(ex, "[VM] Dispose: _disposeCts cancel failed"); }
        _connectionReports?.Dispose();
        _backgroundProbes?.Dispose();
        StopWatchingAutoPickNetwork();

        try { CancelCategoryVerification(); }
        catch (Exception ex) { _logger.Debug(ex, "[VM] Dispose: category verification cancellation failed"); }

#if PLATFORM_WINDOWS
        try { _tgProxyLifetimeCts.Cancel(); }
        catch (Exception ex) { _logger.Debug(ex, "[VM] Dispose: TgProxy cancellation failed"); }
#endif

        try { UnwireOsThemeFollow(); }
        catch (Exception ex) { _logger.Debug(ex, "[VM] Dispose: UnwireOsThemeFollow failed"); }

        try
        {
            _runtimeStatusTimer?.Stop();
            _runtimeStatusTimer = null;
        }
        catch (Exception ex) { _logger.Debug(ex, "[VM] Dispose: _runtimeStatusTimer stop failed"); }

        try { StopSubRefreshTimer(); }
        catch (Exception ex) { _logger.Debug(ex, "[VM] Dispose: StopSubRefreshTimer failed"); }

        try
        {
            _engine.StatusChanged -= OnEngineStatus;
            _engine.SuperStrictStateChanged -= OnEngineSuperStrictStateChanged;
            _engine.Connected -= OnEngineConnected;
            _engine.ExitCheckUnverified -= OnExitCheckUnverified;
            _engine.AutomaticExitChanged -= OnAutomaticExitChanged;
            _engine.AutomaticExitRestored -= OnAutomaticExitRestored;
            _engine.AutomaticExitRejected -= OnAutomaticExitRejected;
            _engine.StillWantsAutomaticExit = _ => false;
            _engine.CanUseAutomaticExit = _ => false;
            _engine.RefreshAutomaticExitFeeds = null;
            _engine.AutoFailoverTriggered -= OnAutoFailoverMessage;
            _engine.TrueSplitEngagedChanged -= OnTrueSplitEngagedChanged;
            _engine.TrueSplitStateChanged -= OnTrueSplitStateChanged;
        }
        catch (Exception ex) { _logger.Debug(ex, "[VM] Dispose: engine StatusChanged unhook failed"); }

        try
        {
            FreeConfigsVm?.Dispose();
        }
        catch (Exception ex) { _logger.Debug(ex, "[VM] Dispose: FreeConfigsVm.Dispose failed"); }

        try
        {
            Zapret2Vm?.Dispose();
        }
        catch (Exception ex) { _logger.Debug(ex, "[VM] Dispose: Zapret2Vm.Dispose failed"); }

        try
        {
            var connectCts = _simpleConnectCts;
            _simpleConnectCts = null;
            connectCts?.Cancel();
        }
        catch (Exception ex) { _logger.Debug(ex, "[VM] Dispose: _simpleConnectCts cancel failed"); }

        try
        {
            var cts = _subRefreshCts;
            _subRefreshCts = null;
            if (cts != null)
            {
                cts.Cancel();
                cts.Dispose();
            }
        }
        catch (Exception ex) { _logger.Debug(ex, "[VM] Dispose: _subRefreshCts cleanup failed"); }

        try
        {
            _statsApi?.Dispose();
            _statsApi = null;
        }
        catch (Exception ex) { _logger.Debug(ex, "[VM] Dispose: _statsApi cleanup failed"); }

#if PLATFORM_WINDOWS
        try
        {
            TgProxyManager? manager;
            lock (_tgProxyStateGate)
            {
                manager = _tgProxy;
                _tgProxy = null;
            }
            if (manager != null)
            {
                manager.StatsUpdated -= OnTgProxyStats;
                manager.Dispose();
            }
        }
        catch (Exception ex) { _logger.Debug(ex, "[VM] Dispose: _tgProxy cleanup failed"); }
#endif

        try { StopZapretProbeElapsedTimer(); }
        catch (Exception ex) { _logger.Debug(ex, "[VM] Dispose: StopZapretProbeElapsedTimer failed"); }

        try
        {
            _zapretAvBlockToastCts?.Cancel();
            _zapretAvBlockToastCts?.Dispose();
            _zapretAvBlockToastCts = null;
            _rulesToastCts?.Cancel();
            _rulesToastCts?.Dispose();
            _rulesToastCts = null;
            _resetDisarmCts?.Cancel();
            _resetDisarmCts?.Dispose();
            _resetDisarmCts = null;
            _tgProxyToastToken++;
            CancelProblemScan();
            try { _serverTestCts?.Cancel(); } catch (ObjectDisposedException) { }
            try { _serverDeepCts?.Cancel(); } catch (ObjectDisposedException) { }
        }
        catch (Exception ex) { _logger.Debug(ex, "[VM] Dispose: toast CTS cleanup failed"); }

        try { _ownedLogger?.Dispose(); }
        catch { }
    }

    private void RefreshLocalization()
    {
        ThemeToggleText = IsDarkTheme ? Strings.ThemeLight : Strings.ThemeDark;
        ConnectButtonText = IsConnected ? Strings.StopVPN : Strings.StartVPN;
        if (TgProxyStatus is "Stopped" or "Остановлен") TgProxyStatus = Strings.Stopped;
        if (ZapretStatus is "Stopped" or "Остановлен") ZapretStatus = Strings.Stopped;
        if (SmpStopUnconfirmed)
            StatusText = Strings.TunnelStopUnconfirmed;
        else if (!IsConnected && !IsConnecting)
            StatusText = Strings.NotConnected;

        foreach (var choice in ConnectionIntentChoices) choice.RefreshLabel();
        ServerDraft?.NotifyLanguageChanged();
        OnPropertyChanged(string.Empty);

        foreach (var group in AppGroups.Concat(BypassAppGroups))
            group.NotifyDisplayNameChanged();
        foreach (var server in Servers)
            server.NotifyLocalizationChanged();
        foreach (var server in SubscriptionServers)
            server.NotifyLocalizationChanged();

        UpdateVm?.NotifyLangChanged();
        Zapret2Vm?.NotifyLocalizationChanged();
    }

    private static Window? GetMainWindow()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            return desktop.MainWindow;
        return null;
    }
}

public sealed class ConnectionIntentChoice(string english, string russian) : ObservableObject
{
    public string Label => Core.Localization.Strings.Ru ? russian : english;
    internal void RefreshLabel() => OnPropertyChanged(nameof(Label));
}

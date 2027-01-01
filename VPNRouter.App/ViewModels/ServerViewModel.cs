using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using VPNRouter.App.Localization;
using VPNRouter.App.ViewModels.Internals;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using CoreStrings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.App.ViewModels;

public partial class ServerViewModel : ViewModelBase
{
    private VlessServerEntry _originalEntry;
    internal VlessServerEntry SourceEntry => _originalEntry;
    internal string? SubscriptionId { get; init; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName), nameof(DisplayNameTip), nameof(SimpleDisplayName), nameof(CountryCode), nameof(CountryFlag),
        nameof(HasCountryFlag), nameof(CountryFlagTooltip), nameof(SimpleLocation))]
    private string _name = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Endpoint), nameof(DisplayName), nameof(DisplayNameTip), nameof(SimpleDisplayName), nameof(CountryCode),
        nameof(CountryFlag), nameof(HasCountryFlag), nameof(CountryFlagTooltip), nameof(SimpleLocation))]
    private string _server = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Endpoint), nameof(SimpleLocation))]
    private int _port = 443;

    public string Endpoint => Port > 0 ? $"{Server}:{Port}" : Server;
    [ObservableProperty] private string _uuid = string.Empty;
    [ObservableProperty] private string _flow = "xtls-rprx-vision";
    [ObservableProperty] private string _security = "reality";
    [ObservableProperty] private string _serverName = "yahoo.com";
    [ObservableProperty] private string _fingerprint = "firefox";
    [ObservableProperty] private string _publicKey = string.Empty;
    [ObservableProperty] private string _shortId = string.Empty;
    [ObservableProperty] private bool _isSelected;

    [ObservableProperty] private bool _isActive;

    [ObservableProperty] private bool _isOrphanFromSubscription;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HostSubtitle))]
    [NotifyPropertyChangedFor(nameof(ProtocolUseCase))]
    [NotifyPropertyChangedFor(nameof(ProtocolUseCaseTooltip))]
    private bool _hasUdpSibling;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PingDisplay), nameof(PingDescription))]
    [NotifyPropertyChangedFor(nameof(StatusDot))]
    [NotifyPropertyChangedFor(nameof(StatusDotBrush))]
    [NotifyPropertyChangedFor(nameof(HasTestResult))]
    [NotifyPropertyChangedFor(nameof(IsPingGood))]
    [NotifyPropertyChangedFor(nameof(IsPingSlow))]
    [NotifyPropertyChangedFor(nameof(IsPingBad))]
    [NotifyPropertyChangedFor(nameof(IsPingUnverified))]
    private ServerProbeStatus _testStatus = ServerProbeStatus.Unknown;

    // The ping pill of a server row: green when the probe passed, amber when slow or implausible, red when it failed.
    public bool IsPingGood => TestStatus == ServerProbeStatus.Ok && !IsPingUnverified;

    // A UDP port that stayed silent (Hysteria2, TUIC): the server may be fine, but no time was measured; the timeout is not a ping.
    public bool IsPingUnverified =>
        TestStatus is ServerProbeStatus.Ok or ServerProbeStatus.Slow &&
        string.Equals(TestError, TcpTlsProbe.UdpNoReplyNote, StringComparison.Ordinal);
    public bool IsPingSlow => TestStatus is ServerProbeStatus.Slow or ServerProbeStatus.Implausible || IsPingUnverified;
    public bool IsPingBad => TestStatus is ServerProbeStatus.TlsFailed or ServerProbeStatus.Unreachable or ServerProbeStatus.Timeout;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PingDisplay), nameof(PingDescription))]
    private int _pingMs;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPingUnverified))]
    [NotifyPropertyChangedFor(nameof(IsPingGood))]
    [NotifyPropertyChangedFor(nameof(IsPingSlow))]
    [NotifyPropertyChangedFor(nameof(PingDisplay), nameof(PingDescription))]
    private string? _testError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusDot))]
    [NotifyPropertyChangedFor(nameof(StatusDotBrush))]
    private bool _isTesting;

    public override string ToString()
    {
        var portStr = Port > 0 ? $":{Port}" : string.Empty;
        if (!string.IsNullOrEmpty(Name)) return $"{Name} ({Server}{portStr})";
        return $"{Server}{portStr}";
    }

    public bool HasTestResult => TestStatus != ServerProbeStatus.Unknown;

    public string PingDisplay => CoreStrings.ProbeLabel(TestStatus, PingMs, TestError);
    public string PingDescription => CoreStrings.ProbeExplanation(TestStatus, PingMs, TestError);

    public string StatusDot => IsTesting ? "…" : TestStatus switch
    {
        ServerProbeStatus.Ok                   => "●",
        ServerProbeStatus.Slow                 => "●",
        ServerProbeStatus.Unreachable          => "●",
        ServerProbeStatus.Timeout              => "●",
        ServerProbeStatus.TlsFailed            => "●",
        ServerProbeStatus.Implausible          => "●",
        ServerProbeStatus.SkippedNotApplicable => "○",
        _                                      => "○"
    };

    private static readonly IBrush FallbackMutedBrush =
        new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromRgb(0x94, 0xA0, 0xB2));

    public IBrush StatusDotBrush
    {
        get
        {
            var key = IsPingUnverified ? "TextMutedBrush" : TestStatus switch
            {
                ServerProbeStatus.Ok                   => "SuccessSolidBrush",
                ServerProbeStatus.Slow                 => "WarningSolidBrush",
                ServerProbeStatus.Implausible          => "WarningSolidBrush",
                ServerProbeStatus.TlsFailed            => "DangerSolidBrush",
                ServerProbeStatus.Unreachable          => "DangerSolidBrush",
                ServerProbeStatus.Timeout              => "DangerSolidBrush",
                ServerProbeStatus.SkippedNotApplicable => "TextMutedBrush",
                _                                      => "TextMutedBrush"
            };
            return LookupBrush(key) ?? FallbackMutedBrush;
        }
    }

    private static IBrush? LookupBrush(string key)
    {
        var app = Avalonia.Application.Current;
        if (app != null &&
            app.Resources.TryGetResource(key, app.ActualThemeVariant, out var res) &&
            res is IBrush brush)
        {
            return brush;
        }
        return null;
    }

    public void NotifyThemeChanged()
    {
        OnPropertyChanged(nameof(StatusDotBrush));
    }

    public void NotifyLocalizationChanged()
    {
        OnPropertyChanged(nameof(PingDisplay));
        OnPropertyChanged(nameof(PingDescription));
        OnPropertyChanged(nameof(DeepDisplay));
        OnPropertyChanged(nameof(ProtocolUseCase));
        OnPropertyChanged(nameof(ProtocolUseCaseTooltip));
        OnPropertyChanged(nameof(HealthVerdictText));
        OnPropertyChanged(nameof(HealthTooltip));
    }

    public void ApplyProbeResult(ServerProbeResult result)
    {
        IsTesting = false;
        TestStatus = result.Status;
        PingMs = result.LatencyMs;
        TestError = result.Error;
        RecomputeHealthVerdict();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HealthVerdictText))]
    [NotifyPropertyChangedFor(nameof(HealthTooltip))]
    [NotifyPropertyChangedFor(nameof(HasHealthVerdict))]
    private ServerHealthVerdict _healthVerdict = ServerHealthVerdict.Unknown;

    private ServerHealthPhases _deepPhases = new();

    public bool HasHealthVerdict => HealthVerdict != ServerHealthVerdict.Unknown;

    public string HealthVerdictText => CoreStrings.HealthVerdictLabel(HealthVerdict);

    public string HealthTooltip
    {
        get
        {
            var sb = new System.Text.StringBuilder(CoreStrings.HealthVerdictLabel(HealthVerdict));
            if (HealthVerdict == ServerHealthVerdict.ProtocolHandshakeBlockedLikely)
                sb.Append("\n\n").Append(CoreStrings.HealthRuBlockWarning);
            else if (HealthVerdict == ServerHealthVerdict.OnlyControlWorks)
                sb.Append("\n\n").Append(CoreStrings.HealthCanaryFailedWarning);
            if (IsProviderHighRisk)
                sb.Append("\n\n").Append(CoreStrings.HealthProviderHighRisk);
            var rec = _originalEntry != null ? ServerHealthStore.GetFreshRecord(_originalEntry) : null;
            if (rec != null)
                sb.Append('\n').Append(CoreStrings.HealthCheckedAgo(DateTimeOffset.UtcNow - rec.RecordedAt));
            if (!string.IsNullOrEmpty(DeepError)) sb.Append('\n').Append(DeepError);
            if (HasTestResult) sb.Append('\n').Append(PingDescription);
            return sb.ToString();
        }
    }

    private void RecomputeHealthVerdict()
    {
        // A UDP probe says nothing about whether the TCP port is open.
        var quick = ServerHealthPhaseMapper.FromQuickProbe(IsPingUnverified ||
            ProtocolKey.Trim() is "hysteria2" or "hy2" or "tuic" ? ServerProbeStatus.Unknown : TestStatus);
        HealthVerdict = ServerHealthClassifier
            .Classify(ServerHealthPhaseMapper.Merge(quick, _deepPhases))
            .Verdict;
        if (_originalEntry != null)
        {
            var entry = _originalEntry;
            var verdict = HealthVerdict;
            var key = ProviderKey.ForIp(entry.Server);
            ServerHealthStore.Record(entry, verdict, providerKey: key);
            if (key is null && !string.IsNullOrWhiteSpace(entry.Server) && verdict != ServerHealthVerdict.Unknown)
            {
                _ = Task.Run(async () =>
                {
                    var resolved = await ProviderKey.ResolveAsync(entry.Server).ConfigureAwait(false);
                    if (resolved == null) return;
                    var cur = ServerHealthStore.GetFreshRecord(entry);
                    if (cur != null)
                        ServerHealthStore.Record(entry, cur.Verdict, cur.RecordedAt, resolved);
                    else
                        ServerHealthStore.Record(entry, verdict, providerKey: resolved);
                });
            }
        }
        OnPropertyChanged(nameof(HealthTooltip));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HealthTooltip))]
    private bool _isProviderHighRisk;

    public static void RefreshProviderRiskFlags(System.Collections.Generic.IEnumerable<ServerViewModel> vms)
    {
        var list = vms as System.Collections.Generic.IReadOnlyList<ServerViewModel> ?? new System.Collections.Generic.List<ServerViewModel>(vms);
        if (list.Count == 0) return;

        var entries = new VlessServerEntry?[list.Count];
        for (int i = 0; i < list.Count; i++)
            entries[i] = list[i]._originalEntry;

        ServerHealthRecordDto?[] recs;
        try { recs = ServerHealthStore.GetFreshRecords(entries); }
        catch { recs = new ServerHealthRecordDto?[list.Count]; }

        RefreshProviderRiskFlagsCore(list, recs);
    }

    internal static void RefreshProviderRiskFlags(
        System.Collections.Generic.IReadOnlyList<ServerViewModel> list,
        ServerHealthRecordDto?[] recs)
    {
        if (list.Count == 0) return;
        RefreshProviderRiskFlagsCore(list, recs);
    }

    private static void RefreshProviderRiskFlagsCore(
        System.Collections.Generic.IReadOnlyList<ServerViewModel> list,
        ServerHealthRecordDto?[] recs)
    {
        System.Collections.Generic.List<(string, ServerHealthVerdict)>? grouped = null;
        for (int i = 0; i < list.Count; i++)
        {
            var rec = recs[i];
            if (!string.IsNullOrEmpty(rec?.ProviderKey))
                (grouped ??= new System.Collections.Generic.List<(string, ServerHealthVerdict)>()).Add((rec.ProviderKey!, rec.Verdict));
        }

        if (grouped is null)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i].IsProviderHighRisk) list[i].IsProviderHighRisk = false;
            return;
        }

        var highRisk = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var risk in ServerHealthClassifier.AnalyzeProviderRisk(grouped))
            if (risk.HighRisk) highRisk.Add(risk.Asn);

        for (int i = 0; i < list.Count; i++)
        {
            var key = recs[i]?.ProviderKey;
            list[i].IsProviderHighRisk = key != null && highRisk.Contains(key);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeepDisplay))]
    private bool _isDeepTesting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeepDisplay))]
    [NotifyPropertyChangedFor(nameof(HasDeepResult))]
    private bool _isDeepVerified;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeepDisplay))]
    [NotifyPropertyChangedFor(nameof(HasDeepResult))]
    private bool _isDeepFailed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeepDisplay))]
    private int _httpLatencyMs;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeepDisplay))]
    private int _bandwidthMbps;

    [ObservableProperty] private string? _deepError;

    public bool HasDeepResult => IsDeepVerified || IsDeepFailed;

    public string DeepDisplay
    {
        get
        {
            if (IsDeepTesting) return "⏳";
            if (IsDeepFailed) return "✗";
            if (IsDeepInconclusive) return "!";
            if (IsDeepVerified)
            {
                if (BandwidthMbps > 0) return $"✓ {BandwidthMbps}M";
                if (HttpLatencyMs > 0) return $"✓ {HttpLatencyMs} {CoreStrings.FcMsUnit}";
                return "✓";
            }
            return "—";
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeepDisplay))]
    private bool _isDeepInconclusive;

    public void ApplyDeepResult(DeepVerifyResult result)
    {
        IsDeepTesting = false;
        _deepPhases = ServerHealthPhaseMapper.FromDeepVerify(result);
        if (result.Ok)
        {
            IsDeepVerified = true;
            IsDeepFailed = false;
            IsDeepInconclusive = false;
            HttpLatencyMs = result.HttpLatencyMs;
            BandwidthMbps = result.BandwidthMbps.HasValue ? (int)Math.Round(result.BandwidthMbps.Value) : 0;
            DeepError = null;
        }
        else
        {
            IsDeepVerified = false;
            var condemning = _deepPhases.ProxiedHttpControl == PhaseOutcome.Fail;
            IsDeepFailed = condemning;
            IsDeepInconclusive = !condemning;
            DeepError = result.Error;
        }
        RecomputeHealthVerdict();
    }

    public ServerViewModel()
    {
        _originalEntry = new VlessServerEntry();
    }

    public ServerViewModel(VlessServerEntry entry)
        : this(entry, ReadFreshVerdictSafe(entry))
    {
    }

    internal ServerViewModel(VlessServerEntry entry, ServerHealthVerdict? persistedVerdict)
    {
        _originalEntry = entry;
        if (persistedVerdict.HasValue) _healthVerdict = persistedVerdict.Value;

        // Assign backing fields directly in constructor (no PropertyChanged listeners exist yet).
        _name = entry.Name;
        _server = entry.Server;
        _port = entry.Port;
        _uuid = entry.Uuid;
        _flow = entry.Flow;
        _security = entry.Security;

        var isReality = _security?.Equals("reality", StringComparison.OrdinalIgnoreCase) == true;

        if (isReality && entry.Reality != null)
        {
            _serverName = entry.Reality.ServerName ?? "yahoo.com";
            _fingerprint = entry.Reality.Fingerprint ?? "firefox";
            _publicKey = entry.Reality.PublicKey ?? "";
            _shortId = entry.Reality.ShortId ?? "";
        }
        else if (entry.Tls != null)
        {
            _serverName = entry.Tls.ServerName ?? entry.Server;
            _fingerprint = entry.Tls.Fingerprint ?? "";
        }
    }

    private static ServerHealthVerdict? ReadFreshVerdictSafe(VlessServerEntry entry)
    {
        try { return ServerHealthStore.GetFresh(entry); }
        catch { return null; }
    }

    public VlessServerEntry ToEntry() => WriteFields(_originalEntry ?? new VlessServerEntry());

    // A provisional save must not mutate a live row or turn display defaults into
    // explicit TLS settings. Include any separate, programmatically entered values.
    internal VlessServerEntry SnapshotEntry()
    {
        var source = _originalEntry;
        if (Name == source.Name && Server == source.Server && Port == source.Port &&
            Uuid == source.Uuid && Flow == source.Flow && Security == source.Security)
        {
            var reality = string.Equals(Security, "reality", StringComparison.OrdinalIgnoreCase);
            if (reality && source.Reality is { } config)
            {
                if (ServerName == (config.ServerName ?? "yahoo.com") && Fingerprint == (config.Fingerprint ?? "firefox") &&
                    PublicKey == (config.PublicKey ?? "") && ShortId == (config.ShortId ?? "")) return source;
            }
            else if (!string.Equals(Security, "tls", StringComparison.OrdinalIgnoreCase) ||
                     ServerName == (source.Tls?.ServerName ?? source.Server)) return source;
        }
        return WriteFields(SettingsCloner.CloneVlessServerEntry(source));
    }

    private VlessServerEntry WriteFields(VlessServerEntry entry)
    {

        entry.Name = Name;
        entry.Server = Server;
        entry.Port = Port;
        entry.Uuid = Uuid;
        entry.Flow = Flow;
        entry.Security = Security;

        if (Security?.Equals("reality", StringComparison.OrdinalIgnoreCase) == true)
        {
            entry.Reality ??= new VlessRealityConfig();
            entry.Reality.Enabled = true;
            entry.Reality.ServerName = ServerName;
            entry.Reality.Fingerprint = Fingerprint;
            entry.Reality.PublicKey = PublicKey;
            entry.Reality.ShortId = ShortId;
        }

        if (Security?.Equals("tls", StringComparison.OrdinalIgnoreCase) == true)
        {
            entry.Tls ??= new VlessTlsConfig();
            entry.Tls.Enabled = true;
            entry.Tls.ServerName = ServerName;
        }

        return entry;
    }

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Server : Name;
    public string? DisplayNameTip => string.IsNullOrWhiteSpace(DisplayName) ? null : DisplayName;

    private string? _cachedExplicitCountryName;
    private string _cachedExplicitCountryCode = string.Empty;
    private string? _cachedIpCountryServer;
    private string _cachedIpCountryCode = string.Empty;

    private string ExplicitCountryCode
    {
        get
        {
            var name = Name;
            if (!string.Equals(_cachedExplicitCountryName, name, StringComparison.Ordinal))
            {
                _cachedExplicitCountryName = name;
                _cachedExplicitCountryCode = ServerCountryFlags.Code(name);
            }
            return _cachedExplicitCountryCode;
        }
    }

    private string IpCountryCode
    {
        get
        {
            var server = Server;
            if (!string.Equals(_cachedIpCountryServer, server, StringComparison.Ordinal))
            {
                _cachedIpCountryServer = server;
                _cachedIpCountryCode = BundledServerIpCountry.Code(server);
            }
            return _cachedIpCountryCode;
        }
    }

    public string SimpleDisplayName => ServerCountryFlags.DisplayName(DisplayName);
    public string CountryCode => ExplicitCountryCode is { Length: > 0 } explicitCode
        ? explicitCode : IpCountryCode;
    public string CountryFlagTooltip => ExplicitCountryCode is { Length: > 0 } explicitCode
        ? explicitCode : CoreStrings.SmpServerCountryByIp(IpCountryCode);
    public string SimpleLocation => CountryCode is { Length: > 0 } country
        ? $"{ServerCountryFlags.CountryName(country)} · {Endpoint}" : Endpoint;
    public IImage? CountryFlag => ServerCountryFlags.Flag(CountryCode);
    public bool HasCountryFlag => CountryFlag != null;

    private string ProtocolKey => (_originalEntry?.Awg != null)
        ? "amneziawg"
        : (_originalEntry?.IsTurnRelay == true)
            ? "turnrelay"
            : (_originalEntry?.Protocol ?? "vless").ToLowerInvariant();

    public string HostSubtitle
    {
        get
        {
            var protocol = ProtocolKey;
            var parts = new System.Collections.Generic.List<string>();

            switch (protocol)
            {
                case "hysteria2":
                    parts.Add("hysteria2");
                    if (!string.IsNullOrWhiteSpace(_originalEntry?.ObfsType))
                        parts.Add(_originalEntry!.ObfsType.ToLowerInvariant());
                    break;

                case "tuic":
                    parts.Add("tuic");
                    if (!string.IsNullOrWhiteSpace(_originalEntry?.CongestionControl))
                        parts.Add(_originalEntry!.CongestionControl.ToLowerInvariant());
                    break;

                case "shadowsocks":
                case "ss":
                    parts.Add("ss");
                    if (!string.IsNullOrWhiteSpace(_originalEntry?.Method))
                        parts.Add(_originalEntry!.Method.ToLowerInvariant());
                    if (!string.IsNullOrWhiteSpace(_originalEntry?.Plugin))
                        parts.Add(_originalEntry!.Plugin.ToLowerInvariant());
                    break;

                case "naive":
                    parts.Add(HasUdpSibling ? "naive + hy2" : "naive");
                    break;

                case "vmess":
                    parts.Add("vmess");
                    if (!string.IsNullOrWhiteSpace(_originalEntry?.Transport?.Type))
                        parts.Add(_originalEntry!.Transport!.Type.ToLowerInvariant());
                    if (_originalEntry?.Tls?.Enabled == true)
                        parts.Add("tls");
                    break;

                case "turnrelay":
                    parts.Add("turnrelay");
                    if (!string.IsNullOrWhiteSpace(_originalEntry?.TurnRelay?.Mode))
                        parts.Add(_originalEntry!.TurnRelay!.Mode.ToLowerInvariant());
                    if (!string.IsNullOrWhiteSpace(_originalEntry?.TurnRelay?.TurnServer))
                        parts.Add(_originalEntry!.TurnRelay!.TurnServer);
                    break;

                case "trusttunnel":
                    parts.Add("TrustTunnel");
                    parts.Add(_originalEntry?.TrustTunnel?.Quic == true ? "HTTP/3" : "HTTP/2");
                    break;

                case "mieru":
                    parts.Add("Mieru");
                    if (_originalEntry?.Mieru?.Transport is { } mieruTransport)
                        parts.Add(mieruTransport.ToUpperInvariant());
                    break;

                case "amneziawg":
                case "awg":
                    parts.Add("amneziawg");
                    if (_originalEntry?.Awg != null && _originalEntry.Awg.Jc > 0)
                        parts.Add("obfs");
                    break;

                default:
                    var transport = _originalEntry?.Transport?.Type;
                    if (!string.IsNullOrWhiteSpace(transport))
                        parts.Add(transport!.ToLowerInvariant());
                    if (!string.IsNullOrWhiteSpace(Security) &&
                        !Security.Equals("none", System.StringComparison.OrdinalIgnoreCase))
                        parts.Add(Security.ToLowerInvariant());
                    break;
            }

            return string.Join(" + ", parts);
        }
    }

    /// <summary>What the server is good for; the lists show it as the coloured icon in front of the name.</summary>
    public ProtocolGroup ProtocolGroup => ProtocolGroups.Of(_originalEntry);

    public bool HasTurnRelayHop { get; private set; }
    public bool IsChainUpstreamMissing { get; private set; }
    public bool IsTurnRelayCoreMissing { get; private set; }
    public string TurnRelayBadgeText => HasTurnRelayHop ? CoreStrings.SmpTurnRelayBadge : string.Empty;
    public string TurnRelayTooltip => HasTurnRelayHop ? CoreStrings.SmpTurnRelayTooltip : string.Empty;
    public string UnavailableReasonText => IsChainUpstreamMissing
        ? CoreStrings.SmpTurnRelayMissingHop
        : IsTurnRelayCoreMissing
            ? CoreStrings.SmpTurnRelayCoreRequired
            : CoreStrings.SmpServerUnsupported;

    // A TurnRelay row is a chain upstream and must never be selected as the exit.
    public bool CanSelectInSimpleMode => ConfigGenerator.IsServerRuntimeAvailable(_originalEntry) &&
        _originalEntry?.IsTurnRelay != true &&
        (_originalEntry?.Dnstt == null || SingBoxFeatures.DnsttAvailable) &&
        !IsChainUpstreamMissing &&
        !IsTurnRelayCoreMissing;

    public string ProtocolUseCase => ProtocolGroup switch
    {
        ProtocolGroup.GamesVoice => Strings.ProtocolUseGamesVoice,
        ProtocolGroup.WebOnly => HasUdpSibling ? Strings.ProtocolUseWebUdpPair : Strings.ProtocolUseWebOnly,
        ProtocolGroup.LowPing => Strings.ProtocolUseLowLatency,
        ProtocolGroup.Emergency => Strings.ProtocolUseEmergency,
        ProtocolGroup.Fallback => Strings.ProtocolUseFallback,
        ProtocolGroup.StealthWeb => Strings.ProtocolUseStealthWeb,
        ProtocolGroup.WebFallback => Strings.ProtocolUseWebFallback,
        _ => Strings.ProtocolUseDaily,
    };

    public string ProtocolUseCaseTooltip => ProtocolGroup switch
    {
        ProtocolGroup.GamesVoice => Strings.ProtocolUseGamesVoiceTip,
        ProtocolGroup.WebOnly => HasUdpSibling ? Strings.ProtocolUseWebUdpPairTip : Strings.ProtocolUseWebOnlyTip,
        ProtocolGroup.LowPing => Strings.ProtocolUseLowLatencyTip,
        ProtocolGroup.Emergency => Strings.ProtocolUseEmergencyTip,
        ProtocolGroup.Fallback => Strings.ProtocolUseFallbackTip,
        ProtocolGroup.StealthWeb => Strings.ProtocolUseStealthWebTip,
        ProtocolGroup.WebFallback => Strings.ProtocolUseWebFallbackTip,
        _ => Strings.ProtocolUseDailyTip,
    };

    public static void RefreshUdpSiblingFlags(System.Collections.Generic.IEnumerable<ServerViewModel> vms)
    {
        var rows = vms as IReadOnlyList<ServerViewModel> ?? vms.ToList();
        var naive = rows.Where(static row => NaivePairing.IsNaive(row.SourceEntry)).ToArray();
        if (naive.Length == 0) return;

        var index = new NaivePairing.UnprobedUdpIndex(rows.Select(static row => row.SourceEntry));
        foreach (var row in naive)
            row.HasUdpSibling = index.HasSibling(row.SourceEntry);
    }

    public static void RefreshChainFlags(System.Collections.Generic.IEnumerable<ServerViewModel> vms)
    {
        var list = new System.Collections.Generic.List<ServerViewModel>(vms);
        foreach (var group in list.GroupBy(v => v.SubscriptionId ?? string.Empty, StringComparer.Ordinal))
        {
            var members = group.ToList();
            var byOutboundId = new System.Collections.Generic.Dictionary<string, (ServerViewModel? First, int Count)>(StringComparer.Ordinal);
            foreach (var m in members)
            {
                var id = m._originalEntry?.OutboundId;
                if (string.IsNullOrEmpty(id)) continue;
                if (byOutboundId.TryGetValue(id, out var existing))
                    byOutboundId[id] = (existing.First, existing.Count + 1);
                else
                    byOutboundId[id] = (m, 1);
            }

            foreach (var v in members)
            {
                var detour = v._originalEntry?.DetourVia;
                bool hasTurnRelay = false;
                bool missingUpstream = false;
                bool missingCore = false;

                if (!string.IsNullOrWhiteSpace(detour))
                {
                    ServerViewModel? uniqueMatch = null;
                    if (byOutboundId.TryGetValue(detour, out var bucket))
                    {
                        var effectiveCount = bucket.Count;
                        var selfMatches = v._originalEntry != null &&
                            string.Equals(v._originalEntry.OutboundId, detour, StringComparison.Ordinal);
                        if (selfMatches) effectiveCount--;

                        if (effectiveCount == 1)
                        {
                            if (!ReferenceEquals(bucket.First, v))
                            {
                                uniqueMatch = bucket.First;
                            }
                            else
                            {
                                foreach (var other in members)
                                {
                                    if (!ReferenceEquals(other, v) &&
                                        other._originalEntry != null &&
                                        string.Equals(other._originalEntry.OutboundId, detour, StringComparison.Ordinal))
                                    {
                                        uniqueMatch = other;
                                        break;
                                    }
                                }
                            }
                        }
                    }

                    if (uniqueMatch != null)
                    {
                        var hop = uniqueMatch._originalEntry!;
                        if (hop.IsTurnRelay)
                        {
                            hasTurnRelay = true;
                            missingCore = !SingBoxFeatures.TurnRelayAvailable;
                        }
                    }
                    else
                    {
                        missingUpstream = true;
                    }
                }

                if (v.HasTurnRelayHop != hasTurnRelay ||
                    v.IsChainUpstreamMissing != missingUpstream ||
                    v.IsTurnRelayCoreMissing != missingCore)
                {
                    v.HasTurnRelayHop = hasTurnRelay;
                    v.IsChainUpstreamMissing = missingUpstream;
                    v.IsTurnRelayCoreMissing = missingCore;
                    v.OnPropertyChanged(nameof(HasTurnRelayHop));
                    v.OnPropertyChanged(nameof(IsChainUpstreamMissing));
                    v.OnPropertyChanged(nameof(IsTurnRelayCoreMissing));
                    v.OnPropertyChanged(nameof(TurnRelayBadgeText));
                    v.OnPropertyChanged(nameof(TurnRelayTooltip));
                    v.OnPropertyChanged(nameof(UnavailableReasonText));
                    v.OnPropertyChanged(nameof(CanSelectInSimpleMode));
                }
            }
        }
    }
}

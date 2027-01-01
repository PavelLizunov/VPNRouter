using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using VPNRouter.App.Localization;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Platform;
using VPNRouter.Core.Services;

namespace VPNRouter.App.ViewModels;

public partial class MainWindowViewModel
{
    private Func<string>? _optionError;
    public string NetworkOptionError => _optionError?.Invoke() ?? "";
    public string L_NetworkPending => Strings.NetworkPending;
    public string L_NetworkHealth => Strings.NetworkHealth;
    public string L_NetworkDns => Strings.NetworkDns;
    public string L_SourceIntent => Strings.SourceIntent;
    public string L_SourceIntentHelp => Strings.SourceIntentHelp;
    public string DnsPreferenceSummary => Strings.DnsPreferenceSummary(
        StrictDns || SuperStrictMode || IsFullTunnel, IsDnsLeakLockdownAvailable, IsDnsLeakLockdownEnabled);
    public string DnsLockdownHelp => IsDnsLeakLockdownAvailable
        ? Strings.TipDnsLeakLockdown : Strings.DnsLeakLockdownUnavailableNote;

    [RelayCommand]
    private void ClearNetworkOptionError() => ShowOptionError(null);

    private void ShowOptionError(Func<string>? message)
    {
        _optionError = message;
        OnPropertyChanged(nameof(NetworkOptionError));
    }

    private void RestoreControl(Action change, string? property = null)
    {
        var loading = _isLoadingUI;
        _isLoadingUI = true;
        try { change(); }
        finally { _isLoadingUI = loading; }

        // Two-way bindings suppress changes sent back by the active setter.
        // Re-read the current value after it returns, even if it changed again.
        if (property != null)
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (!_disposed) OnPropertyChanged(property);
            });
    }

    // Saving a checkbox must not also commit an unfinished editor on another page.
    // Keep the live settings object and its cache references until the write succeeds.
    private bool TryWriteOption(Action<AppSettings> update, Func<bool> current)
    {
        if (_isLoadingUI || _disposed || SafeMode.Enabled || _publishingPublicSelection) return false;
        var original = _settings;
        try
        {
            var before = SettingsLoader.GetSubmittedRevision(original);
            var candidate = SettingsLoader.Copy(original);
            update(candidate);
            BackupConfigFile();
            if (!_settingsStore.TrySave(candidate, AppPaths.ConfigYamlPath, write =>
                {
                    if (_disposed || _isLoadingUI || SafeMode.Enabled || _publishingPublicSelection ||
                        !ReferenceEquals(_settings, original) ||
                        !current() || before != SettingsLoader.GetSubmittedRevision(original)) return false;
                    write();
                    return true;
                })) return false;
            update(original);
            RefreshBackgroundProbeConfigSnapshot();
            return true;
        }
        catch (Exception ex)
        {
            _logger.Warning("[VM] Failed to save a preference ({ErrorType})", ex.GetType().Name);
            return false;
        }
    }

    private void SaveSwitch(bool value, Func<AppConfig, bool> saved, Action<AppConfig, bool> set,
        Func<bool> read, Action<bool> restore, bool affectsTunnel = true)
    {
        if (_isLoadingUI || _disposed || saved(_settings.App) == value) return;
        if (TryWriteOption(settings => set(settings.App, value), () => read() == value))
        {
            ShowOptionError(null);
            if (affectsTunnel) MarkRoutingSettingsChanged();
            return;
        }
        if (_disposed || read() != value) return;
        RestoreControl(() => restore(saved(_settings.App)));
        ShowOptionError(SafeMode.Enabled ? () => Strings.NetworkSaveSkipped : () => Strings.NetworkSaveFailed);
    }

    partial void OnStrictModeChanged(bool value) => SaveSwitch(value, a => a.StrictMode,
        (a, v) => a.StrictMode = v, () => StrictMode, v => StrictMode = v);
    partial void OnStrictDnsChanged(bool value) => SaveSwitch(value, a => a.StrictDns,
        (a, v) => a.StrictDns = v, () => StrictDns, v => StrictDns = v);
    partial void OnIsDnsLeakLockdownEnabledChanged(bool value) => SaveSwitch(value, a => a.DnsLeakLockdown,
        (a, v) => a.DnsLeakLockdown = v, () => IsDnsLeakLockdownEnabled, v => IsDnsLeakLockdownEnabled = v);
    partial void OnForceIpv4OnlyChanged(bool value) => SaveSwitch(value, a => a.ForceIpv4Only,
        (a, v) => a.ForceIpv4Only = v, () => ForceIpv4Only, v => ForceIpv4Only = v);
    partial void OnFlushDnsOnStartChanged(bool value) => SaveSwitch(value, a => a.FlushDnsOnStart,
        (a, v) => a.FlushDnsOnStart = v, () => FlushDnsOnStart, v => FlushDnsOnStart = v, affectsTunnel: false);
    partial void OnBlockAdsChanged(bool value) => SaveSwitch(value, a => a.BlockAds,
        (a, v) => a.BlockAds = v, () => BlockAds, v => BlockAds = v);
    partial void OnBypassRussianTrafficChanged(bool value) => SaveSwitch(value, a => a.BypassRussianTraffic,
        (a, v) => a.BypassRussianTraffic = v, () => BypassRussianTraffic, v => BypassRussianTraffic = v);

    private string? _mtuDraft;
    private Func<string>? _mtuIssue;
    public string MtuDraft
    {
        get => _mtuDraft ?? TunMtu.ToString(CultureInfo.InvariantCulture);
        set
        {
            if (value == MtuDraft) return;
            _mtuDraft = value ?? "";
            MtuAutoTuneStatus = string.Empty;
            SetMtuIssue(null);
            OnPropertyChanged();
        }
    }
    public string MtuIssue => _mtuIssue?.Invoke() ?? "";
    public string MtuInputHint => Strings.NetworkMtuNotSaved;

    private void SetMtuIssue(Func<string>? message)
    {
        _mtuIssue = message;
        OnPropertyChanged(nameof(MtuIssue));
    }

    internal void DiscardMtuDraft()
    {
        _mtuDraft = null;
        SetMtuIssue(null);
        OnPropertyChanged(nameof(MtuDraft));
    }

    internal bool CommitMtuDraft()
    {
        if (_mtuDraft == null) return true;
        var input = _mtuDraft;
        int minimum = _settings.Tun.Ipv6Enabled ? TunSettings.MinimumIpv6Mtu : TunSettings.MinimumMtu;
        if (!int.TryParse(input.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var mtu) ||
            mtu < minimum || mtu > TunSettings.MaximumMtu)
        {
            SetMtuIssue(() => Strings.NetworkMtuRejected);
            return false;
        }
        if (_settings.Tun.Mtu != mtu)
        {
            if (!TryWriteOption(s => s.Tun.Mtu = mtu, () => _mtuDraft == input))
            {
                if (_mtuDraft == input)
                    SetMtuIssue(SafeMode.Enabled ? () => Strings.NetworkSaveSkipped : () => Strings.NetworkMtuReverted);
                return false;
            }
            MarkRoutingSettingsChanged();
        }
        RestoreControl(() => TunMtu = mtu);
        DiscardMtuDraft();
        return true;
    }

    private Func<string>? _loginIssue;
    private bool _loginStateUnknown;
    public string LoginIssue => _loginIssue?.Invoke() ?? "";
    internal Func<bool> ReadLoginRegistration { get; set; } = AutostartHelper.IsEnabled;
    internal Action<bool> SetLoginRegistration { get; set; } = enabled =>
    {
        if (enabled) AutostartHelper.Enable(Environment.ProcessPath!);
        else AutostartHelper.Disable();
    };

    private bool? QueryLoginRegistration()
    {
        try
        {
            var actual = ReadLoginRegistration();
            _loginStateUnknown = false;
            return actual;
        }
        catch (Exception ex)
        {
            _loginStateUnknown = true;
            _logger.Warning("[VM] Failed to read login registration ({ErrorType})", ex.GetType().Name);
            return null;
        }
    }

    private void SetLoginIssue(Func<string>? issue)
    {
        _loginIssue = issue;
        OnPropertyChanged(nameof(LoginIssue));
        OnPropertyChanged(nameof(L_SmpAutostartCardStatus));
    }

    partial void OnAutostartUiChanged(bool value)
    {
        OnPropertyChanged(nameof(L_SmpAutostartCardStatus));
        if (_isLoadingUI || _disposed) return;
        if (SafeMode.Enabled)
        {
            RestoreControl(() => AutostartUi = !value);
            SetLoginIssue(() => Strings.NetworkSaveSkipped);
            return;
        }
        try { SetLoginRegistration(value); }
        catch (Exception ex)
        {
            _logger.Warning("[VM] Failed to change login registration ({ErrorType})", ex.GetType().Name);
        }

        // Some platforms silently ignore a rejected registration or removal.
        // The system is authoritative on the next launch, even if saving YAML fails.
        var actual = QueryLoginRegistration();
        if (actual != value)
        {
            RestoreControl(() => AutostartUi = actual ?? !value);
            SetLoginIssue(actual == null ? () => Strings.LoginOSUnknown : () => Strings.LoginOSFailed);
            return;
        }
        var saved = TryWriteOption(s => s.App.AutostartUi = value, () => AutostartUi == value);
        SetLoginIssue(saved ? null : () => Strings.LoginPrefFailed);
    }
}

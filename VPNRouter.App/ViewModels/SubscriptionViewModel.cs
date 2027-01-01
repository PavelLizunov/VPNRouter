using System;
using CommunityToolkit.Mvvm.ComponentModel;
using VPNRouter.Core.Models;

namespace VPNRouter.App.ViewModels;

public partial class SubscriptionViewModel : ObservableObject
{
    private readonly SubscriptionEntry _entry;
    private readonly Action<SubscriptionViewModel>? _enabledChanged;

    public string Id => _entry.Id;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName), nameof(ShowSourceHost))]
    private string _name;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SourceHost))]
    [NotifyPropertyChangedFor(nameof(CanRefresh))]
    [NotifyPropertyChangedFor(nameof(DisplayName), nameof(ShowSourceHost))]
    private string _url;
    // The full address can contain credentials. It belongs in the explicit editor only.
    public string SourceHost => Uri.TryCreate(Url, UriKind.Absolute, out var address) &&
        address.Scheme is "http" or "https" ? address.Host : string.Empty;
    public string DisplayName => !string.IsNullOrWhiteSpace(Name) && Name != Url &&
        !Name.Contains("://", StringComparison.Ordinal) ? Name :
        SourceHost is { Length: > 0 } host ? host : VPNRouter.Core.Localization.Strings.SmpKindSubscription;
    public bool ShowSourceHost => SourceHost.Length != 0 &&
        !string.Equals(DisplayName.Trim(), SourceHost, StringComparison.OrdinalIgnoreCase);
    public bool CanRefresh => Enabled && !string.IsNullOrWhiteSpace(Url);
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRefresh))]
    private bool _enabled;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LastRefreshedDisplay))]
    [NotifyPropertyChangedFor(nameof(HasLastRefreshed))]
    [NotifyPropertyChangedFor(nameof(UserInfoDisplay))]
    [NotifyPropertyChangedFor(nameof(HasUserInfo))]
    private DateTimeOffset? _lastRefreshedAt;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ServerCountText))]
    private int _lastServerCount;

    public int SelectableServerCount => _entry.Servers?.Count(s => !s.IsTurnRelay) ?? 0;

    public string ServerCountText => VPNRouter.Core.Localization.Strings.SmpKindServers(
        _entry.Servers is { Count: > 0 } ? SelectableServerCount : LastServerCount);
    [ObservableProperty] private bool _isRefreshing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusBadge))]
    private bool _lastRefreshFailed;

    public int CachedServerCount => _entry.Servers?.Count(row => !row.IsRetiredDnsTunnel()) ?? 0;

    public string StatusBadge =>
        !LastRefreshFailed ? string.Empty
        : CachedServerCount > 0 ? VPNRouter.Core.Localization.Strings.SubRefreshFailedCached
        : VPNRouter.Core.Localization.Strings.SubRefreshFailedEmpty;

    public string LastRefreshedDisplay
    {
        get
        {
            if (LastRefreshedAt == null || LastRefreshedAt.Value.Year < 2000)
                return "—";
            return LastRefreshedAt.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        }
    }

    public bool HasLastRefreshed => LastRefreshedAt is { } at && at.Year >= 2000;

    public string UserInfoDisplay
    {
        get
        {
            var ui = VPNRouter.Core.Services.SubscriptionUserInfo.Parse(_entry.UserInfo);
            return ui?.FormatSummary(DateTimeOffset.UtcNow) ?? string.Empty;
        }
    }

    public bool HasUserInfo => UserInfoDisplay.Length > 0;

    public SubscriptionViewModel(SubscriptionEntry entry, Action<SubscriptionViewModel>? enabledChanged = null)
    {
        _entry = entry;
        _enabledChanged = enabledChanged;
        _name = entry.Name;
        _url = entry.Url;
        _enabled = entry.Enabled;
        _lastRefreshedAt = entry.LastRefreshedAt;
        _lastServerCount = entry.LastServerCount;
    }

    partial void OnEnabledChanged(bool value)
    {
        _entry.Enabled = value;
        _enabledChanged?.Invoke(this);
    }

    public SubscriptionEntry ToEntry()
    {
        _entry.Name = Name;
        _entry.Url = Url;
        _entry.Enabled = Enabled;
        _entry.LastRefreshedAt = LastRefreshedAt;
        _entry.LastServerCount = LastServerCount;
        return _entry;
    }

    public SubscriptionEntry UnderlyingEntry => _entry;

    public override string ToString()
    {
        var enabledTag = Enabled ? string.Empty : " (off)";
        var countTag = LastServerCount > 0 ? $" — {LastServerCount} servers" : string.Empty;
        return $"{Name}{enabledTag}{countTag}";
    }
}

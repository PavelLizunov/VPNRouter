using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using VPNRouter.Core.Services;

namespace VPNRouter.App.ViewModels;

public partial class MainWindowViewModel
{
    [ObservableProperty] private string _newSubName = string.Empty;
    [ObservableProperty] private string _newSubUrl = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SimpleConfigModeSummary))]
    [NotifyPropertyChangedFor(nameof(IsFullTunnel))]
    [NotifyPropertyChangedFor(nameof(IsTrueSplitStatusVisible))]
    [NotifyPropertyChangedFor(nameof(IsTrueSplitRetryVisible))]
    [NotifyPropertyChangedFor(nameof(DnsPreferenceSummary))]
    private bool _isSplitTunnel = true;

    public bool IsFullTunnel
    {
        get => !IsSplitTunnel;
        set
        {
            if (IsSplitTunnel != !value)
                IsSplitTunnel = !value;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRoutingAppsModeInclude))]
    [NotifyPropertyChangedFor(nameof(IsRoutingAppsModeExclude))]
    [NotifyPropertyChangedFor(nameof(L_CurrentAppsModeHint))]
    [NotifyPropertyChangedFor(nameof(SplitDirectionHint))]
    [NotifyPropertyChangedFor(nameof(IsTrueSplitStatusVisible))]
    [NotifyPropertyChangedFor(nameof(IsTrueSplitRetryVisible))]
    private string _routingAppsMode = "include";
    public string SplitDirectionHint => Core.Localization.Strings.SplitDirection(IsRoutingAppsModeExclude);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAppsListEditorInclude))]
    [NotifyPropertyChangedFor(nameof(IsAppsListEditorExclude))]
    [NotifyPropertyChangedFor(nameof(ActiveAppGroups))]
    [NotifyPropertyChangedFor(nameof(SelectedActiveAppGroup))]
    private string _appsListEditorMode = "include";

    public bool IsAppsListEditorInclude
    {
        get => string.Equals(AppsListEditorMode, "include", StringComparison.OrdinalIgnoreCase);
        set { if (value) AppsListEditorMode = "include"; }
    }

    public bool IsAppsListEditorExclude
    {
        get => string.Equals(AppsListEditorMode, "exclude", StringComparison.OrdinalIgnoreCase);
        set { if (value) AppsListEditorMode = "exclude"; }
    }

    public ObservableCollection<AppGroupViewModel> ActiveAppGroups =>
        IsAppsListEditorExclude ? BypassAppGroups : AppGroups;

    public AppGroupViewModel? SelectedActiveAppGroup
    {
        get => IsAppsListEditorExclude ? SelectedBypassAppGroup : SelectedAppGroup;
        set
        {
            if (IsAppsListEditorExclude)
                SelectedBypassAppGroup = value;
            else
                SelectedAppGroup = value;
            OnPropertyChanged();
        }
    }

    partial void OnAppsListEditorModeChanged(string value)
    {
        if (value != "include" && value != "exclude")
        {
            AppsListEditorMode = "include";
            return;
        }
        OnPropertyChanged(nameof(ActiveAppGroups));
        OnPropertyChanged(nameof(SelectedActiveAppGroup));
    }

    public bool IsRoutingAppsModeInclude
    {
        get => string.Equals(RoutingAppsMode, "include", StringComparison.OrdinalIgnoreCase);
        set { if (value) RoutingAppsMode = "include"; }
    }

    public bool IsRoutingAppsModeExclude
    {
        get => string.Equals(RoutingAppsMode, "exclude", StringComparison.OrdinalIgnoreCase);
        set { if (value) RoutingAppsMode = "exclude"; }
    }

    partial void OnRoutingAppsModeChanged(string value)
    {
        if (_isLoadingUI) return;
        var canon = (value ?? "include").Trim().ToLowerInvariant();
        if (canon != "include" && canon != "exclude") canon = "include";
        _settings.App.RoutingAppsMode = canon;
        AppsListEditorMode = canon;

        RefreshAppCheckboxes();

        try { SaveSettings(); }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[VM] SaveSettings on apps mode change failed");
        }
        MarkRoutingSettingsChanged();
    }

    private List<string>? _pendingInclude;
    private HashSet<string>? _addedDuringRecovery;

    private List<string>? PendingInclude =>
        !_settings.App.RoutingAppsIncludeInitialized && _settings.App.RoutingAppsInclude is not { Count: > 0 }
            ? _pendingInclude : null;

    private List<string> IncludeEditorList => PendingInclude ?? (_settings.App.RoutingAppsInclude ??= []);

    internal bool IsAppCheckedInCurrentMode(string processName) =>
        string.Equals(_settings.App.RoutingAppsMode, "exclude", StringComparison.OrdinalIgnoreCase)
            ? IsAppCheckedInExcludeList(processName)
            : IsAppCheckedInIncludeList(processName);

    internal void SetAppCheckedInCurrentMode(string processName, bool isChecked)
    {
        if (string.Equals(_settings.App.RoutingAppsMode, "exclude", StringComparison.OrdinalIgnoreCase))
            SetAppCheckedInExcludeList(processName, isChecked);
        else
            SetAppCheckedInIncludeList(processName, isChecked);
    }

    internal bool IsAppCheckedInIncludeList(string processName) =>
        IsAppCheckedInList(IncludeEditorList, processName);

    internal bool IsAppCheckedInExcludeList(string processName) =>
        IsAppCheckedInList(_settings.App.RoutingAppsExclude, processName);

    internal void SetAppCheckedInIncludeList(string processName, bool isChecked) =>
        SetAppCheckedInList(IncludeEditorList, processName, isChecked, isIncludeList: true);

    internal void SetAppCheckedInExcludeList(string processName, bool isChecked) =>
        SetAppCheckedInList(_settings.App.RoutingAppsExclude ??= new List<string>(), processName, isChecked, isIncludeList: false);

    private static bool IsAppCheckedInList(List<string>? list, string processName)
    {
        if (string.IsNullOrEmpty(processName) || list == null) return false;
        return list.Any(p => string.Equals(p, processName, StringComparison.OrdinalIgnoreCase));
    }

    private void SetAppCheckedInList(List<string> list, string processName, bool isChecked, bool isIncludeList)
    {
        if (string.IsNullOrEmpty(processName)) return;
        if (isIncludeList && list != _pendingInclude) _settings.App.RoutingAppsIncludeInitialized = true;
        var existing = list.FirstOrDefault(p =>
            string.Equals(p, processName, StringComparison.OrdinalIgnoreCase));

        if (isChecked)
        {
            if (existing != null) return;
            list.Add(processName);
        }
        else
        {
            if (existing == null) return;
            list.RemoveAll(name => string.Equals(name, processName, StringComparison.OrdinalIgnoreCase));
        }

        if (isIncludeList)
        {
            UpdateUnavailableProfileExclusion(processName, isChecked);
            if (isChecked && !_profileCatalogComplete)
                (_addedDuringRecovery ??= new(StringComparer.OrdinalIgnoreCase)).Add(processName);
            else if (!isChecked)
                _addedDuringRecovery?.Remove(processName);
        }

        if (_isLoadingUI || IsBatchUpdating) return;

        try { SaveSettings(); }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[VM] SaveSettings on per-app list toggle failed");
        }
        var editsActiveList = isIncludeList == !string.Equals(
            _settings.App.RoutingAppsMode, "exclude", StringComparison.OrdinalIgnoreCase);
        if (editsActiveList) MarkRoutingSettingsChanged();
    }

    private void UpdateUnavailableProfileExclusion(string processName, bool include, bool newBypassMember = false)
    {
        // A complete editor rebuilds all profile exclusions on save. Without
        // it, keep the disconnect guard in sync for just the edited process.
        if (_profileCatalogComplete && HasDefaultAppGroups) return;
        // Removing an inactive include must not turn off protection in bypass mode.
        // A new bypass-only row must not extend an existing VPN category either.
        if (!include && !newBypassMember && PendingInclude == null &&
            string.Equals(_settings.App.RoutingAppsMode, "exclude", StringComparison.OrdinalIgnoreCase)) return;
        var name = VpnEngine.StripExeSuffix(processName);
        bool Matches(string other) => !string.IsNullOrWhiteSpace(other) &&
            VpnEngine.StripExeSuffix(other).Equals(name, StringComparison.OrdinalIgnoreCase);
        var excluded = _settings.ExcludedApps ??= [];
        excluded.RemoveAll(Matches);
        if (!include && !IncludeEditorList.Exists(Matches))
            excluded.Add(processName);
    }

    private int _batchUpdateDepth;
    public bool IsBatchUpdating => _batchUpdateDepth > 0;

    public IDisposable BeginBatchUpdate()
    {
        System.Threading.Interlocked.Increment(ref _batchUpdateDepth);
        return new BatchUpdateScope(this);
    }

    private sealed class BatchUpdateScope : IDisposable
    {
        private MainWindowViewModel? _vm;
        public BatchUpdateScope(MainWindowViewModel vm) => _vm = vm;
        public void Dispose()
        {
            var vm = System.Threading.Interlocked.Exchange(ref _vm, null);
            if (vm == null) return;
            if (System.Threading.Interlocked.Decrement(ref vm._batchUpdateDepth) == 0)
            {
                if (!vm._isLoadingUI)
                {
                    try { vm.SaveSettings(); }
                    catch (Exception ex) { vm._logger.Warning(ex, "[VM] SaveSettings after batch update failed"); }
                    vm.MarkRoutingSettingsChanged();
                }
            }
        }
    }

    private void RefreshAppCheckboxes()
    {
        foreach (var group in AppGroups.Concat(BypassAppGroups))
        {
            foreach (var app in group.Apps)
                app.RaiseIsCheckedChanged();
        }
    }
}

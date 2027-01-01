using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.App.Localization;
using SharedStrings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.App.ViewModels;

public partial class MainWindowViewModel
{
    [ObservableProperty] private ServerViewModel? _detailServer;
    [ObservableProperty] private ManualServerDraft? _serverDraft;
    [ObservableProperty] private CustomConfigViewModel? _detailCustomConfig;

    partial void OnDetailServerChanged(ServerViewModel? value) =>
        ServerDraft = value == null ? null : new ManualServerDraft(value);

    public string L_ManualSave => Strings.ManualSave;

    [RelayCommand]
    private void CloseServerDetail() => DetailServer = null;

    [RelayCommand]
    private void CloseCustomConfigDetail() => DetailCustomConfig = null;

    [RelayCommand]
    private void OpenServerDetail(ServerViewModel? server)
    {
        if (server == null || !Servers.Contains(server) || ReferenceEquals(server, DetailServer)) return;
        if (ServerDraft is { Modified: true } draft)
        {
            draft.ShowIssue(() => Strings.ManualEditAlready);
            return;
        }
        DetailServer = server;
    }

    [RelayCommand]
    private void SaveServerDetail()
    {
        if (ServerDraft is not { Modified: true } draft || DetailServer is not { } target) return;
        var index = Servers.IndexOf(target);
        var revision = draft.Revision;
        var existing = _settings;
        var selected = SelectedServer;
        bool Current() => index >= 0 && !_disposed && !_isLoadingUI && !_publishingPublicSelection &&
            index < Servers.Count && ReferenceEquals(Servers[index], target) &&
            ReferenceEquals(SelectedServer, selected) && ReferenceEquals(_settings, existing) &&
            ReferenceEquals(ServerDraft, draft) && revision == draft.Revision && draft.StillMatches(target);

        if (!Current())
        {
            draft.ShowIssue(() => Strings.ManualEditStale);
            return;
        }

        AppSettings candidate;
        VlessServerEntry updated;
        try
        {
            var oldKey = SubscriptionEntry.RowKey(target.SourceEntry);
            candidate = SnapshotDesktopSettings();
            var before = SettingsLoader.GetSubmittedRevision(existing);
            var config = candidate.Vless;
            updated = config.Servers.Where(row => !row.IsRetiredDnsTunnel()).ElementAt(index);
            var updateScalar = SubscriptionCacheProjection.GetScalarKeys(config) is { } keys && keys.Matches(updated);
            var updateChoice = ReferenceEquals(selected, target) &&
                string.Equals(config.ActiveServer, updated.Name, StringComparison.OrdinalIgnoreCase);
            if (!draft.TryApply(updated)) return;
            if (updateScalar) SetLegacyManualServer(config, updated);
            if (updateChoice)
            {
                config.ActiveServer = updated.Name;
                config.ActiveServerRow = config.Servers.Count > 1 ? SubscriptionEntry.RowKey(updated) : null;
            }
            else if (selected != null && string.Equals(updated.Name, selected.Name, StringComparison.OrdinalIgnoreCase) &&
                     string.Equals(config.ActiveServer, selected.Name, StringComparison.OrdinalIgnoreCase))
                config.ActiveServerRow = SubscriptionEntry.RowKey(selected.SourceEntry);
            if (candidate.App.SimpleServerLinkRow == oldKey)
            {
                candidate.App.SimpleServerLinkRow = null;
                candidate.App.SimpleServerLink = null;
            }
            BackupConfigFile();
            if (!_settingsStore.TrySave(candidate, AppPaths.ConfigYamlPath, write =>
                {
                    if (!Current() || SettingsLoader.GetSubmittedRevision(existing) != before) return false;
                    write();
                    return true;
                }))
            {
                draft.ShowIssue(() => SafeMode.Enabled ? Strings.ManualEditFailed : Strings.ManualEditStale);
                return;
            }
        }
        catch (Exception ex)
        {
            _logger.Warning("[VM] Manual server edit save failed ({ErrorType})", ex.GetType().Name);
            draft.ShowIssue(() => Strings.ManualEditFailed);
            return;
        }

        if (ReferenceEquals(_consumedServerEntry, target.SourceEntry)) SmpInput = string.Empty;
        _settings = candidate;
        var replacement = new ServerViewModel(updated);
        _updatingServerPickerSelection = true;
        try
        {
            Servers[index] = replacement;
            SelectedServer = ReferenceEquals(selected, target) ? replacement : selected;
            DetailServer = null;
        }
        finally { _updatingServerPickerSelection = false; }
        RefreshBackgroundProbeConfigSnapshot();
        if (SimpleUsesDirectLink) MarkRoutingSettingsChanged();
        RefreshActiveIndicator();
        RaiseSimpleHomeProps();
    }

    [RelayCommand]
    private void OpenCustomConfigDetail(CustomConfigViewModel? cfg) => DetailCustomConfig = cfg;

    private void MarkOrphanServers()
    {
        if (_settings == null || Servers.Count == 0) return;

        var hasEnabledSubs = _settings.App?.Subscriptions?
            .Any(s => s.Enabled && (s.Servers?.Count ?? 0) > 0) == true;
        if (!hasEnabledSubs)
        {
            foreach (var vm in Servers)
                vm.IsOrphanFromSubscription = false;
            return;
        }

        var subKeys = _settings.App!.Subscriptions!
            .Where(s => s.Enabled)
            .SelectMany(s => s.Servers ?? new System.Collections.Generic.List<VlessServerEntry>())
            .Select(s => $"{s.Server}|{s.Port}|{s.Uuid}")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var vm in Servers)
        {
            var key = $"{vm.Server}|{vm.Port}|{vm.Uuid}";
            vm.IsOrphanFromSubscription = !subKeys.Contains(key);
        }
    }

    private void WireServersOrphanTracking()
    {
        Servers.CollectionChanged += (_, _) =>
        {
            if (_isLoadingUI) return;
            try { ServerViewModel.RefreshUdpSiblingFlags(Servers); }
            catch (Exception) { _logger.Warning("[VM] Auto RefreshUdpSiblingFlags on Servers change failed"); }
            try { ServerViewModel.RefreshProviderRiskFlags(Servers); }
            catch (Exception) { _logger.Warning("[VM] Auto RefreshProviderRiskFlags on Servers change failed"); }
            try { MarkOrphanServers(); }
            catch (Exception) { _logger.Warning("[VM] Auto MarkOrphanServers on Servers change failed"); }
        };
    }

    private sealed record ManualImport(int Added, int Duplicates, int Failed, int FirstLine, bool SaveError, bool Retired);
    private ManualImport? _lastImport;
    public string ManualImportFeedback => _lastImport is { } result
        ? Core.Localization.Strings.ManualImportSummary(result.Added, result.Duplicates, result.Failed,
            result.FirstLine, result.SaveError, result.Retired)
        : string.Empty;
    public bool ManualImportFailed => _lastImport is { Failed: > 0 } or { SaveError: true };
    public bool CanImportServers => !string.IsNullOrWhiteSpace(VlessUri);

    partial void OnVlessUriChanged(string value)
    {
        OnPropertyChanged(nameof(CanImportServers));
        SetImportResult(null);
    }

    private void SetImportResult(ManualImport? result)
    {
        _lastImport = result;
        OnPropertyChanged(nameof(ManualImportFeedback));
        OnPropertyChanged(nameof(ManualImportFailed));
    }

    [RelayCommand]
    private void AddServer()
    {
        if (!CanImportServers || _isLoadingUI || _disposed) return;
        var draft = VlessUri;
        var pending = new List<ServerViewModel>();
        var duplicates = 0;
        var failed = 0;
        var firstLine = 0;
        var retired = false;

        void Reject(int line)
        {
            if (++failed == 1) firstLine = line;
        }

        void Parse(string text, int line, bool wireGuard = false)
        {
            try
            {
                var entry = ServerUriParser.Parse(text);
                if (Servers.Concat(pending).Any(row => wireGuard
                    ? row.Name == entry.Name && row.Server == entry.Server && row.Port == entry.Port
                    : IsDuplicateManualServer(row.SourceEntry, entry)))
                    duplicates++;
                else
                    pending.Add(new ServerViewModel(entry));
            }
            catch (Exception)
            {
                Reject(line);
                if (wireGuard) _logger.Warning("[VM] Failed to import WireGuard / AmneziaWG configuration");
                else _logger.Warning("[VM] Failed to import server URI");
            }
        }

        if (ServerUriParser.IsWireGuardConf(draft.Trim()))
            Parse(draft.Trim(), 1, wireGuard: true);
        else
        {
            var number = 0;
            foreach (var line in draft.Split('\n', StringSplitOptions.TrimEntries))
            {
                number++;
                if (line.Length == 0) continue;
                if (ServerUriParser.IsRetiredDnsTunnelUri(line))
                {
                    StatusText = Core.Localization.Strings.RetiredDnsTunnelSelection;
                    retired = true;
                    Reject(number);
                }
                else if (ServerUriParser.IsSupportedScheme(line))
                    Parse(line, number);
                else
                    Reject(number);
            }
        }

        var saveError = pending.Count > 0 && !PublishManualImport(draft, pending);
        if (draft != VlessUri) return;
        // Never echo raw links or private configuration in the result. A failed
        // write keeps the original editor intact for a retry.
        if (!saveError) VlessUri = string.Empty;
        SetImportResult(new(saveError ? 0 : pending.Count, duplicates, failed, firstLine, saveError, retired));
    }

    private bool PublishManualImport(string draft, List<ServerViewModel> pending)
    {
        if (SafeMode.Enabled) return false;
        var existing = _settings;
        var selected = SelectedServer;
        var count = Servers.Count;
        AppSettings candidate;
        ServerViewModel? pick;
        try
        {
            candidate = SnapshotDesktopSettings();
            var revision = SettingsLoader.GetSubmittedRevision(existing);
            var config = candidate.Vless;
            config.Servers.AddRange(pending.Select(row => row.ToEntry()));
            pick = selected ?? (VlessServersResolver.HasRetiredManualSelection(existing.Vless)
                ? null : Servers.Concat(pending).FirstOrDefault(row => !row.SourceEntry.IsTurnRelay));
            if (pick != null && !(IsSubscribeConfig(candidate.App.ConfigMode) &&
                SelectedSubscriptionServer == null && string.IsNullOrEmpty(candidate.App.ActiveSubscriptionServer) &&
                VlessServersResolver.HasRetiredSubscriptionSelection(existing.App, existing.Vless.ActiveServer)))
            {
                config.ActiveServer = pick.Name ?? string.Empty;
                if (config.Servers.Count(row => string.Equals(row.Name, pick.Name, StringComparison.OrdinalIgnoreCase)) > 1)
                    config.ActiveServerRow = SubscriptionEntry.RowKey(pick.ToEntry());
            }

            BackupConfigFile();
            if (!_settingsStore.TrySave(candidate, AppPaths.ConfigYamlPath, write =>
                {
                    if (_disposed || _isLoadingUI || SafeMode.Enabled || _publishingPublicSelection || draft != VlessUri ||
                        !ReferenceEquals(_settings, existing) || !ReferenceEquals(SelectedServer, selected) ||
                        count != Servers.Count || SettingsLoader.GetSubmittedRevision(existing) != revision) return false;
                    write();
                    return true;
                })) return false;
        }
        catch (Exception ex)
        {
            _logger.Warning("[VM] Server import save failed ({ErrorType})", ex.GetType().Name);
            return false;
        }

        _settings = candidate;
        // A highlighted first row is not a request to reconnect an existing tunnel.
        _updatingServerPickerSelection = true;
        try
        {
            foreach (var row in pending) Servers.Add(row);
            SelectedServer = pick;
            if (selected == null && pick != null)
                _logger.Information("[VM] Manual server selected after import (connected={Connected})", IsConnected);
        }
        finally { _updatingServerPickerSelection = false; }
        RefreshBackgroundProbeConfigSnapshot();
        RefreshActiveIndicator();
        RaiseSimpleHomeProps();
        return true;
    }

    private static bool IsDuplicateManualServer(VlessServerEntry existing, VlessServerEntry candidate)
    {
        if (existing.Name != candidate.Name || existing.Server != candidate.Server || existing.Port != candidate.Port)
            return false;
        return !(IsVlessWebSocket(existing) || IsVlessWebSocket(candidate)) ||
            SubscriptionEntry.RowKey(existing) == SubscriptionEntry.RowKey(candidate);
    }

    private static bool IsVlessWebSocket(VlessServerEntry entry) =>
        string.Equals(entry.Protocol, "vless", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(entry.Transport?.Type, "ws", StringComparison.OrdinalIgnoreCase);

    private bool HasAmbiguousManualName(ServerViewModel selected) => Servers.Any(other =>
        !ReferenceEquals(other, selected) && string.Equals(other.Name, selected.Name, StringComparison.OrdinalIgnoreCase)) ||
        _settings.Vless.Servers.Any(row => row.IsRetiredDnsTunnel() &&
            string.Equals(row.Name, selected.Name, StringComparison.OrdinalIgnoreCase));

    [RelayCommand]
    private void RemoveServer() => RemoveServerByEntry(SelectedServer);

    [RelayCommand]
    private void RemoveServerByEntry(ServerViewModel? entry)
    {
        if (entry == null || !Servers.Contains(entry)) return;
        var index = Servers.IndexOf(entry);
        var id = entry.SourceEntry.OutboundId;
        if (!string.IsNullOrEmpty(id) && Servers.Any(row => !ReferenceEquals(entry, row) &&
            string.Equals(row.SourceEntry.DetourVia, id, StringComparison.OrdinalIgnoreCase)))
        {
            StatusText = Strings.SourceListInUse;
            return;
        }
        var previous = SelectedServer;
        var remains = Servers.Where(row => !ReferenceEquals(row, entry)).ToList();
        var pick = ReferenceEquals(previous, entry) ? remains.FirstOrDefault(row => !row.SourceEntry.IsTurnRelay) : previous;
        var direct = SimpleUsesDirectLink && ReferenceEquals(previous, entry);
        var key = SubscriptionEntry.RowKey(entry.SnapshotEntry());
        var editing = ServerDraft;
        var revision = editing?.Revision;
        if (!TryCommitSourceList(candidate =>
            {
                var config = candidate.Vless;
                var target = config.Servers.Where(row => !row.IsRetiredDnsTunnel()).ElementAt(index);
                config.Servers.Remove(target);
                if (SubscriptionCacheProjection.GetScalarKeys(config) is { } scalar && scalar.Matches(target) &&
                    !config.Servers.Any(scalar.Matches)) config.ClearLegacyScalarServer();
                if (candidate.App.SimpleServerLinkRow == key)
                {
                    candidate.App.SimpleServerLink = null;
                    candidate.App.SimpleServerLinkRow = null;
                }
                if (previous == null && VlessServersResolver.HasRetiredManualSelection(config) ||
                    IsSubscribeConfig(candidate.App.ConfigMode) && SelectedSubscriptionServer == null &&
                    string.IsNullOrEmpty(candidate.App.ActiveSubscriptionServer) &&
                    VlessServersResolver.HasRetiredSubscriptionSelection(candidate.App, config.ActiveServer)) return;
                var selected = pick ?? remains.FirstOrDefault(row => !row.SourceEntry.IsTurnRelay);
                config.ActiveServer = selected?.Name ?? string.Empty;
                config.ActiveServerRow = selected != null && (config.IsExactActiveServer(selected.SourceEntry) ||
                    HasAmbiguousManualName(selected)) ? SubscriptionEntry.RowKey(selected.SnapshotEntry()) : null;
            }, () => ReferenceEquals(editing, ServerDraft) && revision == editing?.Revision &&
                key == SubscriptionEntry.RowKey(entry.SnapshotEntry()))) return;

        if (ReferenceEquals(_consumedServerEntry, entry.SourceEntry)) SmpInput = string.Empty;
        _updatingServerPickerSelection = true;
        try
        {
            if (ReferenceEquals(DetailServer, entry)) DetailServer = null;
            Servers.RemoveAt(index);
            SelectedServer = pick;
        }
        finally { _updatingServerPickerSelection = false; }
        _logger.Information(
            "[VM] Removed server, {Remaining} servers remain", Servers.Count);

        if (direct) MarkRoutingSettingsChanged();
        RefreshBackgroundProbeConfigSnapshot();
        MarkOrphanServers();
        RefreshActiveIndicator();
        RaiseSimpleHomeProps();
    }

    [RelayCommand]
    private async Task AddCustomConfigAsync()
    {
        try
        {
            var window = GetMainWindow();
            if (window == null)
            {
                _logger.Warning("[VM] AddCustomConfig: MainWindow not found");
                StatusText = IsRussian ? "Не удалось открыть диалог выбора файла" : "Failed to open file picker";
                return;
            }

            var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Strings.SelectSingBoxConfig,
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("JSON") { Patterns = new[] { "*.json" } }
                }
            });

            if (files.Count == 0) return;

            var file = files[0];
            var sourcePath = file.TryGetLocalPath();
            if (string.IsNullOrEmpty(sourcePath))
            {
                StatusText = Core.Localization.Strings.JsonSelectedFileUnavailable;
                return;
            }

            var json = await File.ReadAllTextAsync(sourcePath);
            ImportValidatedCustomConfig(sourcePath, json);
        }
        catch (Exception ex)
        {
            _logger.Error("[VM] AddCustomConfig failed ({ExceptionType})", ex.GetType().Name);
            StatusText = Core.Localization.Strings.JsonSelectedFileUnavailable;
        }
    }

    internal void ImportValidatedCustomConfig(string sourcePath, string? content = null)
    {
        if (_isLoadingUI || _disposed) return;
        content ??= File.ReadAllText(sourcePath);
        if (CustomConfigInjector.ValidationIssue(content) is { } issue)
        {
            StatusText = issue;
            return;
        }
        var originalName = Path.GetFileNameWithoutExtension(sourcePath);
        var names = CustomConfigs.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var registered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Reserve(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            var file = new FileInfo(Environment.ExpandEnvironmentVariables(path));
            registered.Add(file.FullName);
            // A missing target can still belong to a registered link.
            if (file.LinkTarget != null && file.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                targets.Add(target.FullName);
        }

        Reserve(_settings.App.CustomConfig);
        foreach (var row in CustomConfigs)
        {
            Reserve(row.Path);
            if (!string.IsNullOrEmpty(row.Name)) Reserve(CustomConfigInjector.GetProgramDataPath(row.Name));
        }

        // Keep a profile's name and its historical recovery path together. A file
        // left by a removed registration may still be used by another profile.
        string configName;
        for (var suffix = 0; ; suffix++)
        {
            configName = suffix == 0 ? originalName : $"{originalName} ({suffix})";
            var destination = Path.GetFullPath(CustomConfigInjector.GetProgramDataPath(configName));
            if (names.Contains(configName) || registered.Contains(destination))
            {
                if (suffix != 0) continue;
                StatusText = Strings.ConfigExists(configName);
                return;
            }
            if (!targets.Contains(destination) && !Path.Exists(destination) &&
                !Path.Exists(CustomConfigInjector.GetAcceptedImportPath(destination, configName))) break;
        }

        // A second read could pick up a different document after the validation above.
        var normalized = CustomConfigInjector.NormalizeImport(sourcePath, content);
        var entry = new CustomConfigEntry { Name = configName, Path = CustomConfigInjector.GetProgramDataPath(configName) };
        if (TryAddCustomProfile(entry, normalized, out var selected))
            StatusText = SharedStrings.JsonProfileAdded(configName, selected);
    }

    internal bool AddImportedCustomConfig(CustomConfigEntry entry) =>
        TryAddCustomProfile(entry, null, out var selected) && selected;

    private bool TryAddCustomProfile(CustomConfigEntry entry, string? normalized, out bool selected)
    {
        // A new registration may fill an empty setup but may not replace an existing or live route.
        bool activate = !HasCustomProfile && !CanPickSimpleSubscriptionServer && Subscriptions.Count == 0 &&
            Servers.Count == 0 && string.IsNullOrWhiteSpace(_settings.Vless.Server) &&
            !IsConnected && !IsConnecting && !IsApplying && !_isReconnecting;
        selected = false;
        CustomConfigEntry? prior = null;
        var legacy = _settings.App.CustomConfig;
        if (CustomConfigs.Count == 0 && !string.IsNullOrWhiteSpace(legacy))
        {
            var name = Path.GetFileNameWithoutExtension(legacy);
            if (string.IsNullOrWhiteSpace(name)) name = "custom";
            if (name.Equals(entry.Name, StringComparison.OrdinalIgnoreCase)) name += " (1)";
            prior = new CustomConfigEntry { Name = name, Path = legacy, LegacyImport = true };
        }
        if (!TrySaveCustomProfiles(app =>
            {
                if (prior != null)
                {
                    app.CustomConfigs.Add(prior);
                    app.CustomConfig = "";
                    app.ActiveCustomConfig = prior.Name;
                }
                if (app.CustomConfigs.Count == 0) app.ActiveCustomConfig = entry.Name;
                app.CustomConfigs.Add(entry);
                if (activate) SelectCustomSource(app, entry.Name);
            }, entry, normalized)) return false;

        if (prior != null) CustomConfigs.Add(new CustomConfigViewModel(prior, isActive: true));
        var added = new CustomConfigViewModel(entry, CustomConfigs.Count == 0);
        CustomConfigs.Add(added);
        SelectedCustomConfig = added;
        if (activate)
        {
            SelectLocalProfile(custom: true);
            MarkRoutingSettingsChanged();
        }
        RaiseSimpleHomeProps();
        selected = activate;
        return true;
    }

    private static void SelectCustomSource(AppConfig app, string name)
    {
        app.ActiveCustomConfig = name;
        app.SubscriptionPreference = null;
        app.ConfigMode = "custom";
    }

    private bool TrySaveCustomProfiles(Action<AppConfig> change, CustomConfigEntry? import = null, string? json = null)
    {
        if (_disposed || _isLoadingUI) return false;
        var original = _settings;
        var selection = SelectedCustomConfig;
        var rows = CustomConfigs.Select(c => (Row: c, c.Name, c.Path, c.IsActive)).ToArray();
        var state = (IsConnected, IsConnecting, IsApplying, _isReconnecting, _routingSettingsRevision);
        try
        {
            var revision = SettingsLoader.GetSubmittedRevision(original);
            var candidate = SnapshotDesktopSettings();
            change(candidate.App);
            BackupConfigFile();
            if (!_settingsStore.TrySave(candidate, AppPaths.ConfigYamlPath, write =>
                {
                    if (_disposed || _isLoadingUI || _publishingPublicSelection || !ReferenceEquals(_settings, original) ||
                        !ReferenceEquals(SelectedCustomConfig, selection) ||
                        state != (IsConnected, IsConnecting, IsApplying, _isReconnecting, _routingSettingsRevision) ||
                        !rows.SequenceEqual(CustomConfigs.Select(c => (c, c.Name, c.Path, c.IsActive))) ||
                        SettingsLoader.GetSubmittedRevision(original) != revision) return false;
                    if (json != null && import != null)
                        CustomConfigInjector.WriteImportCopy(import.Path, json, overwrite: false);
                    try { write(); }
                    catch
                    {
                        // Only the private file we just created is eligible for rollback.
                        if (json != null && import != null && new FileInfo(import.Path).LinkTarget == null &&
                            File.ReadAllText(import.Path) == json) File.Delete(import.Path);
                        throw;
                    }
                    return true;
                }))
            {
                StatusText = SafeMode.Enabled ? SharedStrings.JsonProfileWriteSkipped : SharedStrings.JsonProfileChanged;
                return false;
            }
            _settings = candidate;
        }
        catch (Exception ex)
        {
            _logger.Warning("[VM] Failed to save custom profile changes ({ErrorType})", ex.GetType().Name);
            StatusText = SharedStrings.JsonProfileWriteFailed;
            return false;
        }
        RefreshBackgroundProbeConfigSnapshot();
        return true;
    }

    [RelayCommand]
    private void RemoveCustomConfig()
    {
        if (_isLoadingUI || SelectedCustomConfig is not { } target) return;
        int index = CustomConfigs.IndexOf(target);
        if (index < 0) return;
        var removed = target.ToEntry();
        bool changesRoute = UsesCustomProfile && target.IsActive;
        if (!TrySaveCustomProfiles(app =>
            {
                app.CustomConfigs.RemoveAt(index);
                if (target.IsActive) app.ActiveCustomConfig = app.CustomConfigs.FirstOrDefault()?.Name ?? "";
                if (changesRoute && app.CustomConfigs.Count == 0 && string.IsNullOrWhiteSpace(app.CustomConfig))
                    app.ConfigMode = app.Subscriptions.Any(feed => feed.Enabled) ||
                        !string.IsNullOrWhiteSpace(app.SubscriptionUrl) ? "subscribe" : "generated";
            })) return;

        if (ReferenceEquals(DetailCustomConfig, target)) DetailCustomConfig = null;
        CustomConfigs.RemoveAt(index);
        if (target.IsActive && CustomConfigs.Count > 0) CustomConfigs[0].IsActive = true;
        SelectedCustomConfig = CustomConfigs.FirstOrDefault(c => c.IsActive);
        if (changesRoute) MarkRoutingSettingsChanged();
        RaiseSimpleHomeProps();
        try { CustomConfigInjector.ForgetAcceptedImport(removed, _settings.App.CustomConfigs); }
        catch (Exception ex)
        {
            _logger.Warning("[VM] Could not remove saved custom configuration snapshot ({ExceptionType})", ex.GetType().Name);
            StatusText = SharedStrings.JsonProfileRemovedCopyKept;
            return;
        }
        StatusText = SharedStrings.JsonProfileRemoved(removed.Name);
    }

    private bool UsesCustomProfile =>
        string.Equals(_settings.App.ConfigMode?.Trim(), "custom", StringComparison.OrdinalIgnoreCase);

    private bool HasCustomProfile => CustomConfigs.Count > 0 || !string.IsNullOrWhiteSpace(_settings.App.CustomConfig);

    private void SelectLocalProfile(bool custom)
    {
        CancelCategoryVerification();
        _settings.App.SubscriptionPreference = null;
        _settings.App.ConfigMode = custom ? "custom" : "generated";
        _autoPickResult = null;
        // A previous subscription URL would switch Home straight back on Connect.
        SmpInput = string.Empty;
        IsSubscribeMode = false;
        IsVlessMode = !custom;
    }

    [RelayCommand]
    private void SetActiveCustomConfig(CustomConfigViewModel? config)
    {
        if (_isLoadingUI || config == null || !CustomConfigs.Contains(config) ||
            (config.IsActive && UsesCustomProfile && _settings.App.ActiveCustomConfig == config.Name)) return;
        if (!TrySaveCustomProfiles(app => SelectCustomSource(app, config.Name))) return;
        foreach (var c in CustomConfigs)
            c.IsActive = ReferenceEquals(c, config);
        SelectLocalProfile(custom: true);
        RaiseSimpleHomeProps();
        if (IsConnected && !IsConnecting && !IsApplying && !_isReconnecting)
            _ = ReconnectAsync(config.Name, ReconnectIntent.CustomConfig, selectionSaved: true);
        else
            MarkRoutingSettingsChanged();
    }

    private bool _updatingServerPickerSelection;

    internal bool SelectServerFromPicker(Func<bool> select, Func<ServerViewModel?> getSelection)
    {
        if (_isLoadingUI || (!AutoSelectBestServer && !CanPickSimpleSubscriptionServer && !UsesCustomProfile))
            return select();

        // Let the picker update its binding before reconnect captures the choice.
        ServerViewModel server;
        bool subscription;
        _updatingServerPickerSelection = true;
        try
        {
            if (!select()) return false;
            if (getSelection() is not { } selected) return true;
            server = selected;
            subscription = SubscriptionServers.Contains(server);
            if (subscription) SelectedSubscriptionServer = server;
            else if (Servers.Contains(server)) SelectedServer = server;
            else return false;
        }
        finally { _updatingServerPickerSelection = false; }

        if (subscription)
        {
            AutoSelectBestServer = false;
            _settings.App.SubscriptionPreference = server.SourceEntry.Awg != null && server.SubscriptionId is { } feedId
                ? new() { FeedId = feedId, RowKey = SubscriptionEntry.RowKey(server.SourceEntry) }
                : null;
        }
        else SelectLocalProfile(custom: false);
        HandleServerSelection(server, subscription, disableAutoSelect: true);
        RaiseSimpleHomeProps();
        return true;
    }

    partial void OnAutoSelectBestServerChanged(bool value)
    {
        if (_isLoadingUI || SimpleServerPreference == null) return;
        _autoPickResult = null;
        _settings.App.SubscriptionPreference = null;
        RaiseSimpleHomeProps();
    }

    partial void OnSelectedSubscriptionServerChanged(ServerViewModel? value)
    {
        _autoPickResult = null;
        if (value != null && SmpErrorText == Core.Localization.Strings.SmpSelectionUnavailable)
        {
            if (StatusText == SmpErrorText) StatusText = string.Empty;
            SmpErrorText = string.Empty;
        }
        HandleServerSelection(value, subscription: true);
    }

    partial void OnSelectedServerChanged(ServerViewModel? value) =>
        HandleServerSelection(value, subscription: false);

    private void HandleServerSelection(ServerViewModel? value, bool subscription, bool disableAutoSelect = false)
    {
        if (_isLoadingUI || _updatingServerPickerSelection || value == null ||
            (_isReconnecting && !disableAutoSelect)) return;

        // Keyboard navigation and list maintenance can change the highlighted row.
        if (!subscription && (CanPickSimpleSubscriptionServer || UsesCustomProfile)) return;
        if (subscription && value.SubscriptionId is { } id &&
            (IsSubscribeMode || _settings.App.ConfigMode == "subscribe") &&
            Subscriptions.FirstOrDefault(s => s.Id == id) is { } source)
            SmpInput = source.Url;
        if (subscription && value.IsActive && !disableAutoSelect) return;
        if (disableAutoSelect) AutoSelectBestServer = false;

        if (subscription)
            _logger.Information(
                "[VM] Subscription server selected (connected={Connected}, subscribeMode={SubscribeMode}, connecting={Connecting})",
                IsConnected, IsSubscribeMode, IsConnecting);
        else
            _logger.Information(
                "[VM] Manual server selected (connected={Connected}, vlessMode={VlessMode}, subscribeMode={SubscribeMode}, connecting={Connecting})",
                IsConnected, IsVlessMode, IsSubscribeMode, IsConnecting);
        if (IsConnected && (subscription ? IsSubscribeMode : IsVlessMode) &&
            !IsConnecting && (!disableAutoSelect || !IsApplying) && !_isReconnecting)
        {
            if (IsServiceManagedVpn) { WarnServiceManagedReconnect(value.DisplayName); return; }
            _ = ReconnectAsync(value.DisplayName,
                subscription ? ReconnectIntent.Subscription : ReconnectIntent.ManualVless);
        }
        else if (disableAutoSelect || !subscription && IsVlessMode && HasAmbiguousManualName(value))
        {
            MarkRoutingSettingsChanged();
            try { SaveSettings(); }
            catch (Exception ex)
            {
                _logger.Warning("[VM] Manual server selection save failed ({ErrorType})", ex.GetType().Name);
                StatusText = Strings.ApplyFailed;
            }
        }
    }
}

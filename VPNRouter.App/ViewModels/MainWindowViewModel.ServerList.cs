using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.App.Localization;

namespace VPNRouter.App.ViewModels;

public partial class MainWindowViewModel
{
    [ObservableProperty] private ServerViewModel? _detailServer;
    [ObservableProperty] private CustomConfigViewModel? _detailCustomConfig;

    [RelayCommand]
    private void CloseServerDetail() => DetailServer = null;

    [RelayCommand]
    private void CloseCustomConfigDetail() => DetailCustomConfig = null;

    [RelayCommand]
    private void OpenServerDetail(ServerViewModel? server) => DetailServer = server;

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

    [RelayCommand]
    private void AddServer()
    {
        var rawInput = (VlessUri ?? string.Empty).Trim();
        var addedAny = false;

        if (ServerUriParser.IsWireGuardConf(rawInput))
        {
            try
            {
                var entry = ServerUriParser.Parse(rawInput);
                if (!Servers.Any(s => s.Name == entry.Name && s.Server == entry.Server && s.Port == entry.Port))
                {
                    Servers.Add(new ServerViewModel(entry));
                    addedAny = true;
                }
            }
            catch (Exception)
            {
                _logger.Warning("[VM] Failed to import WireGuard / AmneziaWG configuration");
            }
        }
        else
        {
            var lines = rawInput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var line in lines)
            {
                if (ServerUriParser.IsRetiredDnsTunnelUri(line))
                {
                    StatusText = Core.Localization.Strings.RetiredDnsTunnelSelection;
                    continue;
                }
                if (!ServerUriParser.IsSupportedScheme(line))
                    continue;

                try
                {
                    var entry = ServerUriParser.Parse(line);
                    if (Servers.Any(s => IsDuplicateManualServer(s.SourceEntry, entry)))
                        continue;
                    Servers.Add(new ServerViewModel(entry));
                    addedAny = true;
                }
                catch (Exception)
                {
                    _logger.Warning("[VM] Failed to import server URI");
                }
            }
        }

        if (addedAny)
        {
            if (SelectedServer == null && !VlessServersResolver.HasRetiredManualSelection(_settings.Vless))
                SelectedServer = Servers.FirstOrDefault(row => !row.SourceEntry.IsTurnRelay);
            SaveSettings();
        }

        VlessUri = string.Empty;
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
        if (entry == null) return;
        var wasSelected = ReferenceEquals(SelectedServer, entry);
        Servers.Remove(entry);
        if (wasSelected)
            SelectedServer = Servers.FirstOrDefault(row => !row.SourceEntry.IsTurnRelay);

        SaveSettings();
        _logger.Information(
            "[VM] Removed server, {Remaining} servers remain", Servers.Count);

        MarkOrphanServers();
        RefreshActiveIndicator();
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
            if (string.IsNullOrEmpty(sourcePath)) return;

            var json = await File.ReadAllTextAsync(sourcePath);
            var (isValid, errors) = CustomConfigInjector.Validate(json);
            if (!isValid)
            {
                StatusText = $"{Strings.InvalidConfig} {string.Join("; ", errors)}";
                return;
            }

            ImportValidatedCustomConfig(sourcePath);
        }
        catch (Exception ex)
        {
            _logger.Error("[VM] AddCustomConfig failed ({ExceptionType})", ex.GetType().Name);
            StatusText = IsRussian
                ? $"Ошибка добавления конфига: {ex.Message}"
                : $"Failed to add config: {ex.Message}";
        }
    }

    internal void ImportValidatedCustomConfig(string sourcePath)
    {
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

        var destPath = CustomConfigInjector.CopyToProgramData(sourcePath, configName);
        var activated = AddImportedCustomConfig(new() { Name = configName, Path = destPath });
        StatusText = IsRussian
            ? $"Конфиг \"{configName}\" добавлен" + (activated ? " и активирован" : "")
            : $"Config \"{configName}\" added" + (activated ? " and activated" : "");
    }

    internal bool AddImportedCustomConfig(CustomConfigEntry entry)
    {
        // Importing another file is not permission to replace a configured or live route.
        var activate = !HasCustomProfile && !CanPickSimpleSubscriptionServer && Subscriptions.Count == 0 &&
            Servers.Count == 0 && string.IsNullOrWhiteSpace(_settings.Vless.Server) &&
            !IsConnected && !IsConnecting && !IsApplying && !_isReconnecting;

        // The engine prefers the first named row over custom_config, even with no active name.
        var legacy = _settings.App.CustomConfig;
        if (CustomConfigs.Count == 0 && !string.IsNullOrWhiteSpace(legacy))
        {
            var name = Path.GetFileNameWithoutExtension(legacy);
            if (string.IsNullOrWhiteSpace(name)) name = "custom";
            if (name.Equals(entry.Name, StringComparison.OrdinalIgnoreCase)) name += " (1)";
            var current = new CustomConfigEntry { Name = name, Path = legacy, LegacyImport = true };
            CustomConfigs.Add(new CustomConfigViewModel(current, isActive: true));
            // The path now belongs to this row only. A missing later selection
            // must not silently fall back to a different route.
            _settings.App.CustomConfig = string.Empty;
        }

        var vm = new CustomConfigViewModel(entry, CustomConfigs.Count == 0);
        CustomConfigs.Add(vm);
        SelectedCustomConfig = vm;
        if (activate)
        {
            SelectLocalProfile(custom: true);
            MarkRoutingSettingsChanged();
            RaiseSimpleHomeProps();
        }
        SaveSettings();
        return activate;
    }

    [RelayCommand]
    private void RemoveCustomConfig()
    {
        if (_isLoadingUI || SelectedCustomConfig == null) return;
        var removed = SelectedCustomConfig.ToEntry();
        var name = removed.Name;
        var wasActive = SelectedCustomConfig.IsActive;
        CustomConfigs.Remove(SelectedCustomConfig);

        if (wasActive && CustomConfigs.Count > 0)
        {
            CustomConfigs[0].IsActive = true;
            SelectedCustomConfig = CustomConfigs[0];
        }

        SaveSettings();
        try { CustomConfigInjector.ForgetAcceptedImport(removed, _settings.App.CustomConfigs); }
        catch (Exception ex)
        {
            _logger.Warning("[VM] Could not remove saved custom configuration snapshot ({ExceptionType})", ex.GetType().Name);
            StatusText = IsRussian ? "Конфиг удалён из списка. Копию для восстановления удалить не удалось." :
                "Configuration removed from the list. Its recovery copy could not be deleted.";
            return;
        }
        StatusText = IsRussian ? $"Конфиг \"{name}\" удалён" : $"Config \"{name}\" removed";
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
        foreach (var c in CustomConfigs)
            c.IsActive = ReferenceEquals(c, config);
        SelectLocalProfile(custom: true);
        RaiseSimpleHomeProps();
        if (IsConnected && !IsConnecting && !IsApplying && !_isReconnecting)
        {
            if (IsServiceManagedVpn) { WarnServiceManagedReconnect(config.Name); return; }
            _ = ReconnectAsync(config.Name, ReconnectIntent.CustomConfig);
        }
        else
        {
            MarkRoutingSettingsChanged();
            SaveSettings();
        }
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

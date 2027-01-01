using Android.App;
using Android.Content;
using Java.Interop;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using VPNRouter.Android.Json;
using VPNRouter.Core.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Platform.Android;
using VPNRouter.Core.Services;

namespace VPNRouter.Android;

public static class AndroidStorage
{
    private const string PrefsName = "vpnrouter_settings";

    // Device consent is deliberately outside the shareable VPN settings and selection keys.
    internal static AndroidReportConsent ReportConsent { get; } = new(GetBool, CommitReportConsent);

    private static bool CommitReportConsent(string key, bool enabled)
    {
        var prefs = Application.Context.GetSharedPreferences(PrefsName, FileCreationMode.Private);
        using var editor = prefs?.Edit();
        if (editor == null) return false;
        if (enabled) editor.PutBoolean(key, true);
        else editor.Remove(key);
        return editor.Commit();
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        TypeInfoResolver = JsonTypeInfoResolver.Combine(
            AndroidJsonContext.Default,
            AppJsonContext.Default,
            new DefaultJsonTypeInfoResolver()),
    };

    private const string KeyVlessUri = AndroidSubscriptionRefresh.ManualUri;
    private const string KeySubscriptionUrl = AndroidSubscriptionRefresh.SubscriptionUrl;
    private const string KeyServersJson = AndroidSubscriptionRefresh.StandaloneServers;
    private const string KeySelectedServerName = AndroidSubscriptionRefresh.SelectedName;
    private const string KeyLanguage = "language";
    private const string KeyTheme = "theme";
    private const string KeySubscriptions = AndroidSubscriptionRefresh.Subscriptions;

    private const string KeyV4SubServersPruneDone = "v4_sub_servers_prune_done";

    private const string KeyV4PlaceholderPruneDone = "v4_placeholder_prune_done";
    private const string KeyPlaceholderPruneCount = "v4_placeholder_prune_count";

    private const string KeyConfigMode = AndroidSubscriptionRefresh.ConfigMode;
    private const string KeyCustomConfigJson = AndroidSubscriptionRefresh.CustomJson;
    private const string KeyCustomConfigName = AndroidSubscriptionRefresh.CustomName;

    public static string GetConfigMode() => AndroidSubscriptionRefresh.ReadMode(GetString);
    internal static string SavedServerInput() =>
        AndroidSubscriptionRefresh.SavedServerInput(GetConfigMode(), GetString, GetSubscriptions);

    internal static string? SubscriptionRetryInput() =>
        GetString(AndroidSubscriptionRefresh.PendingInputId) is { } id
            ? AndroidSubscriptionRefresh.RetryInput(id, GetSubscriptions()) : null;

    internal static string? SubscriptionToRefresh(string input) =>
        AndroidSubscriptionRefresh.SubscriptionToRefresh(input, GetConfigMode(), GetString, GetSubscriptions);

    public static bool SetConfigMode(string value) => SetSelectionString(KeyConfigMode, value);

    private const string KeyTunnelLive = "tunnel_live";

    public static bool GetTunnelLive() => GetBool(KeyTunnelLive, false);

    internal const string UiCommandKey = AndroidSubscriptionRefresh.UiCommand;
    internal const string StateEventKey = "vpn_state_event";

    private const string AutoTileCommand = "vpn_auto_tile_command";

    internal static string? BeginUiCommand() => ReserveUiCommand(false);

    internal static string? BeginSettingsReconnect(AndroidTunnelEvent observed, string? localInput)
    {
        try
        {
            return WithCommandPreferences(prefs =>
                MainActivity.ReadTunnelEvent() == observed &&
                AndroidSettingsApply.CanReplaceConnection(key => prefs.GetString(key, null), localInput)
                    ? BeginUiCommand() : null);
        }
        catch { return null; }
    }

    internal static string? BeginTilePermissionCommand() => WithCommandPreferences(_ =>
        ReserveUiCommand(ReadSimpleHomeSources().AutoPickSelected));

    internal static bool RequiresTileVerification(string command) => GetString(AutoTileCommand) == command;

    private static string? ReserveUiCommand(bool autoTile)
    {
        try
        {
            return WithCommandPreferences(prefs =>
            {
                string id = Guid.NewGuid().ToString("N");
                using var editor = prefs.Edit() ?? throw new InvalidOperationException("Preferences unavailable.");
                editor.PutString(UiCommandKey, id);
                // The verification requirement must survive activity recreation or VPN consent.
                if (autoTile) editor.PutString(AutoTileCommand, id);
                else editor.Remove(AutoTileCommand);
                editor.Apply();
                _serverSwitch = null;
                _customPreparation = null;
                return id;
            });
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("VpnRouter", $"VPN command reservation failed ({ex.GetType().Name})");
            return null;
        }
    }

    internal static bool IsCurrentUiCommand(string? id) => AndroidSubscriptionRefresh.IsCurrentSelection(id, GetString);

    internal static bool HasConfirmedTunnel() => TunnelStateResync.IsConfirmedConnected(
        ResolveVpnState(), VPNRouter.Core.Platform.Android.AndroidSingBoxRuntime.HasLiveTunnel());

    public static AndroidPerAppPolicy? GetActivePerAppPolicy()
    {
        if (!HasConfirmedTunnel()) return null;
        var json = GetString("vpn_active_per_app_policy");
        if (json is null) return null;
        try
        {
            var policy = JsonSerializer.Deserialize(json, AndroidJsonContext.Default.AndroidPerAppPolicy);
            return policy is { ActiveMode: not null, ActivePackages: not null, RequestedMode: not null, RequestedPackages: not null }
                ? policy : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>The connection-state record of <c>VpnRouterService</c>, resolved for this process (see <see cref="VpnStateResolver"/>).</summary>
    public static VpnStateSnapshot ResolveVpnState() =>
        VPNRouter.Core.Platform.Android.AndroidSingBoxRuntime.ResolveVpnState();

    public static string? GetCustomConfigJson() => GetString(KeyCustomConfigJson);

    // Only the request which actually read this JSON can be retired by Clear.
    // The UI command by itself may already belong to Stop or a server switch.
    private static string? _customPreparation;

    internal static string? ReadCustomPreparation(string command) => WithCommandPreferences(prefs =>
    {
        if (!IsCurrentUiCommand(command) || GetConfigMode() != "custom" || IsServerSwitch(command)) return null;
        var raw = prefs.GetString(KeyCustomConfigJson, null);
        if (!string.IsNullOrWhiteSpace(raw)) _customPreparation = command;
        return raw;
    });

    internal static (string? Json, string? Revision) CustomEditorSource() =>
        WithCommandPreferences(prefs => (prefs.GetString(KeyCustomConfigJson, null),
            prefs.GetString(AndroidSubscriptionRefresh.ImportRevision, null)));

    internal static bool ClearCustomProfile((string? Json, string? Revision) expected)
    {
        try
        {
            return WithCommandPreferences(prefs =>
            {
                if (prefs.GetString(KeyCustomConfigJson, null) != expected.Json ||
                    prefs.GetString(AndroidSubscriptionRefresh.ImportRevision, null) != expected.Revision) return false;
                CommitUserEdit(prefs, AndroidSubscriptionRefresh.ClearCustomProfile(
                    _customPreparation, key => prefs.GetString(key, null)));
                _customPreparation = null;
                return true;
            });
        }
        catch { return false; }
    }

    public static bool SetCustomConfigJson(string? value) => SetSelectionString(KeyCustomConfigJson, value);

    public static string GetCustomConfigName() => GetString(KeyCustomConfigName) ?? "custom";
    public static bool SetCustomConfigName(string? value) => SetString(KeyCustomConfigName, value);

    public static string? GetVlessUri() => GetString(KeyVlessUri);

    public static string? GetSubscriptionUrl() => GetString(KeySubscriptionUrl);
    internal static string? SelectedSubscriptionId => GetString(AndroidSubscriptionRefresh.SelectedFeedId);

    internal static AndroidProfileSummary ReadProfileSummary()
    {
        try
        {
            var snapshot = WithCommandPreferences(prefs => (
                Servers: prefs.GetString(KeyServersJson, null),
                Feeds: prefs.GetString(KeySubscriptions, null),
                Legacy: !string.IsNullOrWhiteSpace(prefs.GetString(KeySubscriptionUrl, null))));
            return AndroidProfileSummary.Read(snapshot.Servers, snapshot.Feeds, snapshot.Legacy, JsonOptions);
        }
        catch { return default; }
    }

    internal static AndroidPreferenceSummary ReadPreferenceSummary()
    {
        try
        {
            var snapshot = WithCommandPreferences(prefs => (
                Channel: prefs.GetString(KeyUpdateChannel, null),
                Mode: prefs.GetString(KeyPerAppMode, null),
                Packages: prefs.GetString(KeyPerAppPackages, null)));
            return AndroidPreferenceSummary.Read(snapshot.Channel, snapshot.Mode, snapshot.Packages, JsonOptions);
        }
        catch { return default; }
    }

    internal static void ResetServerSelection() => WithCommandPreferences(prefs =>
    {
        AndroidSubscriptionRefresh.ResetServerSelection(GetServers(), key => prefs.GetString(key, null),
            changes => CommitStrings(prefs, changes), JsonOptions);
        return true;
    });

    internal static bool SaveSubscriptionInput(string url, string command)
    {
        try
        {
            return WithCommandPreferences(prefs => AndroidSubscriptionRefresh.SaveSubscriptionInput(url, command,
                GetServers(), key => prefs.GetString(key, null), changes => CommitStrings(prefs, changes), JsonOptions));
        }
        catch { return false; }
    }

    public static List<SubscriptionEntry> GetSubscriptions()
    {
        var json = GetString(KeySubscriptions);
        var result = StorageBlobRecovery.LoadOrRecover<List<SubscriptionEntry>>(
            json,
            j => JsonSerializer.Deserialize<List<SubscriptionEntry>>(j, JsonOptions));

        if (result.Loaded)
            return AndroidSubscriptionRefresh.NormalizeSubscriptions(result.Value);

        if (result.ShouldRecover)
        {
            QuarantineBadValue(KeySubscriptions, json);
            StampRecoveryNotice(
                $"subscriptions cache unreadable ({result.Reason}: {result.Detail}); reset to defaults");
        }

        var legacy = GetString(KeySubscriptionUrl);
        if (!string.IsNullOrWhiteSpace(legacy))
        {
            return [AndroidSubscriptionRefresh.LegacyFeed(legacy, GetServers())];
        }
        return new List<SubscriptionEntry>();
    }

    internal static bool EditSubscriptions(Func<List<SubscriptionEntry>, bool> edit, string? initialInputId = null)
    {
        try
        {
            return WithCommandPreferences(prefs => AndroidSubscriptionRefresh.EditRegistrations(edit, initialInputId,
                key => prefs.GetString(key, null), changes => CommitStrings(prefs, changes), JsonOptions));
        }
        catch { return false; }
    }

    public static bool SetSubscriptions(IEnumerable<SubscriptionEntry>? subs)
    {
        try
        {
            return WithCommandPreferences(prefs =>
            {
                AndroidSubscriptionRefresh.SaveRegistrations(GetSubscriptions(),
                    AndroidSubscriptionRefresh.NormalizeSubscriptions(subs), GetConfigMode(),
                    key => prefs.GetString(key, null), changes => CommitStrings(prefs, changes), JsonOptions);
                return true;
            });
        }
        catch
        {
            return false;
        }
    }

    private static T WithCommandPreferences<T>(Func<ISharedPreferences, T> action)
    {
        var prefs = Application.Context.GetSharedPreferences(PrefsName, FileCreationMode.Private)
            ?? throw new InvalidOperationException("Preferences unavailable.");
        // The service takes the same Java monitor when a tile, stop or revoke supersedes the UI.
        var reference = VPNRouter.Core.Platform.Android.AndroidSingBoxRuntime.ServiceClassReference;
        Java.Interop.JniEnvironment.Monitors.MonitorEnter(reference);
        try { return action(prefs); }
        finally { Java.Interop.JniEnvironment.Monitors.MonitorExit(reference); }
    }

    private static bool SetSelectionString(string key, string? value)
    {
        try
        {
            return WithCommandPreferences(prefs => TryCommitStrings(prefs,
                new Dictionary<string, string?> { [key] = string.IsNullOrWhiteSpace(value) ? null : value },
                pinServer: false, canCommitVerified: null));
        }
        catch { return false; }
    }

    private static void CommitStrings(ISharedPreferences prefs, IReadOnlyDictionary<string, string?> changes, bool pinServer = false) =>
        TryCommitStrings(prefs, changes, pinServer, canCommitVerified: null);

    // For reversible user edits only. A failed Android commit can still publish the
    // entire edit in memory. Stage the undo before committing, under the service lock.
    // Never roll back feed withdrawals or repopulate the invalidated recovery cache.
    private static void CommitUserEdit(ISharedPreferences prefs, IReadOnlyDictionary<string, string?> changes)
    {
        using var undo = prefs.Edit() ?? throw new InvalidOperationException("Preferences unavailable.");
        AndroidSubscriptionRefresh.CommitUserEdit(changes, key => prefs.GetString(key, null),
            edit => CommitStrings(prefs, edit), previous =>
            {
                foreach (var (key, value) in previous) undo.PutString(key, value);
                undo.Apply();
            });
    }

    private static bool TryCommitStrings(ISharedPreferences prefs, IReadOnlyDictionary<string, string?> changes,
        bool pinServer, Func<bool>? canCommitVerified, bool? autoSelect = null)
    {
        var previousAutoSelect = GetAutoSelectBestServer();
        var nextAutoSelect = pinServer ? false : autoSelect ?? previousAutoSelect;
        changes = AndroidSubscriptionRefresh.InvalidateRestore(changes, key => prefs.GetString(key, null),
            nextAutoSelect, previousAutoSelect != nextAutoSelect, JsonOptions);
        using var editor = prefs.Edit() ?? throw new InvalidOperationException("Preferences unavailable.");
        foreach (var (key, value) in changes)
        {
            if (value == null) editor.Remove(key);
            else editor.PutString(key, value);
        }
        if (pinServer || autoSelect != null) editor.PutBoolean(KeyAutoSelectBest, nextAutoSelect);
        void Commit()
        {
            if (!editor.Commit()) throw new InvalidOperationException("VPN settings could not be saved.");
        }

        if (canCommitVerified != null) return MainActivity.TryPublishAutoPick(canCommitVerified, Commit);
        Commit();
        return true;
    }

    internal static string? SubscriptionImportRevision => GetString(AndroidSubscriptionRefresh.ImportRevision);

    internal static bool SaveSubscriptionRefresh(SubscriptionEntry entry, bool rejected, string? selectingCommand,
        string? importRevision, bool selectionWithdrawn) =>
        WithCommandPreferences(prefs => AndroidSubscriptionRefresh.Save(entry, rejected, selectingCommand,
            key => prefs.GetString(key, null), changes => CommitStrings(prefs, changes), JsonOptions, importRevision,
            legacyPin: HasLegacySubscriptionPin(prefs), selectionWithdrawn: selectionWithdrawn));

    private static bool HasLegacySubscriptionPin(ISharedPreferences prefs) =>
        prefs.Contains(KeyAutoSelectBest) && !prefs.GetBoolean(KeyAutoSelectBest, false);

    internal static void PruneSubServerDuplicatesOnce()
    {
        if (GetBool(KeyV4SubServersPruneDone, false)) return;
        try
        {
            WithCommandPreferences(prefs =>
            {
                if (prefs.GetBoolean(KeyV4SubServersPruneDone, false)) return false;
                var remaining = AndroidSubscriptionRefresh.PruneLegacyCopies(
                    key => prefs.GetString(key, null), JsonOptions);
                if (remaining != null)
                    CommitUserEdit(prefs, new Dictionary<string, string?> { [KeyServersJson] = remaining });

                // Retrying after an interrupted marker write is safe. Never mark a rejected edit complete.
                return SetBool(KeyV4SubServersPruneDone, true);
            });
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("VpnRouter.Storage", $"Could not clean up legacy copies ({ex.GetType().Name})");
        }
    }

    internal static void PruneKnownPlaceholdersOnce()
    {
        if (GetBool(KeyV4PlaceholderPruneDone, defaultValue: false)) return;

        try
        {
            int totalRemoved = 0;

            var standalone = GetServers();
            int beforeStandalone = standalone.Count;
            standalone.RemoveAll(s => PlaceholderDefense.IsPlaceholder(s));
            int removedStandalone = beforeStandalone - standalone.Count;
            if (removedStandalone > 0)
            {
                SetServers(standalone);
                totalRemoved += removedStandalone;
                global::Android.Util.Log.Info("VpnRouter.Storage",
                    $"PruneKnownPlaceholdersOnce: removed {removedStandalone} placeholder entry(ies) from KeyServersJson");
            }

            var subsJson = GetString(KeySubscriptions);
            if (!string.IsNullOrWhiteSpace(subsJson))
            {
                List<SubscriptionEntry>? subs = null;
                try
                {
                    subs = JsonSerializer.Deserialize<List<SubscriptionEntry>>(subsJson, JsonOptions);
                }
                catch
                {
                    return;
                }
                if (subs != null)
                {
                    int removedFromSubs = 0;
                    foreach (var sub in subs)
                    {
                        if (sub?.Servers == null) continue;
                        var before = sub.Servers.Count;
                        sub.Servers.RemoveAll(s => PlaceholderDefense.IsPlaceholder(s));
                        removedFromSubs += before - sub.Servers.Count;
                    }
                    if (removedFromSubs > 0)
                    {
                        SetSubscriptions(subs);
                        totalRemoved += removedFromSubs;
                        global::Android.Util.Log.Info("VpnRouter.Storage",
                            $"PruneKnownPlaceholdersOnce: removed {removedFromSubs} placeholder entry(ies) across {subs.Count} subscription(s)");
                    }
                }
            }

            var selectedName = GetSelectedServerName();
            if (!string.IsNullOrEmpty(selectedName))
            {
                bool stillExists = standalone.Any(s =>
                    string.Equals(s?.Name, selectedName, System.StringComparison.OrdinalIgnoreCase));
                if (!stillExists && !string.IsNullOrWhiteSpace(subsJson))
                {
                    try
                    {
                        var freshSubs = JsonSerializer.Deserialize<List<SubscriptionEntry>>(GetString(KeySubscriptions) ?? "[]", JsonOptions);
                        stillExists = freshSubs?.Any(sub =>
                            sub?.Servers?.Any(srv =>
                                string.Equals(srv?.Name, selectedName, System.StringComparison.OrdinalIgnoreCase)) == true) ?? false;
                    }
                    catch { }
                }
                if (!stillExists)
                {
                    SetSelectedServerName(null);
                    global::Android.Util.Log.Info("VpnRouter.Storage",
                        "Cleared a stale server selection");
                }
            }

            if (totalRemoved > 0)
            {
                SetInt(KeyPlaceholderPruneCount, totalRemoved);
            }

            SetBool(KeyV4PlaceholderPruneDone, true);
        }
        catch (System.Exception ex)
        {
            global::Android.Util.Log.Warn("VpnRouter.Storage",
                $"PruneKnownPlaceholdersOnce threw: {ex.GetType().Name}");
        }
    }

    public static int GetPlaceholderPruneCount() => GetInt(KeyPlaceholderPruneCount, defaultValue: 0);

    public static void ClearPlaceholderPruneCount() => SetInt(KeyPlaceholderPruneCount, 0);

    public static List<VlessServerEntry> GetServers()
    {
        var json = GetString(KeyServersJson);
        var result = StorageBlobRecovery.LoadOrRecover<List<VlessServerEntry>>(
            json,
            j => JsonSerializer.Deserialize<List<VlessServerEntry>>(j, JsonOptions));

        if (result.Loaded)
            return result.Value!;

        if (result.ShouldRecover)
        {
            QuarantineBadValue(KeyServersJson, json);
            StampRecoveryNotice(
                $"server cache unreadable ({result.Reason}: {result.Detail}); reset to empty");
        }
        return new List<VlessServerEntry>();
    }

    public static bool SetServers(IEnumerable<VlessServerEntry>? servers)
    {
        try
        {
            if (servers == null)
                return SetSelectionString(KeyServersJson, null);
            var list = new List<VlessServerEntry>(servers);
            var json = JsonSerializer.Serialize(list, JsonOptions);
            return SetSelectionString(KeyServersJson, json);
        }
        catch
        {
            return false;
        }
    }

    public static string? GetSelectedServerName() => GetString(KeySelectedServerName);
    public static bool SetSelectedServerName(string? value) => SetSelectionString(KeySelectedServerName, value);

    internal static bool SelectSingleServer(VlessServerEntry server, string uri, string command) =>
        WithCommandPreferences(prefs => AndroidSubscriptionRefresh.SaveSingleServer(server, uri, command,
            key => prefs.GetString(key, null), changes => CommitUserEdit(prefs, changes), JsonOptions));

    internal static bool SelectServerLinks(IReadOnlyList<VlessServerEntry> entries, string targetUri, string command) =>
        WithCommandPreferences(prefs => AndroidSubscriptionRefresh.SaveServerLinks(entries, targetUri, command,
            key => prefs.GetString(key, null), changes => CommitUserEdit(prefs, changes), JsonOptions));

    // Accessed only under VpnRouterService.class. Never expose an unconfirmed row to Home or restore.
    private static AndroidSubscriptionRefresh.ServerSwitch? _serverSwitch;

    internal static bool IsServerSwitch(string? command) => WithCommandPreferences(_ =>
        command != null && _serverSwitch?.Command == command);

    internal static bool FinishServerSwitch(string? command) => WithCommandPreferences(_ =>
    {
        if (command == null || _serverSwitch?.Command != command) return false;
        _serverSwitch = null;
        return true;
    });

    internal static bool SelectSubscriptionServer(SubscriptionEntry source, VlessServerEntry row, string? command,
        Func<bool>? canCommitVerified = null, bool reconnect = false) => WithCommandPreferences(prefs =>
    {
        var subscriptions = GetSubscriptions();
        if (reconnect)
        {
            if (command == null || canCommitVerified != null) return false;
            var staged = AndroidSubscriptionRefresh.ServerSwitch.Stage(command, source, row, subscriptions,
                key => prefs.GetString(key, null), GetAutoSelectBestServer(), JsonOptions);
            if (staged == null) return false;
            _serverSwitch = staged;
            return true;
        }
        return AndroidSubscriptionRefresh.TrySaveFeedSelection(source, row, command, subscriptions,
            key => prefs.GetString(key, null), changes => TryCommitStrings(prefs, changes, true, canCommitVerified),
            JsonOptions, requireVerifiedSource: canCommitVerified != null,
            hasConfirmedTunnel: command == null && HasConfirmedTunnel());
    });

    internal static void ImportProfile(ConfigShareDocument doc) =>
        WithCommandPreferences(prefs =>
        {
            AndroidSubscriptionRefresh.ImportProfile(doc, key => prefs.GetString(key, null),
                changes => CommitStrings(prefs, changes), JsonOptions, GetSubscriptions());
            return true;
        });

    internal static bool SaveCustomProfile(string raw, (string? Json, string? Revision) expected) =>
        WithCommandPreferences(prefs =>
        {
            if (prefs.GetString(KeyCustomConfigJson, null) != expected.Json ||
                prefs.GetString(AndroidSubscriptionRefresh.ImportRevision, null) != expected.Revision) return false;
            AndroidSubscriptionRefresh.SaveCustomProfile(raw, key => prefs.GetString(key, null),
                changes => CommitUserEdit(prefs, changes), JsonOptions);
            return true;
        });

    public static VlessServerEntry? GetActiveServer(bool persistSelection = true) =>
        WithCommandPreferences(prefs => AndroidSubscriptionRefresh.ResolveActiveServer(GetServers(), GetSubscriptions(),
            GetConfigMode(), key => prefs.GetString(key, null),
            persistSelection ? changes => CommitStrings(prefs, changes) : null, JsonOptions));

    internal static AndroidSimpleHomeSources ReadSimpleHomeSources() =>
        WithCommandPreferences(prefs => AndroidSimpleHomeSources.Read(GetServers(), GetSubscriptions(),
            key => prefs.GetString(key, null), JsonOptions,
            legacyPin: HasLegacySubscriptionPin(prefs)));

    internal static (SubscriptionEntry? Feed, string? ImportRevision) ReadConnectSubscription() =>
        WithCommandPreferences(prefs =>
        {
            string? Read(string key) => prefs.GetString(key, null);
            return (AndroidSubscriptionRefresh.ActiveSubscription(Read, GetSubscriptions),
                Read(AndroidSubscriptionRefresh.ImportRevision));
        });

    internal static bool HasActiveSubscription() =>
        WithCommandPreferences(prefs =>
            AndroidSubscriptionRefresh.HasActiveSubscription(key => prefs.GetString(key, null), GetSubscriptions));

    internal static bool HasRetiredSelection() =>
        WithCommandPreferences(prefs => HasRetiredSelection(prefs));

    private static bool HasRetiredSelection(ISharedPreferences prefs) =>
        AndroidSubscriptionRefresh.HasRetiredSelection(GetServers(), GetSubscriptions(),
            GetConfigMode(), key => prefs.GetString(key, null));

    internal static bool HasRestorableTunnel() => WithCommandPreferences(CanRestore);

    private static bool CanRestore(ISharedPreferences prefs) =>
        prefs.GetBoolean(KeySuperStrictMode, false) == prefs.GetBoolean("last_good_super_strict_mode", false) &&
        AndroidSubscriptionRefresh.CanRestore(key => prefs.GetString(key, null),
            GetAutoSelectBestServer(), JsonOptions);

    internal static bool TryDispatchTileStart(Action<string> dispatch, Action<string> verify) =>
        WithCommandPreferences(prefs => ReadSimpleHomeSources().TryStartFromTile(
            () => CanRestore(prefs), ReserveUiCommand, dispatch, verify));

    private static readonly RestoreCheck RestoreSourceCheck = new();
    private static readonly SwitchCheck ServerSwitchCheck = new();

    internal static void RegisterRestoreSourceCheck()
    {
        var service = AndroidSingBoxRuntime.ServiceClassReference;
        var field = JniEnvironment.StaticFields.GetStaticFieldID(service, "restoreSourceCheck", "Ljava/util/concurrent/Callable;");
        JniEnvironment.StaticFields.SetStaticObjectField(service, field, RestoreSourceCheck.PeerReference);
        var check = JniEnvironment.StaticFields.GetStaticFieldID(service, "serverSwitchCheck", "Ljava/util/concurrent/Callable;");
        JniEnvironment.StaticFields.SetStaticObjectField(service, check, ServerSwitchCheck.PeerReference);
    }

    // The service asks under the same monitor before teardown and at publication. Keep
    // the selection values inside this process, out of intents and persisted staging keys.
    private sealed class SwitchCheck : Java.Lang.Object, Java.Util.Concurrent.ICallable
    {
        public Java.Lang.Object? Call()
        {
            try
            {
                return WithCommandPreferences<Java.Lang.Object?>(prefs =>
                {
                    var staged = _serverSwitch;
                    if (staged == null || !staged.IsCurrent(key => prefs.GetString(key, null), GetAutoSelectBestServer()))
                        return null;
                    var result = new global::Android.OS.Bundle();
                    result.PutString(UiCommandKey, staged.Command);
                    result.PutString(AndroidSubscriptionRefresh.RestoreSourceExtra, staged.Source);
                    var values = new global::Android.OS.Bundle();
                    foreach (var (key, value) in staged.Changes) values.PutString(key, value);
                    result.PutBundle("selection", values);
                    return result;
                });
            }
            catch (Exception) { return null; }
        }
    }

    private sealed class RestoreCheck : Java.Lang.Object, Java.Util.Concurrent.ICallable
    {
        public Java.Lang.Object? Call()
        {
            try
            {
                var source = WithCommandPreferences(prefs => AndroidSubscriptionRefresh.CurrentRestoreSource(
                    key => prefs.GetString(key, null), GetAutoSelectBestServer(), JsonOptions));
                return source == null ? null : new Java.Lang.String(source);
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Warn("VpnRouter", $"Could not check the saved VPN source ({ex.GetType().Name})");
                return null;
            }
        }
    }

    internal static VlessServerEntry? GetActiveServer(string command) =>
        WithCommandPreferences(prefs =>
        {
            var staged = _serverSwitch?.Command == command ? _serverSwitch : null;
            string? Stored(string key) => prefs.GetString(key, null);
            string? Read(string key) => staged == null ? Stored(key) : staged.Read(key, Stored);
            if (staged != null && !staged.IsCurrent(Stored, GetAutoSelectBestServer())) return null;
            return AndroidSubscriptionRefresh.ResolveForConnect(command, GetServers(), staged?.Feeds ?? GetSubscriptions(),
                staged == null ? GetConfigMode() : "subscribe", Read, changes => CommitStrings(prefs, changes), JsonOptions);
        });

    internal static AndroidSubscriptionRefresh.FeedRow? SelectedSubscriptionRow() =>
        WithCommandPreferences(prefs =>
        {
            string? Read(string key) => prefs.GetString(key, null);
            return AndroidSubscriptionRefresh.ReadMode(Read) == "subscribe" && AndroidSubscriptionRefresh.ReadRetainedManual(Read) == null
                ? AndroidSubscriptionRefresh.FindFeedRow(GetSubscriptions(), Read) : null;
        });

    internal static AndroidSubscriptionRefresh.AutoPickSource ReadAutoPickSource() =>
        WithCommandPreferences(prefs => AndroidSubscriptionRefresh.ReadAutoPickSource(
            key => prefs.GetString(key, null), GetSubscriptions, GetDpiBypassMode()));

    internal static (string? RestoreSource, Func<SingBoxConfig, string> DescribeSources) PrepareServerPool(
        VlessConfig config, VlessServerEntry selected, Action<ConnectionReportTarget?>? captureTarget = null,
        string? command = null) =>
        WithCommandPreferences(prefs =>
        {
            var staged = _serverSwitch?.Command == command ? _serverSwitch : null;
            string? Stored(string key) => prefs.GetString(key, null);
            string? Read(string key) => staged == null ? Stored(key) : staged.Read(key, Stored);
            var subscriptions = staged?.Feeds ?? GetSubscriptions();
            var source = AndroidSubscriptionRefresh.PreparePool(config, selected, GetServers(), subscriptions,
                staged == null ? GetConfigMode() : "subscribe", Read, JsonOptions, staged == null && GetAutoSelectBestServer());
            if (staged != null && (source != staged.Source || !staged.IsCurrent(Stored, GetAutoSelectBestServer())))
                throw new InvalidOperationException("The selected VPN route changed.");
            return (source, AndroidSubscriptionRefresh.CaptureSources(config.Servers[0], subscriptions, Read, captureTarget));
        });

    internal static bool TryDispatchPreparedConnect(string command, string sources, Action dispatch) =>
        WithCommandPreferences(prefs =>
        {
            string? Read(string key) => prefs.GetString(key, null);
            if (!AndroidSubscriptionRefresh.SavePreparedConnect(command, sources, GetSubscriptions, Read,
                changes => CommitStrings(prefs, changes))) return false;
            dispatch();
            return true;
        });

    public static string? GetLanguage() => GetString(KeyLanguage);
    public static bool SetLanguage(string? value) => SetString(KeyLanguage, value);

    public static string GetTheme() =>
        ValidateOrDefault(KeyTheme, GetString(KeyTheme), AllowedThemes, "light");
    public static bool SetTheme(string? value) => SetString(KeyTheme, value);

    private const string KeyPerAppMode = "per_app_mode";
    private const string KeyPerAppPackages = "per_app_packages";
    private const string KeyPerAppLastMode = "per_app_last_mode";

    public static string GetPerAppMode()
    {
        var raw = GetString(KeyPerAppMode);
        var normalized = VPNRouter.Core.Models.PerAppFilterMode.Normalize(raw);
        if (!string.IsNullOrWhiteSpace(raw) &&
            !string.Equals(raw, normalized, StringComparison.OrdinalIgnoreCase))
        {
            QuarantineBadValue(KeyPerAppMode, raw);
            StampRecoveryNotice(
                $"per-app filter mode '{raw}' unknown; reset to '{normalized}'");
            SetString(KeyPerAppMode, normalized);
        }
        return normalized;
    }
    public static bool SetPerAppMode(string? value) => SetString(KeyPerAppMode, value);

    public static string GetPerAppLastMode() =>
        VPNRouter.Core.Models.PerAppFilterMode.ResolveLastMode(GetString(KeyPerAppLastMode));
    public static bool SetPerAppLastMode(string? value) => SetString(KeyPerAppLastMode, value);

    public static List<string> GetPerAppPackages()
    {
        var json = GetString(KeyPerAppPackages);
        var result = StorageBlobRecovery.LoadOrRecover<List<string>>(
            json,
            j => JsonSerializer.Deserialize<List<string>>(j, JsonOptions));

        if (result.Loaded)
            return result.Value!;

        if (result.ShouldRecover)
        {
            QuarantineBadValue(KeyPerAppPackages, json);
            StampRecoveryNotice(
                $"per-app package list unreadable ({result.Reason}: {result.Detail}); reset to empty");
        }
        return new List<string>();
    }

    internal static AndroidAppPickerDraft ReadAppPickerDraft() => WithCommandPreferences(_ =>
        new AndroidAppPickerDraft(GetPerAppMode(), GetPerAppLastMode(), GetPerAppPackages(), SubscriptionImportRevision));

    internal static bool IsCurrentPickerDraft(AndroidAppPickerDraft draft) => WithCommandPreferences(prefs =>
        draft.MatchesSaved(GetPerAppMode(), GetPerAppPackages(), prefs.GetString(AndroidSubscriptionRefresh.ImportRevision, null)));

    internal static bool SavePickerDraft(AndroidAppPickerDraft draft) =>
        SavePerAppSelectionCore(draft.Mode, draft.Packages, true, draft);

    public static bool SavePerAppSelection(string mode, IEnumerable<string> packages, bool rememberPickerMode = false) =>
        SavePerAppSelectionCore(mode, packages, rememberPickerMode, null);

    private static bool SavePerAppSelectionCore(string mode, IEnumerable<string> packages, bool rememberPickerMode,
        AndroidAppPickerDraft? expected)
    {
        try
        {
            var json = JsonSerializer.Serialize(new List<string>(packages), JsonOptions);
            return WithCommandPreferences(prefs =>
            {
                if (expected != null && !expected.MatchesSaved(GetPerAppMode(), GetPerAppPackages(),
                    prefs.GetString(AndroidSubscriptionRefresh.ImportRevision, null))) return false;
                using var editor = prefs.Edit();
                using var revert = prefs.Edit();
                if (editor == null || revert == null) return false;
                void Set(string key, string value)
                {
                    revert.PutString(key, prefs.GetString(key, null));
                    editor.PutString(key, value);
                }
                Set(KeyPerAppPackages, json);
                Set(KeyPerAppMode, mode);
                if (rememberPickerMode) Set(KeyPerAppLastMode, mode);
                // Android changes the in-memory map even when the disk write fails.
                // Restore it before a service start or a tile can observe a failed save.
                bool saved = false;
                try { return saved = editor.Commit(); }
                finally { if (!saved) revert.Apply(); }
            });
        }
        catch { return false; }
    }

    private const string KeyRoutingMode = "routing_mode";
    private const string KeyBypassRussianTraffic = "bypass_ru";
    private const string KeyBlockOnVpnFail = "block_on_vpn_fail";
    private const string KeyDnsStrategy = "dns_strategy";
    private const string KeyBlockAds = "block_ads";
    internal const string KeySuperStrictMode = "super_strict_mode";
    private const string KeyAutoSelectBest = "auto_select_best_server";
    private const string KeyPostNotifPrompt = "post_notif_prompt_shown";
    private const string KeyAlwaysOnPrompt = "alwayson_lockdown_prompt_shown";
    private const string KeyExternalControl = "external_control_enabled";
    private const string KeyUpdateChannel = "update_channel";
    private const string KeyAutostartVpn = "autostart_vpn";
    private const string KeyAutostartZapret = "autostart_zapret";
    private const string KeyAutostartTgProxy = "autostart_tgproxy";

    private const string KeyAutoReconnectOnNetworkChange = "auto_reconnect_on_network_change";

    private const string KeyBatteryOptPromptShown = "battery_opt_prompt_shown";
    private const string KeyBatteryOptLastPrompt = "battery_opt_last_prompt";

    private static readonly HashSet<string> AllowedRoutingModes =
        new(StringComparer.OrdinalIgnoreCase) { "split", "full" };
    private static readonly HashSet<string> AllowedDnsStrategies =
        new(StringComparer.OrdinalIgnoreCase) { "ipv4_only", "ipv6_only", "prefer_ipv4", "prefer_ipv6", "default" };
    private static readonly HashSet<string> AllowedUpdateChannels =
        new(StringComparer.OrdinalIgnoreCase) { "stable", "experimental" };
    private static readonly HashSet<string> AllowedThemes =
        new(StringComparer.OrdinalIgnoreCase) { "light", "dark", "system" };

    public static string GetRoutingMode() =>
        VPNRouter.Core.Models.PerAppFilterMode.RoutingModeFor(GetPerAppMode());

    public static bool SetRoutingMode(string value)
    {
        var newPerAppMode = VPNRouter.Core.Models.PerAppFilterMode.PerAppModeForRoutingChange(
            value, GetPerAppMode(), GetPerAppLastMode());
        return newPerAppMode is null || CommitSetting(KeyPerAppMode, newPerAppMode);
    }

    public static bool GetBypassRussianTraffic() => GetBool(KeyBypassRussianTraffic, defaultValue: true);
    public static bool SetBypassRussianTraffic(bool value) => CommitToggle(KeyBypassRussianTraffic, value);

    public static bool GetSuperStrictMode() => GetBool(KeySuperStrictMode, defaultValue: false);
    public static bool SetSuperStrictMode(bool value)
    {
        try
        {
            return WithCommandPreferences(prefs =>
            {
                using var editor = prefs.Edit();
                if (editor == null) return false;
                // Invalidate any in-flight preparation made under the old routing policy.
                editor.PutString(UiCommandKey, Guid.NewGuid().ToString("N"));
                editor.PutBoolean(KeySuperStrictMode, value);
                editor.Apply();
                return true;
            });
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("VpnRouter", $"VPN policy update failed ({ex.GetType().Name})");
            return false;
        }
    }

    public static bool GetBlockOnVpnFail() => GetBool(KeyBlockOnVpnFail, defaultValue: false);
    public static bool SetBlockOnVpnFail(bool value) => SetBool(KeyBlockOnVpnFail, value);

    public static string GetDnsStrategy() =>
        ValidateOrDefault(KeyDnsStrategy, GetString(KeyDnsStrategy), AllowedDnsStrategies, "ipv4_only");
    public static bool SetDnsStrategy(string value) => CommitSetting(KeyDnsStrategy, value);

    public static bool GetBlockAds() => GetBool(KeyBlockAds, defaultValue: false);
    public static bool SetBlockAds(bool value) => CommitToggle(KeyBlockAds, value);

    public static bool GetAutoSelectBestServer() => GetBool(KeyAutoSelectBest, defaultValue: false);
    public static bool SetAutoSelectBestServer(bool value)
    {
        try
        {
            return WithCommandPreferences(prefs => TryCommitStrings(prefs, new Dictionary<string, string?>(),
                pinServer: false, canCommitVerified: null, autoSelect: value));
        }
        catch { return false; }
    }

    public static bool GetPostNotifPromptShown() => GetBool(KeyPostNotifPrompt, defaultValue: false);
    public static bool SetPostNotifPromptShown(bool value) => SetBool(KeyPostNotifPrompt, value);

    public static bool GetAlwaysOnPromptShown() => GetBool(KeyAlwaysOnPrompt, defaultValue: false);
    public static bool SetAlwaysOnPromptShown(bool value) => SetBool(KeyAlwaysOnPrompt, value);

    // The receiver must deny access on a read error. The UI must distinguish
    // that error from a saved revocation.
    internal static bool? ReadExternalControl()
    {
        try { return WithCommandPreferences(prefs => prefs.GetBoolean(KeyExternalControl, false)); }
        catch { return null; }
    }

    public static bool GetExternalControlEnabled() => ReadExternalControl() == true;
    public static bool SetExternalControlEnabled(bool value) => CommitToggle(KeyExternalControl, value);

    private static bool CommitSetting(string key, string value)
    {
        try
        {
            return WithCommandPreferences(prefs =>
            {
                CommitUserEdit(prefs, new Dictionary<string, string?> { [key] = value });
                return true;
            });
        }
        catch { return false; }
    }

    private static bool CommitToggle(string key, bool value)
    {
        try
        {
            return WithCommandPreferences(prefs =>
            {
                using var editor = prefs.Edit();
                using var revert = prefs.Edit();
                if (editor == null || revert == null) return false;
                if (prefs.Contains(key)) revert.PutBoolean(key, prefs.GetBoolean(key, false));
                else revert.Remove(key);
                editor.PutBoolean(key, value);
                bool saved = false;
                try { return saved = editor.Commit(); }
                finally { if (!saved) revert.Apply(); }
            });
        }
        catch { return false; }
    }

    public static string GetUpdateChannel() =>
        ValidateOrDefault(KeyUpdateChannel, GetString(KeyUpdateChannel), AllowedUpdateChannels, "stable");
    public static bool SetUpdateChannel(string value) => CommitSetting(KeyUpdateChannel, value);

    public static bool GetAutostartVpn() => GetBool(KeyAutostartVpn, defaultValue: false);
    public static bool SetAutostartVpn(bool value) => SetBool(KeyAutostartVpn, value);

    public static bool GetAutostartZapret() => GetBool(KeyAutostartZapret, defaultValue: false);
    public static bool SetAutostartZapret(bool value) => SetBool(KeyAutostartZapret, value);

    public static bool GetAutostartTgProxy() => GetBool(KeyAutostartTgProxy, defaultValue: false);
    public static bool SetAutostartTgProxy(bool value) => SetBool(KeyAutostartTgProxy, value);

    private const string KeyDpiBypassMode = "dpi_bypass_mode";
    private static readonly HashSet<string> AllowedDpiBypassModes =
        new(StringComparer.OrdinalIgnoreCase) { "off", "standard", "aggressive" };

    public static string GetDpiBypassMode() =>
        ValidateOrDefault(KeyDpiBypassMode, GetString(KeyDpiBypassMode), AllowedDpiBypassModes, "off");
    public static bool SetDpiBypassMode(string value) => SetString(KeyDpiBypassMode, value);

    private const string KeyActiveProfile = "active_profile";

    public static bool SetActiveProfile(string? value) => SetString(KeyActiveProfile, value);

    public static bool GetAutoReconnectOnNetworkChange() =>
        GetBool(KeyAutoReconnectOnNetworkChange, defaultValue: true);
    public static bool SetAutoReconnectOnNetworkChange(bool value) =>
        SetBool(KeyAutoReconnectOnNetworkChange, value);

    public static bool GetBatteryOptPromptShown() =>
        GetBool(KeyBatteryOptPromptShown, defaultValue: false);
    public static bool SetBatteryOptPromptShown(bool value) =>
        SetBool(KeyBatteryOptPromptShown, value);

    public static string? GetBatteryOptLastPrompt() => GetString(KeyBatteryOptLastPrompt);
    public static bool SetBatteryOptLastPrompt(string value) => SetString(KeyBatteryOptLastPrompt, value);

    private const string KeyPublicActiveSubTab = "public_active_sub_tab";

    public static bool GetPublicActiveSubTabIsSaved() =>
        GetBool(KeyPublicActiveSubTab, defaultValue: false);
    public static bool SetPublicActiveSubTabIsSaved(bool value) =>
        SetBool(KeyPublicActiveSubTab, value);

    private const string KeyAdvancedActiveTab = "advanced_active_tab";

    public static bool SetAdvancedActiveTab(string tabName)
        => SetString(KeyAdvancedActiveTab, tabName ?? "Servers");

    private const string KeySettingsActiveSubSection = "settings_active_subsection";
    internal const int UpdatesSettingsSubSection = 4;

    public static int GetSettingsActiveSubSection()
    {
        var raw = GetString(KeySettingsActiveSubSection);
        if (string.IsNullOrEmpty(raw)) return 0;
        if (!int.TryParse(raw, out var idx) || idx < 0 || idx > 5) return 0;
#if VPNROUTER_PLAY
        if (idx == UpdatesSettingsSubSection) return 0;
#endif
        return idx;
    }

    public static bool SetSettingsActiveSubSection(int index)
        => SetString(KeySettingsActiveSubSection, index.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private const string KeyApplicationsActiveCategory = "applications_active_category";
    private const string KeyCustomCategoriesJson = "custom_categories_json";

    public static string? GetApplicationsActiveCategory()
        => GetString(KeyApplicationsActiveCategory);
    public static bool SetApplicationsActiveCategory(string? id)
        => SetString(KeyApplicationsActiveCategory, id);

    public static List<CustomCategory> GetCustomCategories()
    {
        var json = GetString(KeyCustomCategoriesJson);
        var result = StorageBlobRecovery.LoadOrRecover<List<CustomCategory>>(
            json,
            j => JsonSerializer.Deserialize<List<CustomCategory>>(j, JsonOptions));

        if (result.Loaded) return result.Value!;

        if (result.ShouldRecover)
        {
            QuarantineBadValue(KeyCustomCategoriesJson, json);
            StampRecoveryNotice(
                $"custom categories cache unreadable ({result.Reason}: {result.Detail}); reset to empty");
        }
        return new List<CustomCategory>();
    }

    internal static bool SaveCategoryEdit(IReadOnlyList<CustomCategory> expected,
        IReadOnlyList<CustomCategory> next, string active, string? revision)
    {
        try
        {
            return WithCommandPreferences(prefs =>
            {
                if (prefs.GetString(AndroidSubscriptionRefresh.ImportRevision, null) != revision) return false;
                var json = prefs.GetString(KeyCustomCategoriesJson, null);
                var current = string.IsNullOrWhiteSpace(json) ? new List<CustomCategory>() :
                    JsonSerializer.Deserialize<List<CustomCategory>>(json, JsonOptions);
                if (!AndroidPickerCategories.Same(current, expected)) return false;
                CommitUserEdit(prefs, new Dictionary<string, string?>
                {
                    [KeyCustomCategoriesJson] = JsonSerializer.Serialize(next.ToList(), JsonOptions),
                    [KeyApplicationsActiveCategory] = active,
                });
                return true;
            });
        }
        catch
        {
            return false;
        }
    }

    private const string KeyServerTestResults = "server_test_results";

    public sealed class ServerTestResultDto
    {
        [JsonPropertyName("status")]
        public int Status { get; set; }
        [JsonPropertyName("latency_ms")]
        public int LatencyMs { get; set; }
        [JsonPropertyName("last_tested_at")]
        public DateTimeOffset LastTestedAt { get; set; }
        [JsonPropertyName("error")]
        public string? Error { get; set; }
    }

    public static string BuildServerKey(VlessServerEntry srv)
        => $"{srv.Server}:{srv.Port}:{srv.Uuid}:{srv.Flow}";

    public static Dictionary<string, ServerTestResultDto> GetServerTestResults()
    {
        var json = GetString(KeyServerTestResults);
        var result = StorageBlobRecovery.LoadOrRecover<Dictionary<string, ServerTestResultDto>>(
            json,
            j => JsonSerializer.Deserialize<Dictionary<string, ServerTestResultDto>>(j, JsonOptions));

        if (result.Loaded)
            return new Dictionary<string, ServerTestResultDto>(result.Value!, System.StringComparer.OrdinalIgnoreCase);

        if (result.ShouldRecover)
        {
            QuarantineBadValue(KeyServerTestResults, json);
            StampRecoveryNotice(
                $"server test history unreadable ({result.Reason}: {result.Detail}); reset to empty");
        }
        return new Dictionary<string, ServerTestResultDto>(System.StringComparer.OrdinalIgnoreCase);
    }

    public static bool SetServerTestResults(Dictionary<string, ServerTestResultDto>? results)
    {
        try
        {
            if (results is null || results.Count == 0)
                return SetString(KeyServerTestResults, null);
            var cutoff = DateTimeOffset.UtcNow.AddDays(-7);
            var pruned = new Dictionary<string, ServerTestResultDto>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in results)
            {
                if (kvp.Value.LastTestedAt < cutoff) continue;
                pruned[kvp.Key] = kvp.Value;
            }
            const int MaxEntries = 300;
            if (pruned.Count > MaxEntries)
            {
                var ordered = new List<KeyValuePair<string, ServerTestResultDto>>(pruned);
                ordered.Sort((a, b) => b.Value.LastTestedAt.CompareTo(a.Value.LastTestedAt));
                pruned = new Dictionary<string, ServerTestResultDto>(System.StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < MaxEntries; i++) pruned[ordered[i].Key] = ordered[i].Value;
            }
            var json = JsonSerializer.Serialize(pruned, JsonOptions);
            return SetString(KeyServerTestResults, json);
        }
        catch
        {
            return false;
        }
    }

    private static string? GetString(string key)
    {
        try
        {
            var ctx = Application.Context;
            if (ctx == null) return null;
            var prefs = ctx.GetSharedPreferences(PrefsName, FileCreationMode.Private);
            var v = prefs?.GetString(key, null);
            return string.IsNullOrWhiteSpace(v) ? null : v;
        }
        catch
        {
            return null;
        }
    }

    private static bool SetString(string key, string? value)
    {
        try
        {
            var ctx = Application.Context;
            if (ctx == null) return false;
            var prefs = ctx.GetSharedPreferences(PrefsName, FileCreationMode.Private);
            if (prefs == null) return false;
            using var editor = prefs.Edit();
            if (editor == null) return false;
            if (string.IsNullOrWhiteSpace(value))
                editor.Remove(key);
            else
                editor.PutString(key, value);
            editor.Apply();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool GetBool(string key, bool defaultValue)
    {
        try
        {
            var ctx = Application.Context;
            if (ctx == null) return defaultValue;
            var prefs = ctx.GetSharedPreferences(PrefsName, FileCreationMode.Private);
            return prefs?.GetBoolean(key, defaultValue) ?? defaultValue;
        }
        catch
        {
            return defaultValue;
        }
    }

    private static bool SetBool(string key, bool value)
    {
        try
        {
            var ctx = Application.Context;
            if (ctx == null) return false;
            var prefs = ctx.GetSharedPreferences(PrefsName, FileCreationMode.Private);
            if (prefs == null) return false;
            using var editor = prefs.Edit();
            if (editor == null) return false;
            editor.PutBoolean(key, value);
            editor.Apply();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static int GetInt(string key, int defaultValue)
    {
        try
        {
            var ctx = Application.Context;
            if (ctx == null) return defaultValue;
            var prefs = ctx.GetSharedPreferences(PrefsName, FileCreationMode.Private);
            return prefs?.GetInt(key, defaultValue) ?? defaultValue;
        }
        catch
        {
            return defaultValue;
        }
    }

    private static bool SetInt(string key, int value)
    {
        try
        {
            var ctx = Application.Context;
            if (ctx == null) return false;
            var prefs = ctx.GetSharedPreferences(PrefsName, FileCreationMode.Private);
            if (prefs == null) return false;
            using var editor = prefs.Edit();
            if (editor == null) return false;
            editor.PutInt(key, value);
            editor.Apply();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static readonly object _recoveryLock = new();
    private static string? _lastRecoveryNotice;

    public static string? LastRecoveryNotice
    {
        get { lock (_recoveryLock) return _lastRecoveryNotice; }
    }

    public static string? ConsumeRecoveryNotice()
    {
        lock (_recoveryLock)
        {
            var n = _lastRecoveryNotice;
            _lastRecoveryNotice = null;
            return n;
        }
    }

    private static void StampRecoveryNotice(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        try
        {
            global::Android.Util.Log.Warn("VpnRouter.SelfRepair", "Recovered an invalid preference");
        }
        catch { }

        lock (_recoveryLock)
        {
            _lastRecoveryNotice = string.IsNullOrEmpty(_lastRecoveryNotice)
                ? message
                : $"{_lastRecoveryNotice}; {message}";
        }
    }

    private static string ValidateOrDefault(
        string key, string? raw, HashSet<string> allowed, string defaultValue)
    {
        if (string.IsNullOrWhiteSpace(raw)) return defaultValue;
        var match = allowed.FirstOrDefault(v =>
            string.Equals(v, raw, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(match)) return match!;

        QuarantineBadValue(key, raw);
        StampRecoveryNotice(
            $"setting '{key}' had unknown value '{raw}'; reset to '{defaultValue}'");
        SetString(key, defaultValue);
        return defaultValue;
    }

    private static void QuarantineBadValue(string key, string? value)
    {
        if (string.IsNullOrEmpty(value)) return;
        try
        {
            var ts = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
            var quarantineKey = $"{key}__corrupt_{ts}";
            SetString(quarantineKey, value);
        }
        catch (Exception ex)
        {
            try
            {
                global::Android.Util.Log.Warn("VpnRouter.SelfRepair",
                    $"quarantine of '{key}' failed: {ex.GetType().Name}");
            }
            catch { }
        }
    }

    public static int RepairAllOnLoad()
    {
        try
        {
            var enumKeys = new List<AndroidStorageSane.EnumKeySpec>
            {
                new(KeyRoutingMode, AllowedRoutingModes, "split"),
                new(KeyDnsStrategy, AllowedDnsStrategies, "ipv4_only"),
                new(KeyUpdateChannel, AllowedUpdateChannels, "stable"),
                new(KeyTheme, AllowedThemes, "light"),
                new(KeyDpiBypassMode, AllowedDpiBypassModes, "off"),
            };

            var outcome = AndroidStorageSane.RepairAllOnLoad(
                get: GetString,
                set: (k, v) => { SetString(k, v); },
                enumKeys: enumKeys,
                quarantine: QuarantineBadValue);

            foreach (var change in outcome.Changes)
                StampRecoveryNotice(change);

            return outcome.Changes.Count;
        }
        catch (Exception ex)
        {
            try
            {
                global::Android.Util.Log.Warn("VpnRouter.SelfRepair",
                    $"RepairAllOnLoad failed: {ex.GetType().Name}");
            }
            catch { }
            return 0;
        }
    }

    private const string KeySafeModeBannerPending = "safe_mode_banner_pending";

    public static void QueueSafeModeBannerForUi() => SetBool(KeySafeModeBannerPending, true);

    public static bool ConsumeSafeModeBanner()
    {
        if (!GetBool(KeySafeModeBannerPending, defaultValue: false)) return false;
        try { SetBool(KeySafeModeBannerPending, false); }
        catch { }
        return true;
    }

    private const string KeySafeModeOnNextLaunch = "safe_mode_on_next_launch";

    public static bool SetSafeModeOnNextLaunch(bool value)
        => SetBool(KeySafeModeOnNextLaunch, value);
}

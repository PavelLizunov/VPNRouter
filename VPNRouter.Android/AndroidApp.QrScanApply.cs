#nullable enable

using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Android;

public partial class AndroidApp
{
    private async Task ApplyScannedTextAsync(string? scanned, string command)
    {
        if (!AndroidStorage.IsCurrentUiCommand(command) || string.IsNullOrWhiteSpace(scanned)) return;
        var trimmed = scanned.Trim();
        var lowered = trimmed.ToLowerInvariant();

        if (AndroidSubscriptionRefresh.IsRetiredUri(trimmed))
        {
            ShowMenuFeedback(Localization.RetiredTransport);
            return;
        }

        if (lowered.StartsWith("naive://") ||
            lowered.StartsWith("naive+https://") ||
            lowered.StartsWith("naive+quic://"))
        {
            ShowMenuFeedback(Localization.SmpQrNaiveUnsupportedAndroid);
            return;
        }

        if (lowered.StartsWith("vless://") ||
            lowered.StartsWith("vmess://") ||
            lowered.StartsWith("hy2://") ||
            lowered.StartsWith("hysteria2://") ||
            lowered.StartsWith("tuic://") ||
            lowered.StartsWith("ss://") ||
            NativeTransportUriParser.HasScheme(trimmed))
        {
            ApplyScannedServerUri(trimmed, command);
            return;
        }

        if (lowered.StartsWith("http://") || lowered.StartsWith("https://"))
        {
            await ApplyScannedSubscriptionUrlAsync(trimmed, command);
            return;
        }

        ShowMenuFeedback(Localization.SmpQrUnsupportedScheme);
    }

    private void ApplyScannedServerUri(string uri, string command)
    {
        VlessServerEntry parsed;
        try
        {
            parsed = ServerUriParser.Parse(uri);
        }
        catch (PlaceholderConfigException ex)
        {
            global::Android.Util.Log.Warn("VpnRouter.QrScan",
                $"ApplyScannedServerUri: placeholder rejected — field={ex.OffendingField} value={ex.OffendingValue}");
            ShowMenuFeedback(Localization.PlaceholderCredentialRejected);
            return;
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("VpnRouter.QrScan",
                $"ApplyScannedServerUri: parse failed — {ex.GetType().Name}: {ex.Message}");
            ShowMenuFeedback(Localization.SmpQrUnsupportedScheme);
            return;
        }

        try
        {
            if (!AndroidStorage.SelectSingleServer(parsed, uri, command)) return;
        }
        catch (Exception)
        {
            ShowMenuFeedback(Localization.FcApplyFailed);
            return;
        }

        RefreshConfigModeUiFromStorage();
        ShowMenuFeedback(Localization.SmpQrConnecting);
        CloseAdvancedShell();
        UpdateConfigSummary();

        Dispatcher.UIThread.Post(() =>
        {
            MainActivity.Instance?.RequestConnect(command);
        }, DispatcherPriority.Background);
    }

    // This download precedes RequestConnect and its consent gate. A second
    // tap on the same input must not supersede it and enqueue another fetch.
    private (string Url, string Command, bool FromInput)? _loadingSubscription;

    private bool WantsSubscription(string command) =>
        _loadingSubscription is { } pending && pending.Command == command &&
        (!pending.FromInput || _serverInput?.Text?.Trim() == pending.Url);

    private bool LoadingSubscription =>
        _loadingSubscription is { } pending && WantsSubscription(pending.Command) &&
        AndroidStorage.IsCurrentUiCommand(pending.Command);

    private async Task ApplyScannedSubscriptionUrlAsync(string url, string? reserved = null)
    {
        if (!AndroidSubscriptionRefresh.IsSubscriptionUrl(url))
        {
            ShowMenuFeedback(Strings.AndroidInvalidSubscriptionUrl);
            return;
        }
        if (reserved == null && _loadingSubscription?.Url == url && LoadingSubscription) return;
        var command = reserved ?? ReserveConnectCommand();
        if (command == null || !AndroidStorage.IsCurrentUiCommand(command)) return;
        if (AndroidStorage.HasRetiredSelection() && url == AndroidStorage.SavedServerInput())
        {
            ShowMenuFeedback(Localization.RetiredTransport);
            return;
        }
        var fromInput = _inputCard?.IsVisible == true && _serverInput != null;
        if (fromInput) _serverInput!.Text = url;
        var subs = AndroidStorage.GetSubscriptions();

        var selectedId = AndroidStorage.SelectedSubscriptionId;
        var entry = subs.FirstOrDefault(s => s != null && s.Url == url && s.Id == selectedId)
            ?? subs.FirstOrDefault(s => s != null && s.Url == url);
        if (entry is null)
        {
            var name = ExtractDisplayNameFromUrl(url, fallback: $"Sub {subs.Count + 1}");
            entry = new SubscriptionEntry
            {
                Name = name,
                Url = url,
                Enabled = false,
            };
            var retryId = HasSavedSimpleConfig() ? null : entry.Id;
            if (!AndroidStorage.EditSubscriptions(feeds => { feeds.Add(entry); return true; }, retryId))
            {
                ShowMenuFeedback(Strings.AndroidProfileSaveFailed);
                return;
            }
            if (retryId != null) _boundServerInput = url;
            _subs = AndroidStorage.GetSubscriptions();
            RebuildSubsList();
        }

        _loadingSubscription = (url, command, fromInput);
        RefreshHomeConnectEnabled();
        ShowMenuFeedback(Localization.SmpQrSubscriptionFetching);
        int fetchedCount;
        try
        {
            fetchedCount = await RefreshStoredSubscriptionAsync(entry, command);
            if (!WantsSubscription(command)) return;
        }
        catch (AndroidSubscriptionRefresh.RetiredTransportException)
        {
            if (WantsSubscription(command) && AndroidStorage.IsCurrentUiCommand(command)) ShowMenuFeedback(Localization.RetiredTransport);
            return;
        }
        catch (Exception ex) when (ex is UnsupportedSubscriptionChainException or UnsupportedServerOptionException)
        {
            if (WantsSubscription(command) && AndroidStorage.IsCurrentUiCommand(command)) ShowMenuFeedback(ex.Message);
            return;
        }
        catch (Exception)
        {
            global::Android.Util.Log.Warn("VpnRouter.QrScan",
                "Subscription refresh or save failed");
            if (WantsSubscription(command) && AndroidStorage.IsCurrentUiCommand(command)) ShowMenuFeedback(Localization.SmpQrSubscriptionFailed);
            return;
        }
        finally
        {
            if (_loadingSubscription?.Command == command)
            {
                _loadingSubscription = null;
                RefreshHomeConnectEnabled();
            }
        }

        if (!AndroidStorage.IsCurrentUiCommand(command)) return;
        if (fetchedCount == 0)
        {
            ShowMenuFeedback(Strings.AndroidSubscriptionUnavailable);
            return;
        }

        _ccMode = "subscribe";
        ApplyCcModeVisuals();
        RefreshConfigModeUiFromStorage();
        ShowMenuFeedback(Localization.ButtonConnecting);
        CloseAdvancedShell();
        UpdateConfigSummary();

        Dispatcher.UIThread.Post(() =>
        {
            MainActivity.Instance?.RequestConnect(command);
        }, DispatcherPriority.Background);
    }

    private static string ExtractDisplayNameFromUrl(string url, string fallback)
    {
        try
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var u))
            {
                var host = u.Host;
                if (!string.IsNullOrWhiteSpace(host)) return host;
            }
        }
        catch { }
        return fallback;
    }
}

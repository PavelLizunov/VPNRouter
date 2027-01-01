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
    // This download precedes RequestConnect and its consent gate. A second
    // tap on the same input must not supersede it and enqueue another fetch.
    private (string Url, string Command, bool FromInput)? _loadingSubscription;

    private bool WantsSubscription(string command) =>
        _loadingSubscription is { } pending && pending.Command == command &&
        (!pending.FromInput || _serverInput?.Text?.Trim() == pending.Url);

    private bool LoadingSubscription =>
        _loadingSubscription is { } pending && WantsSubscription(pending.Command) &&
        AndroidStorage.IsCurrentUiCommand(pending.Command);

    private async Task ConnectSubscriptionAsync(string url)
    {
        if (!AndroidSubscriptionRefresh.IsSubscriptionUrl(url))
        {
            ShowMenuFeedback(Strings.AndroidInvalidSubscriptionUrl);
            return;
        }
        if (_loadingSubscription?.Url == url && LoadingSubscription) return;
        var command = ReserveConnectCommand();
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
            ReloadSubscriptions();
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
                UpdateConfigSummary();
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

        Dispatcher.UIThread.Post(() =>
        {
            if (AndroidStorage.IsCurrentUiCommand(command)) MainActivity.Instance?.RequestConnect(command);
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

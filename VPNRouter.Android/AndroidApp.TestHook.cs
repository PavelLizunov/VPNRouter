#if VPNROUTER_TESTHOOK
using System;
using System.Collections.Generic;
using Android.Content;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Android;

/// <summary>
/// UI-side actions of <see cref="TestHookReceiver"/>. They reuse the handlers behind the real buttons so a hook call
/// leaves the same state as a user action. Compiled only into builds made with -p:VpnRouterTestHook=true.
/// </summary>
public partial class AndroidApp
{
    private static AndroidApp? TestHookApp => Avalonia.Application.Current as AndroidApp;

    internal static bool TestHookUiReady() => TestHookApp?._serverInput is not null && MainActivity.Instance is not null;

    /// <summary>Window and layout numbers for the inset checks (read-only, no secrets).</summary>
    internal static void TestHookWriteLayout(System.Text.Json.Utf8JsonWriter w)
    {
        w.WriteStartObject("layout");
        try
        {
            var app = TestHookApp;
            var scroller = app?._mainScroller;
            if (app is null || scroller is null)
            {
                w.WriteString("error", "ui-not-ready");
            }
            else
            {
                static string T(Avalonia.Thickness t) => $"{t.Left:0.#},{t.Top:0.#},{t.Right:0.#},{t.Bottom:0.#}";
                static string R(Avalonia.Rect r) => $"x{r.X:0.#} y{r.Y:0.#} w{r.Width:0.#} h{r.Height:0.#}";
                w.WriteString("activitySafeArea", T(MainActivity.CurrentSafeArea));
                w.WriteString("appliedSafeArea", T(app._currentSafeArea));
                w.WriteString("scrollerPadding", T(scroller.Padding));
                if (app._mainContentGrid is not null) w.WriteString("contentMargin", T(app._mainContentGrid.Margin));
                w.WriteString("scrollerBounds", R(scroller.Bounds));
                w.WriteNumber("imeBottom", MainActivity.CurrentImeBottom);
                w.WriteBoolean("imeVisible", MainActivity.CurrentImeVisible);
                w.WriteString("pageRootMargin", app._pageRoot is null ? "" : T(app._pageRoot.Margin));
                w.WriteString("extent", $"{scroller.Extent.Width:0.#}x{scroller.Extent.Height:0.#}");
                w.WriteString("viewport", $"{scroller.Viewport.Width:0.#}x{scroller.Viewport.Height:0.#}");
                w.WriteString("offset", $"{scroller.Offset.X:0.#},{scroller.Offset.Y:0.#}");
                w.WriteString("scrollMax", $"{scroller.ScrollBarMaximum.X:0.#},{scroller.ScrollBarMaximum.Y:0.#}");
                var top = Avalonia.Controls.TopLevel.GetTopLevel(scroller);
                if (top is not null)
                {
                    w.WriteString("topLevelSize", $"{top.Bounds.Width:0.#}x{top.Bounds.Height:0.#}");
                    w.WriteNumber("renderScaling", top.RenderScaling);
                    var mgr = top.InsetsManager;
                    if (mgr is not null)
                    {
                        w.WriteString("avaloniaSafeArea", T(mgr.SafeAreaPadding));
                        foreach (var name in new[] { "DisplayEdgeToEdgePreference", "DisplayEdgeToEdge" })
                        {
                            var prop = mgr.GetType().GetProperty(name);
                            if (prop is not null) w.WriteString(name, prop.GetValue(mgr)?.ToString());
                        }
                    }
                }
                if (scroller.Content is Avalonia.Controls.Control content)
                {
                    w.WriteString("contentBounds", R(content.Bounds));
                    if (content is Avalonia.Controls.Panel panel && panel.Children.Count > 0)
                        w.WriteString("wrapperBounds", R(panel.Children[0].Bounds));
                }
                var metrics = MainActivity.Instance?.Resources?.DisplayMetrics;
                if (metrics is not null) w.WriteNumber("density", metrics.Density);
            }
        }
        catch (Exception ex)
        {
            w.WriteString("error", ex.GetType().Name);
        }
        w.WriteEndObject();
    }

    internal static string TestHookSetConfig(string? value)
    {
        const string action = "TEST_SET_CONFIG";
        var app = TestHookApp;
        if (app?._serverInput is null)
            return TestHookJson.Result(action, false, w => w.WriteString("error", "ui-not-ready"));

        var raw = (value ?? string.Empty).Trim();
        if (raw.Length == 0)
            return TestHookJson.Result(action, false, w => w.WriteString("error", "empty-value"));

        if (raw.StartsWith("{", StringComparison.Ordinal))
        {
            var (isValid, errors) = CustomConfigInjector.Validate(raw);
            AndroidStorage.SetCustomConfigJson(raw);
            AndroidStorage.SetConfigMode("custom");
            app._ccMode = "custom";
            app.ApplyCcModeVisuals();
            app.UpdateConfigSummary();
            return TestHookJson.Result(action, true, w =>
            {
                w.WriteString("kind", "custom-json");
                w.WriteString("mode", AndroidStorage.GetConfigMode());
                w.WriteBoolean("valid", isValid);
                w.WriteNumber("validationErrors", errors.Count);
            });
        }

        // Newline-separated hop + target links let on-device tests paste a chained
        // VLESS + TurnRelay route in one action. The target link is selected.
        var lines = raw.Replace("\r\n", "\n").Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToList();
        if (lines.Count > 1 && lines.All(ServerUriParser.IsSupportedScheme))
        {
            var entries = new List<VlessServerEntry>(lines.Count);
            var targetIndex = -1;
            for (var index = 0; index < lines.Count; index++)
            {
                VlessServerEntry parsed;
                try { parsed = ServerUriParser.Parse(lines[index]); }
                catch (Exception ex)
                {
                    return TestHookJson.Result(action, false, w =>
                    {
                        w.WriteString("error", "invalid-share-link");
                        w.WriteNumber("line", index + 1);
                        w.WriteString("detail", ex.GetType().Name);
                    });
                }
                entries.Add(parsed);
                if (!string.IsNullOrEmpty(parsed.DetourVia)) targetIndex = index;
            }
            if (targetIndex < 0) targetIndex = entries.Count - 1;

            // SelectServerLinks takes the last row as the active exit.
            var targetLine = lines[targetIndex];
            var targetEntry = entries[targetIndex];
            if (targetIndex != entries.Count - 1)
            {
                entries.RemoveAt(targetIndex);
                entries.Add(targetEntry);
            }

            app._serverInput.Text = targetLine;
            var linkCommand = app.ReserveConnectCommand();
            var linksRejected = linkCommand == null ||
                !AndroidStorage.SelectServerLinks(entries, targetLine, linkCommand);
            if (!linksRejected)
            {
                app.RefreshConfigModeUiFromStorage();
                app._cachedServers = AndroidStorage.GetServers();
                app.UpdateServerListView();
                app.UpdateConfigSummary();
            }
            return TestHookJson.Result(action, !linksRejected, w =>
            {
                w.WriteString("kind", "share-links");
                w.WriteNumber("links", entries.Count);
                w.WriteBoolean("chained", targetEntry.IsTurnRelay == false &&
                    !string.IsNullOrEmpty(targetEntry.DetourVia));
                w.WriteString("mode", AndroidStorage.GetConfigMode());
                w.WriteBoolean("rejectedByInputCheck", linksRejected);
            });
        }

        string kind;
        if (ServerUriParser.IsSupportedScheme(raw)) kind = "share-link";
        else if (raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                 raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) kind = "subscription-url";
        else
            return TestHookJson.Result(action, false, w => w.WriteString("error", "unsupported-value"));

        app._serverInput.Text = raw;
        var command = app.ReserveConnectCommand();
        var rejected = command == null || !app.TrySaveServerInput(command);
        return TestHookJson.Result(action, !rejected, w =>
        {
            w.WriteString("kind", kind);
            w.WriteString("mode", AndroidStorage.GetConfigMode());
            w.WriteBoolean("rejectedByInputCheck", rejected);
        });
    }

    /// <summary>Shows one look of the status ring on the main screen (off, connecting, connected, error) without
    /// touching the connection state, so every look can be checked on an emulator where the tunnel cannot start.</summary>
    internal static string TestHookSetHero(string? value)
    {
        const string action = "TEST_SET_HERO";
        var card = TestHookApp?._statusCard;
        if (card is null)
            return TestHookJson.Result(action, false, w => w.WriteString("error", "ui-not-ready"));
        var look = (value ?? string.Empty).Trim().ToLowerInvariant();
        if (look is not ("off" or "connecting" or "connected" or "error"))
            return TestHookJson.Result(action, false, w => w.WriteString("error", "unknown-look"));
        card.IsOn = look == "connected";
        card.IsWarn = look == "connecting";
        card.IsError = look == "error";
        card.IsOff = look == "off";
        return TestHookJson.Result(action, true, w => w.WriteString("look", look));
    }

    internal static string TestHookConnect()
    {
        const string action = "TEST_CONNECT";
        var app = TestHookApp;
        if (app is null || MainActivity.Instance is null)
            return TestHookJson.Result(action, false, w => w.WriteString("error", "ui-not-ready"));
        if (MainActivity.IntendedConnected)
            return TestHookJson.Result(action, false, w => w.WriteString("error", "already-intended-connected"));

        app.OnConnectClicked(null, new Avalonia.Interactivity.RoutedEventArgs());
        return TestHookJson.Result(action, true, w => w.WriteString("note", "requested-through-the-connect-button-handler"));
    }

    internal static string TestHookDisconnect()
    {
        const string action = "TEST_DISCONNECT";
        var activity = MainActivity.Instance;
        if (activity is null)
            return TestHookJson.Result(action, false, w => w.WriteString("error", "activity-not-ready"));

        activity.RequestDisconnect();
        return TestHookJson.Result(action, true, w => w.WriteBoolean("wasIntendedConnected", MainActivity.IntendedConnected));
    }

    internal static string TestHookReset()
    {
        const string action = "TEST_RESET";
        var app = TestHookApp;
        if (MainActivity.IntendedConnected) MainActivity.Instance?.RequestDisconnect();

        AndroidStorage.SetVlessUri(null);
        AndroidStorage.SetSubscriptionUrl(null);
        AndroidStorage.SetServers(null);
        AndroidStorage.SetSelectedServerName(null);
        AndroidStorage.SetSubscriptions(null);
        AndroidStorage.SetCustomConfigJson(null);
        AndroidStorage.SetConfigMode("manual");

        var prefs = global::Android.App.Application.Context.GetSharedPreferences("vpnrouter_settings", FileCreationMode.Private);
        var editor = prefs?.Edit();
        if (editor is not null)
        {
            foreach (var key in new[]
            {
                "vpn_state", "vpn_state_reason", "vpn_state_pid", "vpn_state_at_ms",
                "last_good_config_json", "last_good_per_app_mode", "last_good_per_app_packages_lines",
                "last_good_dns_tunnel_domain", "last_good_dns_tunnel_resolvers_lines",
                "last_good_dns_tunnel_cert", "last_good_dns_tunnel_port", "last_good_dns_tunnel_use_system_resolver",
            })
            {
                editor.Remove(key);
            }
            editor.PutBoolean("tunnel_live", false);
            editor.Commit();
        }

        if (app is not null)
        {
            app._ccMode = "manual";
            if (app._serverInput is not null) app._serverInput.Text = string.Empty;
            app._cachedServers = new List<VlessServerEntry>();
            app.UpdateServerListView();
            app.ApplyCcModeVisuals();
            app.UpdateConfigSummary();
        }

        return TestHookJson.Result(action, true, w => w.WriteBoolean("uiUpdated", app is not null));
    }
}
#endif

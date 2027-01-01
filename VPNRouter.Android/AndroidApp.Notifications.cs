using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using System;
using System.Linq;
using Strings = VPNRouter.Core.Localization.Strings;
using UiIcons = VPNRouter.Core.Services.UiIcons;

namespace VPNRouter.Android;

public partial class AndroidApp
{
    private const int MenuFeedbackDismissMs = 3000;

    private void ConsumeAndSurfaceRecoveryNotice()
    {
        var coreNotice = VPNRouter.Core.Services.SettingsLoader.ConsumeRecoveryNotice();
        var androidNotice = AndroidStorage.ConsumeRecoveryNotice();
        var safeMode = AndroidStorage.ConsumeSafeModeBanner();
        var placeholderCount = AndroidStorage.GetPlaceholderPruneCount();

        var parts = new System.Collections.Generic.List<string>(4);
        if (!string.IsNullOrWhiteSpace(coreNotice))
            parts.Add(Localization.SettingsRecoverySummary(coreNotice));
        if (!string.IsNullOrWhiteSpace(androidNotice)) parts.Add(androidNotice);
        if (placeholderCount > 0)
        {
            var anyServerLeft =
                (AndroidStorage.GetServers().Count > 0) ||
                AndroidStorage.GetSubscriptions().Any(s => s?.Servers?.Count > 0);
            parts.Add(anyServerLeft
                ? string.Format(Localization.PlaceholderPruneBanner, placeholderCount)
                : Localization.PlaceholderPruneBannerAllGone);
            AndroidStorage.ClearPlaceholderPruneCount();
        }
        if (safeMode)
        {
            parts.Add(Localization.Ru
                ? $"Были проблемы при запуске. Выберите в меню «{Localization.MenuItemExportDiag}»."
                : $"Startup issues detected. Choose {Localization.MenuItemExportDiag} from the menu.");
        }

        if (parts.Count == 0) return;
        var combined = string.Join(" — ", parts);
        ShowMenuFeedback(combined);
    }

    private TextBlock? _checkSummary;
    private Avalonia.Controls.Button? _checkDetails;
    private bool _exportingDiagnostics;

    private Border BuildLogOverlay()
    {
        _logViewerTitle = HomeText(Strings.AndroidLogHeading, 13, "TextPrimaryBrush", strong: true);
        _logViewerCloseBtn = DocumentAction(UiIcons.X, Localization.AboutCloseBtn);
        _logViewerCloseBtn.Click += (_, _) => CloseDocument();
        _logViewerRefreshBtn = DocumentAction(UiIcons.RefreshCw, Strings.AndroidReloadLog);
        _logViewerRefreshBtn.Click += (_, _) => LoadLogContent();
        var header = DocumentHeader(_logViewerTitle, _logViewerCloseBtn, _logViewerRefreshBtn);

        _logViewerContent = new TextBlock
        {
            FontFamily = new FontFamily("monospace"),
            FontSize = UiScale.Fs(10),
            TextWrapping = TextWrapping.Wrap,
        }.BindToken(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        _logViewerEmptyState = HomeText(string.Empty, 12, "TextMutedBrush");
        _logViewerEmptyState.HorizontalAlignment = HorizontalAlignment.Center;
        _logViewerEmptyState.VerticalAlignment = VerticalAlignment.Center;
        _logViewerEmptyState.TextAlignment = TextAlignment.Center;
        _logViewerEmptyState.Padding = new Thickness(24);
        _logViewerEmptyState.IsVisible = false;
        AutomationProperties.SetLiveSetting(_logViewerEmptyState, AutomationLiveSetting.Polite);
        _checkSummary = HomeText(string.Empty, 11, "TextPrimaryBrush");
        _checkSummary.LineHeight = UiScale.Lh(16);
        _checkDetails = HomeGhostButton(Strings.AndroidShowDiagnostics);
        _checkDetails.Click += (_, _) =>
        {
            _logViewerContent.IsVisible = !_logViewerContent.IsVisible;
            _checkDetails.Content = _logViewerContent.IsVisible ? Strings.AndroidHideDiagnostics : Strings.AndroidShowDiagnostics;
        };
        _logViewerScroller = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(16), Spacing = 12,
                Children = { _checkSummary, _checkDetails, _logViewerContent },
            },
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        AttachTouchScrolling(_logViewerScroller);
        var body = new Grid { Children = { _logViewerScroller, _logViewerEmptyState } };
        Grid.SetRow(body, 1);
        return new Border
        {
            IsVisible = false,
            Child = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { header, body } },
        }.BindToken(Border.BackgroundProperty, "SurfaceAppBrush");
    }

    private bool OpenLogDocument(bool checking)
    {
        if (_logOverlay == null || _openDocument != null) return false;
        _logViewerTitle!.Text = checking ? Localization.MenuItemHealthCheck : Strings.AndroidLogHeading;
        _logViewerRefreshBtn!.IsVisible = !checking;
        AutomationProperties.SetName(_logViewerCloseBtn!, Localization.AboutCloseBtn);
        AutomationProperties.SetName(_logViewerRefreshBtn, Strings.AndroidReloadLog);
        _logViewerContent!.IsVisible = !checking;
        _checkSummary!.IsVisible = _checkDetails!.IsVisible = checking;
        _checkSummary.Text = string.Empty;
        _checkDetails.Content = Strings.AndroidShowDiagnostics;
        _logViewerScroller!.Offset = default;
        if (checking) ShowLogEmptyState(Strings.SetupWizardChecksRunning);
        OpenDocument(_logOverlay, _logViewerCloseBtn!);
        return true;
    }

    private void OnMenuOpenLogClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_kebabPopup is not null) _kebabPopup.IsOpen = false;
        ShowLogViewer();
    }

    private void ShareDiagnosticsZip(string zipPath, string name)
    {
        try
        {
            var ctx = global::Android.App.Application.Context;
            var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(
                ctx, ctx.PackageName + ".fileprovider", new Java.IO.File(zipPath));
            var send = new global::Android.Content.Intent(global::Android.Content.Intent.ActionSend);
            send.SetType("application/zip");
            send.PutExtra(global::Android.Content.Intent.ExtraStream, uri);
            send.AddFlags(global::Android.Content.ActivityFlags.GrantReadUriPermission);
            var chooser = global::Android.Content.Intent.CreateChooser(send, name);
            chooser!.AddFlags(global::Android.Content.ActivityFlags.NewTask);
            ctx.StartActivity(chooser);
        }
        catch (Exception ex)
        {
            ShowMenuFeedback(Strings.AndroidShareUnavailable);
            global::Android.Util.Log.Warn("VpnRouter", $"AND-DIAG-SHARE: {ex.GetType().Name}");
        }
    }

    private void OnMenuExportDiagClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_kebabPopup is not null) _kebabPopup.IsOpen = false;
        if (_exportingDiagnostics) return;
        MainActivity.Instance?.ConfirmProfileChange(Localization.MenuItemExportDiag,
            Strings.AndroidAssistantExportNotice, Strings.AndroidAssistantChooseShare, ExportAndShareDiagnostics);
    }

    private async void ExportAndShareDiagnostics()
    {
        if (_exportingDiagnostics) return;
        _exportingDiagnostics = true;
        if (_menuExportDiagItem != null) _menuExportDiagItem.IsEnabled = false;
        try
        {
            var connected = MainActivity.IntendedConnected;
            var configMode = AndroidStorage.GetConfigMode();

            var result = await System.Threading.Tasks.Task.Run(() =>
                AndroidDiagnosticsExporter.Export(System.DateTime.Now, connected, configMode));

            if (result.ZipPath is not null)
            {
                var name = System.IO.Path.GetFileName(result.ZipPath);
                ShowMenuFeedback(result.Warnings.Count == 0 ? Strings.DiagnosticsArchiveReady :
                    Strings.DiagnosticsArchiveIncomplete(result.Warnings.Count));
                ShareDiagnosticsZip(result.ZipPath, name);
                global::Android.Util.Log.Info("VpnRouter",
                    $"AND-DIAG-EXPORT: ready ({result.Entries.Count} entries, {result.Warnings.Count} warnings)");
            }
            else
            {
                ShowMenuFeedback(Strings.DiagnosticsArchiveFailed);
                global::Android.Util.Log.Warn("VpnRouter",
                    $"AND-DIAG-EXPORT: failed ({result.Warnings.Count} warnings)");
            }
        }
        catch (System.Exception ex)
        {
            ShowMenuFeedback(Strings.DiagnosticsArchiveFailed);
            global::Android.Util.Log.Warn("VpnRouter",
                $"AND-DIAG-EXPORT: {ex.GetType().Name}");
        }
        finally
        {
            _exportingDiagnostics = false;
            if (_menuExportDiagItem != null) _menuExportDiagItem.IsEnabled = true;
        }
    }

    private void ShowLogViewer()
    {
        if (OpenLogDocument(checking: false)) LoadLogContent();
    }

    private void LoadLogContent()
    {
        if (_logViewerContent is null) return;
        try
        {
            var logPath = AndroidDiagnosticsExporter.ResolveSingboxLogPath();

            if (logPath is null || !System.IO.File.Exists(logPath))
            {
                ShowLogEmptyState(Localization.LogViewerEmpty);
                return;
            }

            const int MaxBytes = 50_000;
            string text;
            using (var fs = System.IO.File.Open(logPath, System.IO.FileMode.Open,
                                                System.IO.FileAccess.Read,
                                                System.IO.FileShare.ReadWrite))
            {
                if (fs.Length <= MaxBytes)
                {
                    using var sr = new System.IO.StreamReader(fs);
                    text = sr.ReadToEnd();
                }
                else
                {
                    fs.Seek(-MaxBytes, System.IO.SeekOrigin.End);
                    using var sr = new System.IO.StreamReader(fs);
                    sr.ReadLine();
                    text = sr.ReadToEnd();
                }
            }

            if (string.IsNullOrEmpty(text))
            {
                ShowLogEmptyState(Localization.LogViewerEmpty);
                return;
            }

            _logViewerContent.Text = text;
            if (_logViewerEmptyState is not null) _logViewerEmptyState.IsVisible = false;
            if (_logViewerScroller is not null)
            {
                _logViewerScroller.IsVisible = true;
                var session = _documentSession;
                Dispatcher.UIThread.Post(() =>
                {
                    if (_logViewerScroller is null || session != _documentSession) return;
                    _logViewerScroller.Offset = new Vector(0, _logViewerScroller.Extent.Height);
                }, DispatcherPriority.Background);
            }
        }
        catch (Exception)
        {
            ShowLogEmptyState(Localization.LogViewerError);
        }
    }

    private void ShowLogEmptyState(string message)
    {
        if (_logViewerEmptyState is not null)
        {
            _logViewerEmptyState.Text = message;
            _logViewerEmptyState.IsVisible = true;
        }
        if (_logViewerScroller is not null) _logViewerScroller.IsVisible = false;
    }

    private void CopyToClipboard(string label, string text)
    {
        try
        {
            var ctx = global::Android.App.Application.Context;
            var clipboard = ctx.GetSystemService(global::Android.Content.Context.ClipboardService)
                            as global::Android.Content.ClipboardManager;
            if (clipboard is null) return;
            var clip = global::Android.Content.ClipData.NewPlainText(label, text);
            clipboard.PrimaryClip = clip;
        }
        catch
        {
        }
    }

    private TextBlock? _advancedFeedback;
    private int _feedbackVersion;

    private async void ShowMenuFeedback(string text)
    {
        var notice = _advShellOverlay?.IsVisible == true ? _advancedFeedback : _menuFeedback;
        if (notice is null) return;
        var version = ++_feedbackVersion;
        if (_menuFeedback != null && notice != _menuFeedback) _menuFeedback.IsVisible = false;
        if (_advancedFeedback != null && notice != _advancedFeedback) _advancedFeedback.IsVisible = false;
        notice.Text = text;
        notice.IsVisible = true;
        await System.Threading.Tasks.Task.Delay(MenuFeedbackDismissMs);
        if (_feedbackVersion == version) notice.IsVisible = false;
    }
}

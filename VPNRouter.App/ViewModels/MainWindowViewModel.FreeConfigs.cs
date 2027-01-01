#nullable enable
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Interactivity;
using VPNRouter.App.Views;
using Avalonia.Media;
using VPNRouter.App.Localization;
using VPNRouter.App.ViewModels.FreeConfigs;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Core.Services.FreeConfigs;

namespace VPNRouter.App.ViewModels;

public partial class MainWindowViewModel
{
    // The engine commits on a worker before the UI can adopt the new settings.
    private AppSettings? _committedFreeConfig;
    private bool _publishingPublicSelection;

    private Task<PublicApplyOutcome> ApplyPublicSelectionAsync(FreeConfigEntry entry) =>
        ApplyPublicSelectionAsync(entry, _engine.ConnectVerifiedFreeConfigAsync, ShowFreeConfigSecurityWarningAsync);

    internal async Task<bool> ApplyFreeConfigAsync(FreeConfigEntry entry,
        Func<AppSettings, Action, bool, CancellationToken, Task<bool>> connect) =>
        await ApplyPublicSelectionAsync(entry, connect, ShowFreeConfigSecurityWarningAsync) == PublicApplyOutcome.Connected;

    internal async Task<PublicApplyOutcome> ApplyPublicSelectionAsync(FreeConfigEntry entry,
        Func<AppSettings, Action, bool, CancellationToken, Task<bool>> connect, Func<Task<bool?>> confirm)
    {
        if (_disposed || SafeMode.Enabled || entry.Status != FreeConfigStatus.Verified ||
            IsConnecting || IsApplying || _isReconnecting || IsServiceManagedVpn)
            return PublicApplyOutcome.Failed;

        var previousPid = _engine.SingBoxPid;
        bool previousConnected = IsConnected;
        var attempted = false;
        IsConnecting = true;
        try
        {
            if (!_settings.App.FreeConfigSecurityWarningAcked)
            {
                var accepted = await confirm();
                if (!accepted.HasValue) return PublicApplyOutcome.Failed;
                if (!accepted.Value) return PublicApplyOutcome.Declined;
            }
            if (_disposed || SafeMode.Enabled || entry.Status != FreeConfigStatus.Verified ||
                _isReconnecting || IsApplying || IsServiceManagedVpn)
                return PublicApplyOutcome.Failed;

            // Until this handoff completes, other editors still see the previous
            // profile. Do not let them write that snapshot over the chosen server.
            _publishingPublicSelection = true;
            var candidate = SnapshotDesktopSettings();
            var index = FreeConfigSelection.SelectOrAdd(candidate.Vless.Servers, entry.ToVlessServerEntry());
            var target = candidate.Vless.Servers[index];
            candidate.Vless.ActiveServer = target.Name;
            candidate.Vless.ActiveServerRow = null; // SelectOrAdd guarantees a unique name.
            candidate.App.ConfigMode = "generated";
            candidate.App.FreeConfigSecurityWarningAcked = true;

            using var cts = new CancellationTokenSource(Internals.TwoPhaseStartCoordinator.DefaultPhaseABudget +
                Internals.TwoPhaseStartCoordinator.DefaultPhaseBBudget);
            void CommitSelection()
            {
                // The lifecycle gate is held here. Never wait for the UI to finish a channel change.
                lock (SettingsLoader.FileWriteLock)
                {
                    candidate.Update.Channel = _settings.Update.Channel;
                    _settingsStore.Save(candidate, AppPaths.ConfigYamlPath);
                    _committedFreeConfig = candidate;
                }
            }
            attempted = true;
            var applied = await Task.Run(() => connect(candidate, CommitSelection, _skipVpnConflictThisSession, cts.Token));
            if (!applied)
            {
                StatusText = Strings.ApplyFailed;
                return PublicApplyOutcome.Failed;
            }

            _settings = candidate;
            _isLoadingUI = true;
            try
            {
                LoadServersIntoUI();
                IsSubscribeMode = false;
                IsVlessMode = true;
                SelectedServerModeIndex = 0;
            }
            finally { _isLoadingUI = false; }
            RefreshBackgroundProbeConfigSnapshot();

            _displayExternalTunnel = false;
            IsConnected = true;
            _lastSuccessfulConnectAt = DateTime.UtcNow;
            ConnectButtonText = Strings.StopVPN;
            StartSubRefreshTimer();
            RestoreConnectedStatus();
            ConflictingVpnWarningText = string.Empty;
            return PublicApplyOutcome.Connected;
        }
        catch (Exception ex)
        {
            _logger.Warning("ApplyFreeConfig failed ({Type})", ex.GetType().Name);
            StatusText = Strings.ApplyFailed;
            return PublicApplyOutcome.Failed;
        }
        finally
        {
            lock (SettingsLoader.FileWriteLock) _committedFreeConfig = null;
            _publishingPublicSelection = false;
            IsConnecting = false;
            if (attempted)
            {
                var currentPid = _engine.SingBoxPid;
                IsConnected = currentPid.HasValue &&
                    ((previousConnected && currentPid == previousPid) || _engine.DescribeReadiness(currentPid.Value) == null);
                ConnectButtonText = IsConnected ? Strings.StopVPN : Strings.StartVPN;
            }
        }
    }

    private AppSettings SnapshotDesktopSettings()
    {
        var current = _settings;
        try
        {
            _settings = SettingsLoader.Copy(current);
            ReadSettingsFromControls(refreshProbeSnapshot: false, staging: true);
            if (!string.IsNullOrEmpty(CustomRulesErrorText))
                throw new InvalidOperationException("Invalid custom routing rules");
            // The controls return their backing server objects. Detach those before choosing the candidate.
            return SettingsLoader.Copy(_settings);
        }
        finally { _settings = current; }
    }

    private async Task<bool?> ShowFreeConfigSecurityWarningAsync()
    {
        var owner = GetMainWindow();
        return owner is { IsVisible: true } ? await CreatePublicProxyWarning(owner).ShowDialog<bool>(owner) : null;
    }

    internal static Window CreatePublicProxyWarning(Window owner)
    {

        IBrush Tok(string key, IBrush fallback)
            => owner.TryFindResource(key, owner.ActualThemeVariant, out var v)
                && v is IBrush b
                ? b
                : fallback;

        var proceedBtn = new Button
        {
            Content = Strings.FcSecWarnProceed,
            Padding = new Thickness(12, 6),
            FontWeight = FontWeight.SemiBold,
            Background = Tok("WarningActionSolidBrush", Avalonia.Media.Brushes.DarkOrange),
            Foreground = Tok("WarningActionOnSolidBrush", Avalonia.Media.Brushes.Black),
            CornerRadius = new CornerRadius(4),
        };
        var cancelBtn = new Button
        {
            Content = Strings.FcSecWarnCancel,
            IsCancel = true,
            Padding = new Thickness(12, 6),
            CornerRadius = new CornerRadius(4),
        };

        var details = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock
                {
                    [Controls.PictogramText.IconsProperty] = "warning",
                    [Controls.PictogramText.TextProperty] = "\u26a0 " + Strings.FcSecWarnHeader,
                    FontSize = 15,
                    FontWeight = FontWeight.Bold,
                    Foreground = Tok("WarningFgBrush", Avalonia.Media.Brushes.DarkOrange),
                    TextWrapping = TextWrapping.Wrap,
                },
                new TextBlock
                {
                    Text = Strings.FcSecWarnBody,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                },
                new Border
                {
                    Padding = new Thickness(10, 8),
                    Background = Tok("WarningBgBrush", Avalonia.Media.Brushes.LightYellow),
                    BorderBrush = Tok("WarningBorderBrush", Avalonia.Media.Brushes.Goldenrod),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Child = new TextBlock
                    {
                        [Controls.PictogramText.IconsProperty] = "error",
                        [Controls.PictogramText.TextProperty] = Strings.FcSecWarnDontUseList,
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = Tok("WarningFgBrush", Avalonia.Media.Brushes.SaddleBrown),
                    },
                },
            },
        };
        var actions = new WrapPanel
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 6, 0, 0),
            Children = { cancelBtn, proceedBtn },
        };
        cancelBtn.Margin = new Thickness(0, 0, 8, 4);
        Grid.SetRow(actions, 1);
        var dialog = new Window
        {
            Title = Strings.FcSecWarnTitle,
            Width = 520,
            Height = 320,
            MinWidth = 300,
            MinHeight = 250,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = true,
            ShowInTaskbar = false,
            Content = new Grid
            {
                Margin = new Thickness(16),
                RowDefinitions = new RowDefinitions("*,Auto"),
                Children = { new ScrollViewer { Content = details }, actions },
            },
        };
        _ = new WindowWorkArea(dialog);
        dialog.Opened += (_, _) => cancelBtn.Focus();
        proceedBtn.Click += (_, _) => dialog.Close(true);
        cancelBtn.Click += (_, _) => dialog.Close(false);
        dialog.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            dialog.Close(false);
        }, RoutingStrategies.Tunnel);
        return dialog;
    }
}

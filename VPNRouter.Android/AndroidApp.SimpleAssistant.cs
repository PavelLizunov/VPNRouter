using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using VPNRouter.Core.Models;
using VPNRouter.Core.Platform.Android;
using VPNRouter.Core.Services;
using VPNRouter.UI.Controls;
using Button = Avalonia.Controls.Button;
using RadioButton = Avalonia.Controls.RadioButton;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Android;

public partial class AndroidApp
{
    private const int AutostartSubSection = 5;
    private Control? _homeAssistantEntry;
    private Button? _homeAssistantLauncher;
    private TextBlock? _homeAssistantEntryLabel;
    private Grid? _homeAssistantOverlay;
    private Border? _homeAssistantSheet;
    private ScrollViewer? _homeAssistantScroller;
    private Button? _homeAssistantClose;
    private TextBlock? _homeAssistantHeading;
    private RadioButton? _homeAssistantSettingsTab;
    private RadioButton? _homeAssistantDiagnosticsTab;
    private StackPanel? _homeAssistantSettings;
    private StackPanel? _homeAssistantDiagnostics;
    private TextBox? _homeAssistantGoal;
    private Button? _homeAssistantSend;
    private TextBlock? _homeAssistantNotice;
    private TextBlock? _homeAssistantState;
    private TextBlock? _homeAssistantStatus;
    private TextBlock? _homeAssistantConfirmation;
    private StackPanel? _homeAssistantDecision;
    private Button? _homeAssistantAccept;
    private Button? _homeAssistantDecline;
    private readonly List<(Button Button, Func<string> Label)> _homeAssistantActions = [];
    private Action? _homeAssistantApproved;
    private CancellationTokenSource? _homeAssistantRequest;
    private (string Id, string Url)? _homeAssistantDraftOwner;

    private Control BuildHomeAssistantEntry()
    {
        _homeAssistantEntryLabel = HomeText(Strings.AssistantTitle, 11, "TextPrimaryBrush", strong: true);
        _homeAssistantLauncher = HomeNavigationRow(UiIcons.MessageCircle, _homeAssistantEntryLabel, accent: true);
        AutomationProperties.SetAutomationId(_homeAssistantLauncher, "Assistant.Open");
        _homeAssistantLauncher.Click += (_, _) => OpenHomeAssistant();
        _homeAssistantEntry = HomeCard(_homeAssistantLauncher, "SurfaceBaseBrush");
        _homeAssistantEntry.IsVisible = false;
        return _homeAssistantEntry;
    }

    private Grid BuildHomeAssistantOverlay()
    {
        var handle = new Border
        {
            Width = 36, Height = 4, CornerRadius = new CornerRadius(2),
            HorizontalAlignment = HorizontalAlignment.Center,
        }.BindToken(Border.BackgroundProperty, "BorderStrongBrush");

        _homeAssistantHeading = HomeText(Strings.AssistantTitle, 14, "TextPrimaryBrush", strong: true);
        _homeAssistantClose = HomeButton(IconContent(UiIcons.X, 18)
            .BindToken(IconView.ForegroundProperty, "TextSecondaryBrush"));
        _homeAssistantClose.Width = 48;
        _homeAssistantClose.HorizontalContentAlignment = HorizontalAlignment.Center;
        _homeAssistantClose.Click += (_, _) => CloseHomeAssistant();
        var title = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children = { _homeAssistantHeading, _homeAssistantClose },
        };
        Grid.SetColumn(_homeAssistantClose, 1);

        _homeAssistantSettingsTab = HomeSegment("SimpleAssistantTabs", "Assistant.SettingsTab");
        _homeAssistantDiagnosticsTab = HomeSegment("SimpleAssistantTabs", "Assistant.DiagnosticsTab");
        _homeAssistantSettingsTab.Click += (_, _) => ShowHomeAssistantTab(diagnostics: false);
        _homeAssistantDiagnosticsTab.Click += (_, _) => ShowHomeAssistantTab(diagnostics: true);
        var tabs = HomeSegments(_homeAssistantSettingsTab, _homeAssistantDiagnosticsTab);

        _homeAssistantSend = HomeGhostButton(Strings.AssistantPlan);
        _homeAssistantSend.Margin = new Thickness(0, 1, 3, 1);
        _homeAssistantSend.Click += (_, _) => PreviewHomeAssistantRequest();
        AutomationProperties.SetAutomationId(_homeAssistantSend, "Assistant.Send");
        _homeAssistantGoal = new TextBox
        {
            MinHeight = 52,
            MaxHeight = 96,
            MaxLength = 384,
            FontSize = UiScale.Fs(10),
            Padding = new Thickness(10, 6),
            AcceptsReturn = false,
            TextWrapping = TextWrapping.Wrap,
            VerticalContentAlignment = VerticalAlignment.Center,
            InnerRightContent = _homeAssistantSend,
        }.BindToken(TextBox.CornerRadiusProperty, "RadiusMd")
         .BindToken(TextBox.PlaceholderForegroundProperty, "TextSecondaryBrush");
        _homeAssistantGoal.Classes.Add("assistant-goal");
        AutomationProperties.SetAutomationId(_homeAssistantGoal, "Assistant.Goal");
        _homeAssistantGoal.TextChanged += (_, _) => RefreshHomeAssistantSend();
        _homeAssistantGoal.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None ||
                !_homeAssistantGoal.IsFocused || !_homeAssistantSend.IsEffectivelyEnabled) return;
            e.Handled = true;
            PreviewHomeAssistantRequest();
        };

        _homeAssistantNotice = HomeText(string.Empty, 9, "TextSecondaryBrush");
        _homeAssistantNotice.IsVisible = false;
        _homeAssistantSettings = new StackPanel
        {
            Spacing = 6,
            Children = { _homeAssistantGoal, _homeAssistantNotice },
        };

        _homeAssistantState = HomeText(string.Empty, 11, "TextSecondaryBrush");
        var health = HomeAssistantAction(() => Localization.MenuItemHealthCheck, () =>
        {
            CloseHomeAssistant();
            OnMenuHealthCheckClicked(null, new Avalonia.Interactivity.RoutedEventArgs());
        });
        var logs = HomeAssistantAction(() => Localization.MenuItemOpenLogs, () =>
        {
            CloseHomeAssistant();
            ShowLogViewer();
        });
        var export = HomeAssistantAction(() => Localization.MenuItemExportDiag, () =>
            ConfirmHomeAssistant(Strings.AndroidAssistantExportNotice, Strings.AndroidAssistantChooseShare, () =>
            {
                CloseHomeAssistant();
                OnMenuExportDiagClicked(null, new Avalonia.Interactivity.RoutedEventArgs());
            }));
        _homeAssistantDiagnostics = new StackPanel
        {
            Spacing = 6,
            IsVisible = false,
            Children = { _homeAssistantState, health, logs, export },
        };

        _homeAssistantStatus = HomeText(string.Empty, 10, "TextSecondaryBrush");
        _homeAssistantStatus.IsVisible = false;
        _homeAssistantConfirmation = HomeText(string.Empty, 11, "TextPrimaryBrush");
        _homeAssistantConfirmation.Focusable = true;
        _homeAssistantAccept = HomeAssistantAction(() => Strings.AssistantConfirm, ApproveHomeAssistant);
        _homeAssistantDecline = HomeAssistantAction(() => Strings.AssistantCancel, CancelHomeAssistantDecision);
        var decisionActions = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            ColumnSpacing = 8,
            Children = { _homeAssistantAccept, _homeAssistantDecline },
        };
        Grid.SetColumn(_homeAssistantDecline, 1);
        _homeAssistantDecision = new StackPanel
        {
            Spacing = 6,
            IsVisible = false,
            Children = { _homeAssistantConfirmation, decisionActions },
        };

        var content = new StackPanel
        {
            Spacing = 8,
            Children = { handle, title, tabs, _homeAssistantSettings, _homeAssistantDiagnostics,
                _homeAssistantStatus, _homeAssistantDecision },
        };
        var scroller = _homeAssistantScroller = new ScrollViewer
        {
            Content = content,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        void RevealComposer()
        {
            if (_homeAssistantGoal?.IsFocused == true) _homeAssistantGoal.BringIntoView();
        }

        scroller.SizeChanged += (_, e) =>
        {
            if (_homeAssistantApproved != null && !_imeVisible && e.NewSize.Height > e.PreviousSize.Height)
                RevealHomeAssistantDecision();
            else
                RevealComposer();
        };
        scroller.AddHandler(InputElement.GotFocusEvent, (_, _) => RevealComposer(),
            Avalonia.Interactivity.RoutingStrategies.Bubble);
        _homeAssistantSheet = HomeCard(scroller, "SurfaceBaseBrush")
            .BindToken(Border.CornerRadiusProperty, "RadiusSheetTop")
            .BindToken(Border.BorderBrushProperty, "BorderStrongBrush");
        _homeAssistantSheet.BorderThickness = new Thickness(1, 1, 1, 0);
        _homeAssistantSheet.MaxWidth = 460;
        _homeAssistantSheet.VerticalAlignment = VerticalAlignment.Bottom;
        _homeAssistantSheet.HorizontalAlignment = HorizontalAlignment.Stretch;
        KeyboardNavigation.SetTabNavigation(_homeAssistantSheet, KeyboardNavigationMode.Cycle);

        var scrim = new Border().BindToken(Border.BackgroundProperty, "ModalScrimBrush");
        scrim.PointerReleased += (_, e) =>
        {
            e.Handled = true;
            CloseHomeAssistant();
        };
        _homeAssistantOverlay = new Grid { IsVisible = false, Children = { scrim, _homeAssistantSheet } };
        _homeAssistantOverlay.SizeChanged += (_, e) =>
            SetHomeAssistantMaxHeight(e.NewSize.Height);
        _homeAssistantOverlay.KeyDown += (_, e) =>
        {
            if (e.PhysicalKey != PhysicalKey.Escape || !HandleHomeAssistantBack()) return;
            e.Handled = true;
        };
        return _homeAssistantOverlay;
    }

    private Button HomeAssistantAction(Func<string> label, Action action)
    {
        var button = HomeButton(HomeText(label(), 11, "AccentFgBrush", strong: true), "AccentBgSubtleBrush");
        _homeAssistantActions.Add((button, label));
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.Click += (_, _) => action();
        return button;
    }

    private void OpenHomeAssistant()
    {
        if (_homeAssistantOverlay?.IsVisible != false) return;
        RefreshHomeAssistantEligibility(AndroidStorage.ReadSimpleHomeSources());
        if (_homeAssistantEntry?.IsVisible != true) return;
        RefreshHomeAssistantStrings();
        SetHomeAssistantStatus(string.Empty);
        _homeAssistantOverlay.IsVisible = true;
        _homeLayout!.Classes.Add("assistant-backdrop");
        _homeLayout.IsEnabled = false;
        ShowHomeAssistantTab(diagnostics: true);
        FocusHomeAssistant(_homeAssistantClose!);
    }

    private bool HandleHomeAssistantBack()
    {
        if (_homeAssistantOverlay?.IsVisible != true) return false;
        if (_imeVisible)
            HideAndroidSoftKeyboard();
        else if (_homeAssistantApproved != null)
            CancelHomeAssistantDecision();
        else
            CloseHomeAssistant();
        return true;
    }

    private bool CloseHomeAssistant(bool restoreFocus = true)
    {
        if (_homeAssistantOverlay?.IsVisible != true) return false;
        var request = _homeAssistantRequest;
        _homeAssistantRequest = null;
        request?.Cancel();
        DismissHomeAssistantDecision();
        _homeAssistantOverlay.IsVisible = false;
        if (_homeAssistantDraftOwner == null) ClearHomeAssistantDraft();
        _homeLayout!.IsEnabled = true;
        _homeLayout.Classes.Remove("assistant-backdrop");
        HideAndroidSoftKeyboard();
        if (restoreFocus) _homeAssistantLauncher?.Focus();
        return true;
    }

    private void ApplyHomeAssistantSafeArea(Thickness insets)
    {
        if (_homeAssistantSheet == null) return;
        _homeAssistantSheet.Padding = new Thickness(16 + insets.Left, 8, 16 + insets.Right, 12 + insets.Bottom);
        if (_homeAssistantOverlay is { Bounds.Height: > 0 })
            SetHomeAssistantMaxHeight(_homeAssistantOverlay.Bounds.Height);
    }

    private void SetHomeAssistantMaxHeight(double height)
    {
        if (_homeAssistantSheet == null || height <= 0) return;
        var available = Math.Max(0, height - _currentSafeArea.Top - 12);
        _homeAssistantSheet.MaxHeight = _imeVisible ? available : Math.Min(available, height * 0.68);
    }

    private void RefreshHomeAssistantEligibility(AndroidSimpleHomeSources sources)
    {
        if (_homeAssistantEntry == null) return;
        _homeAssistantEntry.IsVisible = sources.CanUseAssistant;
        var owner = sources.AssistantDraftOwner;
        if (!sources.CanUseAssistant || owner != _homeAssistantDraftOwner)
        {
            CloseHomeAssistant(restoreFocus: false);
            _homeAssistantDraftOwner = owner;
            ClearHomeAssistantDraft();
        }
        if (_homeAssistantOverlay?.IsVisible == true && _homeAssistantDiagnostics?.IsVisible == true)
            UpdateHomeAssistantDiagnostics();
    }

    private void ClearHomeAssistantDraft()
    {
        if (_homeAssistantGoal is not { } composer) return;
        // Disabling undo clears Avalonia's history before the composer changes accounts.
        composer.IsUndoEnabled = false;
        composer.Text = string.Empty;
        composer.IsUndoEnabled = true;
    }

    private void RefreshHomeAssistantStrings()
    {
        if (_homeAssistantGoal == null) return;
        _homeAssistantEntryLabel!.Text = Strings.AssistantTitle;
        _homeAssistantHeading!.Text = Strings.AssistantTitle;
        AutomationProperties.SetName(_homeAssistantClose!, Strings.AssistantClose);
        SetHomeSegmentLabel(_homeAssistantSettingsTab!, Strings.AssistantCommands);
        SetHomeSegmentLabel(_homeAssistantDiagnosticsTab!, Strings.AssistantDiagnostics);
        _homeAssistantGoal.PlaceholderText = Strings.AssistantGoalHint;
        AutomationProperties.SetName(_homeAssistantGoal, Strings.AssistantGoalHint);
        _homeAssistantSend!.Content = Strings.AssistantPlan;
        foreach (var (button, label) in _homeAssistantActions)
            ((TextBlock)button.Content!).Text = label();
        RefreshHomeAssistantSend();
    }

    private void ShowHomeAssistantTab(bool diagnostics)
    {
        if (_homeAssistantRequest != null || _homeAssistantApproved != null) return;
        StyleHomeSegment(_homeAssistantSettingsTab!, !diagnostics);
        StyleHomeSegment(_homeAssistantDiagnosticsTab!, diagnostics);
        RefreshHomeAssistantSend();
        SetHomeAssistantStatus(string.Empty);
        if (diagnostics)
        {
            HideAndroidSoftKeyboard();
            UpdateHomeAssistantDiagnostics();
        }
    }

    private void UpdateHomeAssistantDiagnostics()
    {
        if (_homeAssistantState == null) return;
        var state = AndroidStorage.ResolveVpnState();
        var label = state.State switch
        {
            VpnConnectionState.Connected => Strings.AssistantVpnActive,
            VpnConnectionState.Connecting => Strings.SmpStatusConnecting,
            VpnConnectionState.Disconnecting => Localization.Disconnecting,
            VpnConnectionState.Error => Localization.TunnelError(state.Reason),
            _ => Strings.AssistantVpnStopped,
        };
        _homeAssistantState.Text = Strings.AssistantDiagnosticsHint + "\n\n" + label + "\n" +
            Strings.PerAppPolicySummary(AndroidStorage.GetActivePerAppPolicy(),
            AndroidStorage.GetPerAppMode(), AndroidStorage.GetPerAppPackages());
    }

    private void PreviewHomeAssistantRouting(bool split)
    {
        var current = AndroidStorage.GetPerAppMode();
        var lastMode = AndroidStorage.GetPerAppLastMode();
        if (PerAppFilterMode.IsSplit(current) == split)
        {
            SetHomeAssistantStatus(Strings.AssistantNoChanges);
            return;
        }

        ConfirmHomeAssistant(split ? Strings.AndroidAssistantAppsConfirmation : Strings.AndroidAssistantAllConfirmation,
            Strings.AssistantConfirm, () =>
            {
                if (current != AndroidStorage.GetPerAppMode() || (split && lastMode != AndroidStorage.GetPerAppLastMode()))
                {
                    SetHomeAssistantStatus(Strings.AssistantSettingsChanged);
                    return;
                }
                SetHomeAssistantStatus(SetHomeRouting(split) ? Strings.AssistantPreferenceSaved : Strings.AssistantApplyFailed);
            });
    }

    private void PreviewHomeAssistantRequest()
    {
        var sources = AndroidStorage.ReadSimpleHomeSources();
        RefreshHomeAssistantEligibility(sources);
        if (_homeAssistantOverlay?.IsVisible != true) return;
        var goal = _homeAssistantGoal?.Text?.Trim() ?? string.Empty;
        if (!AndroidSimpleHomeState.IsValidAssistantGoal(goal))
        {
            SetHomeAssistantStatus(Strings.AssistantInvalidGoal);
            return;
        }
        var (action, control) = AndroidSimpleHomeState.AssistantAction(goal);
        switch (action)
        {
            case AndroidAssistantAction.Unsupported:
                SetHomeAssistantStatus(Strings.AndroidAssistantUnsupported);
                return;
            case AndroidAssistantAction.OpenPage:
                PreviewHomeAssistantPage(control!);
                return;
            case AndroidAssistantAction.Connect:
            case AndroidAssistantAction.Disconnect:
                PreviewHomeAssistantVpn(action == AndroidAssistantAction.Connect);
                return;
            case AndroidAssistantAction.UseApps:
            case AndroidAssistantAction.UseAllTraffic:
                PreviewHomeAssistantRouting(action == AndroidAssistantAction.UseApps);
                return;
            case AndroidAssistantAction.ConfigureAppRule:
                PreviewHomeAssistantPage("OpenApplications", Strings.AndroidAssistantChooseApp);
                return;
        }
        if (sources.AssistantSubscription is not { } feed)
        {
            SetHomeAssistantStatus(Strings.AssistantSubscription);
            return;
        }
        ConfirmHomeAssistant(Strings.AndroidAssistantSendNotice, Strings.AssistantPlan, () =>
        {
            if (_homeAssistantGoal?.Text?.Trim() != goal || ReadHomeAssistantFeed() is not { } current ||
                current.Id != feed.Id || current.Url != feed.Url)
            {
                SetHomeAssistantStatus(Strings.AssistantSettingsChanged);
                return;
            }
            _ = SendHomeAssistantRequestAsync(current, goal);
        });
    }

    private bool PreviewHomeAssistantPage(string control, string? message = null)
    {
        Action? open = control switch
        {
            "OpenServerSettings" => () => OpenServersFromHome(),
            "OpenSubscriptions" => () => OpenAdvancedShell(AdvancedTab.Subscribe),
            "OpenNetworkSettings" => () => OpenAdvancedShell(AdvancedTab.Settings),
            "OpenApplications" => ShowAppPicker,
            "OpenFreeConfigurations" => () => OpenAdvancedShell(AdvancedTab.Public),
            _ => null,
        };
        if (open == null) return false;
        ConfirmHomeAssistant(message ?? Strings.AssistantChangeDescription(control, null, null, false),
            Strings.AssistantConfirm, () =>
            {
                CloseHomeAssistant();
                open();
            });
        return true;
    }

    private void PreviewHomeAssistantVpn(bool connect)
    {
        var before = ReadHomeAssistantTunnel();
        if (before.Busy)
        {
            SetHomeAssistantStatus(Strings.AndroidAssistantVpnBusy);
            return;
        }
        if (connect == before.Connected)
        {
            SetHomeAssistantStatus(connect ? Strings.AssistantVpnActive : Strings.AssistantVpnStopped);
            return;
        }
        if (connect && !HasSavedSimpleConfig())
        {
            SetHomeAssistantStatus(Strings.AndroidErrorNoServerConfigured);
            return;
        }

        ConfirmHomeAssistant(Strings.AssistantChangeDescription("SetVpnConnected", connect, null, before.Connected),
            Strings.AssistantConfirm, () =>
            {
                if (ReadHomeAssistantTunnel() != before || MainActivity.Instance is not { } activity)
                {
                    SetHomeAssistantStatus(Strings.AssistantSettingsChanged);
                    return;
                }
                CloseHomeAssistant();
                if (connect) activity.RequestConnect();
                else activity.RequestDisconnect();
            });
    }

    private static (AndroidTunnelEvent? Owner, bool Connected, bool Busy) ReadHomeAssistantTunnel()
    {
        var owner = MainActivity.ReadTunnelEvent();
        var state = AndroidStorage.ResolveVpnState();
        var hasOwnedSession = owner is { StateEvent: not null, Session: not null } active &&
            MainActivity.ReadServiceEvent() is { } published &&
            active.StateEvent == published.StateEvent && active.Session == published.Session;
        var serviceLive = hasOwnedSession && state.State == VpnConnectionState.Connected && AndroidSingBoxRuntime.HasLiveTunnel();
        var transportActive = serviceLive && MainActivity.IsVpnTransportActive(MainActivity.Instance);
        var current = owner != null && owner == MainActivity.ReadTunnelEvent();
        var (connected, busy) = AndroidSimpleHomeState.Observe(state, current,
            owner is { } value && MainActivity.IsPreparing(value), hasOwnedSession, serviceLive, transportActive);
        return (owner, connected, busy);
    }

    private static SubscriptionEntry? ReadHomeAssistantFeed() => AndroidStorage.ReadSimpleHomeSources().AssistantSubscription;

    private static readonly AssistantControl[] HomeAssistantControls =
    [
        new(1, "OpenServerSettings", "press", null),
        new(2, "OpenSubscriptions", "press", null),
        new(3, "OpenNetworkSettings", "press", null),
        new(4, "OpenApplications", "press", null),
        new(5, "OpenFreeConfigurations", "press", null),
    ];

    private async Task SendHomeAssistantRequestAsync(SubscriptionEntry feed, string goal)
    {
        using var request = new CancellationTokenSource();
        _homeAssistantRequest = request;
        SetHomeAssistantStatus(Strings.AssistantPlanning);
        RefreshHomeAssistantSend();
        try
        {
            var tunnel = ReadHomeAssistantTunnel();
            var observation = new AssistantObservation(tunnel.Connected, tunnel.Busy, true, HomeAssistantControls, null);
            var result = await SubscriptionAssistantClient.Shared.StepAsync(feed.Url, goal, Localization.Ru, observation, request.Token);
            if (_homeAssistantRequest != request || request.IsCancellationRequested) return;
            if (ReadHomeAssistantFeed() is not { } current || current.Id != feed.Id || current.Url != feed.Url)
            {
                SetHomeAssistantStatus(Strings.AssistantSettingsChanged);
                return;
            }

            if (result is { Status: AssistantStepStatus.Act, Control: { } control } &&
                PreviewHomeAssistantPage(control.Name))
                return;
            SetHomeAssistantStatus(result.Status switch
            {
                AssistantStepStatus.AccessDenied => Strings.AssistantAccessDenied,
                AssistantStepStatus.RateLimited => Strings.AssistantRateLimited,
                AssistantStepStatus.InvalidRequest => Strings.AssistantInvalidGoal,
                AssistantStepStatus.EndpointUnavailable => Strings.AssistantEndpointUnavailable,
                AssistantStepStatus.Unavailable => Strings.AssistantUnavailable,
                _ => Strings.AndroidAssistantScope,
            });
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            if (_homeAssistantRequest == request) SetHomeAssistantStatus(Strings.AssistantUnavailable);
        }
        finally
        {
            if (_homeAssistantRequest == request)
            {
                _homeAssistantRequest = null;
                RefreshHomeAssistantSend();
            }
        }
    }

    private void ConfirmHomeAssistant(string message, string accept, Action approved)
    {
        SetHomeAssistantStatus(string.Empty);
        _homeAssistantApproved = approved;
        _homeAssistantConfirmation!.Text = message;
        ((TextBlock)_homeAssistantAccept!.Content!).Text = accept;
        _homeAssistantDecision!.IsVisible = true;
        RefreshHomeAssistantSend();
        HideAndroidSoftKeyboard();
        RevealHomeAssistantDecision();
    }

    private void ApproveHomeAssistant()
    {
        var approved = _homeAssistantApproved;
        DismissHomeAssistantDecision();
        if (_homeAssistantEntry?.IsVisible == true) approved?.Invoke();
    }

    private void CancelHomeAssistantDecision()
    {
        DismissHomeAssistantDecision();
        SetHomeAssistantStatus(Strings.AssistantNoChanges);
        FocusHomeAssistant(_homeAssistantDiagnosticsTab!.IsChecked == true
            ? _homeAssistantDiagnosticsTab : _homeAssistantSend!);
    }

    private void RevealHomeAssistantDecision() => Dispatcher.UIThread.Post(() =>
    {
        if (_homeAssistantOverlay?.IsVisible != true || _homeAssistantApproved == null) return;
        _homeAssistantConfirmation!.Focus();
        _homeAssistantScroller!.Offset = default;
    }, DispatcherPriority.Loaded);

    private void DismissHomeAssistantDecision()
    {
        _homeAssistantApproved = null;
        _homeAssistantDecision!.IsVisible = false;
        RefreshHomeAssistantSend();
    }

    private void RefreshHomeAssistantSend()
    {
        if (_homeAssistantSend == null) return;
        var busy = _homeAssistantRequest != null || _homeAssistantApproved != null;
        var goal = _homeAssistantGoal?.Text?.Trim() ?? string.Empty;
        _homeAssistantSend.IsEnabled = !busy && goal.Length != 0;
        var notice = busy ? null : AndroidSimpleHomeState.AssistantComposerNotice(goal);
        _homeAssistantNotice!.Text = notice;
        _homeAssistantNotice.IsVisible = notice != null;
        AutomationProperties.SetHelpText(_homeAssistantGoal!, notice ?? string.Empty);
        _homeAssistantGoal!.IsEnabled = !busy;
        _homeAssistantSettingsTab!.IsEnabled = _homeAssistantDiagnosticsTab!.IsEnabled = !busy;
        var diagnostics = _homeAssistantDiagnosticsTab.IsChecked == true;
        var deciding = _homeAssistantApproved != null;
        _homeAssistantSettings!.IsVisible = !deciding && !diagnostics;
        _homeAssistantDiagnostics!.IsVisible = !deciding && diagnostics;
        _homeAssistantDiagnostics.IsEnabled = !busy;
    }

    private void SetHomeAssistantStatus(string text)
    {
        _homeAssistantStatus!.Text = text;
        _homeAssistantStatus.IsVisible = text.Length != 0;
    }

    private void FocusHomeAssistant(Control control) => Dispatcher.UIThread.Post(() =>
    {
        if (_homeAssistantOverlay?.IsVisible == true && control.IsEffectivelyVisible)
        {
            control.Focus();
            control.BringIntoView();
        }
    }, DispatcherPriority.Loaded);
}

using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using VPNRouter.App.Localization;
using VPNRouter.App.ViewModels;
using VPNRouter.Core.Models;

namespace VPNRouter.App.Controls;

/// <summary>Bind acceptance to the same action and item that opened the flyout.</summary>
public abstract class ConfirmationButton : Button
{
    protected override Type StyleKeyOverride => typeof(Button);
    internal Flyout? Prompt { get; private set; }

    protected sealed record Request(object Item, string Question, string Name, string? Accept = null);
    protected abstract Request? Describe();

    protected override void OnClick()
    {
        if (Prompt != null || Describe() is not { } target || Command is not { } command) return;
        var cancel = new Button { Content = Strings.Cancel, MinHeight = 34 };
        var accept = new Button { Content = target.Accept ?? Strings.Remove, MinHeight = 34, Classes = { "danger-soft" } };
        AutomationProperties.SetName(accept, $"{accept.Content}. {target.Question} {target.Name}");
        var prompt = Prompt = new Flyout
        {
            Content = new StackPanel
            {
                Width = 260,
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = target.Question, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                    new ScrollViewer
                    {
                        MaxHeight = 120,
                        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                        Content = new TextBlock { Text = target.Name, TextWrapping = TextWrapping.Wrap }
                    },
                    new WrapPanel
                    {
                        HorizontalAlignment = HorizontalAlignment.Right,
                        ItemSpacing = 8, LineSpacing = 6, Children = { cancel, accept }
                    }
                }
            }
        };
        prompt.Opened += (_, _) => cancel.Focus();
        prompt.Closed += (_, _) => Prompt = null;
        cancel.Click += (_, _) => prompt.Hide();
        accept.Click += (_, _) =>
        {
            if (!ReferenceEquals(Prompt, prompt) || !prompt.IsOpen) return;
            prompt.Hide();
            if (this.IsAttachedToVisualTree() && IsEffectivelyVisible && IsEffectivelyEnabled &&
                ReferenceEquals(command, Command) && target == Describe() && command.CanExecute(CommandParameter))
                base.OnClick();
        };
        prompt.ShowAt(this);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Prompt?.Hide();
        base.OnDetachedFromVisualTree(e);
    }
}

public sealed class RemovalButton : ConfirmationButton
{
    protected override Request? Describe() => CommandParameter switch
    {
        ServerViewModel server => new((server, SubscriptionEntry.RowKey(server.SnapshotEntry()),
            server.SourceEntry.DirectIpv6), Strings.RemoveServerQuestion,
            server.DisplayName == server.Endpoint ? server.DisplayName : $"{server.DisplayName}\n{server.Endpoint}"),
        SubscriptionViewModel source => new((source, source.Url, source.Enabled, source.UnderlyingEntry.Servers,
            source.UnderlyingEntry.Servers.Count), Strings.RemoveSourceQuestion,
            source.ShowSourceHost ? $"{source.DisplayName}\n{source.SourceHost}" : source.DisplayName),
        AppGroupViewModel group => new(group, Strings.RemoveCategoryQuestion, group.DisplayName),
        AppItemViewModel app => new(app, app.IsSavedExclusionOnly
            ? Strings.RemoveExclusionQuestion : Strings.RemoveProcessQuestion, app.ProcessName),
        null when DataContext is MainWindowViewModel { SelectedCustomConfig: { } config } vm &&
                  ReferenceEquals(Command, vm.RemoveCustomConfigCommand) =>
            new(config, Strings.RemoveConfigQuestion, config.Name),
        _ => null
    };
}

public sealed class ConflictChoiceButton : ConfirmationButton
{
    protected override Request? Describe()
    {
        if (DataContext is not MainWindowViewModel vm || !vm.HasConflictingVpnWarning) return null;
        if (ReferenceEquals(Command, vm.KillConflictingVpnCommand) && vm.CanReviewConflicts)
            return new(vm.ConflictSnapshot, Strings.ConflictForceQuestion, vm.ConflictTargets, Strings.ConflictForceAccept);
        if (ReferenceEquals(Command, vm.IgnoreVpnConflictAndConnectCommand))
            return new(vm.ConflictSnapshot, Strings.ConflictIgnoreQuestion, vm.ConflictTargets, Strings.ConflictConnectAccept);
        return null;
    }
}

public sealed class RemoveToolServicesButton : ConfirmationButton
{
    protected override Request? Describe() => DataContext switch
    {
        MainWindowViewModel owner when ReferenceEquals(Command, owner.RemoveZapretServiceCommand) =>
            new(owner, Strings.ToolServiceQuestion, Strings.ToolServiceImpact),
        Zapret2ViewModel other when ReferenceEquals(Command, other.RemoveZapretServiceCommand) =>
            new(other, Strings.ToolServiceQuestion, Strings.ToolServiceImpact),
        _ => null
    };
}

public sealed class ReplaceProxySecretButton : ConfirmationButton
{
    protected override Request? Describe() =>
        DataContext is MainWindowViewModel { HasProxySecret: true, IsTgProxyDownloading: false } vm &&
        ReferenceEquals(Command, vm.RegenerateTgProxySecretCommand)
            ? new((vm, vm.ProxySecretRevision, vm.TgProxyEnabled), Strings.ProxyReplaceQuestion,
                Strings.ProxyReplaceDetails, Strings.ProxyReplaceAccept)
            : null;
}

using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using VPNRouter.App.Localization;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.App.ViewModels;

/// <summary>Six editable fields. Keep partial input away from the settings and live route.</summary>
public sealed partial class ManualServerDraft : ViewModelBase
{
    private readonly ServerViewModel _target;
    private readonly string _originalKey;
    private readonly (string Name, string Host, int Port, string Uuid, string Key, string ShortId) _initial;
    private Func<string>? _issue;

    internal ManualServerDraft(ServerViewModel row)
    {
        _target = row;
        _originalKey = SubscriptionEntry.RowKey(row.SourceEntry);
        _initial = Values(row);
        _name = _initial.Name;
        _server = _initial.Host;
        _port = row.Port.ToString(CultureInfo.InvariantCulture);
        _uuid = _initial.Uuid;
        _publicKey = _initial.Key;
        _shortId = _initial.ShortId;
        HasIdentifier = row.SourceEntry.Protocol?.ToLowerInvariant() is "vless" or "vmess";
        HasReality = string.Equals(row.Security, "reality", StringComparison.OrdinalIgnoreCase);
    }

    [ObservableProperty] private string _name;
    [ObservableProperty] private string _server;
    [ObservableProperty] private string _port;
    [ObservableProperty] private string _uuid;
    [ObservableProperty] private string _publicKey;
    [ObservableProperty] private string _shortId;

    public bool HasIdentifier { get; }
    public bool HasReality { get; }
    public bool Modified => Name != _initial.Name || Server != _initial.Host ||
        Port != _initial.Port.ToString(CultureInfo.InvariantCulture) || Uuid != _initial.Uuid ||
        PublicKey != _initial.Key || ShortId != _initial.ShortId;
    public string Message => _issue?.Invoke() ?? string.Empty;
    internal int Revision { get; private set; }

    private static (string, string, int, string, string, string) Values(ServerViewModel row) =>
        (row.Name ?? "", row.Server ?? "", row.Port, row.Uuid ?? "", row.PublicKey ?? "", row.ShortId ?? "");

    internal bool StillMatches(ServerViewModel row) => ReferenceEquals(_target, row) &&
        _initial == Values(row) &&
        _originalKey == SubscriptionEntry.RowKey(row.SourceEntry);

    internal void ShowIssue(Func<string> message)
    {
        _issue = message;
        NotifyLanguageChanged();
    }

    internal void NotifyLanguageChanged() => OnPropertyChanged(nameof(Message));

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(Message) or nameof(Modified)) return;
        Revision++;
        OnPropertyChanged(nameof(Modified));
        if (_issue == null) return;
        _issue = null;
        OnPropertyChanged(nameof(Message));
    }

    internal bool TryApply(VlessServerEntry copy)
    {
        var host = VlessUriParser.NormalizeHost(Server?.Trim() ?? "");
        if (Server != _initial.Host && Uri.CheckHostName(host) == UriHostNameType.Unknown)
            return Invalid(() => Strings.ManualEditHost);
        if (!int.TryParse(Port?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var port) ||
            port is < 1 or > 65535)
            return Invalid(() => Strings.ManualEditPort);
        if (HasIdentifier && Uuid != _initial.Uuid && (string.IsNullOrWhiteSpace(Uuid) || Uuid.Trim().Any(char.IsWhiteSpace)))
            return Invalid(() => Strings.ManualEditId);
        if (HasReality && PublicKey != _initial.Key && !VlessUriParser.IsValidRealityPublicKey(PublicKey?.Trim()))
            return Invalid(() => Strings.ManualEditKey);
        if (HasReality && ShortId != _initial.ShortId && !VlessUriParser.IsValidRealityShortId(ShortId?.Trim()))
            return Invalid(() => Strings.ManualEditShort);

        if (Name != _initial.Name) copy.Name = Name?.Trim() ?? "";
        if (Server != _initial.Host)
        {
            copy.Server = host;
            copy.DirectIpv6 = null;
        }
        copy.Port = port;
        if (HasIdentifier && Uuid != _initial.Uuid) copy.Uuid = Uuid.Trim();
        if (HasReality && (PublicKey != _initial.Key || ShortId != _initial.ShortId))
        {
            copy.Reality ??= new VlessRealityConfig { Enabled = true };
            if (PublicKey != _initial.Key) copy.Reality.PublicKey = PublicKey?.Trim() ?? "";
            if (ShortId != _initial.ShortId) copy.Reality.ShortId = ShortId?.Trim() ?? "";
        }
        return true;
    }

    private bool Invalid(Func<string> message)
    {
        ShowIssue(message);
        return false;
    }
}

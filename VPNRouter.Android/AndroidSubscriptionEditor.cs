using VPNRouter.Core.Models;

namespace VPNRouter.Android;

// Keep a draft across view rebuilds, but never let it overwrite an edited or imported registration.
internal sealed class AndroidSubscriptionEditor(SubscriptionEntry source, string? revision)
{
    private readonly string _id = source.Id;
    private readonly string _originalUrl = source.Url;
    private readonly string _originalName = source.Name;
    internal string? Name { get; set; } = SafeName(source);
    internal string? Url { get; set; } = source.Url;
    internal bool ChangesAddress => _originalUrl != Url?.Trim();
    internal bool Changed => ChangesAddress || (Name?.Trim() ?? "") != SafeName(_originalName, _originalUrl);

    internal static string SafeName(SubscriptionEntry source) => SafeName(source.Name, source.Url);
    private static string SafeName(string? name, string? url) =>
        string.IsNullOrWhiteSpace(name) || name == url || name.Contains("://", StringComparison.Ordinal)
            ? AndroidSubscriptionRefresh.SubscriptionHost(url) ?? string.Empty : name.Trim();

    internal bool Matches(SubscriptionEntry feed) =>
        _id == feed.Id && _originalUrl == feed.Url && _originalName == feed.Name;

    internal bool Current(List<SubscriptionEntry> feeds, string? importRevision) =>
        revision == importRevision && feeds.Count(Matches) == 1;

    internal enum Failure { Changed, Invalid, Duplicate, Disabled }

    internal Failure? Save(List<SubscriptionEntry> feeds, string? importRevision)
    {
        if (!Current(feeds, importRevision)) return Failure.Changed;
        var current = feeds.Find(Matches)!;
        if (AndroidSubscriptionRefresh.IsManualServerList(current)) return Failure.Invalid;
        var url = Url?.Trim();
        if (string.IsNullOrEmpty(url) || !AndroidSubscriptionRefresh.IsSubscriptionUrl(url)) return Failure.Invalid;
        if (ChangesAddress && feeds.Find(feed => feed.Url == url) is { } duplicate)
            return duplicate.Enabled ? Failure.Duplicate : Failure.Disabled;
        // Never preserve the previous provider's generated host label across an address change.
        var useHost = ChangesAddress && Name?.Trim() == AndroidSubscriptionRefresh.SubscriptionHost(current.Url);
        current.Name = SafeName(useHost ? null : Name, url);
        current.Url = url;
        return null;
    }
}

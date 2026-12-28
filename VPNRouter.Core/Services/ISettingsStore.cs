#nullable enable

using System;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

public interface ISettingsStore
{
    AppSettings Load(string? path = null);

    void Save(AppSettings settings, string? path = null);

    bool TrySave(AppSettings settings, string? path, Func<Action, bool> publish) =>
        !SafeMode.Enabled && publish(() => Save(settings, path));

    string? ResetToDefaults(string? path = null);

    string? ConsumeRecoveryNotice();

    (int Count, string AtUtc) ConsumePlaceholderPruneNotice(AppSettings settings);

    void StartWatching(string? path = null, Action<AppSettings>? onReload = null);

    void WatchRevisions(Action<AppSettings?, string> onReload) =>
        StartWatching(onReload: settings => onReload(settings, SettingsLoader.GetSubmittedRevision(settings)));

    void StopWatching();
}

public sealed class RealSettingsStore : ISettingsStore
{
    public static RealSettingsStore Instance { get; } = new();

    private RealSettingsStore() { }

    private Task<SettingsLoader.StartupRead?>? _startupRead;

    internal void PrepareDesktopRead() =>
        _startupRead = Task.Run(() => SettingsLoader.ReadForStartup(AppPaths.ConfigYamlPath));

    public AppSettings Load(string? path = null)
    {
        var startup = Interlocked.Exchange(ref _startupRead, null);
        var settings = SettingsLoader.Load(path, startup?.GetAwaiter().GetResult());
        new SubscriptionRejectionJournal(path ?? AppPaths.ConfigYamlPath).RetireRevokedCaches(settings);
        return settings;
    }

    public void Save(AppSettings settings, string? path = null) =>
        SettingsLoader.Save(settings, path);

    public bool TrySave(AppSettings settings, string? path, Func<Action, bool> publish) =>
        SettingsLoader.TrySave(settings, path, publish);

    public string? ResetToDefaults(string? path = null) =>
        SettingsLoader.ResetToDefaults(path);

    public string? ConsumeRecoveryNotice() =>
        SettingsLoader.ConsumeRecoveryNotice();

    public (int Count, string AtUtc) ConsumePlaceholderPruneNotice(AppSettings settings) =>
        SettingsLoader.ConsumePlaceholderPruneNotice(settings);

    public void StartWatching(string? path = null, Action<AppSettings>? onReload = null) =>
        SettingsLoader.StartWatching(path, onReload);

    public void WatchRevisions(Action<AppSettings?, string> onReload) => SettingsLoader.WatchRevisions(null, onReload);

    public void StopWatching() => SettingsLoader.StopWatching();
}

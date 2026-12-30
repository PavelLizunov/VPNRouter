using System.Runtime.ExceptionServices;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using VPNRouter.Core.Models;
using VPNRouter.Core.Yaml;

namespace VPNRouter.Core.Services;

public static class SettingsLoader
{
    private static readonly string DefaultConfigPath = AppPaths.ConfigYamlPath;

    public static string? LastRecoveryNotice { get; private set; }

    public static string? ConsumeRecoveryNotice()
    {
        var notice = LastRecoveryNotice;
        LastRecoveryNotice = null;
        return notice;
    }

    internal sealed class StartupRead(string yaml, AppSettings settings)
    {
        internal AppSettings? ForText(string current) => current == yaml ? settings : null;
    }

    internal static StartupRead? ReadForStartup(string path)
    {
        if (SafeMode.Enabled || !File.Exists(path)) return null;
        try
        {
            var yaml = ReadSettingsText(path);
            return new StartupRead(yaml, ReadValidatedSettings(yaml));
        }
        catch (Exception) { return null; } // Only the foreground load can report or recover a bad file.
    }

    internal static AppSettings Load(string? path = null, StartupRead? startup = null)
    {
        try
        {
            return LoadCore(path, startup);
        }
        catch (Exception ex)
        {
            try
            {
                Console.Error.WriteLine($"[SettingsLoader] Load failed ({ex.GetType().Name}). Using defaults.");
            }
            catch { }
            return CreateDefaults().EnsureSane();
        }
    }

    private static AppSettings LoadCore(string? path, StartupRead? startup)
    {
        var configPath = path ?? DefaultConfigPath;

        if (SafeMode.Enabled)
            return CreateDefaults().EnsureSane();

        if (!File.Exists(configPath))
            return CreateDefaultsAndWriteExample(configPath);

        if (!TryReadConfig(configPath, out var yaml))
            return CreateDefaults().EnsureSane();

        AppSettings parsed;
        try
        {
            // A concurrent writer may have replaced the file, even keeping its size and timestamp.
            parsed = Normalize(startup?.ForText(yaml) ?? ReadValidatedSettings(yaml), persistMigrations: true);
        }
        catch (Exception parseEx)
        {
            return RecoverFromUnparsableConfig(configPath, parseEx);
        }

        var validation = SettingsValidator.Validate(parsed);
        if (validation.Warnings.Count > 0)
            Console.Error.WriteLine($"[SettingsValidator] Warnings: {validation.Warnings.Count}");
        if (!validation.IsValid)
            return RecoverFromInvalidConfig(configPath, validation);

        PersistClashApiSecretIfMissing(parsed, yaml, configPath);
        LogLoadedSummary(parsed);

        return parsed;
    }

    private static AppSettings CreateDefaultsAndWriteExample(string configPath)
    {
        var defaults = CreateDefaults().EnsureSane();
        try { WriteExample(configPath, defaults); }
        catch (Exception writeEx)
        {
            try
            {
                Console.Error.WriteLine(
                    $"[SettingsLoader] Could not write example settings ({writeEx.GetType().Name}). Using in-memory defaults.");
            }
            catch { }
        }
        return defaults;
    }

    private static string ReadSettingsText(string path)
    {
        // The service publishes by atomic replacement during auto-failover.
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = new StreamReader(file);
        return reader.ReadToEnd();
    }

    private static bool TryReadConfig(string configPath, out string yaml)
    {
        try
        {
            yaml = ReadSettingsText(configPath);
        }
        catch (Exception readEx)
        {
            try
            {
                Console.Error.WriteLine(
                    $"[SettingsLoader] Could not read settings ({readEx.GetType().Name}). Using session defaults.");
            }
            catch { }
            yaml = string.Empty;
            return false;
        }
        return true;
    }

    private static AppSettings RecoverFromUnparsableConfig(string configPath, Exception parseEx)
    {
        try
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var backup = $"{configPath}.unloadable-{stamp}";
            File.Move(configPath, backup, overwrite: false);
            Console.Error.WriteLine(
                $"[SettingsLoader] Settings parse failed ({parseEx.GetType().Name}). Backup saved. Using session defaults.");
            LastRecoveryNotice =
                $"config.yaml parse failed ({parseEx.GetType().Name}); restored defaults. Backup: {backup}";
        }
        catch
        {
            LastRecoveryNotice =
                $"config.yaml parse failed ({parseEx.GetType().Name}); restored defaults.";
        }
        return CreateDefaults().EnsureSane();
    }

    private static AppSettings RecoverFromInvalidConfig(string configPath, SettingsValidationResult validation)
    {
        var reasonsJoined = string.Join("; ", validation.Reasons);
        string? backup = null;
        try
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            backup = $"{configPath}.invalid-{stamp}";
            File.Move(configPath, backup, overwrite: false);
        }
        catch
        {
            backup = null;
        }

        var defaults = CreateDefaults();
        try { Save(defaults, configPath); }
        catch { }

        Console.Error.WriteLine(
            $"[SettingsValidation] Settings rejected. Errors: {validation.Reasons.Count}, backup saved: {backup != null}. Using defaults.");
        LastRecoveryNotice = backup != null
            ? $"config.yaml was invalid ({reasonsJoined}); restored defaults. Backup: {backup}"
            : $"config.yaml was invalid ({reasonsJoined}); restored defaults.";
        return defaults;
    }

    private static void PersistClashApiSecretIfMissing(AppSettings parsed, string yaml, string configPath)
    {
        try
        {
            if (!string.IsNullOrEmpty(parsed.SingBox?.ClashApiSecret) &&
                !yaml.Contains("clash_api_secret:", StringComparison.Ordinal))
            {
                Save(parsed, configPath);
            }
        }
        catch { }
    }

    private static void LogLoadedSummary(AppSettings parsed)
    {
        try
        {
            var mode = parsed.App.ConfigMode.Trim().ToLowerInvariant();
            var summary = $"[SettingsLoader] Loaded schema={parsed.SchemaVersion}, config_mode={mode}, " +
                $"subscriptions={parsed.App.Subscriptions.Count}, vless.servers={parsed.Vless.Servers.Count}";
            Console.Error.WriteLine(summary);
            Serilog.Log.Information("{SettingsSummary:l}", summary);
        }
        catch { }
    }

    internal static AppSettings Copy(AppSettings settings)
    {
        var copy = SettingsCloner.Clone(settings);
        foreach (var feed in copy.App?.Subscriptions ?? [])
            if (feed?.Servers != null) DualStackRoutes.BindHops(feed.Servers);
        copy.ProjectedSubscriptionCaches = settings.ProjectedSubscriptionCaches;
        return copy;
    }

    internal static string GetSubmittedRevision(AppSettings settings) => GetRevision(Serialize(settings));

    internal static string GetRevision(string yaml) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(yaml)));

    internal static AppSettings? ParseLiveCandidate(string yaml) => ParseCandidate(yaml, false, out _);

    internal static AppSettings? ParseRepairCandidate(string yaml, out int? normalizedMtu) =>
        ParseCandidate(yaml, true, out normalizedMtu);

    private static AppSettings? ParseCandidate(string yaml, bool repairMtu, out int? normalizedMtu)
    {
        normalizedMtu = null;
        if (string.IsNullOrWhiteSpace(yaml)) return null;
        try
        {
            var candidate = Parse(yaml, persistMigrations: false);
            if (repairMtu && AssistantRepairPolicy.SuggestMtu(candidate.Tun, null) is int mtu)
            {
                candidate.Tun.Mtu = mtu;
                normalizedMtu = mtu;
            }
            return SettingsValidator.Validate(candidate).IsValid ? candidate : null;
        }
        catch (Exception) { return null; }
    }

    private static readonly IDeserializer YamlDeserializer =
        new StaticDeserializerBuilder(new YamlStaticContext())
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .WithTypeConverter(new DateTimeOffsetYamlConverter())
            .IgnoreUnmatchedProperties()
            .Build();

    private static readonly ISerializer YamlSerializer =
        new StaticSerializerBuilder(new YamlStaticContext())
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .WithTypeConverter(new DateTimeOffsetYamlConverter())
            .Build();

    private static readonly HashSet<string> KnownRootKeys = new(StringComparer.Ordinal)
    {
        "schema_version", "app", "profile_sources", "active_profile",
        "vless", "tun", "dns", "singbox", "monitoring",
        "custom_apps", "custom_group_apps", "custom_categories", "update",
        "emergency_channel",
    };

    private static AppSettings Deserialize(string yaml) =>
        YamlDeserializer.Deserialize<AppSettings>(yaml);

    internal static string Serialize(AppSettings settings) =>
        YamlSerializer.Serialize(settings);

    public static AppSettings Parse(string yaml) => Parse(yaml, persistMigrations: true);

    // Single-pass streaming validator fed directly to the typed deserializer.
    // Preserves YamlStream syntax, root-mapping, KnownRootKeys, duplicate-key and
    // anchor/alias checks without building a throwaway DOM or buffering events.
    private sealed class ValidatingSettingsParser(IParser source) : IParser
    {
        private struct ContainerFrame
        {
            public bool IsMapping;
            public bool ExpectingKey;
            public bool CompletingComplexKey;
        }

        private readonly List<ContainerFrame> _frames = new(8);
        private readonly List<HashSet<string>> _keySets = new(8);
        private HashSet<string>? _definedAnchors;
        private int _docCount;
        private bool _inFirstDoc;
        private bool _expectingRoot;
        private bool _hasKnownKey;

        public ParsingEvent? Current { get; private set; }
        public InvalidDataException? ValidationFailure { get; private set; }
        public bool RequiresCompatibilityFallback { get; private set; }
        public bool ReachedStreamEnd { get; private set; }

        public bool MoveNext()
        {
            bool moved;
            try
            {
                moved = source.MoveNext();
            }
            catch (Exception ex)
            {
                throw Fail(new InvalidDataException($"config.yaml is not valid YAML: {ex.Message}", ex));
            }

            if (!moved)
            {
                Current = null;
                return false;
            }

            var ev = source.Current!;
            Current = ev;
            Inspect(ev);
            return true;
        }

        private InvalidDataException Fail(InvalidDataException ex)
        {
            ValidationFailure ??= ex;
            return ex;
        }

        private void Inspect(ParsingEvent ev)
        {
            // Hot path: scalar inside a mapping (the vast majority of events in config.yaml).
            if (ev is Scalar scalar && !_expectingRoot && _frames.Count > 0)
            {
                if (!scalar.Anchor.IsEmpty)
                    (_definedAnchors ??= new HashSet<string>(StringComparer.Ordinal)).Add(scalar.Anchor.Value);

                var topIdx = _frames.Count - 1;
                var top = _frames[topIdx];
                if (!top.IsMapping) return;

                if (top.ExpectingKey)
                {
                    var keyText = scalar.Value ?? string.Empty;
                    if (!_keySets[topIdx].Add(keyText))
                        throw Fail(new InvalidDataException(
                            $"config.yaml is not valid YAML: Duplicate key '{keyText}'."));
                    if (topIdx == 0 && _inFirstDoc && scalar.Value != null && KnownRootKeys.Contains(scalar.Value))
                        _hasKnownKey = true;
                    top.ExpectingKey = false;
                }
                else
                {
                    top.ExpectingKey = true;
                }
                _frames[topIdx] = top;
                return;
            }

            InspectNonHot(ev);
        }

        private void InspectNonHot(ParsingEvent ev)
        {
            switch (ev)
            {
                case StreamStart:
                case Comment:
                    return;

                case StreamEnd:
                    ReachedStreamEnd = true;
                    return;

                case DocumentStart:
                    _docCount++;
                    _definedAnchors?.Clear();
                    _frames.Clear();
                    _inFirstDoc = _docCount == 1;
                    _expectingRoot = _inFirstDoc;
                    if (_inFirstDoc) _hasKnownKey = false;
                    return;

                case DocumentEnd:
                    _inFirstDoc = false;
                    _expectingRoot = false;
                    _frames.Clear();
                    return;
            }

            if (ev is NodeEvent nodeEvent && !nodeEvent.Anchor.IsEmpty)
            {
                (_definedAnchors ??= new HashSet<string>(StringComparer.Ordinal)).Add(nodeEvent.Anchor.Value);
            }
            else if (ev is AnchorAlias alias)
            {
                // Aliases (especially as mapping keys or root keys) are rare in config.yaml;
                // defer to the exact YamlStream compatibility path so alias key resolution,
                // duplicate detection, and KnownRootKeys checks match baseline identically.
                RequiresCompatibilityFallback = true;
                if (_definedAnchors == null || !_definedAnchors.Contains(alias.Value.Value))
                    throw Fail(new InvalidDataException(
                        $"config.yaml is not valid YAML: Anchor '{alias.Value}' not found."));
            }

            if (_expectingRoot)
            {
                _expectingRoot = false;
                if (ev is not MappingStart)
                {
                    var nodeType = ev switch
                    {
                        Scalar => "Scalar",
                        SequenceStart => "Sequence",
                        AnchorAlias => "Alias",
                        _ => ev.GetType().Name
                    };
                    throw Fail(new InvalidDataException(
                        $"config.yaml root must be a YAML mapping (key: value pairs), got {nodeType}. Check indentation / syntax."));
                }
                PushMapping();
                return;
            }

            if (_frames.Count == 0)
            {
                if (ev is MappingStart) PushMapping();
                else if (ev is SequenceStart) PushSequence();
                return;
            }

            var topIdx = _frames.Count - 1;
            var top = _frames[topIdx];

            if (top.IsMapping)
            {
                if (top.ExpectingKey)
                {
                    switch (ev)
                    {
                        case MappingEnd:
                            _frames.RemoveAt(topIdx);
                            if (topIdx == 0 && _inFirstDoc && !_hasKnownKey)
                            {
                                throw Fail(new InvalidDataException(
                                    "config.yaml does not contain any recognized VPNRouter settings keys " +
                                    $"(expected at least one of: {string.Join(", ", KnownRootKeys.Take(5))}, ...). " +
                                    "The file may be corrupted or from a different application."));
                            }
                            if (_frames.Count > 0) OnChildContainerClosed();
                            break;

                        case AnchorAlias:
                            RequiresCompatibilityFallback = true;
                            top.ExpectingKey = false;
                            _frames[topIdx] = top;
                            break;

                        case MappingStart:
                            RequiresCompatibilityFallback = true;
                            top.ExpectingKey = false;
                            top.CompletingComplexKey = true;
                            _frames[topIdx] = top;
                            PushMapping();
                            break;

                        case SequenceStart:
                            RequiresCompatibilityFallback = true;
                            top.ExpectingKey = false;
                            top.CompletingComplexKey = true;
                            _frames[topIdx] = top;
                            PushSequence();
                            break;
                    }
                }
                else
                {
                    switch (ev)
                    {
                        case AnchorAlias:
                            top.ExpectingKey = true;
                            _frames[topIdx] = top;
                            break;

                        case MappingStart:
                            PushMapping();
                            break;

                        case SequenceStart:
                            PushSequence();
                            break;
                    }
                }
            }
            else
            {
                switch (ev)
                {
                    case SequenceEnd:
                        _frames.RemoveAt(topIdx);
                        if (_frames.Count > 0) OnChildContainerClosed();
                        break;

                    case MappingStart:
                        PushMapping();
                        break;

                    case SequenceStart:
                        PushSequence();
                        break;
                }
            }
        }

        private void PushMapping()
        {
            var depth = _frames.Count;
            while (_keySets.Count <= depth)
                _keySets.Add(new HashSet<string>(StringComparer.Ordinal));
            _keySets[depth].Clear();
            _frames.Add(new ContainerFrame { IsMapping = true, ExpectingKey = true });
        }

        private void PushSequence()
        {
            _frames.Add(new ContainerFrame { IsMapping = false });
        }

        private void OnChildContainerClosed()
        {
            var parentIdx = _frames.Count - 1;
            var parent = _frames[parentIdx];
            if (!parent.IsMapping) return;

            if (parent.CompletingComplexKey)
            {
                parent.CompletingComplexKey = false;
                parent.ExpectingKey = false;
            }
            else
            {
                parent.ExpectingKey = true;
            }
            _frames[parentIdx] = parent;
        }
    }

    internal static AppSettings ReadValidatedSettings(string yaml)
    {
        if (string.IsNullOrWhiteSpace(yaml)) return Deserialize(yaml);
        using var reader = new StringReader(yaml);
        var parser = new ValidatingSettingsParser(new Parser(reader));
        AppSettings parsed;
        try
        {
            parsed = YamlDeserializer.Deserialize<AppSettings>(parser);
            // Validate any remaining tokens or trailing documents through StreamEnd.
            while (parser.MoveNext()) { }
        }
        catch (InvalidDataException)
        {
            if (parser.RequiresCompatibilityFallback)
                return ReadValidatedSettingsWithDom(yaml);
            throw;
        }
        catch
        {
            if (parser.ValidationFailure != null && !parser.RequiresCompatibilityFallback)
                ExceptionDispatchInfo.Capture(parser.ValidationFailure).Throw();
            // Aliases, complex mapping keys, or deserialization errors encountered before StreamEnd
            // defer to the exact baseline YamlStream validation path so structural/duplicate-key
            // InvalidDataException precedence and alias resolution match baseline identically.
            if (parser.RequiresCompatibilityFallback || !parser.ReachedStreamEnd)
                return ReadValidatedSettingsWithDom(yaml);
            throw;
        }

        if (parser.RequiresCompatibilityFallback)
            return ReadValidatedSettingsWithDom(yaml);

        return parsed;
    }

    internal static AppSettings ReadValidatedSettingsWithDom(string yaml)
    {
        if (string.IsNullOrWhiteSpace(yaml)) return Deserialize(yaml);
        using var reader = new StringReader(yaml);
        try
        {
            var yamlStream = new YamlStream();
            yamlStream.Load(new Parser(reader));
            if (yamlStream.Documents.Count > 0)
            {
                var root = yamlStream.Documents[0].RootNode;
                if (root is not YamlMappingNode map)
                    throw new InvalidDataException(
                        $"config.yaml root must be a YAML mapping (key: value pairs), got {root.NodeType}. Check indentation / syntax.");

                var hasKnownKey = map.Children.Keys
                    .OfType<YamlScalarNode>()
                    .Any(k => k.Value != null && KnownRootKeys.Contains(k.Value));
                if (!hasKnownKey)
                    throw new InvalidDataException(
                        "config.yaml does not contain any recognized VPNRouter settings keys " +
                        $"(expected at least one of: {string.Join(", ", KnownRootKeys.Take(5))}, ...). " +
                        "The file may be corrupted or from a different application.");
            }
        }
        catch (InvalidDataException) { throw; }
        catch (Exception ex)
        {
            throw new InvalidDataException($"config.yaml is not valid YAML: {ex.Message}", ex);
        }
        return Deserialize(yaml);
    }

    private static AppSettings Parse(string yaml, bool persistMigrations) =>
        Normalize(ReadValidatedSettings(yaml), persistMigrations);

    private static AppSettings Normalize(AppSettings settings, bool persistMigrations)
    {
        settings = settings.EnsureSane();

        if (string.Equals(settings.Vless.Server, "your.server.com", StringComparison.OrdinalIgnoreCase))
        {
            settings.Vless.Server = string.Empty;
            settings.Vless.Uuid = string.Empty;
            settings.Vless.Reality = new VlessRealityConfig();
        }
        if (string.Equals(settings.Vless.Uuid, "your-uuid-here", StringComparison.OrdinalIgnoreCase))
        {
            settings.Vless.Uuid = string.Empty;
        }
        settings.Vless.Servers.RemoveAll(s =>
            string.Equals(s.Server, "your.server.com", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(s.Uuid,   "your-uuid-here",  StringComparison.OrdinalIgnoreCase) ||
            (string.IsNullOrWhiteSpace(s.Server) && string.IsNullOrWhiteSpace(s.Uuid)));

        settings.App.RoutingMode = string.IsNullOrWhiteSpace(settings.App.RoutingMode)
            ? "split"
            : settings.App.RoutingMode.Trim().ToLowerInvariant();

        if (string.IsNullOrWhiteSpace(settings.App.Theme))
            settings.App.Theme = "light";

        if (settings.SchemaVersion < AppSettings.CurrentSchemaVersion)
        {
            var old = settings.SchemaVersion;
            settings = SettingsMigrator.Migrate(
                settings,
                from: settings.SchemaVersion,
                to: AppSettings.CurrentSchemaVersion);
            if (persistMigrations)
            {
                try { Save(settings); } catch { }
            }
        }

        var pruneCount = SettingsMigrator.PruneKnownPlaceholders(settings, null);
        if (pruneCount > 0)
        {
            settings.App.PlaceholderPruneCount = pruneCount;
            settings.App.PlaceholderPruneAtUtc_Str =
                DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
            if (persistMigrations)
            {
                try { Save(settings); } catch { }
            }
        }

        SubscriptionServerPreference.PreserveManualAwg(settings);
        return settings;
    }

    public static (int Count, string AtUtc) ConsumePlaceholderPruneNotice(AppSettings settings)
    {
        if (settings?.App == null) return (0, string.Empty);
        var count = settings.App.PlaceholderPruneCount;
        var at = settings.App.PlaceholderPruneAtUtc_Str ?? string.Empty;
        settings.App.PlaceholderPruneCount = 0;
        settings.App.PlaceholderPruneAtUtc_Str = string.Empty;
        return (count, at);
    }

    internal static object FileWriteLock { get; } = new();

    internal static void Save(AppSettings settings, string? path = null)
    {
        lock (FileWriteLock)
            SaveCore(settings, path);
    }

    internal static string? SaveServiceApply(AppSettings settings, string path, int managerPid)
    {
        lock (FileWriteLock)
            return SaveCore(settings, path, managerPid);
    }

    internal static bool TrySave(AppSettings settings, string? path, Func<Action, bool> publish)
    {
        lock (FileWriteLock)
            return SaveCore(settings, path, publish: publish) != null;
    }

    private static string? SaveCore(AppSettings settings, string? path, int? managerPid = null,
        Func<Action, bool>? publish = null)
    {
        if (SafeMode.Enabled)
            return null;

        var configPath = path ?? DefaultConfigPath;
        if ((OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            && Path.GetFullPath(configPath) == Path.GetFullPath(AppPaths.ConfigYamlPath))
        {
            AppPaths.EnsurePrivateUnixDirectory(AppPaths.DataDir);
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
        }

        var yaml = Serialize(settings);
        if (managerPid is int pid)
            yaml = ServiceSettingsReceipt.StampApply(yaml, pid, new SubscriptionRejectionJournal(configPath).CaptureRevision());

        // Temp file, fsync, atomic rename: a crash mid-write must not truncate config.yaml.
        var tmp = configPath + ".tmp";
        try
        {
            using (var stream = AppPaths.CreatePrivateFile(tmp))
            using (var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false)))
            {
                writer.Write(yaml);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            void Publish() => File.Move(tmp, configPath, overwrite: true);
            if (publish == null) Publish();
            else if (!publish(Publish)) return null;
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
        return managerPid.HasValue ? GetRevision(yaml) : string.Empty;
    }

    private static readonly object _watchGate = new();
    private static FileSystemWatcher? _watcher;
    private static System.Timers.Timer? _debounceTimer;
    private static Action<AppSettings?, string>? _reloadCallback;
    private static long _watchGeneration;

    public static void StartWatching(string? path = null, Action<AppSettings>? onReload = null) =>
        WatchRevisions(path, (settings, _) => { if (settings != null) onReload?.Invoke(settings); });

    internal static void WatchRevisions(string? path, Action<AppSettings?, string> onReload)
    {
        StopWatching();

        var configPath = path ?? DefaultConfigPath;
        var dir = Path.GetDirectoryName(configPath);
        var file = Path.GetFileName(configPath);

        if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(file)) return;
        if (!Directory.Exists(dir)) return;

        lock (_watchGate)
        {
            var generation = ++_watchGeneration;
            _reloadCallback = onReload;
            FileSystemWatcher? watcher = null;
            try
            {
                watcher = new FileSystemWatcher(dir, file)
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName
                };
                watcher.Changed += (_, _) => ScheduleReload(configPath, generation);
                watcher.Created += (_, _) => ScheduleReload(configPath, generation);
                watcher.Renamed += (_, _) => ScheduleReload(configPath, generation);
                _watcher = watcher;
                watcher.EnableRaisingEvents = true;
            }
            catch
            {
                try { watcher?.Dispose(); } catch { }
                _watcher = null;
                _reloadCallback = null;
            }
        }
    }

    public static void StopWatching()
    {
        FileSystemWatcher? watcher;
        System.Timers.Timer? timer;
        lock (_watchGate)
        {
            _watchGeneration++;
            watcher = _watcher;
            _watcher = null;
            timer = _debounceTimer;
            _debounceTimer = null;
            _reloadCallback = null;
        }
        try { watcher?.Dispose(); } catch { }
        try { timer?.Stop(); timer?.Dispose(); } catch { }
    }

    private static void ScheduleReload(string configPath, long generation)
    {
        System.Timers.Timer? oldTimer;
        System.Timers.Timer newTimer;
        lock (_watchGate)
        {
            if (_watcher == null || _watchGeneration != generation) return;
            oldTimer = _debounceTimer;
            newTimer = new System.Timers.Timer(2000) { AutoReset = false };
            newTimer.Elapsed += (_, _) =>
            {
                Action<AppSettings?, string>? callback;
                lock (_watchGate)
                {
                    if (_watchGeneration != generation) return;
                    callback = _reloadCallback;
                }
                if (callback == null) return;
                try
                {
                    AppPaths.VerifyLocalSystemPath(configPath);
                    var yaml = File.ReadAllText(configPath);
                    var settings = ParseLiveCandidate(yaml);
                    callback(settings, GetRevision(yaml));
                }
                catch (UnauthorizedAccessException ex)
                {
                    Serilog.Log.Warning("[SettingsLoader] Settings reload refused: {Reason}", ex.Message);
                }
                catch { }
            };
            _debounceTimer = newTimer;
        }

        try { oldTimer?.Stop(); oldTimer?.Dispose(); } catch { }
        try { newTimer.Start(); } catch (ObjectDisposedException) { }
    }

    public static string? ResetToDefaults(string? path = null)
    {
        var configPath = path ?? DefaultConfigPath;
        string? backup = null;

        if (File.Exists(configPath))
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            backup = $"{configPath}.backup-{stamp}";
            File.Copy(configPath, backup, overwrite: false);
        }

        Save(CreateDefaults(), configPath);
        return backup;
    }

    private static AppSettings CreateDefaults() => new()
    {
        App = new AppConfig
        {
            LogLevel = "info",
            LogFile = Path.Combine(AppPaths.LogsDir, "vpnrouter.log")
        },
        ProfileSources = new List<ProfileSource>
        {
            new()
            {
                Type = "local",
                Path = Path.Combine(AppPaths.ProfilesDir,
                    OperatingSystem.IsMacOS() ? "default-macos.json"
                    : OperatingSystem.IsLinux() ? "default-linux.json"
                    : "default.json")
            }
        },
        ActiveProfile = string.Empty,

        Vless = new VlessConfig
        {
            Server = string.Empty,
            Port = 443,
            Uuid = string.Empty,
            Flow = "xtls-rprx-vision",
            Security = "reality",
            Reality = new VlessRealityConfig
            {
                Enabled = true,
                ServerName = string.Empty,
                Fingerprint = "firefox",
                PublicKey = string.Empty,
                ShortId = string.Empty
            },
            Transport = new VlessTransportConfig
            {
                Type = "tcp",
                Path = "/"
            }
        },
        Tun = new TunSettings
        {
            InterfaceName = "VPNRouter-TUN",
            Ipv4Address = "172.19.0.1/30",
            Ipv6Enabled = false,
            Mtu = TunSettings.DefaultMtu,
            AutoRoute = true,
            StrictRoute = false
        },
        Dns = new DnsSettings
        {
            Strategy = "ipv4_only",
            VpnDns = "https://8.8.8.8/dns-query",
            LocalDns = "local"
        },
        SingBox = new SingBoxSettings
        {
            ExecutablePath = AppPaths.SingBoxExePath,
            AutoDownload = true
        },
        Monitoring = new MonitoringSettings
        {
            HealthCheckInterval = 30,
            RestartOnFailure = true,
            MaxRestartAttempts = 5,
            ProcessScanInterval = 60
        }
    };

    private static void WriteExample(string path, AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Save(settings, path);
    }
}

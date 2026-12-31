#nullable enable
using System.Buffers;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
#if PLATFORM_WINDOWS
using System.Management;
#endif
using System.Text.Json;
using VPNRouter.Core.Platform.Linux;
using VPNRouter.Core.Platform.macOS;
using YamlDotNet.RepresentationModel;

namespace VPNRouter.Core.Services;

internal enum RuntimeOwnerRecordKind
{
    Missing,
    Malformed,
    LegacyV1,
    CurrentV2
}

internal readonly record struct OwnedProcessIdentity(
    int Pid,
    long StartedAtUtcTicks,
    string ExecutablePath,
    int? ParentPid = null);

internal readonly record struct RuntimeOwnerRecord(
    int SchemaVersion,
    string ExecutablePath,
    int OwnerPid,
    long OwnerStartedAtUtcTicks,
    int ChildPid,
    long ChildStartedAtUtcTicks);

internal readonly record struct RuntimeOwnerRecordRead(
    RuntimeOwnerRecordKind Kind,
    RuntimeOwnerRecord? Record);

internal static class ProcessOwnership
{
    private const int CurrentOwnerSchema = 2;
    private const int LegacyOwnerSchema = 1;
    private const string OwnerFileName = "runtime-owner.json";

    private static string BinDir => AppPaths.BinDir;
    private static string OwnerRecordPath => Path.Combine(AppPaths.DataDir, OwnerFileName);
    private static string? _configuredExePath;

    internal static string? ConfiguredExePath
    {
        get => Volatile.Read(ref _configuredExePath);
        set
        {
            Volatile.Write(ref _configuredExePath, value);
            if (!string.IsNullOrWhiteSpace(value))
                TunOwnershipLock.RegisterExecutablePath(value);
        }
    }

    internal static bool IsUnderDirectory(string? path, string? dir)
    {
        if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(dir)) return false;
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        try
        {
            var fullPath = Path.GetFullPath(path);
            var fullDir = Path.GetFullPath(dir);
            if (!fullDir.EndsWith(Path.DirectorySeparatorChar))
                fullDir += Path.DirectorySeparatorChar;
            return fullPath.StartsWith(fullDir, comparison);
        }
        catch
        {
            return false;
        }
    }

    internal static bool IsSamePath(string? a, string? b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        try
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), comparison);
        }
        catch
        {
            return string.Equals(a, b, comparison);
        }
    }

    internal static string? ImagePathOf(Process process)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                return ProcessImagePath.TryGetByPid(process.Id);
            return process.MainModule?.FileName;
        }
        catch
        {
            return null;
        }
    }

    internal static bool IsTrustedRuntimePath(
        string? processPath,
        string? trustedBinDir,
        string? validatedDurablePath)
        => IsUnderDirectory(processPath, trustedBinDir)
           || IsSamePath(processPath, validatedDurablePath);

    public static bool IsOwnedSingBox(Process process) =>
        TryReadOwnedSingBoxIdentity(process) is not null;

    internal static OwnedProcessIdentity? TryReadProcessIdentity(Process process) =>
        TryReadIdentity(process);

    internal static OwnedProcessIdentity? TryReadOwnedSingBoxIdentity(Process process, bool elevatedHelper = false)
    {
        var identity = TryReadIdentity(process);
        if (identity is not { } value) return null;
        if (elevatedHelper && OperatingSystem.IsLinux() && value.ExecutablePath == LinuxDesktopPackage.Runtime)
            return LinuxDesktopPackage.IsTunnelCommand(ReadCommandLine(value.Pid), AppPaths.CurrentConfigPath,
                LinuxDesktopPackage.CallerOwnsConfig) ? value : null;
        if (IsUnderDirectory(value.ExecutablePath, BinDir)) return value;
        if (OperatingSystem.IsMacOS() &&
            MacPrivilegePaths.IsPrivilegedSingBoxPath(value.ExecutablePath))
            return value;

        var owner = ReadRuntimeOwnerRecord(OwnerRecordPath);
        var owned = owner.Kind switch
        {
            RuntimeOwnerRecordKind.CurrentV2 =>
                owner.Record is { } v2 && MatchesCurrentRecord(v2, value),
            RuntimeOwnerRecordKind.LegacyV1 =>
                owner.Record is { } v1 && MatchesLegacyRecord(v1, value, ReadCommandLine),
            RuntimeOwnerRecordKind.Missing when OperatingSystem.IsLinux() && value.ExecutablePath == LinuxDesktopPackage.Runtime =>
                LinuxDesktopPackage.IsTunnelCommand(ReadCommandLine(value.Pid), AppPaths.CurrentConfigPath),
            _ => false
        };
        return owned ? value : null;
    }

    internal static bool IsCurrentRuntimeOwnerPair(
        OwnedProcessIdentity owner,
        OwnedProcessIdentity child) =>
        IsCurrentRuntimeOwnerPair(
            ReadRuntimeOwnerRecord(OwnerRecordPath),
            owner,
            child);

    internal static bool IsCurrentRuntimeOwnerPair(
        RuntimeOwnerRecordRead ownerRecord,
        OwnedProcessIdentity owner,
        OwnedProcessIdentity child) =>
        ownerRecord.Kind == RuntimeOwnerRecordKind.CurrentV2
        && ownerRecord.Record is { } record
        && MatchesOwnerIdentity(record, owner)
        && MatchesCurrentRecord(record, child);

    internal static bool IsSameProcessIdentity(
        OwnedProcessIdentity expected,
        OwnedProcessIdentity current) =>
        expected.Pid == current.Pid
        && expected.StartedAtUtcTicks == current.StartedAtUtcTicks
        && IsSamePath(expected.ExecutablePath, current.ExecutablePath);

    public static bool AnySingBoxOwned()
        => FindOwnedSingBox(ReadConfiguredExecutablePath(AppPaths.ConfigYamlPath)) is not null;

    internal static OwnedProcessIdentity? FindOwnedSingBox(string? configuredCandidate)
    {
        var owner = ReadRuntimeOwnerRecord(OwnerRecordPath);
        if (owner.Kind == RuntimeOwnerRecordKind.CurrentV2 && owner.Record is { } v2)
        {
            var liveOwner = TryReadIdentityByPid(v2.OwnerPid);
            if (liveOwner is not { } ownerIdentity || !MatchesOwnerIdentity(v2, ownerIdentity))
                return null;

            var liveChild = ReadRecordedChild(v2);
            if (liveChild is { } child && MatchesCurrentRecord(v2, child))
                return child;

            return null;
        }

        return FindOwnedSingBox(
            owner,
            EnumerateCandidateProcesses(owner.Record?.ExecutablePath, configuredCandidate),
            ReadCommandLine);
    }

    internal static OwnedProcessIdentity? FindOwnedSingBox(
        RuntimeOwnerRecordRead owner,
        IReadOnlyList<OwnedProcessIdentity> candidates,
        Func<int, string?> commandLineReader,
        string? trustedBinDir = null,
        string? currentConfigPath = null,
        Func<int, OwnedProcessIdentity?>? identityReader = null)
    {
        trustedBinDir ??= BinDir;
        currentConfigPath ??= AppPaths.CurrentConfigPath;

        if (owner.Kind == RuntimeOwnerRecordKind.CurrentV2)
        {
            if (owner.Record is not { } v2) return null;
            identityReader ??= TryReadIdentityByPid;
            var liveOwner = identityReader(v2.OwnerPid);
            if (liveOwner is not { } ownerIdentity
                || !MatchesOwnerIdentity(v2, ownerIdentity))
                return null;
            return candidates.FirstOrDefaultOrNull(candidate => MatchesCurrentRecord(v2, candidate));
        }

        if (owner.Kind == RuntimeOwnerRecordKind.LegacyV1)
        {
            if (owner.Record is not { } v1) return null;
            return candidates.FirstOrDefaultOrNull(candidate =>
                MatchesLegacyRecord(v1, candidate, commandLineReader, currentConfigPath));
        }

        if (owner.Kind == RuntimeOwnerRecordKind.Malformed) return null;

        foreach (var candidate in candidates)
        {
            if (IsUnderDirectory(candidate.ExecutablePath, trustedBinDir))
                return candidate;
            if (OperatingSystem.IsLinux() && candidate.ExecutablePath == LinuxDesktopPackage.Runtime &&
                LinuxDesktopPackage.IsTunnelCommand(commandLineReader(candidate.Pid), currentConfigPath))
                return candidate;
            if (OperatingSystem.IsMacOS() &&
                MacPrivilegePaths.IsPrivilegedSingBoxPath(candidate.ExecutablePath))
                return candidate;
        }

        return null;
    }

    internal static IReadOnlyList<string> CandidateProcessNames(
        string? defaultPath,
        string? durablePath,
        string? configuredPath)
    {
        var comparer = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
        var names = new HashSet<string>(comparer);

        Add(defaultPath);
        Add(durablePath);
        Add(configuredPath);
        return names.ToArray();

        void Add(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                var name = Path.GetFileNameWithoutExtension(path);
                if (!string.IsNullOrWhiteSpace(name)) names.Add(name);
            }
            catch
            {
            }
        }
    }

    // The fallback runs on each status poll when the platform has no named semaphore.
    // Keep just the literal path, never a settings tree, a process identity or a live status.
    private sealed record ExecutableSetting(byte[] Digest, string? Literal);
    private static ExecutableSetting? _lastExecutableSetting;

    internal static string? ReadConfiguredExecutablePath(string configPath)
    {
        try
        {
            if (!File.Exists(configPath)) return null;

            using var stream = new FileStream(
                configPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var literal = ReadExecutableSetting(stream);
            return string.IsNullOrWhiteSpace(literal) ? null : Environment.ExpandEnvironmentVariables(literal);
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadExecutableSetting(FileStream stream)
    {
        // Hash and parse the same bytes, including in-place rewrites with equal size and mtime.
        // Bound the scratch space. Larger documents retain the streaming reader.
        var length = stream.Length;
        if (length > 4 * 1024 * 1024) return ParseExecutableSetting(stream);
        var buffer = ArrayPool<byte>.Shared.Rent((int)length);
        try
        {
            var bytes = buffer.AsSpan(0, (int)length);
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1)
            {
                stream.Position = 0;
                return ParseExecutableSetting(stream);
            }

            var digest = SHA256.HashData(bytes);
            var cached = Volatile.Read(ref _lastExecutableSetting);
            if (cached != null && digest.AsSpan().SequenceEqual(cached.Digest)) return cached.Literal;

            using var copy = new MemoryStream(buffer, 0, bytes.Length, writable: false);
            var literal = ParseExecutableSetting(copy);
            Volatile.Write(ref _lastExecutableSetting, new ExecutableSetting(digest, literal));
            return literal;
        }
        finally { ArrayPool<byte>.Shared.Return(buffer, clearArray: true); }
    }

    private static string? ParseExecutableSetting(Stream stream)
    {
        using var reader = new StreamReader(stream, leaveOpen: true);
        var yaml = new YamlStream();
        yaml.Load(reader);
        if (yaml.Documents.Count != 1 || yaml.Documents[0].RootNode is not YamlMappingNode root)
            return null;
        if (!TryGetMapping(root, "singbox", out var singBox)) return null;
        return TryGetScalar(singBox, "executable_path", out var path) ? path : null;
    }

    internal static RuntimeOwnerRecordRead ReadRuntimeOwnerRecord(string path)
    {
        if (!File.Exists(path))
            return new RuntimeOwnerRecordRead(RuntimeOwnerRecordKind.Missing, null);

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new RuntimeOwnerRecordRead(RuntimeOwnerRecordKind.Malformed, null);

            var schema = ReadInt(root, "schema_version", "SchemaVersion");
            var executablePath = ReadString(root, "executable_path", "ExecutablePath");
            var childPid = ReadInt(
                root,
                "child_pid",
                "ChildPid",
                "pid",
                "process_id",
                "ProcessId");

            if (string.IsNullOrWhiteSpace(executablePath) || childPid <= 0)
                return new RuntimeOwnerRecordRead(RuntimeOwnerRecordKind.Malformed, null);

            if (schema == LegacyOwnerSchema)
            {
                return new RuntimeOwnerRecordRead(
                    RuntimeOwnerRecordKind.LegacyV1,
                    new RuntimeOwnerRecord(schema, executablePath, 0, 0, childPid, 0));
            }

            var ownerPid = ReadInt(root, "owner_pid", "OwnerPid");
            var ownerStartedAt = ReadLong(
                root,
                "owner_started_at_utc_ticks",
                "OwnerStartedAtUtcTicks");
            var childStartedAt = ReadLong(
                root,
                "child_started_at_utc_ticks",
                "ChildStartedAtUtcTicks",
                "process_started_at_utc_ticks",
                "ProcessStartedAtUtcTicks",
                "started_at_utc_ticks",
                "StartedAtUtcTicks");
            if (schema != CurrentOwnerSchema
                || ownerPid <= 0
                || ownerStartedAt <= 0
                || childStartedAt <= 0)
                return new RuntimeOwnerRecordRead(RuntimeOwnerRecordKind.Malformed, null);

            return new RuntimeOwnerRecordRead(
                RuntimeOwnerRecordKind.CurrentV2,
                new RuntimeOwnerRecord(
                    schema,
                    executablePath,
                    ownerPid,
                    ownerStartedAt,
                    childPid,
                    childStartedAt));
        }
        catch
        {
            return new RuntimeOwnerRecordRead(RuntimeOwnerRecordKind.Malformed, null);
        }
    }

    internal static void WriteRuntimeOwnerRecord(string path, OwnedProcessIdentity child)
    {
        var owner = TryReadIdentityByPid(Environment.ProcessId)
            ?? throw new InvalidOperationException("Cannot read runtime owner process identity.");
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var tempPath = path + "." + Environment.ProcessId + ".tmp";
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                writer.WriteNumber("schema_version", CurrentOwnerSchema);
                writer.WriteString("executable_path", child.ExecutablePath);
                writer.WriteNumber("owner_pid", owner.Pid);
                writer.WriteNumber("owner_started_at_utc_ticks", owner.StartedAtUtcTicks);
                writer.WriteNumber("child_pid", child.Pid);
                writer.WriteNumber("child_started_at_utc_ticks", child.StartedAtUtcTicks);
                writer.WriteEndObject();
            }

            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(tempPath); } catch { }
        }
    }

    internal static void WriteRuntimeOwnerRecord(OwnedProcessIdentity child)
        => WriteRuntimeOwnerRecord(OwnerRecordPath, child);

    internal static bool PersistedCliStateMatches(
        int statePid,
        DateTime stateWrittenAtUtc,
        Func<int, OwnedProcessIdentity?>? identityReader = null,
        RuntimeOwnerRecordRead? ownerOverride = null,
        Func<int, string?>? commandLineReader = null)
    {
        if (statePid <= 0 || stateWrittenAtUtc == default) return false;

        var owner = ownerOverride ?? ReadRuntimeOwnerRecord(OwnerRecordPath);
        if (owner.Record is not { } record || record.ChildPid != statePid)
            return false;

        identityReader ??= TryReadIdentityByPid;
        commandLineReader ??= ReadCommandLine;
        var live = identityReader(statePid);

        if (owner.Kind == RuntimeOwnerRecordKind.LegacyV1)
            return live is { } legacyLive
                   && MatchesLegacyRecord(record, legacyLive, commandLineReader);

        if (owner.Kind != RuntimeOwnerRecordKind.CurrentV2)
            return false;

        var liveOwner = identityReader(record.OwnerPid);
        if (liveOwner is not { } ownerIdentity
            || !MatchesOwnerIdentity(record, ownerIdentity))
            return false;

        if (stateWrittenAtUtc.ToUniversalTime().Ticks < record.ChildStartedAtUtcTicks)
            return false;

        return live is null || MatchesCurrentRecord(record, live.Value);
    }

    internal static bool PersistedChildIsAlive(int childPid)
    {
        var owner = ReadRuntimeOwnerRecord(OwnerRecordPath);
        if (owner.Record is not { } record || record.ChildPid != childPid)
            return false;

        var live = ReadRecordedChild(record);
        if (live is not { } identity) return false;
        return owner.Kind switch
        {
            RuntimeOwnerRecordKind.CurrentV2 => MatchesCurrentRecord(record, identity),
            RuntimeOwnerRecordKind.LegacyV1 => MatchesLegacyRecord(record, identity, ReadCommandLine),
            _ => false
        };
    }

    private static OwnedProcessIdentity? ReadRecordedChild(RuntimeOwnerRecord record) =>
        OperatingSystem.IsLinux() && record.SchemaVersion == CurrentOwnerSchema &&
        record.ExecutablePath == LinuxDesktopPackage.Runtime
            ? ReadPackagedChild(record.ChildPid, record.OwnerPid)
            : TryReadIdentityByPid(record.ChildPid);

    // A file-capability or pkexec child can hide /proc/PID/exe from its
    // parent. Only follow the specific child we launched or recorded. This
    // is never the executable identity check used by the signal helper.
    internal static OwnedProcessIdentity? ReadPackagedChild(int pid, int parentPid)
    {
        if (!OperatingSystem.IsLinux() || pid <= 0 || parentPid <= 0) return null;
        try
        {
            using var child = Process.GetProcessById(pid);
            var started = child.StartTime.ToUniversalTime().Ticks;
            if (TryGetParentPid(child) != parentPid ||
                !LinuxDesktopPackage.IsTunnelCommand(ReadCommandLine(pid), AppPaths.CurrentConfigPath) ||
                ImagePathOf(child) is { } path && path != LinuxDesktopPackage.Runtime ||
                child.HasExited) return null;
            return new OwnedProcessIdentity(pid, started, LinuxDesktopPackage.Runtime, parentPid);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or
            System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static OwnedProcessIdentity? FindProcessAtPath(
        string executablePath,
        long notBeforeUtcTicks,
        int expectedParentPid)
    {
        var candidates = EnumerateCandidateProcesses(executablePath, null);
        return candidates
            .Where(candidate => CanPublishChildIdentity(
                candidate,
                executablePath,
                notBeforeUtcTicks,
                expectedParentPid,
                enforceParent: OperatingSystem.IsWindows()))
            .OrderBy(candidate => candidate.StartedAtUtcTicks)
            .FirstOrDefaultOrNull();
    }

    internal static bool CanPublishChildIdentity(
        OwnedProcessIdentity candidate,
        string executablePath,
        long notBeforeUtcTicks,
        int expectedParentPid,
        bool enforceParent)
        => candidate.Pid != Environment.ProcessId
           && IsSamePath(candidate.ExecutablePath, executablePath)
           && candidate.StartedAtUtcTicks >= notBeforeUtcTicks
           && (!enforceParent || candidate.ParentPid == expectedParentPid);

    private static IReadOnlyList<OwnedProcessIdentity> EnumerateCandidateProcesses(
        string? durablePath,
        string? configuredCandidate)
    {
        var result = new List<OwnedProcessIdentity>();
        var seenPids = new HashSet<int>();
        var policyPath = SingBoxRuntimePolicy.Current?.SelectedExecutablePath;
        var names = new HashSet<string>(CandidateProcessNames(
            AppPaths.SingBoxExePath,
            durablePath,
            configuredCandidate ?? ConfiguredExePath));
        if (!string.IsNullOrEmpty(policyPath))
        {
            names.UnionWith(CandidateProcessNames(policyPath, null, null));
        }

        foreach (var name in names)
        {
            Process[]? processes = null;
            try
            {
                processes = Process.GetProcessesByName(name);
                foreach (var process in processes)
                {
                    var identity = TryReadIdentity(process);
                    if (identity is { } value && seenPids.Add(value.Pid))
                        result.Add(value);
                }
            }
            catch
            {
            }
            finally
            {
                if (processes is not null)
                    foreach (var process in processes)
                        try { process.Dispose(); } catch { }
            }
        }

        var owner = ReadRuntimeOwnerRecord(OwnerRecordPath);
        if (owner.Kind == RuntimeOwnerRecordKind.CurrentV2 && owner.Record is { } v2)
        {
            var exact = TryReadIdentityByPid(v2.ChildPid);
            if (exact is { } value && seenPids.Add(value.Pid)) result.Add(value);
        }
        else if (owner.Kind == RuntimeOwnerRecordKind.LegacyV1 && owner.Record is { } v1)
        {
            var exact = TryReadIdentityByPid(v1.ChildPid);
            if (exact is { } value && seenPids.Add(value.Pid)) result.Add(value);
        }

        return result;
    }

    internal static OwnedProcessIdentity? TryReadIdentityByPid(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return TryReadIdentity(process);
        }
        catch
        {
            return null;
        }
    }

    private static OwnedProcessIdentity? TryReadIdentity(Process process)
    {
        try
        {
            if (process.HasExited) return null;
            var path = ImagePathOf(process);
            if (string.IsNullOrWhiteSpace(path)) return null;
            return new OwnedProcessIdentity(
                process.Id,
                process.StartTime.ToUniversalTime().Ticks,
                path,
                TryGetParentPid(process));
        }
        catch
        {
            return null;
        }
    }

    private static bool MatchesCurrentRecord(RuntimeOwnerRecord record, OwnedProcessIdentity identity)
        => record.SchemaVersion == CurrentOwnerSchema
           && record.ChildPid == identity.Pid
           && record.ChildStartedAtUtcTicks == identity.StartedAtUtcTicks
           && IsSamePath(record.ExecutablePath, identity.ExecutablePath);

    private static bool MatchesOwnerIdentity(RuntimeOwnerRecord record, OwnedProcessIdentity identity)
        => record.SchemaVersion == CurrentOwnerSchema
           && record.OwnerPid == identity.Pid
           && record.OwnerStartedAtUtcTicks == identity.StartedAtUtcTicks;

    private static int? TryGetParentPid(Process process)
    {
        try
        {
#if PLATFORM_WINDOWS
            if (OperatingSystem.IsWindows())
            {
                var status = NtQueryInformationProcess(
                    process.Handle,
                    0,
                    out var basic,
                    Marshal.SizeOf<ProcessBasicInformation>(),
                    out _);
                if (status != 0) return null;
                var parent = basic.InheritedFromUniqueProcessId.ToInt64();
                return parent is > 0 and <= int.MaxValue ? (int)parent : null;
            }
#endif
            if (OperatingSystem.IsLinux())
            {
                var stat = File.ReadAllText($"/proc/{process.Id}/stat");
                var commandEnd = stat.LastIndexOf(')');
                if (commandEnd < 0 || commandEnd + 2 >= stat.Length) return null;
                var fields = stat[(commandEnd + 2)..]
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries);
                return fields.Length > 1 && int.TryParse(fields[1], out var parent)
                    ? parent
                    : null;
            }
        }
        catch
        {
        }

        return null;
    }

    private static bool MatchesLegacyRecord(
        RuntimeOwnerRecord record,
        OwnedProcessIdentity identity,
        Func<int, string?> commandLineReader,
        string? currentConfigPath = null)
    {
        if (record.SchemaVersion != LegacyOwnerSchema
            || record.ChildPid != identity.Pid
            || !IsSamePath(record.ExecutablePath, identity.ExecutablePath))
            return false;

        var commandLine = commandLineReader(identity.Pid);
        return LegacyCommandLineLooksLikeTunnel(
            commandLine,
            currentConfigPath ?? AppPaths.CurrentConfigPath);
    }

    internal static bool LegacyCommandLineLooksLikeTunnel(string? commandLine, string currentConfigPath)
    {
        if (string.IsNullOrWhiteSpace(commandLine) || string.IsNullOrWhiteSpace(currentConfigPath))
            return false;

        var normalized = commandLine.Replace('\0', ' ');
        return normalized.Contains(" run ", StringComparison.OrdinalIgnoreCase)
               && normalized.Contains(" -c ", StringComparison.OrdinalIgnoreCase)
               && normalized.Contains(currentConfigPath, PathComparison);
    }

    private static string? ReadCommandLine(int pid)
    {
        try
        {
#if PLATFORM_WINDOWS
            if (OperatingSystem.IsWindows())
            {
                using var searcher = new ManagementObjectSearcher(
                    $"SELECT CommandLine FROM Win32_Process WHERE ProcessId = {pid}");
                using var results = searcher.Get();
                foreach (ManagementObject item in results)
                {
                    using (item)
                        return item["CommandLine"] as string;
                }
                return null;
            }
#endif

            var procPath = $"/proc/{pid}/cmdline";
            return File.Exists(procPath) ? File.ReadAllText(procPath) : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool TryGetMapping(YamlMappingNode parent, string key, out YamlMappingNode mapping)
    {
        foreach (var pair in parent.Children)
        {
            if (pair.Key is YamlScalarNode scalar
                && string.Equals(scalar.Value, key, StringComparison.OrdinalIgnoreCase)
                && pair.Value is YamlMappingNode value)
            {
                mapping = value;
                return true;
            }
        }

        mapping = null!;
        return false;
    }

    private static bool TryGetScalar(YamlMappingNode parent, string key, out string value)
    {
        foreach (var pair in parent.Children)
        {
            if (pair.Key is YamlScalarNode scalar
                && string.Equals(scalar.Value, key, StringComparison.OrdinalIgnoreCase)
                && pair.Value is YamlScalarNode result
                && result.Value is not null)
            {
                value = result.Value;
                return true;
            }
        }

        value = string.Empty;
        return false;
    }

    private static int ReadInt(JsonElement root, params string[] names)
    {
        var value = ReadProperty(root, names);
        return value is { ValueKind: JsonValueKind.Number } number && number.TryGetInt32(out var result)
            ? result
            : 0;
    }

    private static long ReadLong(JsonElement root, params string[] names)
    {
        var value = ReadProperty(root, names);
        return value is { ValueKind: JsonValueKind.Number } number && number.TryGetInt64(out var result)
            ? result
            : 0;
    }

    private static string? ReadString(JsonElement root, params string[] names)
    {
        var value = ReadProperty(root, names);
        return value is { ValueKind: JsonValueKind.String } text ? text.GetString() : null;
    }

    private static JsonElement? ReadProperty(JsonElement root, params string[] names)
    {
        foreach (var property in root.EnumerateObject())
            if (names.Any(name => string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)))
                return property.Value;
        return null;
    }

    private static StringComparison PathComparison => OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    private static T? FirstOrDefaultOrNull<T>(this IEnumerable<T> source, Func<T, bool>? predicate = null)
        where T : struct
    {
        foreach (var item in source)
            if (predicate is null || predicate(item))
                return item;
        return null;
    }

#if PLATFORM_WINDOWS
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessBasicInformation
    {
        public IntPtr Reserved1;
        public IntPtr PebBaseAddress;
        public IntPtr Reserved2_0;
        public IntPtr Reserved2_1;
        public IntPtr UniqueProcessId;
        public IntPtr InheritedFromUniqueProcessId;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(
        IntPtr processHandle,
        int processInformationClass,
        out ProcessBasicInformation processInformation,
        int processInformationLength,
        out int returnLength);
#endif
}

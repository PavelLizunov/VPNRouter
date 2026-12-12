using System.Diagnostics;
using System.Net.Http;
using System.Text;
using Serilog;
using VPNRouter.Core.Models;
using VPNRouter.Core.Platform.macOS;

namespace VPNRouter.Core.Services;

public enum SingBoxState { Stopped, Starting, Running, Restarting, Failed }

/// <summary>
/// A replacement apply is a two-part transition: the new process can start even
/// when the bounded controller confirmation cannot finish. Callers must not
/// report a started runtime as a failed start.
/// </summary>
internal enum ConfigApplyState { NotStarted, StartedUnconfirmed, Confirmed, LaunchRejectedAfterStop }

internal sealed class TunnelLaunchRejectedException()
    : InvalidOperationException("The saved route changed before the tunnel could start.")
{
}

public partial class SingBoxManager : IDisposable
{
    private readonly SingBoxSettings _settings;
    private readonly ILogger _logger;

    private readonly IProcessRunner _runner;
    private IProcessHandle? _handle;
    private string _currentConfigPath = string.Empty;
    private volatile string? _macPrivilegeLaunchId;
    private bool _macLaunchPending;
    internal string? MacPrivilegeLaunchId => _macPrivilegeLaunchId;
    private int _disposed;
    private TunOwnershipLock _tunLock;

    private int _stopState;

    // Process-wide ordered queue: TUN removal can outlive the manager, and a reconnect must not race a prior pnputil removal.
    private static readonly object s_tunRemovalGate = new();
    private static Task<TunAdapterNotReadyException?> s_pendingTunRemoval =
        Task.FromResult<TunAdapterNotReadyException?>(null);

    internal static void ResetTunRemovalQueueForTests()
    {
        lock (s_tunRemovalGate)
        {
            s_pendingTunRemoval = Task.FromResult<TunAdapterNotReadyException?>(null);
        }
    }

    internal static IProcessRunner Runner { get; set; } = new ProcessRunner();

    private bool _linuxUsedPkexec;
    private bool _ownsTunLock;
    private SingBoxRuntimePolicy? _policy;

    // Sticky: production denial wins, the first fixture stays, a later fixture cannot replace it.
    private SingBoxRuntimePolicy? EffectivePolicy => SingBoxRuntimePolicy.Capture(ref _policy);
    private bool _exactStopUnconfirmed;
    private readonly object _lifecycleGate = new();

    private readonly IHttpClient _http;

    // Test seam: starts no server, so fixtures can answer the bounded /proxies probe.
    private static readonly AsyncLocal<IHttpClient?> s_controllerTransportForTests = new();
    internal static IHttpClient? ControllerTransportForTests
    {
        get => s_controllerTransportForTests.Value;
        set => s_controllerTransportForTests.Value = value;
    }

    public SingBoxState State { get; private set; } = SingBoxState.Stopped;
    public int? Pid => _handle is { HasExited: false } handle ? handle.Pid : null;
    internal bool HasActiveTunnel => Pid.HasValue ||
        (OperatingSystem.IsMacOS() && _exactStopUnconfirmed) ||
        (_ownsTunLock && (OperatingSystem.IsMacOS() || _linuxUsedPkexec) &&
            ProcessOwnership.FindOwnedSingBox(ProcessOwnership.ConfiguredExePath) != null) ||
        IsRunning();
    internal IProcessHandle? OwnedProcessHandle => _handle;
    internal SubscriptionRejectionJournal? LaunchJournal { get; set; }
    internal Func<bool>? MayRestartAcceptedTunnel { get; set; }
    internal long SpawnGeneration => Interlocked.Read(ref _spawnGeneration);
    private long _spawnGeneration;
    internal long RetirementGeneration => Interlocked.Read(ref _retirementGeneration);
    private long _retirementGeneration;

    internal readonly record struct RuntimeIdentity(IProcessHandle? Handle, string? MacLaunchId);

    internal RuntimeIdentity CaptureRuntimeIdentity() => new(_handle, _macPrivilegeLaunchId);

    private bool MacHelperRuntimeHandoffStarted =>
        OperatingSystem.IsMacOS() &&
        State == SingBoxState.Running &&
        _macLaunchPending &&
        MacPrivilegeLaunchId is { Length: > 0 };

    /// <summary>
    /// Compares the runtime identity captured before a replacement. On macOS the
    /// launcher handle is not the process identity; the helper launch id is.
    /// </summary>
    internal bool IsSameRuntimeIdentity(RuntimeIdentity identity)
    {
        if (OperatingSystem.IsMacOS())
        {
            return string.Equals(identity.MacLaunchId, _macPrivilegeLaunchId, StringComparison.Ordinal);
        }

        return ReferenceEquals(identity.Handle, _handle);
    }

    /// <summary>
    /// Proves that the exact runtime captured before a replacement is still
    /// serving. A macOS launcher handle may exit while the helper-owned runtime
    /// remains alive, so the launch id plus a live controller is the proof there.
    /// </summary>
    internal bool IsRuntimeIdentityLive(RuntimeIdentity identity)
    {
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                return identity.MacLaunchId is { Length: > 0 } launchId &&
                    string.Equals(launchId, _macPrivilegeLaunchId, StringComparison.Ordinal) &&
                    IsRunning();
            }

            return identity.Handle is { } handle &&
                ReferenceEquals(handle, _handle) &&
                handle.QueryHasExited() == false &&
                IsRunning();
        }
        catch
        {
            return false;
        }
    }

    internal bool RetainsRuntimeIdentity(RuntimeIdentity identity)
    {
        if (OperatingSystem.IsMacOS() && identity.MacLaunchId is { Length: > 0 })
            return _macLaunchPending && IsSameRuntimeIdentity(identity);

        return identity.Handle is { } handle && ReferenceEquals(handle, _handle) && handle.QueryHasExited() != true;
    }
    internal bool ExactStopUnconfirmed => _exactStopUnconfirmed;
    public event EventHandler? Crashed;
    public event Action<int>? Started;

    private const int StderrBufferSize = 50;
    private readonly string[] _capturedStderr = new string[StderrBufferSize];
    private int _capturedStderrCount;
    private readonly object _capturedStderrLock = new();

    private volatile bool _restartInProgress;

    private volatile bool _stopInProgress;

    public bool LastCrashWasTunOrphan { get; private set; }

    internal bool LastCrashWasLinuxTunPermissionFailure { get; private set; }

    internal SingBoxManager(SingBoxSettings settings, (Uri Endpoint, string? Secret) controller,
        ILogger? logger = null, IHttpClient? http = null) : this(settings, logger, http) =>
        SetClashController(controller);

    public SingBoxManager(SingBoxSettings settings, ILogger? logger = null, IHttpClient? http = null, IProcessRunner? runner = null)
    {
        _settings = settings;
        _logger = logger ?? Log.Logger;
        _http = (http ?? ControllerTransportForTests) switch
        {
            null or PolicyHttpClient => LocalControllerHttp,
            IDirectHttpClient direct => direct,
            _ => throw new ArgumentException("The controller requires a direct HTTP transport.", nameof(http))
        };
        _runner = runner ?? Runner;
        _tunLock = TunOwnershipLock.Instance(_logger);
        _policy = SingBoxRuntimePolicy.Current;

        AppDomain.CurrentDomain.ProcessExit += OnAppDomainProcessExit;
    }

    private void OnAppDomainProcessExit(object? sender, EventArgs e)
    {
        if (Volatile.Read(ref _disposed) == 0)
            _tunLock.Dispose();
    }

    private const long MaxLogSizeBytes = 10 * 1024 * 1024;

    private string RuntimeExecutablePath => Path.GetFullPath(
        EffectivePolicy?.SelectedExecutablePath ??
        (OperatingSystem.IsMacOS()
            ? MacPrivilegePaths.RootSingBoxPath
            : AppPaths.DeployedSingBoxExePath(_settings)));

    internal Task<bool> CheckRuleSetAsync(string path, CancellationToken ct) =>
        CheckCandidateAsync(RuleSetFile.BuildCheckConfig(path), ct);

    internal async Task<bool> CheckCandidateAsync(string json, CancellationToken ct, SingBoxSettings? nextDeployment = null)
    {
        EffectivePolicy?.Authorize(SingBoxRuntimeOperation.Verify);
        var executable = nextDeployment == null ? RuntimeExecutablePath :
            EffectivePolicy?.SelectedExecutablePath ?? AppPaths.SingBoxDeploymentSource(
                AppPaths.BundledSingBoxExePath, AppPaths.DeployedSingBoxExePath(nextDeployment));
        var check = new ProcessRequest(Path.GetFullPath(executable), ["check", "-c", "stdin"], StdinInput: json,
            Timeout: TimeSpan.FromSeconds(15));
        var result = await _runner.RunAsync(check, ct).ConfigureAwait(false);
        return result.ExitCode == 0 && !result.TimedOut;
    }

    public void ReloadConfigJson(string configJson, bool forceRestart = false) =>
        ReloadConfigJsonWithResult(configJson, forceRestart);

    internal bool ReloadConfigJsonWithResult(string configJson, bool forceRestart = false, Func<bool>? mayReplaceTunnel = null) =>
        ReloadConfigJsonWithOutcome(configJson, forceRestart, mayReplaceTunnel) == ConfigApplyState.Confirmed;

    internal ConfigApplyState ReloadConfigJsonWithOutcome(string configJson, bool forceRestart = false,
        Func<bool>? mayReplaceTunnel = null, bool retainLeaseOnFailure = false)
    {
        lock (_lifecycleGate)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                _logger.Debug("[SingBoxManager] ReloadConfigJson ignored — manager already disposed");
                return ConfigApplyState.NotStarted;
            }
            if (!_ownsTunLock)
            {
                _logger.Warning("[SingBoxManager] ReloadConfigJson ignored — manager does not own valid TUN lease");
                return ConfigApplyState.NotStarted;
            }

            mayReplaceTunnel ??= MayRestartAcceptedTunnel;
            if (_exactStopUnconfirmed && !retainLeaseOnFailure)
            {
                if (mayReplaceTunnel != null || !TryStopForRestart()) return ConfigApplyState.NotStarted;
                forceRestart = true;
            }

            if (OperatingSystem.IsMacOS())
            {
                // The privileged helper stages the config root-owned before it
                // starts sing-box; the staged contract is part of the apply.
                configJson = MacPrivilegedConfigContract.Prepare(configJson);
                forceRestart = true;
            }

            // sing-box 1.14.4's PUT /configs answers 204 without applying the
            // document, so every apply is a real restart followed by a bounded
            // controller tag check. The check confirms the new process serves
            // the applied outbounds instead of trusting a no-op response.
            _logger.Information(
                "[SingBoxManager] Reloading config via restart{Mode}",
                forceRestart ? " (forced)" : "");
            var previousRuntime = CaptureRuntimeIdentity();
            bool restarted;
            try { restarted = RestartWithConfig(configJson, mayReplaceTunnel, retainLeaseOnFailure); }
            catch (TunnelLaunchRejectedException) { return ConfigApplyState.LaunchRejectedAfterStop; }
            if (!restarted && (IsSameRuntimeIdentity(previousRuntime) || !MacHelperRuntimeHandoffStarted))
                return ConfigApplyState.NotStarted;

            // The macOS launcher handle may exit while the helper-owned runtime
            // remains alive. In that case the bounded tag check decides whether
            // the runtime actually started; it is never reported as NotStarted.
            return VerifyAppliedConfigTags(configJson)
                ? ConfigApplyState.Confirmed
                : ConfigApplyState.StartedUnconfirmed;
        }
    }

    private const string DefaultTunInterfaceName = "VPNRouter-TUN";

    public void Dispose() => DisposeCore(requireConfirmedStop: false);

    internal bool TryRetireForReplacement() => DisposeCore(requireConfirmedStop: true);

    internal bool TryRetireForReplacement(IProcessHandle? expectedChild, CancellationToken ct,
        Func<bool>? mayRetire, Action? beforeStop = null) =>
        DisposeCore(requireConfirmedStop: true, expectedChild, ct, mayRetire, beforeStop);

    private bool DisposeCore(bool requireConfirmedStop, IProcessHandle? expectedChild = null,
        CancellationToken ct = default, Func<bool>? mayRetire = null, Action? beforeStop = null)
    {
        lock (_lifecycleGate)
        {
            if (ct.IsCancellationRequested || (expectedChild != null &&
                (!ReferenceEquals(expectedChild, _handle) || expectedChild.QueryHasExited() != false))) return false;
            if (Volatile.Read(ref _disposed) != 0) return true;

            EnsureLaunchAllowed(mayRetire);
            if (beforeStop != null)
            {
                beforeStop();
                if (ct.IsCancellationRequested) return false;
                EnsureLaunchAllowed(mayRetire);
            }
            StopInternal(releaseLock: true);
            if (_ownsTunLock || (requireConfirmedStop && (_exactStopUnconfirmed ||
                (_handle is { } handle && handle.QueryHasExited() != true))))
            {
                _logger.Warning("[SingBoxManager] Retaining manager because exact stop was not confirmed (state={State})", State);
                return false;
            }

            Volatile.Write(ref _disposed, 1);
            AppDomain.CurrentDomain.ProcessExit -= OnAppDomainProcessExit;
            LastCrashWasTunOrphan = false;
            LastCrashWasLinuxTunPermissionFailure = false;
            _handle?.Dispose();
            _handle = null;
            return true;
        }
    }
}

public class ProcessMetrics
{
    public long MemoryMb { get; init; }
    public TimeSpan CpuTime { get; init; }
    public DateTime? StartTime { get; init; }
}

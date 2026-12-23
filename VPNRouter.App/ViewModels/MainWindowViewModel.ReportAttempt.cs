using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.App.ViewModels;

public partial class MainWindowViewModel
{
    // The click can outlive a stopped tunnel. Keep only the allowlisted target between retries.
    private sealed class ManualReportAttempt(long id)
    {
        internal long Id { get; } = id;
        internal ConnectionReportTarget? FailedTarget { get; set; }
        internal long Network { get; set; }
    }

    internal sealed class ReportLaunch
    {
        private int _started;
        private int _connected;
        internal void Started(int pid) => Interlocked.CompareExchange(ref _started, pid, 0);
        internal void Connected(int pid) => Interlocked.CompareExchange(ref _connected, pid, 0);
        internal int StartedPid => Volatile.Read(ref _started);
        internal int? ConnectedPid
        {
            get
            {
                var connected = Volatile.Read(ref _connected);
                var started = StartedPid;
                return connected > 0 && (started == 0 || started == connected) ? connected : null;
            }
        }
    }

    private ManualReportAttempt? BeginConnectionReportAttempt()
    {
        try
        {
            if (_connectionReports is not { } reports || VPNRouter.App.Services.AppAutomationDriver.IsRunning) return null;
            return reports.Begin() is long id ? new ManualReportAttempt(id) : null;
        }
        catch { return null; }
    }

    private void DropConnectionReportAttempt(ManualReportAttempt? attempt)
    {
        if (attempt == null) return;
        try { _connectionReports?.Complete(attempt.Id, null, ConnectionReportResult.Unverified); }
        catch { }
    }

    private void CompleteConnectedConnectionReport(ManualReportAttempt? attempt, AcceptedTunnelInfo? tunnel,
        AppSettings? capturedSettings, int reportedPid)
    {
        if (attempt == null) return;
        try
        {
            ConnectionReportTarget? target = null;
            if (!_disposed && !_displayExternalTunnel && !IsServiceManagedVpn &&
                tunnel is not null && capturedSettings is not null &&
                ReferenceEquals(_engine.AcceptedTunnel, tunnel) &&
                TryGetOwnedPid(reportedPid) is { } pid &&
                _engine.CaptureReadinessGuard(pid)() &&
                ResolveConnectionReportTarget(tunnel, capturedSettings) is { } resolved)
                target = resolved;
            var result = tunnel?.ExactProxyHttpsWarmupSucceeded == true
                ? ConnectionReportResult.Verified
                : ConnectionReportResult.Unverified;
            _connectionReports?.Complete(attempt.Id, target, result);
        }
        catch { }
    }

    private void CaptureFailedConnectionReport(ManualReportAttempt? attempt, AcceptedTunnelInfo? tunnel,
        AppSettings? capturedSettings, int reportedPid)
    {
        if (attempt == null) return;
        try
        {
            ConnectionReportTarget? target = null;
            if (!_disposed && !_displayExternalTunnel && !IsServiceManagedVpn &&
                tunnel is not null && capturedSettings is not null &&
                ReferenceEquals(_engine.AcceptedTunnel, tunnel) &&
                TryGetOwnedPid(reportedPid) is { } pid &&
                _engine.HasActiveTunnel &&
                tunnel.ExactProxyHttpsWarmupSucceeded == false &&
                ResolveConnectionReportTarget(tunnel, capturedSettings) is { } resolved)
                target = resolved;
            attempt.FailedTarget = target;
        }
        catch { }
    }

    private void FinishFailedConnectionReport(ManualReportAttempt? attempt, CancellationToken cancellationToken)
    {
        if (attempt?.FailedTarget is not { } target || _disposed || cancellationToken.IsCancellationRequested ||
            IsConnected || attempt.Network != Interlocked.Read(ref _autoPickNetworkGeneration)) return;
        try
        {
            _connectionReports?.Complete(attempt.Id, target, ConnectionReportResult.Failed);
        }
        catch { }
    }

    private int? TryGetOwnedPid(int reportedPid)
    {
        if (_engine.SingBoxPid is not { } current || current <= 0) return null;
        if (reportedPid != current) return null;
        return current;
    }

    private ConnectionReportTarget? ResolveConnectionReportTarget(AcceptedTunnelInfo tunnel, AppSettings settings)
    {
        try
        {
            if (!tunnel.MatchesSubscription(settings)) return null;
            if (string.IsNullOrEmpty(tunnel.Server.FeedId) || string.IsNullOrEmpty(tunnel.Server.RowKey)) return null;
            var feed = settings.App.Subscriptions?.FirstOrDefault(feed => feed is not null && feed.Id == tunnel.Server.FeedId);
            var row = feed?.Servers?.FirstOrDefault(row => row is not null &&
                SubscriptionEntry.RowKey(row) == tunnel.Server.RowKey);
            var viaIpv6 = false;
            if (row?.DirectIpv6 != null)
            {
                if (_engine.VerifiedPrimaryIpv6 is not { } verified) return null;
                viaIpv6 = verified;
            }
            return ConnectionReportTarget.FromSubscription(settings, tunnel.Server.FeedId, tunnel.Server.RowKey, viaIpv6);
        }
        catch { return null; }
    }
}

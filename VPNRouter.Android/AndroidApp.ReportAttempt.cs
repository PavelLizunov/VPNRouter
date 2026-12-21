using System;
using VPNRouter.Core.Services;

namespace VPNRouter.Android;

public partial class AndroidApp
{
    private AndroidConnectionReportAttempt? _manualConnectReport;

    private AndroidConnectionReportAttempt ManualConnectReport => _manualConnectReport ??= new(
        () => QualityReports?.Begin(),
        (id, target, result) => QualityReports?.Complete(id, target, result),
        () => QualityReports?.Cancel(),
        AndroidStorage.IsCurrentUiCommand);

    private static void WithManualReport(Action<AndroidConnectionReportAttempt> action)
    {
        try
        {
            if (Avalonia.Application.Current is AndroidApp app) action(app.ManualConnectReport);
        }
        catch { }
    }

    internal static void OnManualConnectRequested(string command) =>
        WithManualReport(report => report.Start(command));

    internal static bool ShouldCaptureReportTarget(string command) =>
        Avalonia.Application.Current is AndroidApp app && app._manualConnectReport?.Owns(command) == true;

    internal static void OnManualConnectDispatched(string command, ConnectionReportTarget? target) =>
        WithManualReport(report => report.CaptureTarget(command, target));

    private void ObserveManualConnectIntent(AndroidTunnelEvent owner, bool connected)
    {
        try
        {
            if (_manualConnectReport is not { HasActiveAttempt: true } report) return;
            if (!connected)
            {
                report.Stop(owner.Command);
                return;
            }
            var state = AndroidStorage.ResolveVpnState().State;
            var live = VPNRouter.Core.Platform.Android.AndroidSingBoxRuntime.HasLiveTunnel();
            report.ObserveConnected(owner, MainActivity.ReadServiceEvent(), state, live);
        }
        catch { _manualConnectReport?.Cancel(); }
    }

    internal static void OnManualConnectInterrupted(string? command) =>
        WithManualReport(report => report.Stop(command));

    internal static void OnManualConnectCanceled() =>
        WithManualReport(report => report.Cancel());
}

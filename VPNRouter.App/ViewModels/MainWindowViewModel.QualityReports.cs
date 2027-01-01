using CommunityToolkit.Mvvm.Input;
using VPNRouter.App.Localization;
using VPNRouter.App.Services;
using VPNRouter.Core.Services;

namespace VPNRouter.App.ViewModels;

public partial class MainWindowViewModel
{
    private readonly ConnectionReports? _connectionReports;
    // Fakes must never touch the real desktop user's consent marker.
    internal Func<bool> ClearReportsMarker { get; init; }
    private bool _reportsPreviewOpen;
    private bool? _failedConsentChoice;
    private bool _reportsResetFailed;

    internal event Action? ConnectionReportsRequested;

    public string ReportsTitle => Strings.ReportsTitle;
    public string ReportsStatus => Strings.ReportsStatus(ReportsEnabled);
    public string ReportsBannerText => ReportsEnabled ? Strings.ReportsActiveBanner : ReportsStatus;
    public string ReportsShowExample => Strings.ReportsShowExample;
    public string ReportsHideExample => Strings.ReportsHideExample;
    public string ReportsAction => Strings.ReportsAction(ReportsIsRevokeAction);
    public string ReportsIntro => Strings.ReportsIntro;
    public string ReportDataHeading => Strings.ReportDataHeading;
    public string ReportIpHeading => Strings.ReportIpHeading;
    public string ReportStopHeading => Strings.ReportStopHeading;
    public string ReportsUnavailable => Strings.ReportsUnavailable;
    public string ReportsScope => Strings.ReportsScope;
    public string ReportsNetwork => Strings.ReportsNetwork;
    public string ReportsStop => Strings.ReportsStop;
    public string ReportsExample => Strings.ReportsExample;
    public string ReportsSampleJson => Strings.ReportsSampleJson;
    public string ReportsEndpoint => ConnectionReports.Endpoint;
    public string ReportsClose => Strings.AboutCloseBtn;
    public string ReportsSaveError => _reportsResetFailed ? Strings.ReportsResetError :
        _failedConsentChoice is bool choice ? Strings.ReportsSaveError(choice) : string.Empty;
    public bool ReportsEnabled => _connectionReports?.Enabled == true;
    public bool HasReportsSaveError => _failedConsentChoice.HasValue;
    public bool ShowReportsBanner => ReportsEnabled || HasReportsSaveError;
    public bool ReportsIsRevokeAction => ReportsEnabled || _failedConsentChoice == false;
    public bool ReportsAvailable => !_disposed && _connectionReports != null;

    private static ConnectionReports? CreateConnectionReports()
    {
        try
        {
            var consent = ConnectionReportConsent.ForCurrentUser();
            return new ConnectionReports(consent.Read, consent.Write,
                stillAllowed: () => !AppAutomationDriver.IsRunning, readGrant: consent.ReadGrant);
        }
        catch { return null; } // Reporting must never prevent VPN startup.
    }

    [RelayCommand]
    private void ShowConnectionReports()
    {
        if (_disposed || _reportsPreviewOpen || ConnectionReportsRequested is not { } open) return;
        _reportsPreviewOpen = true;
        try { open(); }
        catch
        {
            CloseConnectionReports();
            throw;
        }
    }

    internal void CloseConnectionReports() => _reportsPreviewOpen = false;

    [RelayCommand]
    private void ChangeReportsConsent()
    {
        if (!_reportsPreviewOpen || !ReportsAvailable) return;
        // Revocation is immediate even if deleting the marker fails. In that
        // case the next click must retry deletion, including after reopening.
        SaveReportsConsent(!ReportsEnabled && _failedConsentChoice != false);
    }

    private bool SaveReportsConsent(bool enabled, bool resetting = false)
    {
        // A sender initialization failure must not leave an opt-in behind on reset.
        var saved = _connectionReports?.SetEnabled(enabled) ??
            (resetting && !enabled && ClearReportsMarker());
        _reportsResetFailed = resetting && !saved;
        _failedConsentChoice = saved ? null : enabled;
        OnPropertyChanged(nameof(ReportsEnabled));
        OnPropertyChanged(nameof(ReportsStatus));
        OnPropertyChanged(nameof(ReportsBannerText));
        OnPropertyChanged(nameof(ReportsAction));
        OnPropertyChanged(nameof(ReportsIsRevokeAction));
        OnPropertyChanged(nameof(ReportsSaveError));
        OnPropertyChanged(nameof(HasReportsSaveError));
        OnPropertyChanged(nameof(ShowReportsBanner));
        return saved;
    }
}

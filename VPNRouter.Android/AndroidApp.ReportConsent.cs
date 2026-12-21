using System;
using VPNRouter.Core.Services;

namespace VPNRouter.Android;

public partial class AndroidApp
{
    // One consent generation and sender across activity recreation. The app
    // owns them for the lifetime of the process, including the VPN permission UI.
    private static readonly Lazy<ConnectionReports?> ReportSender = new(() =>
    {
        try
        {
            var consent = AndroidStorage.ReportConsent;
            return new ConnectionReports(consent.Read, consent.Write, stillAllowed: consent.Read);
        }
        catch { return null; }
    });

    private ConnectionReports? QualityReports => ReportSender.Value;

    private bool SaveQualityReportsConsent(bool enabled) =>
        QualityReports?.SetEnabled(enabled) == true;
}

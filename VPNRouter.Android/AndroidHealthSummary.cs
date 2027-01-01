using System;
using System.Collections.Generic;
using System.Linq;
using VPNRouter.Core.Localization;
using VPNRouter.Core.Services;
using Finding = VPNRouter.Core.Services.HealthCheck.Finding;
using Level = VPNRouter.Core.Services.HealthCheck.Level;

namespace VPNRouter.Android;

internal static class AndroidHealthSummary
{
    // Android embeds the VPN runtime. Missing desktop PID records and a missing
    // standalone process say nothing about the phone's connection. Keep those
    // messages in the technical report and always surface warnings and errors.
    internal static string Describe(IReadOnlyList<HealthCheck.Result> results)
    {
        var rows = results.Where(row => row.Severity is Level.Warn or Level.Err ||
            row.Kind is not (Finding.Stopped or Finding.NoState or Finding.Running or Finding.ActiveOwner)).ToList();
        if (rows.Count == 0) return Strings.SetupWizardNoResults;
        var warnings = rows.Count(row => row.Severity == Level.Warn);
        var errors = rows.Count(row => row.Severity == Level.Err);
        var conclusion = warnings + errors != 0 ? Strings.SetupWizardChecksSummary(warnings, errors)
            : rows.Any(row => row.Severity == Level.Ok) ? Strings.SetupWizardChecksPassed : Strings.SetupWizardResultTitle;
        var lines = rows.OrderByDescending(row => row.Severity switch { Level.Err => 2, Level.Warn => 1, _ => 0 })
            .Select(row =>
            {
                var heading = row.Severity switch
                {
                    Level.Err => Strings.SetupWizardCheckError,
                    Level.Warn => Strings.SetupWizardCheckWarning,
                    Level.Ok => Strings.SetupWizardCheckOk,
                    _ => Strings.SetupWizardCheckInfo,
                };
                var summary = row.Kind == Finding.Unknown ? Strings.AndroidHealthUnknown : Strings.SetupWizardFinding(row.Kind);
                return $"{heading} · {summary}";
            });
        return $"{conclusion}\n{Strings.AndroidChecksScope}\n\n{string.Join("\n\n", lines)}";
    }
}

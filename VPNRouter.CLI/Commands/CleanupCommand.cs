using Spectre.Console;
using Spectre.Console.Cli;
using VPNRouter.Core.Services;

namespace VPNRouter.CLI.Commands;

public class CleanupSettings : CommandSettings
{
    [CommandOption("--dry-run")]
    [System.ComponentModel.Description("Print what would be removed and change nothing.")]
    public bool DryRun { get; set; }
}

/// <summary>
/// Removes what VPNRouter leaves in Windows outside its install folder (firewall rules, DNS settings, its driver
/// services, the current user's autostart value). Used by the uninstaller; safe to run any number of times.
/// </summary>
public class CleanupCommand : Command<CleanupSettings>
{
    protected override int Execute(CommandContext context, CleanupSettings settings, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            var fw = VPNRouter.Core.Platform.PlatformServices.CreateFirewallFactory()();
            using (fw)
            {
                if (fw is VPNRouter.Core.Interfaces.ISuperStrictFirewall ss && ss.IsSuperStrictActive())
                {
                    if (settings.DryRun)
                    {
                        AnsiConsole.MarkupLine("[yellow]Dry run: would release VPNRouter Super-strict OS guard.[/]");
                        return 0;
                    }
                    var released = ss.ReleaseSuperStrict();
                    AnsiConsole.MarkupLine(released
                        ? "[green]Released VPNRouter Super-strict OS guard.[/]"
                        : "[red]Failed to release VPNRouter Super-strict OS guard (check root/sudo privileges).[/]");
                    return released ? 0 : 1;
                }
            }
            AnsiConsole.MarkupLine("[yellow]cleanup only applies to Windows (no active Super-strict guard found on this OS).[/]");
            return 0;
        }

        if (!settings.DryRun && !AdminHelper.IsAdmin())
        {
            AnsiConsole.MarkupLine("[red]✗ Administrator rights required (use --dry-run to only look).[/]");
            return 1;
        }

        if (settings.DryRun && !AdminHelper.IsAdmin())
            AnsiConsole.MarkupLine("[yellow]Not elevated: firewall rules and services may not be listed completely.[/]");

        var cleanup = new SystemCleanup(new ProcessRunner(), new WindowsCleanupRegistry());
        var report = cleanup.Run(settings.DryRun);

        // Plain text on purpose: an uninstaller captures this output, and rule names may contain brackets.
        Console.WriteLine(report.Format());

        return report.HasFailures ? 1 : 0;
    }
}

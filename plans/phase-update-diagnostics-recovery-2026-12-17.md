# Phase: Update Diagnostics and Failure Recovery (2026-12-17)

## Intent

Fix update observability and silent-exit failures across desktop platforms so failed updates do not leave users with a closed app and missing logs:

1. Windows publisher (`packaging/windows/installer/publish-windows-update.ps1`):
   - Capture child script output (`stop-vpnrouter.ps1`, `zapret-maintenance.ps1`, service restart) and timestamped step/error entries into `<InstallDir>\update.log`.
   - When an update fails after acquiring `.update-backup.lock`, release the lock and relaunch `VPNRouter.GUI.exe` (unless `-SkipRelaunch` is set or the updating parent process is still running), instead of exiting silently with the app closed.
   - Preserve the contended-publisher invariant: when `.update-backup.lock` cannot be acquired, do not touch `<InstallDir>\update.log`, `.update-failed`, or relaunch.
2. macOS updater (`VPNRouter.Core/Services/UpdateChecker.Apply.cs`):
   - Write install receipt when `writeInstallReceipt` is true (parity with Windows and Linux).
   - Write update log durably to `AppPaths.LogsDir/update.log` (falling back to `/tmp/vpnrouter-update-<pid>.log` only if `LogsDir` is unavailable).
   - Relaunch the intact/restored `.app` bundle on `mv` or `ditto` failure so the user is not stranded with a closed app and sees the failure banner immediately.
3. Failed-update startup banner (`VPNRouter.Core/Services/UpdateChecker.Receipt.cs`):
   - Extract and redact the last failure reason from the corresponding `update.log` (only from the latest run, ignoring stale prior errors) and include it in the warning returned by `CheckInstallReceipt`.
4. Diagnostics export (`VPNRouter.Core/Services/Diagnostics/DiagnosticsExporter.cs`):
   - Export `<WindowsInstallDir>\update.log` as `update-install.log` on Windows (when present and distinct from `AppPaths.LogsDir/update.log`).
   - Export optional `%TEMP%\vpnrouter-bootstrap.log` as `bootstrap.log`, `AppPaths.LogsDir/vpnrouter-launch-error.log` as `launch-error.log`, and recent legacy `/tmp/vpnrouter-update-*.log` (macOS) / `/tmp/vpnrouter-relaunch-*.log` (Linux).
   - Append a redacted `Update state` summary section to `summary.txt` (install dir, receipt state, `.update-failed` marker, `app.bak` presence, update log metadata).
5. Desktop update lifecycle logging (`VPNRouter.App/ViewModels/UpdateNotificationViewModel.cs`):
   - Log update start, status milestones, verified package download, and helper handoff before exiting in `vpnrouter.log`.
6. Deep-audit pass (startup recovery, trampoline repair, blocked-helper detection, rollback artifacts):
   - Persist early pre-Serilog startup health check, rollback, `--migrate-zapret`, and launch-counter recovery diagnostics into `vpnrouter-launch-error.log` (instead of dropping them on GUI `Console.Error` or `SilentLogger`).
   - Capture combined output tail when `VPNRouter.GUI` trampoline auto-repair (`RunRepair`) fails so `vpnrouter-trampoline.log` records the exact cause.
   - Detect silent/blocked update helper execution in `CheckInstallReceipt` by comparing `.update-installed-version` timestamp against `update.log` modification time, and stop swallowing `TryWriteInstallReceipt()` errors on Windows.
   - Extend `UpdateChecker.Windows.cs` early-crash wait to 1000ms and include exit code + failure reason from `update.log` before app exit.
   - Export `<WindowsInstallDir>\rollback-*.log`, `launch-counter.json`, `self-repair-marker`, `app.bak.id`, receipt version/timestamp, and redacted `.update-failed` text in `DiagnosticsExporter`.

## Scope

- `packaging/windows/installer/publish-windows-update.ps1`
- `VPNRouter.Core/Services/UpdateChecker.Apply.cs`
- `VPNRouter.Core/Services/UpdateChecker.Receipt.cs`
- `VPNRouter.Core/Services/UpdateChecker.Windows.cs`
- `VPNRouter.Core/Services/Diagnostics/DiagnosticsExporter.cs`
- `VPNRouter.App/Program.cs`
- `VPNRouter.App/Services/SingleInstance.cs`
- `VPNRouter.App/ViewModels/UpdateNotificationViewModel.cs`
- `VPNRouter.GUI/repair.go`
- `VPNRouter.GUI/repair_test.go`
- `VPNRouter.Tests/DiagnosticsExporterTests.cs`
- `VPNRouter.Tests/UpdateCheckerTests.cs`
- `VPNRouter.Tests/UpdateNotificationViewModelTests.cs`
- `VPNRouter.Tests/Windows/Test-WindowsUpdatePublisher.ps1`

## Invariants

- Never write from elevated Windows `publish-windows-update.ps1` to user-writable `ProgramData` paths; keep writes inside verified administrator-protected `<InstallDir>`.
- Contended Windows publisher (lock held by another publisher/rollback) must exit 1 without creating/modifying `<InstallDir>\update.log`, `.update-failed`, or live payload, and without relaunching.
- Release `.update-backup.lock` before relaunching `VPNRouter.GUI.exe` on failure.
- All exported logs and extracted warning reasons pass through `DiagnosticsRedactor.RedactLogText`.
- No local builds/tests on `omarchy`; verify via full GitHub CI on the task PR at exact HEAD SHA.

## Verification

Candidate follow-up for v2.53.0-r4. At 7fcd7c12 all nine checks passed.
Trace the Windows handoff, failure before and after the lock, log I/O
failure, incomplete recovery, and macOS copy and launch failures. Protect
the only usable installation. Keep the Windows parent open until the helper
is ready. Only an acknowledged handoff can publish. Preserve Zapret ownership
checks. Never infer a specific driver conflict from the migration exit alone.
Keep Unix relaunch logs private. Exercise the production helper with fixture
processes and the macOS script with simulated commands on Linux. Verify
Release build, focused and full suites, isolated visuals, PR and tag CI,
then published binaries on WINBRAT. Self-review only per owner instructions.
No mechanical split. Roll back via a new corrective PR and immutable tag.

- GitHub PR CI checks across Windows, Linux, macOS, and Windows Update workflow (`Test-WindowsUpdatePublisher.ps1`), verifying `headRefOid` matches local `HEAD`.

## Outcome

- Pass 1 (commits `464b9f71`, `6852f81d`): implemented Windows/macOS updater logging + failure relaunch, receipt failure reason extraction, diagnostics update log export, and Android build guard; verified on PR #822.
- Pass 2 (deep audit): added durable `vpnrouter-launch-error.log` diagnostics for early startup health checks, rollback handoff, self-repair, `--migrate-zapret`, launch-counter strikes, and unresponsive `SingleInstance` signals; captured `--migrate-zapret` stderr directly in `publish-windows-update.ps1` (into `update.log` and the surfaced error reason); detected missing/stale `update.log` (blocked helper / AV kill) via receipt timestamp comparison; stopped swallowing receipt write errors and extended Windows fast-fail publisher wait to 1000ms with exit code and log reason; captured combined stderr/stdout tail from `VPNRouter.GUI` `RunRepair`; exported `rollback-*.log`, `launch-counter.json`, `self-repair-marker`, `app.bak.id`, and parsed receipt/failure-marker state in `DiagnosticsExporter`. All nine checks passed at 7fcd7c12.


## Candidate verification follow-up

- Windows publisher requires an attempt-specific acknowledgement after lock
  acquisition and parent identity verification. No acknowledgement, no copy.
  Log append failures no longer block rollback. A failed recovery keeps the
  marker without starting a partial installation. Added Windows fixtures.
- macOS stages beside the bundle and keeps the original until open succeeds.
  Linux checks its relaunch prerequisites, reports a timeout and writes a
  private application log. Added four macOS shell scenarios and a Linux
  relaunch test. Diagnostic export skips unrelated temporary files and links.
- Review PASS in source for the four ledger findings. Self-review only.
  PowerShell parser, generated Bash syntax and whitespace checks passed.
  Updated brief and tests. Release build, full CI and post-ship checks are
  pending the exact commit. Mechanical characterization gate N/A.
- The installed client supplies the updater. The first upgrade from an older
  client still runs the older helper. Use the full installer for affected
  Windows users and test the fixed updater separately.

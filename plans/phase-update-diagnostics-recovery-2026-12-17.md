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
   - Log update start, verified package download, and helper handoff before exiting in `vpnrouter.log`.

## Scope

- `packaging/windows/installer/publish-windows-update.ps1`
- `VPNRouter.Core/Services/UpdateChecker.Apply.cs`
- `VPNRouter.Core/Services/UpdateChecker.Receipt.cs`
- `VPNRouter.Core/Services/Diagnostics/DiagnosticsExporter.cs`
- `VPNRouter.App/ViewModels/UpdateNotificationViewModel.cs`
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

- GitHub PR CI checks across Windows, Linux, macOS, and Windows Update workflow (`Test-WindowsUpdatePublisher.ps1`), verifying `headRefOid` matches local `HEAD`.

## Outcome

- Pending implementation and CI verification.

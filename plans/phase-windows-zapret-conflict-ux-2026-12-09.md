# Surface Zapret DPI bypass conflict banner with explicit user-confirmed resolution

- Branch: `dsh/windows-zapret-conflict-ux-20261209`
- Base: `84bc82ab704e98268816c97cd7346bff8afe8caa`
- Risk: MEDIUM. Adds read-only Windows process/service/driver conflict inspection and an explicit, two-step user-confirmed conflict release action (stopping an owning non-system Win32 own-process service, stopping foreign `winws`/`winws2` processes with identity verification, and unloading/removing foreign `WinDivert*` registrations). Zero automatic mutation; automatic startup/probe/update paths remain strictly fail-closed.
- Blast radius:
  - `VPNRouter.Core/AppVersion.cs` (`2.52.0-r3`)
  - `VPNRouter.Core/Services/ZapretConflictResolver.cs` (new)
  - `VPNRouter.Core/Localization/Strings.Zapret.cs`
  - `VPNRouter.App/Localization/Strings.cs`
  - `VPNRouter.App/ViewModels/MainWindowViewModel.Zapret.cs`
  - `VPNRouter.App/ViewModels/Zapret2ViewModel.cs`
  - `VPNRouter.App/Views/Pages/DpiBypassPage.axaml`
  - `VPNRouter.App/Views/Pages/DpiBypass2Page.axaml`
  - `VPNRouter.Tests/ZapretConflictTests.cs` (new)
- Rollback: Revert branch; no config schema, installer helper, or Core `ZapretManager` ownership contract changes.

## Why

When testing `v2.52.0-r2` on a Windows machine with a third-party DPI bypass (`NINA`, which runs `winws2.exe` via a Windows service and registers `WinDivert` to `C:\Program Files\NINA\engine\WinDivert64.sys`), clicking `Install & Enable Zapret 2` failed with a subtle grey footer message that did not identify the blocking process, service, or driver and gave the user no in-app way to release the conflict.

## Safety & Ownership Invariants

1. **No silent killing:** Automatic Zapret start, probe, manual strategy start, and update paths NEVER stop foreign services, kill foreign processes, or delete foreign drivers. Existing fail-closed tests (`OtherRunningHelper_ReportsConflictWithoutStartingOrStoppingAnyProcess`, `DriverConflictPreservesCurrentStrategyOnManualRestartAndFreshProbe`, `SystemCleanupTests`) remain intact.
2. **Explicit two-step confirmation:** The UI surfaces a prominent warning banner listing exact detected blockers (process path, owning service name, WinDivert driver path). Clicking `Stop & release` reveals an inline confirmation listing what will be stopped; mutation runs only on `Confirm stop`.
3. **Strict target scope:**
   - Process termination only targets `winws`/`winws2` PIDs re-verified by `(Pid, StartedAtUtcTicks, ExecutablePath)`.
   - Parent-service discovery walks ancestor PIDs (depth <= 8), matching ONLY `SERVICE_WIN32_OWN_PROCESS` (`0x10`) services whose image is outside `%SystemRoot%` and is not a VPNRouter main VPN service; third-party owning services are stopped via SCM `Stop()` and never deleted or disabled.
   - Driver release only targets `WinDivert`, `WinDivert14`, `WinDivert15` kernel drivers (`Type == 1`) outside VPNRouter's protected runtime paths: calls `Stop()` first and calls `Delete()` only if still present and stopped.
   - Re-inspects after resolution and reports any remaining conflict honestly.

## Verification

- Cross-platform unit and Avalonia headless tests in `VPNRouter.Tests/ZapretConflictTests.cs`.
- Full GitHub CI (`test`, `characterization-windows`, `compile`, `grep`, `headless-publish`, `headless-contract`, `packaging-arch`, `go-test-windows`, `test-update`, `macos-privileged-system`).
- Prerelease `v2.52.0-r3` + live verification on Windows VM (testing with `NINA` started to verify banner detection + explicit one-click release + Zapret 2 start).

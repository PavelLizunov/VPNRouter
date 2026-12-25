# Phase: Fix Zapret 1 IPSet refresh overwrite, Android diagnostics archive retention, and dead version helper

Date: 2026-12-25
Branch: `dsh/fix-zapret-ipset-android-diag-deadcode-2026-12-25`
Base: `origin/main` (`7fe456a8077b4b06028499c75d823b8734992024`)

## Intent

Fix two verified low-severity bugs and remove one verified unused dead-code block on `main`:

1. **Windows Zapret 1 IPSet read-back overwrite**:
   - In `VPNRouter.App/ViewModels/MainWindowViewModel.Zapret.cs`, `UpdateIpSetListAsync` assigns `IpSetModeIndex = (int)ZapretActions.GetIpSetMode()` while `_isLoadingUI` is `false`.
   - If `GetIpSetMode()` fails to read `lists/ipset-all.txt`, it returns `IpSetMode.Any` (`0`), triggering `OnIpSetModeIndexChanged(0)` -> `ZapretActions.SetIpSetMode(IpSetMode.Any)`, which moves the working `ipset-all.txt` into `.backup` and overwrites it with an empty file ("any IP").
   - Fix: guard programmatic Zapret 1 filter refreshes with `_isRefreshingZapretFilters` (matching `_isRefreshingFilters` in `Zapret2ViewModel.cs`), check it in `OnGameFilterModeIndexChanged`, `OnIpSetModeIndexChanged`, and `OnZapretAutoUpdateCheckChanged`, and add `ZapretActions.TryGetIpSetMode` so a transient read failure leaves both the disk file and UI state untouched.

2. **Android diagnostics archive retention**:
   - In `VPNRouter.Android/AndroidDiagnosticsExporter.cs`, every export creates a new `diagnostics/vpnrouter-diag-<stamp>-<guid>/VPNRouter-diagnostics-<stamp>.zip` directory and never prunes old exports.
   - Fix: add `DiagnosticsArchiveRetention.PruneOldExportDirs` in `VPNRouter.Core/Services/Diagnostics/DiagnosticsArchiveRetention.cs` and call it from `AndroidDiagnosticsExporter.WriteZip` after creating the ZIP, keeping the latest 5 export directories (`MaxRetainedExports = 5`), always protecting the freshly created export directory (even if system clocks shift backwards), leaving unrelated directories untouched, and ignoring per-directory I/O errors so locked/in-use shares never break export.

3. **Dead code removal**:
   - Remove unused `VersionText` and `GetSingBoxVersion()` from `VPNRouter.App/ViewModels/MainWindowViewModel.Settings.cs` while keeping `AppVersionShortText` and leaving `VPNRouter.App/Views/AboutWindow.axaml.cs` untouched.

## Scope & Invariants

- `VPNRouter.App/ViewModels/MainWindowViewModel.Zapret.cs`
- `VPNRouter.Core/Services/ZapretActions.cs`
- `VPNRouter.Core/Services/Diagnostics/DiagnosticsArchiveRetention.cs` (new shared Core helper, source-linked by `VPNRouter.Android`)
- `VPNRouter.Android/AndroidDiagnosticsExporter.cs`
- `VPNRouter.App/ViewModels/MainWindowViewModel.Settings.cs`
- Targeted tests in `VPNRouter.Tests/`:
  - Zapret 1 IPSet refresh guard test (verifies read error / `Any` return during refresh does not overwrite `ipset-all.txt` or create `.backup`).
  - Android diagnostics retention test (verifies consecutive exports prune to the retention cap, always preserve the active shared directory, tolerate locked/non-matching directories).
- Preserve all public bindings (`AppVersionShortText`, `IpSetModeIndex`, `GameFilterModeIndex`, `ZapretAutoUpdateCheck`), keep `AboutWindow.axaml.cs` untouched.

## Verification Plan

- No local `dotnet build` / `dotnet test` (forbidden on development workstation per `AGENTS.md`).
- Local static verification: `git diff --check`, symbol/reference check for `VersionText` / `GetSingBoxVersion`, C# syntax/brace/`#if` checks.
- GitHub Actions PR CI at exact HEAD SHA: all Linux, Windows (`characterization-windows`), Android (`compile`, `build-apks`, Android 9/14 leak tests), macOS, and contract checks green.
- Verification gap (to report explicitly): no live Windows Zapret 1 GUI click-through or physical Android share-sheet run in this pass.

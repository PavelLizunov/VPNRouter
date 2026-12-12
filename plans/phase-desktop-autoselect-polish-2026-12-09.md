# Polish PR #795 Auto-select retry reuse, Simple Mode cancellation, and ARM64 emulator docs

- Branch: `dsh/desktop-autoselect-polish-20261209`
- Base: `36dde0d9fa93942705194d29b2d63332b9d0b82e`
- Risk: LOW. Fixes two concrete follow-up defects in PR #795's Auto-select retry loop and updates `docs/test-workers.md` so future sessions know where the ARM64 Android emulator (`pixel6-arm34` on `mac-worker`) lives.
- Blast radius:
  - `VPNRouter.Core/AppVersion.cs` (`2.52.0-r4`)
  - `VPNRouter.App/ViewModels/MainWindowViewModel.SimpleMode.cs`
  - `VPNRouter.App/ViewModels/MainWindowViewModel.Connection.cs`
  - `VPNRouter.App/ViewModels/MainWindowViewModel.Settings.cs`
  - `VPNRouter.App/ViewModels/MainWindowViewModel.cs`
  - `VPNRouter.App/Views/Pages/SimplePage.axaml`
  - `VPNRouter.Tests/SimpleConnectStatusTests.cs`
  - `docs/test-workers.md`
- Rollback: Revert commit.

## What

1. **Instant reuse for `stopOnFirstVerified` (`General` intent):** When `AutoPickProbeLedger` already holds a verified (`Ok: true, HttpLatencyMs > 0`) remaining candidate from an earlier concurrent probe in the same Connect click, `VerifyServerCandidatesAsync` skips `Parallel.ForEachAsync` and returns it immediately instead of probing the rest of the subscription pool.
2. **User-cancellable Simple Mode connect / retry loop with zero inter-retry flicker:** Tracks `_simpleConnectCts` + `IsSimpleConnectActive` across the retry loop, wires the connecting pill CTA in `SimplePage.axaml` to `CancelSimpleConnectCommand` (`Отменить` / `Cancel`), and handles user-requested cancellation in `ToggleConnectionCoreAsync` cleanly (`NotConnected`, no bogus Phase A timeout error).
3. **Worker inventory accuracy:** Documents `mac-worker` ARM64 Android 14 emulator (`pixel6-arm34` in `/Volumes/ssd_512gb/android-build`) and T3 Device hub prerequisite alongside local `x86_64` AVDs in `docs/test-workers.md`.

## Verification

- New regression tests in `VPNRouter.Tests/SimpleConnectStatusTests.cs`:
  - `GeneralConnectRetryReusesAlreadyVerifiedProbeWithoutExtraProbes`
  - `SimpleConnectCancelStopsLongPoolScanAndReturnsIdleCleanly`
- Full hosted GitHub CI on PR + `v2.52.0-r4` prerelease + live Windows VM deployment.

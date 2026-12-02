# Android bounded late tunnel close

## Why

- The owner reports that Android keeps displaying that the previous engine is still
  closing. Sanitized evidence now confirms the slow native close path.
- At accepted main `b93af639`, `VpnRouterService.stopTunnel` publishes a permanent
  `Error("tunnel-closing")` when the bounded native stop does not confirm, while
  `scheduleCloseCheck` only releases descriptors and never settles the visible state.
  A start arriving during that retirement is rejected immediately even when the native
  close completes moments later.
- Sanitized owner evidence from stable 2.51.1 on Android 17: sing-box emitted
  `close outbound take too much time to finish!` and the Mieru variant at 16:19:57
  during 36 Mieru proxy-response timeouts in DNS/connect; the diagnostics export at
  16:20:42 showed disconnected. This confirms a real slow native close, not an
  immediate one. It does not identify the UI branch or the final release time.
- This is separate from #756 (per-app package validation). The accepted Android 14
  ARM64 fast path already shows normal stops under 0.4 s and paired stop/start under
  0.5 s; this task covers the delayed branch.

## Measured baseline (sanitized)

- Unmodified signed 2.51.2-r1, ARM64 API 34, loopback Mieru TCP peer withholding
  replies: the service emitted `tunnel-closing` with live VPN and TUN at 4.565 s.
  The TUN was absent at 12.119 s and both VPN and TUN were absent at 12.530 s. The
  error record remained through 26 s. The engine logged the same slow-close warning.
- Corrected-build acceptance must show no stale `tunnel-closing` error, a terminal
  disconnected record after the real close, and a newer start that does not overlap
  the retiring engine. The lead owns that device run.
- Suggested lead check on the same synthetic Mieru peer: sample the state record at
  4.5 s and after 26 s after Stop; expect no `tunnel-closing` or stuck error, a fresh
  disconnected record once VPN and TUN are gone, and one new session after Connect.

## Scope

- `VPNRouter.Android/VpnRouterService.java`: one process-wide close barrier, bounded
  start wait, late completion, bounded actionable error, supersession guards.
- `VPNRouter.Android/AndroidTunnelClose.java`: new close barrier with a deterministic
  wait seam.
- `VPNRouter.Android/Localization.cs`: actionable stuck-close text.
- `VPNRouter.Android/AGENTS.md`: map the new lifecycle barrier.
- `VPNRouter.Core/Services/VpnTileLogic.cs`: short tile text for the same reason.
- `VPNRouter.Tests/Android/AndroidTunnelCloseTest.java`: deterministic delayed, late,
  cancelled and overlapping close regressions.
- `VPNRouter.Tests/Android/AndroidTunnelLifecycleTest.java`: service order and
  ownership pins.
- `.github/workflows/android-compile.yml`: compile and run the new JVM test.
- `plans/OPEN-DEFECTS.md`: ledger entry.

Out of scope: desktop, Business, merges, tags, releases and owner-device execution.
The slow native close is confirmed; the exact final release time and the UI branch in
the owner session are not.

## Invariants

- Only one native engine slot exists. A retired session stays owned until Libbox main
  is idle, its descriptors are closed and its sidecar future completed successfully.
- A user stop publishes Disconnecting while the engine still owns the tunnel.
  Confirmed retirement publishes Disconnected and broadcasts the terminal state.
- A newer start waits for the same retirement up to the deadline, aborts immediately
  on stop, selection or revoke supersession, and reports one actionable error only if
  the close is genuinely stuck.
- State writes are conditional on the state event and UI command that own them, so an
  old service instance, scheduled check or late completion cannot overwrite a newer
  transition.
- Late completion clears only the bounded stuck error; it never overwrites Connecting,
  Connected or another failure.
- Revoke keeps `no-permission`; service destruction keeps the same owner check.

## How

1. Add `AndroidTunnelClose` with a session barrier, 30 s stuck deadline, 20 s fallback
   start wait and a clock/pause/condition seam for host-JVM tests. The 30 s bound
   covers the observed slow Mieru close envelope without changing the core.
2. `stopTunnel` publishes Disconnecting before retirement when it owns the state, always
   retires, schedules checks while unconfirmed and writes conditionally.
3. `startTunnel` replaces the immediate `previousTunnelClosed` rejection with the
   bounded wait; a timeout publishes `tunnel-close-stuck`.
4. Scheduled checks poll, publish the stuck error once, keep watching and publish
   Disconnected when the close finally succeeds.
5. Revoke passes `publish=false`; old service completion uses the same conditional
   state write.

## Risks

- The single lifecycle executor can block for the start deadline. The wait checks
  current, ended and stopRequested every 100 ms and aborts.
- A native close that fails forever cannot be recovered in-process. The slot stays
  unavailable and the actionable error asks for a restart.
- A slow Mieru outbound close can legitimately hold the barrier for tens of seconds.
  The 30 s deadline only reports after that observed envelope; late completion always
  clears the report. Core protocol behavior is unchanged.
- A session can outlive its service instance. Completion uses the newest service as
  reporter when one exists and writes preferences under the shared class monitor.
- The delayed branch reproduced on a native Android 14 ARM64 emulator. The owner's
  Android 17 device supplied diagnostics for the original failure.

## Rollback

To roll back the combined Android lifecycle change on a new branch, revert
merge commit `314ca0c7` relative to its first parent. This includes the final
Disconnecting-state and test changes from `cbfc32de` and `cc23554a`. The
per-app fix predates that merge. No data migration is required.

## Initial implementation checks at b2334727

1. Build - PASS: PR #758 `compile` at b2334727 built the Release arm64 APK,
   including the new `AndroidJavaSource`; no local SDK build.
2. Tests - PASS: `compile` ran `AndroidTunnelCloseTest` and
   `AndroidTunnelLifecycleTest`; `test` ran the full .NET suite. The host-JVM cases
   cover the measured 12.5 s close, the 30 s deadline, late release, descriptor and
   sidecar ownership, overlap, supersession and cancellation.
3. Documentation - PASS: this record, Outcome, zone map and OPEN-DEFECTS entry.
4. Review - PARTIAL: self-review of correctness, concurrency/lifetime, fail-closed
   behavior and test coverage; no independent second-model review in this sub-agent.
   No confirmed blocker remains.
5. UI/device - N/A in this sub-agent: no AVD or Windows guest. The lead owns the
   synthetic Mieru device run and UI observation.
6. Characterization - PASS: no mechanical split; the service-order pins were updated
   deliberately for the new bounded behavior and pass in `compile`.

## Unknowns

- The sanitized evidence confirms a slow Mieru native close but not the exact release
  time or which UI branch the owner saw.
- The real native close duration varies with outbound state. Thirty seconds is a bound
  above the observed envelope, not a diagnosis.

## Initial outcome at b2334727

- Source: `VpnRouterService` now uses one static `AndroidTunnelClose` barrier. The user
  stop publishes Disconnected, the barrier keeps the native engine, descriptors and
  sidecar owned until Libbox main is idle, and scheduled checks republish the terminal
  record on late completion. A newer start waits up to 30 s on the same barrier and
  aborts on stop, selection or revoke supersession. A genuine stuck close publishes
  `tunnel-close-stuck` after the deadline; late completion clears it. Revoke keeps
  `no-permission`; old service writes are guarded by the owning UI command and state
  event.
- Files: `VpnRouterService.java`, new `AndroidTunnelClose.java`, `Localization.cs`,
  `VpnTileLogic.cs`, `VPNRouter.Android.csproj`, JVM tests, lifecycle pins, workflow,
  zone map, plan and ledger.
- Checks: PR #758 at code head b2334727: `compile`, `test`, `characterization-windows`,
  `go-test-windows`, `grep`, `headless-contract`, `headless-publish` and
  `packaging-arch` passed. No local SDK build, AVD or WINBRAT run.
- Review: self-review found and fixed three issues before CI: a start wait could block
  the only lifecycle executor while another service instance still owned the engine;
  an old destroy could overwrite a newer state; a revoke's `no-permission` could be
  replaced by the stop path. Independent review was not run in this sub-agent.
- Surprises: the measured synthetic close was 12.5 s, not the 4 s stop attempt, and
  the old error survived 26 s. The first implementation omitted the Android Java source
  registration; fixed in b2334727 before the green run.
- Follow-up: lead device run on the synthetic Mieru peer; check no stale error at
  4.5/12.5/26 s, a fresh disconnected record when VPN and TUN are gone, and one new
  session after Connect. Merge, tag and release remain parent-owned.
- This initial implementation was superseded before merge. See Rollback for the released change.

## Pre-merge follow-up

At 607d94a3 the service wrote Disconnected before even requesting native shutdown. Show Disconnecting in Standard's phone UI and quick settings while resources remain owned. Keep Connect available during retirement and publish the terminal state only on completion. Verify service-state ordering, tile decoding and dead-process recovery, then repeat all three Mieru device cases on the exact APK. The owner approved PR merge, a new 2.51.2-r2 and stable after the combined gates.

## Released behavior

PR #758 merged at `314ca0c7` after an independent review of `cc23554a` and all eight CI checks. The published r2 app displayed Disconnecting while the old VPN retired. On Android 14 ARM64, Home accepted Connect 2.49 seconds after Stop and established one fresh session at 9.04 seconds. The stop, queued reconnect and cancelled reconnect cases also passed. The exact owner-device cleanup time remains unknown. See the [v2.51.2 release record](phase-stable-2.51.2-2026-11-29.md).

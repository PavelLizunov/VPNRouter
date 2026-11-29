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
- A user stop publishes Disconnected promptly and never a permanent error before the
  bounded deadline. The real close republishes the terminal record and broadcast.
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
2. `stopTunnel` publishes Disconnected before retirement when it owns the state, always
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
- No device reproduction is available. The delayed branch is deterministic in JVM
  tests; the owner device check remains separate.

## Rollback

Revert the implementation commit. There is no data or schema migration and the state
record stays compatible.

## Verification gates

1. Build: PR Android compile check builds the Release arm64 APK. No local SDK build.
2. Tests: new JVM close test, updated lifecycle test, PR .NET suite and Android workflow.
3. Documentation: this record, Outcome and the defect ledger entry.
4. Review: source review of ownership and supersession; independent review only when a
   permitted route is available.
5. UI/device: not run here (no AVD or Windows guest). The lead owns device follow-up.
6. Characterization: no mechanical split; the existing service order pins are updated
   deliberately for the new bounded behavior.

## Unknowns

- The sanitized evidence confirms a slow Mieru native close but not the exact release
  time or which UI branch the owner saw.
- The real native close duration varies with outbound state. Thirty seconds is a bound
  above the observed envelope, not a diagnosis.

## Outcome

Pending implementation.

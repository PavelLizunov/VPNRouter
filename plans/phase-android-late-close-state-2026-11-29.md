# Android bounded late tunnel close

## Why

- The owner reports that Android keeps displaying that the previous engine is still
  closing; phone logs are pending.
- At accepted main `b93af639`, `VpnRouterService.stopTunnel` publishes a permanent
  `Error("tunnel-closing")` when the bounded native stop does not confirm, while
  `scheduleCloseCheck` only releases descriptors and never settles the visible state.
  A start arriving during that retirement is rejected immediately even when the native
  close completes moments later.
- This is separate from #756 (per-app package validation). The accepted Android 14
  ARM64 fast path already shows normal stops under 0.4 s and paired stop/start under
  0.5 s; this task covers the delayed branch, not the owner incident cause.

## Scope

- `VPNRouter.Android/VpnRouterService.java`: one process-wide close barrier, bounded
  start wait, late completion, bounded actionable error, supersession guards.
- `VPNRouter.Android/AndroidTunnelClose.java`: new close barrier with a deterministic
  wait seam.
- `VPNRouter.Android/Localization.cs`: actionable stuck-close text.
- `VPNRouter.Core/Services/VpnTileLogic.cs`: short tile text for the same reason.
- `VPNRouter.Tests/Android/AndroidTunnelCloseTest.java`: deterministic delayed, late,
  cancelled and overlapping close regressions.
- `VPNRouter.Tests/Android/AndroidTunnelLifecycleTest.java`: service order and
  ownership pins.
- `.github/workflows/android-compile.yml`: compile and run the new JVM test.
- `plans/OPEN-DEFECTS.md`: ledger entry.

Out of scope: desktop, Business, merges, tags, releases and owner-device execution.
The owner incident is not attributed without the pending phone logs.

## Invariants

- Only one native engine slot exists. A retired session stays owned until Libbox main
  is idle, its descriptors are closed and its sidecar future completed successfully.
- A user stop publishes Disconnected promptly and never a permanent error before the
  bounded deadline.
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

1. Add `AndroidTunnelClose` with a session barrier, 12 s stuck deadline, 8 s fallback
   start wait and a clock/pause/condition seam for host-JVM tests.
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

- Owner phone logs are absent; the path comes from accepted source, not incident proof.
- The real native close duration on the owner's provider is unknown. Twelve seconds is
  a bound, not a diagnosis.

## Outcome

Pending implementation.

# Android subscription refresh and Auto-select on Connect

The owner reported that v2.51.4-r1 used the old subscription list until a manual
refresh and that Home's Auto-select radio became empty even though the header
still showed its chosen server. The diagnostic export contains the native
tunnel log; selection progress is recorded in Android Logcat.

## Scope

- On cold Android app Connect, refresh the exact enabled subscription before
  resolving the outbound. Reuse recent refreshes in this process and retain a
  valid cache after a transient fetch failure. Honor authoritative rejection
  and command supersession before resolving a row.
- Default eligible subscriptions to the existing verified picker when no row
  was pinned explicitly. Preserve manual routes, chained rows and legacy pins.
  Use the same Connect command when persisting the winner.
- Show the persisted Auto-select mode and its saved server on Home. Scope the
  latency badge to the measured network, feed generation and DPI mode.
- Keep credentials out of evidence. Use a synthetic feed with two duplicate
  names and different addresses. The public candidate remains immutable.

## Verification

1. Check the Release build and Android APK in CI or on a preflighted worker.
2. Run the focused Android subscription and Home projection tests and the
   regular CI suite.
3. Check updated-feed ordering, HTTP failure/rejection, exact manual pins, and
   Connect supersession during scan publication.
4. On the Android lab, verify default Connect, explicit selection, persistence
   after restart, and the selected Auto-select row after a VPN network change.
5. Inspect source and publication guards with independent review. WINBRAT UI
   and ARM64 in-place upgrade are required only for the applicable release gates.
6. Record evidence and outstanding testing. Roll back by reverting this task
   branch change. Existing subscription, row and tunnel keys remain compatible.

## Outcome

Pending implementation and verification.

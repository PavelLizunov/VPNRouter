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

Cold app Connect refreshes its active registration before resolving the command.
A cache fetched in the current process can be reused for five minutes. A
transient fetch failure retains the previous cache. An authoritative rejection
evicts it. A superseded command cannot save the verified winner or start the
tunnel. A saved legacy pin with ambiguous provenance is retained, and a removed
pin stays unavailable until the user chooses another server.

The standard WINBRAT pre-commit hook passed on the staged implementation.
The Release solution build reported zero errors, the hook passed 555 tests
with seven skips, and the focused Android subscription and Home suite passed
99 of 99. The worker had eight logical CPUs at 1% load, 12,810 MiB free RAM,
zero MiB pagefile use, 23.91 GiB free disk, and no competing build. SDK 10.0.404
and the installed Android 36 packs produced the x86_64 Release lab APK with
zero errors. The packaged libbox matched the pinned 1.14.7 AAR. The worker
checkout and scratch SDK were removed and its lease was released.

The Android 16 lab accepted an in-place installation over its earlier
test-signed build and retained settings. A two-row synthetic feed with one
working relay verified the second candidate without an Auto-select tap.
The connected Home showed a selected radio and the chosen name without
a stale latency badge. Reopening the app preserved that indicator. On the
next Connect, the feed returned two rows in reverse order and renamed the
working row. The app fetched the list before checking candidates, verified
the renamed row, and connected with the updated label visible. After choosing
that row manually, a further restart and refresh preserved its exact endpoint,
updated its display name, and connected without invoking the scanner.

The independent review caught a legacy pin falling through to a same-name
neighbor. The refresh transaction now stores the manual pin and the tests
exercise both name-only and exact legacy preferences. The review also found a
second selected radio in search results, which now follow the saved mode.

Real mobile LTE and the signed ARM64 upgrade were outside the lab scenario.
GitHub PR CI provides the standard ARM64 APK and remaining cross-platform checks.

The first Android CI run for PR #776 stopped before APK compilation. The Java
lifecycle fixture expected Connect to evaluate the input edit at the manual
save branch. The updated fixture checks the shared edit decision, import path,
and command ownership before resolving the outbound after a cold refresh.

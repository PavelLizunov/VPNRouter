# VPNRouter 2.54.0 release review

Base `2d164c577344a010fd344809ad6b2b9cb4f3d1fe` (r4). The owner requested four
independent checks and a verified stable release. The previous stable is 2.53.2.

## Why

A green package build cannot establish which subscription or Android policy
a reconnect will use, whose consent is active or whether a rollback preserves
server identity. The release must keep those decisions consistent on failures.

## What and how

Use separate changes for desktop Auto and selection, Android routing and
restoration, voluntary reporting, and safe updates. Track the review in
[the ledger](OPEN-DEFECTS.md). Preserve manual pins, cancellation, network
isolation, existing settings and both off-by-default choices. Correct the
description of disabling reports. No change to the backend or existing tags.

Risk is high for routing and privacy. Keep the previous stable available and
stop promotion on failure. Revert an offending change through review and issue
a new candidate. Do not recommend downgrading a profile that needs a newer
server identity check. APT must order the stable package after existing builds.

## Verification

1. Build pending on the exact accepted revision, including Android.
2. Run focused behavioral regressions, full suites and platform packaging.
3. Check version descriptions, consent instructions and release evidence.
4. Four independent reviews compared 2.53.2 with r4. Recheck the fixes.
5. Exercise the public builds and updater on WINBRAT, including two cold
   connection cycles per gate, isolated layouts and HTTPS and UDP probes.
   Check Android app routing and installation compatibility separately.
6. No mechanical split. Verify upgrade ordering, rollback and feed behavior.

## Outcome

Pending. The r4 baseline passed 644 focused Windows tests and the shipment
verifier on WINBRAT. Real provider benefits cannot be inferred from empty
daily aggregates. Preserve this distinction in the notes.

### Debian package order

The installed r4 outranks both a bare 2.54.0 and 2.54.0-1 in dpkg. Use one
version mapper for packaging and APT validation. Only the Debian field gets
the 2.54.0+1 transition. Check consecutive updates with real dpkg on Linux,
including r4, r5, double-digit candidates, stable and the next patch.
UPDATE-DEB remains open until the desktop updater checks package ownership
before stopping the tunnel.

### Additional device checks on r4

- Windows: both optional dialogs passed the isolated English/Russian layout,
  scroll, preview and synthetic consent checks. Two live runs in opposite
  orders opened both dialogs, dismissed them with opt-ins off, used Auto,
  passed the HTTPS and UDP boundary probes and disconnected. Repeated
  opens via Windows UI Automation also exposed intermittent process loss
  (0xC0000602). Check the native exit path, distinguish a client problem
  from interaction with the verifier, and repeat both orders before release.
  The native exception and five frames were in dcomp.dll on Windows build
  17763. A dump was not needed. Try Avalonia's redirection surface on this
  build alone. Verify by alternating the two menus on the same VM, then
  test both release packages. Leave other OS builds and UI Automation intact.
- Android 16, x86_64 build at r4: save only Chrome, switch to Exclude and
  add Calendar, restart before Done. Both apps appeared under Selected only.
  The inverse edit also persisted the partial change. Repeat in both directions
  with and without Done on the fix. These are settings tests, not packet traces.

### Windows dialog verification and Android changes

- #854 at 09026d5c passed seven checks. WINBRAT had 8 CPUs at 4%, 3189 MB
  free, 705 MB swap in use, 77 GB free disk, SDK 10.0.404 and no competing
  jobs before publishing the test app, service and CLI. The first mixed
  trial was rejected and r4 restored. The consistent trial used the same
  verified r4 launcher and core. At 1% CPU and 3304 MB free it survived 12
  alternating dialog opens and closes in one process, both JSON previews,
  Auto, tunnel-only HTTPS and UDP (20/64/512/1200/1392), disconnect and
  cleanup. All 81 events were clean. Restored public r4 and released the VM.
- Stage mode changes together with the Android app list until Done. Keep
  same-mode edits immediate and surface load or write failure. Ignore stale
  scans. Auto tile requests need a fresh verified network. A switch from a
  running tunnel keeps the previous selection until the service accepts the
  proposed replacement. Recheck the command, settings and source on commit.
- Test the picker, tile planner, switch and supersession in .NET and Java.
  Run Android compilation and leak checks, then repeat both picker directions
  in the emulator. Recheck release binaries separately.

### Android verification and update safety

- #855 at ff195368 passed all eleven checks, including Android 9 and 14
  routing tests. On the Android 16 emulator, the x86_64 CI build passed
  four app-list restarts with Chrome and Calendar. Both unsaved changes
  were discarded and both saved changes survived.
- A synthetic subscription had one offline and two switchable relays
  restricted to the HTTPS probes. The service rejected two switches with a
  missing rule set, kept North and accepted South after disabling that rule
  on the isolated device. Manual tile restore retained South. Auto tile
  changed from South to North when only North replied and refused to connect
  with all three offline. Both live relays counted the expected HTTPS probes.
- Additional finding ANDROID-AUTO-STALE. After a successful Auto scan, stop
  every relay and repeat the scan. It shows no responses. The ordinary
  Connect button can still start a tunnel and show Connected. Recheck Auto
  at connection time, repeat the failure, then restore only the other relay.
- Update safety. Inspect every stored profile before offering rollback to
  a version without certificate pins. Invalidate offers on channel changes
  and settings reloads. Check dpkg ownership before downloading, stopping
  the VPN or installing. Cover old, hidden, unreadable and unpinned profiles,
  channel changes while waiting for a result and owned installations in CI.

### Update verification and Android Auto follow-up

- #856 at 1ccb3f0b passed twelve checks, including the Windows upgrade and
  full Windows characterization jobs. Linux ran 6,049 passing tests with
  127 skips and one separate layout check. Leak checks passed on API 28
  and API 34. Check the actual Debian metadata, APT digest and live Windows
  upgrade paths again on the tagged builds.
- On ff195368, choose North from the Auto row, then leave only South up.
  Connect opened North with no new requests to either relay. Keep the last
  selected row as a preference, clear its display measurement when scanning
  and require an independent positive result on every new Auto command.
  Manual selection, automatic recovery within a command and full service
  restoration use their existing paths. Repeat the same-network relay tests.
- Desktop also retains its measurement after a new unsuccessful verification.
  Its start checks the tunnel separately. Test that the stale first candidate
  is discarded after a failed scan while preserving reuse of a successful
  measurement and retry within one click.
- Reproduced on the Android 16 emulator using the r4 x86_64 CI build as well.
  One feed fetch, four successful verification requests, then zero live relays.
  A new scan reported no response from all three, yet Connect displayed
  Connected with no additional probe. Exercise success, outage and recovery
  on the same network with a saved Auto choice and a manual pin in tests.

### Android outage evidence and desktop changes

- #857 at c2e892b0 passed all eleven checks. The Windows run had 6,221
  passes with 54 skips, Linux 6,051 passes with 127 skips before its layout
  check. The x86_64 Android 16 app checked all three offline candidates
  after the rescan, showed the failure and never started a tunnel. Restoring
  only South produced two HTTPS probes to South and a connected tunnel.
  Switching availability from South to North between scan and Connect led
  to two probes through North and the correct selection. The feed did not
  refresh in between. A manual North pin bypassed Auto. A delayed request
  cancelled during the first probe left the tunnel stopped after the timeout.
- Desktop changes should compare an immutable route, feed registration and
  hop against current settings on refresh. Preserve retry timing on rollback,
  prioritize new alternatives before rejected ones and check cancellation
  before publication. Separate browsing from explicitly confirming a source.
  Include the failed rescan case alongside the positive-reuse coverage.
- AUTO-PIN also covers importing a JSON profile while a different source
  is selected. Adding a file must keep the current connection and pin.
  Only the first profile on an empty setup can become the source by default.
  Confirming a highlighted profile must still switch to it.

### Desktop verification and consent changes

- #858 at 7a46c6fb passed all 13 checks. Windows had 6,241 passes with
  54 skips, Linux 6,070 with 128 skips and a separate layout pass. Both
  Android leak jobs and macOS helper checks passed.
- Validate the signed-in Windows account and refuse inaccessible consent.
  Bind each attempt to the active grant and each reportable row to this
  session's first-hop official response. Keep normal VPN use independent
  of consent, redirects and report delivery. Check legacy markers, cross-
  process revocation, third-party and replaced lists, both platforms and
  independent opt-ins. Correct both languages of the help and privacy text.
- The Android 16 UI showed the banner and required a second tap to turn
  reports off. The device agent's test input method did not show a soft
  keyboard. Code inspection shows both normal indicators disappear during
  typing. Provide a compact control by the VPN badge in each mode without
  taking space from the editor or moving any consent action into the header.

### Reports during input

- The Android 16 emulator on the #859 CI build displayed an update over
  the Advanced title and VPN badge. Dismissing the offer revealed both.
  Both modes share this floating layer above the reports header. The
  keyboard status changes the report location without moving the offer.
- While typing, hide only the floating container. Keep the pending update,
  progress, download and dismissal state intact. Restore the container
  when the keyboard closes. Check both distribution variants, run Android
  compilation and routing CI, and exercise the report and update controls.
  The emulator's test input method did not show a real software keyboard.

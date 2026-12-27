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

1. Build the exact accepted revision, including Android.
2. Run focused behavioral regressions, full suites and platform packaging.
3. Check version descriptions, consent instructions and release evidence.
4. Four independent reviews compared 2.53.2 with r4. Recheck the fixes.
5. Exercise the public builds and updater on WINBRAT, including two cold
   connection cycles per gate, isolated layouts and HTTPS and UDP probes.
   Check Android app routing and installation compatibility separately.
6. No mechanical split. Verify upgrade ordering, rollback and feed behavior.

## Outcome

Published v2.54.0 on 2026-12-26 after verifying v2.54.0-r5. Both use
`e1de67e7`. See [final tests](#final-source-and-tests),
[Windows checks](#windows-release-checks) and [channels](#public-channels).

The r4 baseline passed 644 focused Windows tests and the shipment
verifier on WINBRAT. Real provider benefits cannot be inferred from empty
daily aggregates. Preserve this distinction in the notes.

### Debian package order

The installed r4 outranks both a bare 2.54.0 and 2.54.0-1 in dpkg. Use one
version mapper for packaging and APT validation. Only the Debian field gets
the 2.54.0+1 transition. Check consecutive updates with real dpkg on Linux,
including r4, r5, double-digit candidates, stable and the next patch.
Resolved in #853 and #856. The updater checks package ownership before
stopping the tunnel.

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

### Cross-check of the reviewed changes

Four separate reviewers changed areas at e9ff7a1d. The privacy fixes passed
review. Six important cases require further work before tagging. These are
source traces, not reproductions on live accounts. Keep each change bounded,
try to disprove each scenario and check the failure branch as well as recovery.

- Android. Serialize the decision to stage or save a manual choice with the
  service committing its first connection. A rejected, superseded or cancelled
  command cannot replace the last connected server in storage.
- Desktop recovery. On A+B to A+C, try C instead of a revoked B. If a newly
  accepted B disappears before publication, keep recovery possible without
  persisting B, replaying a removed route or overriding a manual selection.
- Preserve a legacy custom JSON choice on import and keep a concurrent channel
  change on successful and failed connections to a free profile.
- Emergency Windows recovery. Reject incompatible or indeterminate backups
  before handing off a restore when settings need a public key pin. Keep the
  good install and snapshot intact. Verify safe recovery and no regression in
  the ordinary updater, using disposable files for fault injection.
- Correct both the Android download page and the bilingual overview. Explain
  consent, the recipient, turning it off and Android install permissions.
  Keep the download routine unchanged and check the public page after Pages
  deploys the stable tag. Use the existing release and device gates above.

### Privacy checks before the follow-up changes

- #859, 36e4f812, all 11 CI checks passed. Windows ran 6,256 tests with
  54 skips. Linux ran 6,085 with 128 skips plus the separate layout check.
  #860, e9ff7a1d, also passed all 11 jobs. Both included the Android 9 and
  Android 14 routing suites. Both resulting main trees matched the PR trees.
- On Android 16, the isolated x86_64 #859 build started with reports off.
  Enabling them exposed ninitux.com on Home and Advanced. Restarting retained
  consent. Opening the indicator and turning it off worked in both modes.
  A second restart preserved the off state. The #860 build kept the indicator
  in both modes as well. Checked the keyboard-specific transition in source
  only. The non-Play update container follows the input inset, independent of
  its child offer. The Play build excludes that container.
- On the #860 CI build, a Chrome-only profile made two HTTPS probes through
  South. After stopping every relay, a new scan and Connect both reported no
  responses. The state remained disconnected. Restoring only North led to two
  HTTPS probes through North and a connected tunnel. The client was disconnected
  and both relays stopped. These x86_64 CI installations use test signatures.
- Checked both receiver routes on the ingress. Access logging was excluded
  on both. No real reports or background checks in the current UTC day at
  the time of inspection. We did not submit synthetic reports to production.
  This is not evidence of a performance improvement from real-world hints.
- The separately tracked native Android #689 owner-cache question remains
  open. Passing the tested Android flows does not exclude immediate cross-UID
  socket reuse. No such leak was observed in the covered cases.

### Android selection and download page

- #861, 937547c7, passed all seven jobs. The Android landing page kept
  its download script byte for byte. Checked the actual labels, HTML and
  linked privacy guide. Publication of this text follows stable deployment.
- The unreserved selection path can wait behind the service commit. Recheck
  confirmed ownership under the same command monitor. If A won that race,
  reject the old tap, keep the picker open and ask the user to select again.
  On retry, use the normal two-phase replacement. If no service is live the
  choice can still supersede a pending start. Exercise the preference writes,
  restore source, command identity and both service outcomes in CI.

### Verified public profiles and channel changes

- #862, 34d7d3ab, passed eleven checks. Android 16 x86_64 on a fresh
  installation with the synthetic feed selected North after two HTTPS
  requests. Two refused switches kept North. Changing the RU bypass setting
  on this isolated device then allowed a switch to South and persisted the
  new route. This checks the refusal and acceptance branches, not a timed
  reproduction of concurrent service publication.
- New release blocker ANDROID-GEO. Enabled by default, the RU bypass needs
  two validated files. The Android path checks them without ever acquiring
  them. A fresh device may connect with that rule omitted and reject every
  live change, even to a working server. Repeated on #855 and #862. Restore
  rule availability on Android, preserve the protection for a live session
  and state clearly what happens if verification fails. Exercise a fresh
  installation without changing routing options before promotion.
- FREE-CHANNEL. Merge the latest update channel at verified profile commit.
  Serialize both writes and keep the new row during the wait for the UI.
  Test both channel directions on either side of the commit, the saved
  server, a rejected connection, and the next version list.

### Provision the Android routing lists

- #863 at 0d0407a7 passed all seven jobs, including both test platforms.
- WINBRAT at merge cf77b24b, isolated negative controls. Preflight 0% CPU,
  8 cores, 3014 MB free, 379 MB swap, 79 GB disk, no competing tasks or
  locks, interactive desktop, SDK 10.0.404, Git 2.55.0.windows.3. Eight
  deliberately disabled guards caused all ten expected assertion failures
  among 21 cases. The guards cover both Auto pickers, Android command
  ownership, both reporting consents, redirect trust, Hysteria2 rollback
  and channel changes. Checked the test report and removed the scratch copy.
- ANDROID-GEO. Reuse the two existing SagerNet downloads and the native
  file validation used on desktop. Prepare both files off the UI thread
  within one time budget on an actual connect. Skip for Super-strict or
  a disabled rule. Do not send a server, app list or subscription to the
  download host. Disclose the request and its timing.
- On network failure allow the existing first connection with a clear
  warning. Keep a live route intact if the new one cannot honor this
  setting. Reject a superseded command and distinguish geo from other
  missing rules. Check the cache and failure paths, CI and the same fresh
  Android 16 manual switch without disabling the rule.

### Import without route replacement

- All eleven jobs passed on #864, head 3fb96e11, Android 16 x86_64. Checked the APK artifact hash.
  With default routing, a fresh Chrome-only install established North after
  two HTTPS checks. Live selection of South started the tunnel and saved
  that route on two fresh installs. The first fixture accepted names only
  and rejected the browser's IP destinations. Repeated with a local TLS
  relay restricted to the same two named sites. An HTTPS document loaded
  in Chrome via North and then South. The second request added one gstatic
  connection on South and none on North. The choice survived Disconnect.
  With both relays stopped, Chrome excluded via Done could load a new URL.
  With Chrome included via Done the same test first worked through South,
  failed when both relays stopped and succeeded when South returned. Used
  distinct URLs and fresh Chrome processes for the outage checks. Stopped
  the VPN and fixtures. This tests the observed Chrome paths, not every
  app or the published ARM64 build.
- LEGACY-IMPORT. Preserve a single-file registration, its original path and
  its accepted copy when adding a second configuration. Make the old
  choice a named row without letting it shadow a later explicit choice.
  Block a colliding import before copying. Check restart, explicit switch,
  missing files and removal. Do not delete the user's original file.
- Related readers at 82167f91. The CLI dry run and doctor inspect only the
  old path. Use the engine's effective registration for both so the preview
  agrees with the connected route, even when an old copy is needed.

### Keep Auto working across feed updates

- #865, 9fe5e6f3, passed all 12 jobs including macOS privileged system
  acceptance on retry. The merged tree matched the tested head.
- On mac-worker at 9fe5e6f3 the native contract suite passed with address
  and undefined-behavior sanitizers plus all eight simulated installation
  cases. macOS 26.5.2 arm64, 10 CPUs, one-minute load 1.62, 47618 free
  and 356418 inactive 16 KiB pages, 1632 MiB swap used, 4.7 GiB free,
  no build jobs, Git 2.50.1, clang 21.0.0, SDK 26.5. Only the small
  native suite used this machine. Installed .NET SDK 8.0.125 is too old
  for the solution. The system TUN fixture requires a fresh hosted runner.
  Two hosted jobs were cancelled before starting due to ARM64 capacity.
- AUTO-NEW-EXIT and AUTO-PUBLISH. When a connected feed rotates from A+B
  to A+C, verify the new C without retrying B or applying any pending edits.
  If the engine accepted B just before it was removed, keep recovery
  possible without publishing B or overwriting an explicit user choice.
  Limit the lifetime of obsolete rejection records. Check both orderings,
  revocation, cancellation, cache identity, and privacy of the detached
  probes and the saved settings.

### Emergency Windows recovery

- #866, 8de55405, all eleven jobs passed. The merged tree matched the
  checked revision. Covered replacement of B with C, removal of the former
  winner and removal after the switch but before publication.
- EMERGENCY-PIN. Verify saved settings under the update lock before
  handoff, again after preflight and for direct rollback. If settings are
  unreadable or include any saved Hysteria2 public key pin, require a
  consistent release at least 2.53.3-r2. Check all seven managed payload
  stamps without running the backup. Verified the complete ProductVersion
  format with the published Windows ZIPs for 2.53.2, 2.53.3-r2 and 2.54.0-r4.
- Keep both application trees on refusal. Bound repair attempts, carry the
  exact compatible version through Windows elevation in the encoded
  command, and pin the native launcher's own release when managed code
  is unavailable. Preserve normal channel selection for readable unpinned
  profiles. Test mixed, unknown, legacy, compatible and broken snapshots,
  repair dispatch, loop suppression, delayed cleanup and lock release.
- A second instance can still save a profile during the wait for parent
  exit. Hold a read handle through publication for an older backup and
  check for a newly created file when none existed. Reproduce the gap
  with a controlled parent and inert child, retaining both trees on failure.

### Independent review of the recovery changes

- Four reviewers checked dfae1c98 through 9d793080. Android switching,
  initial list downloads and emergency Windows recovery had no further
  blocking findings. A source review found three more failure paths.
- IMPORT-ALIAS. Keep any existing destination intact when the active
  profile reaches it via another path. Reimporting a removed file must
  still work. Exercise a symlink, direct duplicate and deliberate selection.
- FREE-INTERMEDIATE. Defer writes while verifying a public profile and
  while restoring a previous connection. Keep a concurrent channel choice
  and previous group selection on disk if startup fails after filtering.
- AUTO-RESTORE. Recheck live feed membership when a failed replacement
  could relaunch an older server. A working next exit must remain eligible.
  Preserve the protection rules if the previous exit is no longer valid.
- Isolate each of these changes and check failure and recovery before
  building the release. Revert any failed change through review.
- #867 merged as 9a6f873d with the same tree as 9d793080 after 12 green
  checks. Both published APT endpoints serve the signed 2.53.2 baseline.
  Its DEB and Homebrew DMG references match the release hashes.
- IMPORT-ALIAS now reserves the source, linked target, recovery name and
  occupied destinations. Additions use a non-replacing move. Confirmed
  recovery copies still support replacement. The regression reopens
  settings, switches, removes, reimports and simulates a competing writer.

### Preserve settings during an unconfirmed connection

- #868 passed all 12 checks including 6,122 Linux tests and the independent
  headless test. The merged tree matches 9e39b399.
- FREE-INTERMEDIATE. Keep pruning missing groups in the candidate. Only
  publish the result through the verified selection callback. Recovery of
  an earlier tunnel also must not change the saved selection. Abort after
  filtering and compare the complete settings file with the last user save.
- The same migration on an ordinary start reads the current app path and
  previously wrote to the settings loader's cached default. Use one path,
  serialize the read and write with channel changes, and skip a migration
  when a newer selection has already replaced the original groups.

### Automatic recovery after an ordinary removal

- #869 passed all 12 checks including 6,125 Linux tests and the independent
  headless test. Its merged tree matches fa786a3e.
- AUTO-RESTORE. Store the accepted automatic route identity together with
  its journal check before health monitoring starts or resumes. Recheck
  the live feed on rollback and process restart. Do not use membership of
  the previous exit to veto the switch to a new server.
- Test removed and retained exits, a failed HTTPS check after replacing
  the process, a successful replacement and retention of block rules.
- The startup pipeline attaches the check to its own manager before
  monitoring and reuses it for cold restoration. Apply binds the check
  to the newly accepted route, retaining the prior check for rollback.
  The Windows fixture refuses an independent restart without stopping
  the current process, then simulates working and failed alternatives.

### Desktop status after recovery fails

- #875 merged as 3024d18e with the same tree as 28a8b37b. All 12 jobs
  passed, including 6,301 Windows tests (54 skipped), 6,125 Linux tests
  (131 skipped), the headless check and Android API 28 and 34 leak tests.
- Reviewed the three fixes against the earlier findings. New imports
  use a non-replacing move. Candidate settings stay private until
  verification. Recovery checks the accepted route and allows a new
  eligible exit. The extra independent review could not start because
  its provider was unavailable.
- AUTO-STATUS. The desktop can still show protection until its next poll
  after the previous and replacement tunnels have both stopped. Use the
  existing typed rejection event. Clear only the lost local connection,
  preserving the settings, service state and block rules. Reject stale
  callbacks, ignore successful rollback and test an intervening connection.
  Revert this UI change independently if it affects a newer session.

The desktop now listens for the terminal rejection and invalidates an
in-flight poll before showing a retry. The regression opens the home page,
checks the state and pending edits, and delivers a late notification across
a disconnect and reconnect or a newly accepted tunnel. Validate the
subscription to this event by removing it in the isolated negative test.

### Final source and tests

- #876 passed all eleven checks. The tree of `38625ca4` matches
  `e1de67e7ae0302d0da71f795f9c159c62cdf4f54` on main. On WINBRAT,
  disabling guards in 16 isolated groups caused the 25 expected failures,
  including the lost-tunnel notification. The original code passed 48
  focused checks. There were no open P0 or P1 entries at promotion.
- On this main commit, all nine CI checks passed. The Linux suite in
  [51997676826](https://github.com/PavelLizunov/VPNRouter/actions/runs/51997676826)
  passed 6,126 cases with 131 skips, plus a separate layout check. Reviewed
  the seven isolated screenshots. On WINBRAT a clean Release build had
  505 warnings and zero errors. The unfiltered suite passed 6,303 cases
  with 54 skips. Six isolated UI cases passed, generating 38 frames.
- WINBRAT preflights used eight cores, SDK 10.0.404, Git 2.55.0.windows.3,
  an interactive desktop owned by the test account and no other jobs or
  locks. Before the final build, suite and isolated UI checks, respectively,
  CPU was 0, 1 and 1 percent, free memory 3346, 3326 and 3714 MB, swap
  used 685, 695 and 730 MB and free disk 75 GB.
- On the ARM64 Mac mini the native helper passed with address and undefined
  behavior sanitizers and all eight installation cases passed. Preflight
  on macOS 26.5.2 showed ten CPUs, load 1.44, 3993 free and 330219 inactive
  16 KiB pages, 1632 MiB swap used, 22 GiB free disk, no build jobs,
  clang 21.0.0, Apple SDK 26.5 and Git 2.50.1. The installed .NET 8.0.125
  SDK cannot build this app. Both macOS app builds ran on GitHub instead.

### Published builds

Both tags resolve to the full main commit above. Both have 18 files with
unchanged identities from draft to public release, nine matching SHA-256
files and working public downloads. Compared each upload with its exact
workflow artifact and verified each tag's description and channel.

| GitHub Actions run | v2.54.0-r5 | v2.54.0 |
| --- | --- | --- |
| Tests | [51999820080 attempt 2](https://github.com/PavelLizunov/VPNRouter/actions/runs/51999820080) | [52009429639 attempt 2](https://github.com/PavelLizunov/VPNRouter/actions/runs/52009429639) |
| Windows packages and update | [51999830255](https://github.com/PavelLizunov/VPNRouter/actions/runs/51999830255) | [52009439094](https://github.com/PavelLizunov/VPNRouter/actions/runs/52009439094) |
| Android app routing | [51999824966](https://github.com/PavelLizunov/VPNRouter/actions/runs/51999824966) | [52009434559](https://github.com/PavelLizunov/VPNRouter/actions/runs/52009434559) |
| macOS | [51999806053 attempt 2](https://github.com/PavelLizunov/VPNRouter/actions/runs/51999806053) | [52009416278](https://github.com/PavelLizunov/VPNRouter/actions/runs/52009416278) |
| Linux | [51999810547](https://github.com/PavelLizunov/VPNRouter/actions/runs/51999810547) | [52009421321](https://github.com/PavelLizunov/VPNRouter/actions/runs/52009421321) |
| Android | [51999815492](https://github.com/PavelLizunov/VPNRouter/actions/runs/51999815492) | [52009425395](https://github.com/PavelLizunov/VPNRouter/actions/runs/52009425395) |
| Draft integrity | [52005161447](https://github.com/PavelLizunov/VPNRouter/actions/runs/52005161447) | [52013123172](https://github.com/PavelLizunov/VPNRouter/actions/runs/52013123172) |
| APT and Pages | [52005372359](https://github.com/PavelLizunov/VPNRouter/actions/runs/52005372359) | [52013288862](https://github.com/PavelLizunov/VPNRouter/actions/runs/52013288862) |
| Public integrity | [52005372330](https://github.com/PavelLizunov/VPNRouter/actions/runs/52005372330) | [52013288838](https://github.com/PavelLizunov/VPNRouter/actions/runs/52013288838) |

The r5 Windows job initially failed four backup cases that depend on shared
settings. On the same commit all 24 backup cases and 17 relaunch cases
passed in isolation on WINBRAT. The first stable Windows run stopped
four synthetic relaunch cases at the same Hysteria2 guard before their
expected paths. Isolation of both fixtures is tracked in #870. On both
tags the second attempt passed all 41 relevant cases in the Windows job
(6,302 passes, 54 skips). The checks and product code were unchanged.
The first macOS attempt lacked ARM64 capacity. The retry built r5.
Both release preparations resumed after the empty GitHub drafts became
visible. No tag or release file was replaced.

- Both Windows archives contain all seven matching product versions and
  the same three verified True Split driver files, checksums and license.
  The installer has no Authenticode signature.
- The signed Android ARM64 packages have version codes 205400005 and
  205400099. Checked the production certificate, native library and
  manifest. Android 9 and 14 passed both app routing modes on both tags.
  The relays saw HTTP and DNS for the included app and neither for the
  excluded app.
- On an isolated Android 16 x86_64 emulator using the final commit, Auto
  selected North and a manual switch reached South. Chrome loaded a page
  through each. With both endpoints stopped the page failed inside the VPN,
  then loaded with Chrome excluded. A fresh Auto attempt refused the
  unreachable saved choice and later used South when it alone returned.
  Stopped both relays, disconnected and removed the temporary device.
  This used the CI emulator APK. A physical ARM64 installation, immediate
  cross-UID port reuse and a long memory soak remain unverified.
- All three Linux formats contained identical app and core payloads within
  each release. Checked launchers, helper and permissions. Debian versions
  were `2.54.0+1~r5` and `2.54.0+1`. Checked the macOS version metadata
  and verified both DMG hashes and disk images on the Mac mini. No Linux
  or macOS desktop installation was performed.

Strict verification passed 11 checks before and 13 after publication on
both tags. No checks were excused. The two DMG checks had load 1.53 and
1.41, free plus inactive memory above 5 GiB, 1632 MiB swap used, 22 and
24 GiB free disk respectively, with no conflicting job.

### Windows release checks

The fixed WINBRAT identity passed. Each post-ship verifier checked the
exact published revision, UI screenshots, public files and both True Split
archives. The VM used a read-only public GitHub adapter because it had no
authenticated GitHub CLI. Each real update completed the helper copy,
launched the exact target and consumed the receipt. Both verified baseline
downloads were removed. The event counts cover each run including cycles.

| Run | Cold cycles | Events, no errors | Local evidence under `artifacts/brat-stability/` |
| --- | ---: | ---: | --- |
| 2.54.0-r5 post-ship | 2 | 154 | `20261226-204154-ColdCycles.jsonl` |
| 2.53.2 to 2.54.0-r5 | 2 | 165 | `20261226-204539-ColdCycles.jsonl` |
| 2.54.0 post-ship | 2 | 155 | `20261226-214844-ColdCycles.jsonl` |
| 2.54.0-r5 to 2.54.0 | 2 | 165 | `20261226-215210-ColdCycles.jsonl` |

Each cycle held a working tunnel, proved HTTPS and UDP at 20, 64, 512,
1200 and 1392 bytes through the proxy and disconnected. No unexpected
error, restart or fatal event occurred. Each package also passed one
Auto connection from Home with the same probes after 12 alternating
dialog opens and closes. The deployed process survived. The separate
dialog runs each recorded 80 clean events. Both examples
opened and both opt-ins stayed off.

Checked the profile tabs and subscription, changed and restored the
update channel, viewed version history, opened both dialogs from
Settings and returned to Home. The first UI Automation selection only
changed the radio state. Using Toggle opened Advanced. Both strategy
cache buttons and IPSet were accessible. No strategy or cache was changed.

Preflight measurements on the same eight-core VM with the pinned SDK,
no competing jobs, no locks and the verified desktop identity follow.
For repeat navigation attempts the same checks ran again. The table
shows the first attempt for each package.

| Operation | CPU % | Free RAM MB | Swap used MB | Free disk GB |
| --- | ---: | ---: | ---: | ---: |
| verify-r5 | 0 | 3616 | 704 | 75 |
| upgrade-r5 | 0 | 3372 | 704 | 74 |
| dialogs-r5 | 1 | 3343 | 703 | 74 |
| navigation-r5 | 1 | 3415 | 722 | 74 |
| verify-stable | 1 | 3562 | 759 | 74 |
| upgrade-stable | 0 | 3331 | 725 | 73 |
| dialogs-stable | 0 | 3328 | 725 | 73 |
| navigation-stable | 0 | 3379 | 724 | 73 |

Both runs ended with one UI process, no active core and no TUN device.
Recorded the sanitized counts and evidence filenames before removing
the isolated working directory and releasing WINBRAT.

### Public channels

- [r5](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.54.0-r5)
  became available at 20:37:56 UTC on 2026-12-26. APT and Homebrew stayed
  at 2.53.2 until stable publication.
- [2.54.0](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.54.0)
  became Latest at 21:45:56 UTC on 2026-12-26. Public release APIs selected
  stable. The Android page, Linux installers and Windows install and
  uninstall scripts matched the tag. Checked both APT endpoints, the
  pinned key, signed indexes and the served DEB against the release.
- Homebrew [notification](https://github.com/PavelLizunov/VPNRouter/actions/runs/52013288748)
  and [cask update](https://github.com/PavelLizunov/homebrew-vpnrouter/actions/runs/52013312299)
  passed. Cask revision `24f61524` matched the final DMG URL and SHA-256.
  No mirror synchronization or tag retirement was requested or attempted.

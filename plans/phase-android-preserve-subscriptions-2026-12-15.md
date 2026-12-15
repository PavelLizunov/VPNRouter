# Android subscription loss on reopening the app

- Branch `dsh/android-preserve-subscriptions-20261215`
- Base `48a664fbc5cb3ad4d62e657309045dab4ce4f3e5`
- Reported version `v2.51.3` (`5ebc42e7`), Standard Android
- Risk is high for saved profiles and per-app routing. Scope is Android and the Android installation notes.
- Revert the implementation commit to roll back. Reverting cannot restore data already removed.

## Why

After a stalled connection and attempts to reconnect, two saved subscriptions
disappeared together twice. The user saw the empty subscription tab and an
apparent settings reset. The diagnostic archive contains an engine restart
and no contemporary managed crash report. Its server count covers standalone
rows only. It cannot establish which path ran on the phone.

Both the released code and the base count every MainActivity creation but
mark a launch stable from a one-shot Avalonia view attachment. Recreating
the activity in a surviving process can accumulate false strikes. At five
unacknowledged launches, the next startup can delete all feeds, the legacy
URL and app routing preferences via ResetUserSettings without a backup.

## Scope and approach

Pair launch accounting with the Android lifecycle. Make automatic recovery
non-destructive at every threshold, including counters left by older builds.
Keep intentional user actions and desktop recovery separate. Verify the
Android activity, app initialization, storage reset boundaries and the
subscription connection path. Check whether the existing diagnostic summary
can distinguish saved feeds from standalone servers without disclosing data.

## Scenarios and gates

1. Build the Release solution and Android APK at the exact implementation revision.
2. Run focused regressions and the applicable full suite. Exercise repeated
   successful returns, interrupted launches at and beyond the reset threshold,
   two subscriptions, legacy data, per-app selection and deliberate edits.
3. Record the confirmed cause, limits of the device evidence and verification here.
4. Review the diff for lifecycle races, lost settings, secret handling and test
   coverage. The owner's Astra policy requires self-review only.
5. Exercise the Android scenario with synthetic data, including an in-place
   upgrade from the affected version. Keep the Windows UI unchanged.
6. Check all launch and reset callers and preserve existing desktop behavior.
   Mechanical split characterization is inapplicable.

## Target and field evidence

The owner subsequently requested 2.53.0. Include the manual update check,
repeated Connect, confirmation of saved app choices and an upgrade retaining
data. Check the signing, Play Protect and stable release gates separately.
Do not present an emulator-only build as an installable production update.

On an isolated Android 16 x86_64 AVD with the 2.51.4-r4 lab build
(`57d6cd36`), two synthetic feeds and the selected second server were
visible. Back finished the Activity while the process survived. After three
unacknowledged reopens the next open cleared caches. After five the next
open ran the settings reset. Home still showed two servers. Connect failed
twice with the profile and app-selection error. A cold restart showed the
empty Home and "No subscriptions yet" in Subscribe. This reproduces the
reported symptoms without tapping Connect until after the data loss.
The local UI host had 32 CPUs, load 2.36/2.66/2.53, 40490 MiB available,
3227 MiB swap used, 125 GiB free, no competing job and adb 37.0.3.

WINBRAT preflight had 8 CPUs at 2%, 2829 MiB available, 637 MiB pagefile
used, 137.91 GiB free and no conflicting job. Its private Android workload
is on SDK 10.0.301. The separate 10.0.404 installation lacks Android packs.
Use hosted CI with the pinned SDK and exact source SHA for build/test,
including a separate, short-lived x86_64 upgrade pair signed only for QA.

## Subscription and retry checks

Exercise Add, refresh one and all, a slow first connection, repeated taps,
cancel and retry, cold restart, unavailable source and partial failure. Use
the existing command and cache validity checks. An explicit removal, import
or rejected transport must still supersede older work. Only clear a new
entry field after persistence succeeds. Preserve selections and previously
usable rows on a network failure. Count the built-in manual list separately.
Check the existing recovery options before giving backup advice. Document
the one-time manual update for the old client without changing asset names.

Use the existing URL editor for manual retrieval while links are still
present. The disconnected whole-profile import UI would allow an empty file
to replace saved registrations even if its backup failed. Do not make that
a recovery path. Add accessible action labels. Verify the manual reset
copy and scope, active command ownership, first-entry retries and language
changes. Preserve only an ID pointing at the initial retry in the private
preferences. A user-disabled subscription must never become a retry by
inference. Do not include the retry ID or any addresses in diagnostics.

System Back left the app from the menu and Advanced on API 36. Check
[AvaloniaActivity](https://github.com/AvaloniaUI/Avalonia/blob/12.0.3/src/Android/Avalonia.Android/AvaloniaActivity.cs)
and its AndroidX callback. Handle its existing BackRequested event for
both legacy and current Android, respecting already-handled requests.
Verify closing layers in order and leaving the app from Home only.

On 7b28a66a a first HTTP 503 in Advanced followed by a healthy source
produced "No server configured" with no retry on Connect. Preserve a
first explicitly enabled feed as the selected source in an empty profile.
Keep previous server choices on later additions. Cover changes to the input
while waiting, including when a new explicit choice hides the old field.
A withdrawn selection must follow the superseded-response path even when
the command is still current. A rejection must still revoke outdated rows.

On the Android 16 lab, a slow page refresh completed after leaving
Advanced and the list showed the new server while Home remained stale.
Refresh Home after a single or bulk operation finishes. Keep the name
and address in an open editor while the same registration is redrawn.
Do not carry those values into a different registration or an import.

## Distribution evidence

The 2.51.3 UI reported latest despite 2.52.0 being stable. Compare its
APK predicate with #764. Its old predicate cannot be changed remotely.
The 2.51.4-r4 lab build at `57d6cd36` uses the same SideloadSource as
the proposed fix. In the same AVD it automatically offered the current
stable 2.52.0 (50.2 MB). After download it refused the release signer
because the lab install used a different key. No installation was started.
The host had 32 CPUs, load 1.24/1.70/2.47, 34480 MiB RAM available,
3269 MiB swap used, 123 GiB free, no other build and adb 37.0.3.

Verified released ARM64 artifacts against both the release digest and the
published checksum file. The four packages use the same package name, signer
and permissions. Signature certificate SHA-256 is
`6e50af0f51ff021db30883eca9fd5d4e66c18d7d64fab3b1b346942bf045a221`.

| Version | APK SHA-256 | Code | libbox SHA-256 prefix |
|---|---|---:|---|
| 2.51.3-r2 | `e4c0ce69443719de168f95cc532b1ac919dcaa5b22af63182a4623359533cc6b` | 2051003 | c1a656c4 |
| 2.51.3 | `9e646d8b03e8921074edd7a225c638bc014d0d3fa12f5ab35c6634b88d1a81ea` | 2051003 | c1a656c4 |
| 2.52.0 | `da85c879a4db9cd485cf8552044059c5db19660ad54036ba415722eac6e12526` | 205200099 | 2a3adae9 |
| 2.52.1-r2 | `f35d4fbf458e03f97e65f56831b9169ec32fa1c90cd980a3858a0858006bb35c` | 205200102 | 2a3adae9 |

The first pair shares source and DEX. Android 16 Google APIs accepted
2.51.3-r2 to 2.51.3 and, in a separate install, 2.51.3 to 2.52.0 to
2.52.1-r2, retaining first-install time. The host had 32 CPUs, load
1.78/1.97/2.19, 35476 MiB available, 3274 MiB swap used, 124 GiB free,
no conflicting job and adb 37.0.3. This installation check used the
official packages. It does not exercise the ARM runtime or Play Protect.
The image has the license checker only. The Android 16 Play Protect
finding stays open. A connected Android 17 ARM64 Pixel was unavailable.

## Outcome

The isolated [first unfiltered run](https://github.com/PavelLizunov/VPNRouter/actions/runs/49428223151)
on Windows had 401/401 targeted checks, then 6130 passed, 51 skipped and
two failed visual comparisons for Tools and DPI bypass. All 118 page
captures, nine headless GUI tests and 345 Android tests passed. The worker
had 4 CPUs at 2%, 13898220 KiB free RAM, 0 MiB pagefile usage, 225088 MiB
free disk, no other build and SDK 10.0.405. Reproduce the visual differences
on the unmodified base and compare the isolated renders before deciding
whether an intentional layout change needs its reference image updated.
Desktop behavior and the 2% threshold remain unchanged.

Isolated comparisons on [main](https://github.com/PavelLizunov/VPNRouter/actions/runs/49430773381)
and [the Android fix](https://github.com/PavelLizunov/VPNRouter/actions/runs/49430778491)
produced byte-identical PNGs on all three screens, including the two
failures. Both runners had 4 CPUs, no competing jobs, no pagefile usage
and SDK 10.0.405. The first had 7% CPU, 14052868 KiB RAM and 150480 MiB
disk free. The second had 5% CPU, 13985552 KiB RAM and 150481 MiB disk
free. Inspected both comparisons. The reference images predate the new
Zapret 2 tab, the Classic label and revised buttons introduced by
`0c72a31a` and [`bcf6dace`](phase-windows-zapret2-ux-2026-12-09.md).
Take only the two changed references from main's isolated run.
The [isolated rerun](https://github.com/PavelLizunov/VPNRouter/actions/runs/49431568215)
at `d4f79673` passed 3/3 comparisons unchanged. The worker had 4 CPUs
at 1%, 13588796 KiB RAM available, zero pagefile usage, 225088 MiB free,
no competing job and SDK 10.0.405. All eight PR checks passed.

The first UI startup per process is paired with the first successful resume.
Warm activity recreation no longer changes the counter. The Android mapping
can clear named caches or suggest local diagnostics. The automatic preference
wipe and the generic registration deletion in the selection reset are gone.
Diagnostics read profile counts without quarantine writes and distinguish
unreadable data. The desktop launch policy is unchanged.

Self-review checked callback order, stale command invalidation, legacy
registration preservation and diagnostic privacy. Added lifecycle wiring
checks, counter and profile summary tests and strengthened the explicit
selection reset test. Static checks passed. The exact sequence on the
reporting phone cannot be determined from a post-recovery archive.

## Device pass on 7b28a66a

The x86_64 emulator pair came from the same isolated hosted run. Builds
used SDK 10.0.405, 4 CPUs, 14 GiB available RAM and zero swap usage with
no other build process. The older checkout had load 0.93/0.36/0.16 and
87616 MiB free disk. The newer checkout had 3.96/1.98/0.79 and 85879 MiB
free disk. Verified exact source SHAs, SHA-256 hashes, v2/v3 signatures and
the common disposable signer. The UI host had 32 CPUs, load 1.26/1.26/1.64,
36146 MiB available, 3272 MiB swap in use, 123 GiB free and adb 37.0.3.
No competing builds. No test receiver or production key.

- Also reproduced the reset on 2.51.3 itself. Six warm reopens cleared
  app routing. Home retained the two-server label until Connect reported
  no server. A cold launch confirmed an empty subscription list.
- Repeated on a clean install with two distinct synthetic subscriptions,
  the second server selected and a single test application included.
  After five warm reopens, updated in place to the 2.53.0 test build.
  First-install time was unchanged. The exported summary showed five
  unfinished starts, ClearCaches, two subscriptions, two cached servers
  and zero standalone servers. No feed names or addresses in the summary.
- Ten more warm reopens, cold restart and inspecting both tabs retained
  both sources, the second server and the single selected app. Denied
  consent once. Cancelled a slow subscription check after granting consent.
  No late connection. Retried, observed the tunnel device, include mode,
  two outbound web probes on the selected relay, three warm reopens while
  connected, Stop and reconnect. With HTTP 503 on the selected subscription
  at cold start, Connect used the cache and the tunnel came up.
- Also reproduced misleading refresh results with one and two failing
  sources. An unavailable first source was reported as empty. After
  restart it hid the input and offered to connect without an endpoint.
  Three taps while fetching a new source made three serial requests.

## Retry and navigation changes

Registration edits now use the current preferences under the existing
command monitor. A failed commit keeps the input. The first explicit draft
stores an ID only. A failed initial Advanced fetch keeps a selected feed.
Repeating Connect on an unchanged URL shares the pending action. A withdrawn
request cannot select the old feed, including when the editor becomes hidden.
Rejection handling continues to invalidate revoked routes.

Single and bulk refresh report empty and partial results, redraw Home and
protect open edits. The manual reset label describes its limited scope.
Back uses the existing Avalonia event. The Android installation page and
both guides describe the one-time stable upgrade from 2.51.3.

Static checks include whitespace, registration writers, app and launch
callback ownership, localization and the landing page asset predicate.
Use fresh CI and an exact-revision emulator pair to verify this block.
For the Advanced/503 case above, the local host had 32 CPUs, load
1.10/1.13/1.74, 34948 MiB available, 3261 MiB swap used, 123 GiB free,
no competing build, adb 37.0.3 and the isolated Android 16 AVD.

## Device pass on dad9d1c0

The [hosted run](https://github.com/PavelLizunov/VPNRouter/actions/runs/49436484634)
used 4 CPUs and SDK 10.0.405 with no competing jobs. Android build workers
had 14 GiB available and no swap. Loads were 1.15/0.48/0.23 and 3.87/2.33/1.00
with 83259 and 82614 MiB free disk respectively. The Windows worker had
0% CPU use, 13904772 KiB free RAM, no pagefile usage and 225088 MiB free
disk. Passed 423 targeted tests. Unfiltered suite had 6154 passed, 51
skipped and zero failed, including 367 Android tests, 118 page captures,
nine headless GUI tests and three visual comparisons. All eight PR checks
passed, including ARM64 APK and Play AAB in run 49436471678.

Installed the standalone Telegram 13.4.6 APK from the official site.
Verified its signer against the official app links declarations. No account
or messages. On Android 16, upgraded from the paired 2.51.3 with two test
feeds, the second selected, only Telegram included and five unacknowledged
starts. The isolated UI host had 32 CPUs, adb 37.0.3, 123 GiB free disk
and no build job. Load, available RAM and used swap in MiB were
1.06/1.42/1.71, 35001, 3227 for Telegram and 1.44/1.46/1.66, 34253, 3227
for the upgrade. For additional destructive-action and first-entry cases
the numbers were 1.93/3.63/3.39, 34890, 3223.

- First-install time, both registrations, caches, second server and Telegram
  survived the update, ten warm reopens and a cold launch. Observed the
  expected five starts with cache cleanup, then zero with no recovery.
- Editing a name during a slow request retained the draft. Back closed
  the editor, delete prompt, Advanced and translated menu independently.
  With one HTTP 503, then 503 and empty, then healthy responses, refresh
  reported 1/2, 0/2 and success. Both cached servers stayed available.
- Denied consent, retried, cancelled a slow check and saw no late start.
  On success Android routed only Telegram and its sandbox, excluding Chrome.
  Observed four bidirectional TCP connections to Telegram networks via the
  selected test relay and three warm returns without disconnection. A cold
  start with HTTP 503 used the cache and Telegram traffic flowed again.
  Checked the ZIP locally for test URLs, identifiers and labels. None found.
- A deliberate selection reset retained both registrations, caches and
  Telegram after restart, but showed a subscription server as manual.
  With both registrations switched off, Home looked empty. Two quick
  presses could also accept deletion or reset, undo Stop or cancel Connect.

## Repeated actions, saved sources and diagnostics

Check a single tap, a burst, a pause followed by explicit cancellation or
confirmation, Back, language changes and different buttons. Use Android's
double-tap interval for touch actions only. Leave service commands, consent,
the notification and tile independent. Exercise the saved-but-disabled
state, an explicit retry after an unavailable first source, late replies,
and reset with legacy, disabled, rejected and current sources. Do not
silently enable a feed or recover an obsolete server choice. Distinguish
the installed build from the update preference and expose aggregate app
selection only. Check invalid data and privacy with focused tests, CI and
a fresh in-place emulator upgrade before handoff.

In dad9d1c0 a first HTTP 503 through Quick Add in Russian kept the field
and restored the link on cold launch. Three rapid taps triggered one fetch.
Refusing the Android dialog left the selection available. In Advanced the
first HTTP 503 survived a restart. Retrying made one successful request and
connected. Replacing input during a slow initial download kept the edit and
prevented consent, selection and automatic activation. Explicit removal while
another request ran survived its late response. A new choice from Advanced
replaced the old draft and refreshed Home after leaving the page.

Keep confirmation expiry visible, disarm on language change, retain the
edit draft, update QR labels and avoid duplicate instructions on controls
that cannot cancel a check. Check these alongside the repeated actions.

## Repeated action changes

The connect, cancel and disconnect controls share one sliding double-tap
window on the UI thread. Delete and reset have independent windows.
Delete confirms the same registration, original address and import revision.
Its prompt expires visibly and switching language disarms both prompts.
Home links to the saved list even when all subscriptions are off. Reset
clears pinned state and keeps subscription mode for the default usable
feed. Empty, explicitly enabled feeds can retry without inheriting a pin.
Diagnostics distinguish build, channel, saved app filter and counts.

Self-review checked tap call sites, UI-only timing, picker binding after
reset, read-only diagnostics, both languages and the Android wiring tests.
Check the changes on the next exact-SHA Windows and Android builds, then
repeat the gesture and upgrade scenarios with the new artifacts.

## Device pass on 6fb20b63 and candidate scope

The owner authorized merging after verification and publishing 2.53.0-r1,
then delegated the remaining decisions. Keep the existing Play Protect P1
open, defer only that item for this candidate, warn in the notes and do
not ask anyone to disable device protection. No stable waiver.

All eight checks and the [exact-revision lab](https://github.com/PavelLizunov/VPNRouter/actions/runs/49441769382)
passed. Windows had four CPUs at 10%, 13831788 KiB available RAM, zero MiB
pagefile usage and 150480 MiB free. Passed 439 targeted and 6170 unfiltered
tests, with 51 skips. Passed 383 Android tests, nine headless GUI tests,
118 pages and three visual comparisons. The Android build hosts had four
CPUs, 14 GiB available RAM, zero swap use, loads 1.17/0.45/0.16 and
3.71/1.97/0.78 and 83259 and 82614 MiB free disk. All used SDK 10.0.405
and had no competing build. The Android lab had 32 CPUs, load
2.66/3.98/3.86, 34012 MiB available, 3353 MiB swap in use, 122 GiB free,
adb 37.0.3 and no build.

- Verified paired APK hashes and signatures. Upgraded 2.51.3 at the five
  strike boundary, retained both subscriptions, the second server and
  Telegram. Ten more reopens, cold restart, deny/retry, cancel, wait for
  late response and three warm returns while connected passed.
- Three presses on Connect during an eight-second wait made one request.
  With HTTP 503 at cold start the cache still worked. Each time, Telegram
  exchanged data over four TCP connections via the selected relay. Android
  excluded Chrome. Double Stop at 115 ms stayed off, including after a wait.
- Refresh results were 0/2, 1/2 and 2/2. Both cached rows stayed available.
  The inactive Home action reopened two unchecked subscriptions after cold
  launch. Export showed 0 of 2 enabled, two cached rows, one selected app,
  include mode and stable channel without the synthetic addresses, labels
  or app names. Both registrations could be enabled again.
- A double tap on the subscription trash icon did not confirm deletion and
  the prompt expired. Double reset in the menu still performed a reset at
  two requested intervals. The reset retained both feeds and correctly
  returned to subscription mode, but relying on timing for consent is
  insufficient. Replace both confirmation prompts with a separate Android
  dialog, safe cancellation and checks on the current Activity and selection.
  Test Back, explicit consent, quick repeats and translated labels. For the
  authorized candidate use the full prerelease version in the next QA pair.

The native dialog now owns cancellation, dismissal and the positive action.
The positive action starts disabled for Android's double-tap interval. If
the activity or imported profile changes, the old dialog cannot authorize
a write. Deletion checks the registration ID and original URL against the
current list. Static checks passed for the wiring and removal of both
same-position confirmations. Repeat with the 2.53.0-r1 lab APK.

## Candidate verification on 356dac60

All eight PR checks passed. The [clean builds and regression run](https://github.com/PavelLizunov/VPNRouter/actions/runs/49444368102)
used .NET 10.0.405 and no competing build. Windows reported four CPUs at 1%,
13635204 KiB free RAM, zero MiB pagefile used and 150480 MiB free disk.
The paired Android builds used four CPUs, 14 GiB available RAM, no swap
used, 83259 and 82614 MiB free disk, loads 1.85/0.60/0.21 and 4.07/1.91/0.74.
The lab host had 32 CPUs, load 1.71/2.05/3.34, 33529 MiB available RAM,
3351 MiB swap in use, 120 GiB free, adb 37.0.3 and no competing build.
Verified the artifact digests, both internal APK digests, matching
temporary signer and the exact revisions. The targeted run passed 439
tests. The full run passed 6170 with 51 skips, including 383 Android tests,
118 pages, three visual comparisons and nine headless GUI tests.

On the Android 16 emulator with paired x86_64 Release builds:

- Updated 2.51.3 to 2.53.0-r1 (205300001) at five unfinished launches.
  Install time stayed unchanged. Diagnostics recorded cache-only recovery.
  Ten warm reopens and a cold launch retained both sources, the second
  selection and the Telegram-only rule. Next launch recorded zero strikes.
- Denied VPN permission, retried and cancelled a slow request. The late
  reply left the tunnel down. Three presses 100 ms apart then produced one
  request. The VPN stayed up across three Back and reopen cycles. Telegram
  exchanged traffic on four TCP connections through the selected relay.
  The system included only Telegram and its sandbox, excluding Chrome.
- Confirmed the same routing and traffic with HTTP 503 and cached rows.
  Two presses on Disconnect 115 ms apart left the VPN off. A first failed
  addition in Advanced could retry after restart. The later fetch succeeded.
  During an outage a server probe failed without losing the link. A new
  attempt connected using the saved server.
- Verified refresh results for zero, one and two working feeds. Reopened
  both disabled registrations from Home after a cold launch without
  enabling them. Enabling the second then the first retained the second
  selection. The diagnostic archives passed the redaction checks. They
  distinguish the prerelease build from the saved stable update channel.
- Two reset taps at both 70 and 115 ms left the confirmation open. Back
  and Cancel kept the second selection. Checked both languages. Confirming
  in Russian kept both links and the Telegram filter. After restarting,
  Connect made one request to the default feed and applied the filter.
- Rapid presses on Remove opened a separate prompt. Back and Cancel left
  both registrations intact. Only explicitly confirming Delete removed one
  feed. After restarting, the other feed and app filter remained.

Self-review covered launch recovery, current selection checks, stale
dialog ownership, edit and refresh ordering and diagnostic disclosure.
The phone's original failure remains an inference from a reproduced
scenario. The incident archive was exported after the links were re-added.
A lab APK cannot establish a Play Protect verdict for the signed release.
Keep the existing distribution defect open. The full profile import stays
out of scope. No change to the desktop product or release inventory.

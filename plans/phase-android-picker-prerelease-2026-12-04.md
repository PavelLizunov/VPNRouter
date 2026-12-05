# Android picker and 2.51.4-r1 candidate

## Intent and scope

The owner reports that the published Android app makes server selection
difficult and displays unnamed rows from a subscription. Verify the actual
import-to-picker path before treating that report as fixed. Prepare the next
rolling candidate with the changes in PR #769. Do not change the stable channel,
reuse an existing tag, or include unrelated post-quantum planning.

## Initial evidence

- GitHub Latest is `v2.51.3`, published 2026-11-30. No `v2.51.4*` tag was found.
  `v2.51.4-r1` is the proposed candidate; its Android version code is `2051004`.
- PR #769 is draft, with 10 green checks on `b7d343b1`. It is not accepted
  `main` (`7339b7c`). The existing APK on the Omarchy Android 16 AVD is the
  test-signed x86_64 lab build of that head, not a phone update.
- The PR adds a searchable Home picker with exact row selection. Its
  preference tests cover selection across reopen, not the reported feed's
  rendered names. The public package must not be advertised as a confirmed
  fix for that feed without reproduction.

## Verification and release gates

1. Import a sanitized fixture in the reported format. Use two named rows with
   different endpoints, including a name with a country flag and non-Latin
   text. Check both names on Home, search, select the second row, then reopen
   and confirm its identity. Repeat after refresh. Do not use private feed URLs
   or credentials in evidence. If the symptom survives, fix the first layer
   that loses the name and repeat the same steps.
2. Reconcile the earlier ledger entries against exact-head evidence. Do not
   close entries only because CI is green. The rolling-candidate skill requires
   the release ledger gate, full exact-commit verification and independent review.
3. Obtain separate explicit merge authority, prepare the version change, run
   the standard hook and verify exact-commit CI, then prepare the tag only from
   accepted `main`. Require all canonical assets and the signed Android APK.
4. Verify the staged inventory before publishing as a prerelease, then run
   the canonical post-ship gate. Signed ARM64 update verification remains
   separate from the x86_64 emulator smoke test.

## Android lab outcome

On Android 16 in `VPNRouter_Lab_API36_x86_64`, the native x86_64 lab APK
from exact source `b7d343b1b6fc` imported a two-row fixture in vpnctl's
app-config response format: a JSON object containing Base64-encoded VLESS
share links. The device also accepted the raw Base64 form. Both Home picker
rows showed the supplied names and their distinct documentation addresses.
The picker displayed the Finnish flag beside the second row. Searching for
the Cyrillic name returned the intended row, and selecting it marked
`198.51.100.50:443` as selected after relaunch. The second response reversed
the row order and renamed that row. After refreshing only the test feed and
relaunching again, Home showed the new name at the same selected address.
No picker code change was needed for this reproduction. The signed ARM64
upgrade from stable with retained settings remains open.

## Auto-select follow-up

The existing Android lab build failed to verify a server in the existing
subscription. A separate one-row VLESS fixture passed both HTTPS checks
through its relay and displayed a winner and measured latency. The failure
screen did not distinguish an exhausted list from a run that hit its shared
20-second budget. Keep the verified-only selection contract and report an
incomplete run separately. Match approved mockup 3 after a successful probe:
keep one action row, align the lightning icon to the server emblem column,
use the subtler selected fill, and omit the repeated header label above it.
Verify the pending, incomplete, exhausted and successful states on an exact
lab build. The existing subscriptions and saved server should survive a check
that produces no verified result.

## Discoverability with the server list collapsed

The owner could see the saved server and Show servers on Home, with no visible
Auto-select action until the list opened. Put the existing Auto-select row
between the source disclosure and the manual picker. A tap should start the
same verified selection from either list state and show its result in place.
Keep the row a separate target from Show servers. Check it on a narrow Android
screen, including an eligible feed, a filtered manual search and an empty pool.

## Android Auto-select coverage

The owner reproduced the timeout from Home. The lab log showed 3 of 21
eligible candidates checked on the subscription before the shared 20-second
cutoff. Repeating the action scanned the same prefix. Scan the eligible rows
once per tap, with the existing per-candidate deadline and one verification
session at a time. Show progress and let the same row cancel the scan. Keep
exact-row persistence and the existing network, source and VPN-state guards.
Verify a healthy fifth candidate after four timed-out probes, cancellation,
and the original subscription on the native x86_64 lab build.

## Release verification at 310a9bb

On the native x86_64 lab APK from `310a9bbf7a6b`, Home showed the Auto-select
action while the manual list was collapsed. The previous shared deadline had
stopped after 3 of 21 rows on the existing subscription. A controlled five-row
feed reproduced that cutoff. The new scan timed out on the first four rows,
verified the fifth in about 22 seconds, and preserved the previous choice when
cancelled. The existing subscription also returned a verified WebSocket row
with a reported latency of 1687 ms. The exact-head WINBRAT Release hook and 114
focused Android tests passed. With 21 slow rows a complete scan can take about
126 seconds before overhead. The lab receipt covers the late winner and
cancellation. The layout source assertion alone does not cover eligibility,
progress, or cancellation.

[PR #769](https://github.com/PavelLizunov/VPNRouter/pull/769) reached 11 green
checks and zero unresolved review threads. [CI run
47404335066](https://github.com/PavelLizunov/VPNRouter/actions/runs/47404335066)
records a Release build and a Linux TRX with 5,260 passed and zero failed.
The same run's `headless-contract` passed `SubscriptionRefreshChecks`, including
renamed mirrors, alternate generations, independent scalars and exact manual
selection. Windows characterization passed
`Apply_ChangingToDnsTunnelRetainsCurrentProcessUntilColdReconnect` and all four
`GuardedSpawnOrdersHotAndColdLaunchAgainstRevocation` cases skipped on Linux.
The prior WINBRAT receipts still identify their own tested commits.

The full WINBRAT run on `a4cc4175` had 5,609 passes, 46 skips and two failures.
All five installer-maintenance cases passed on the isolated `dec468b3` rerun.
The Naive configuration fixture selected a worker runtime without
`with_naive_outbound`. Its lookup uses the presence of a neighboring Cronet DLL.
Hosted CI reports the test as passed even when it returns early without a
runtime, so the native Naive config check remains outstanding.

The ledger review closed eight P1 entries and left eleven open. The open
items include device HTTPUpgrade egress, signed Android update acceptance and
the separate-process launch, watcher and generation checks. The historical
Omarchy shell-session entry lives in the Linux lifecycle audit outside the
single `## Open` section that the gate reads. Its status and the gate scope
stay as documented.

The official production Android signer is the tag-bound
`build-android.yml` workflow, which verifies the embedded signing certificate.
The candidate source calculates `2051004`, above stable `2051003`. The signed
candidate requires a release tag on accepted `main`, and the current T3 Devices
inventory exposes only x86_64 emulators. Both the production APK and a native
ARM64 stable-to-candidate settings retention receipt remain open. Merge to
`main` still requires separate owner authority.

## Verification follow-up at 7e53c47

All eleven PR checks passed on `7e53c47108bf`, with no unresolved review
threads. [CI run 47408858642](https://github.com/PavelLizunov/VPNRouter/actions/runs/47408858642)
recorded 5,260 Linux tests passed and zero failed. The TRX confirms
`RefreshEntryAsync_ExplicitlyRejectedPinCannotRetainLegacyUnpinnedCache`
for standalone VLESS/WS JSON and
`SimpleConnectDoesNotStartThroughLegacyCacheWhenTheFeedRejectsAPin`.
The latter supplies the exact unpinned VLESS/WS cache, rejects the new pin
option, checks persisted eviction and asserts the tunnel launcher was never
called. That closes the import and stale-cache finding. Native CLI and service
process entry-point checks remain separate.

The earlier [live SCM watcher receipt](phase-vpnrouter-acceptance-2026-12-02.md#windows-service-revocation-follow-up)
already records the service child PID and creation time across ordinary save,
stale Apply and a successful explicit Apply after revocation. The
[canonical Desktop and service pair](phase-vpnrouter-acceptance-2026-12-02.md#canonical-same-head-windows-verification)
subsequently passed that sequence. The outstanding live cases are automatic
routing changes and automatic feed refresh. The current Desktop refresh test
did not submit settings or request a reconnect across rejection and refresh.
The GUI also honors a separate journal's marker after legacy migration. Actual
CLI/Service authorship of that marker still needs coverage.

Ten P1 entries remain in the release gate after this reconciliation. The
Android production APK can first be signed through the tag-bound workflow
after an authorized merge. Its device upgrade receipt stays required before
publication.

## WINBRAT Naive test runtime selection

The binary at the installed-runtime path reports version 1.14.5-vpnctl.1
without `with_naive_outbound`, even though an adjacent Cronet DLL exists.
The release profile intentionally omits this tag. Inspect the candidate
executable's actual version tags before selecting it in the existing native
config fixture. If no matching runtime is available, report an explicit skip.
Verify the mixed installation on WINBRAT and run the config check with a
hash-verified capable control. Leave the installed binary, DLL and release
packages untouched. Roll back this change by reverting the test-only commit.

### Naive native fixture on WINBRAT

On WINBRAT the full pre-commit hook passed, including 545 focused tests and
seven skips. The installed core reported `1.14.5-vpnctl.1` without the Naive tag,
and the native fixture now records an explicit skip on that mixed installation.
With the hash-verified upstream `1.14.5` Windows core and its bundled Cronet DLL
in the temporary source checkout, the same fixture passed the generated
configuration check. No VPN session, installed files, or release package was
changed.

WINBRAT preflight found eight logical CPUs at 1% load, 12,557 MiB available RAM,
no pagefile use, 26.03 GiB free, and no competing build or VPN process. The
isolated, hash-verified SDK was 10.0.404. The full Release suite on test commit
`80389ed92935` passed 5,611 tests with 46 skipped and zero failed. The Naive
native check and the Windows maintenance cases passed in that run. The final
amendment records these results without modifying the tested source.

## Desktop overflow menu icon parity

The owner identified the Android overflow menu as the reference for the
Windows and macOS menu. Use the same Lucide shapes and a shared icon column
in the desktop flyout in Simple and Advanced modes. Keep command bindings,
keyboard behavior, localization, and danger styling. The desktop-only setup,
window size and version-history actions receive matching Lucide icons.

Build on WINBRAT with the standard hook, exercise the actual desktop flyout
in Russian light and dark configurations, and inspect the headless captures.
Run hosted CI for the exact new head. Android and the packaged runtimes are
outside this change. Roll back by reverting the desktop menu change.

WINBRAT built the source at `8007f03a` with SDK 10.0.404 and passed the
standard hook, including 545 focused tests and seven skips. The two live
headless flyout checks passed at 380 px: Russian light Advanced and English
dark Simple. All eleven icon positions and foreground brushes matched their
rows, and scrolling reached About. Inspected both themes and the lower part
of the Advanced menu. The macOS worker has SDK 8.0.125, so native macOS
rendering remains unverified. Both desktop targets use the same edited AXAML.

## Candidate core update to sing-box-vpnctl 1.14.7

The owner asked to include `1.14.7-vpnctl.1` in `v2.51.4-r1`. Use the
attested Windows AMD64, macOS universal, Linux AMD64, and Android API 21
legacy libbox artifacts from core revision `12e8aa8e90add`. Update the
Windows build and CI cache, the macOS and Linux bundles, the Arch and Linux
test runtime, and the Android build and compile pins together. Preserve the
existing package version, signing path, and legacy Slipstream helper.
The runtime's Soar and CONNECT-UDP tags are present in all four artifacts.
Existing app paths and configuration semantics stay within this update's scope.
Rollback is a revert of these pins and the associated package evidence before
any tag is created.

Verified all four archives against the upstream SHA256SUMS and GitHub build
attestations. Compared the Android public Java declarations, native ABIs,
and manifest with the preceding AAR. The four tested native payloads retain
the required VPNRouter tags and omit NaiveProxy and Cronet. Run the
Windows package/update tests, the Linux and Arch native runtime contracts,
the macOS package acceptance and the Android Release compilation on CI.
Repeat the applicable Android and Windows live scenarios on the new runtime.
Record the accepted commit and separate signed ARM64 upgrade and post-ship
receipts before calling the candidate verified.

The standard WINBRAT hook on `a56224b9` passed the Release build and scoped
tests (546 passed, seven skipped). All 18 targeted packaging and embedded
capability cases passed. The worker ran the hook in a separate checkout while
the owner's existing Windows preview remained connected and retained its
running core. The final amendment changes only this receipt.

## WINBRAT release verification at cde3e259

The disconnected owner preview received the SHA-256-verified
`1.14.7-vpnctl.1` executable in both isolated runtime locations.
Auto-select showed a verified row. Connect brought up the test TUN with
that core version, and Disconnect retired the core and TUN.

The exact `cde3e259` Release solution build passed. Preflight recorded
eight logical CPUs at 2% load, 13,512 MiB available RAM, 636 MiB pagefile
use, 24.25 GiB free, no competing job, and SDK 10.0.404. The full run
with native runtime fixtures passed 5,626 tests, skipped 23 and failed
11. Nine packaging fixture failures disappeared with process-scoped
PowerShell script execution enabled. Schannel rejected the ephemeral TLS
fixture key. The installer-repair fixture still failed in temporary
directory cleanup on a focused retry.

The separate-process Headless scenarios used a synthetic loopback feed
returning an unsupported proxy chain. A real Headless writer refreshed
the feed while a separate Core process held the earlier admission. The
renamed scalar mirror and the disabled registration with a different
same-URL generation both lost admission. The live and reopened Headless
readers omitted the rejected rows. Both journal generations were present
on disk in the alias case. These runs did not start a tunnel.

## Installer-repair fixture cleanup

On WINBRAT the installer cases reach cleanup, where Windows PowerShell
retains handles in the fixture tree. Scoped deletion succeeds after the
fixture exits. Release pending handles before deleting this fixture tree
and repeat the standalone fixture, the Windows maintenance test group and
the normal hook. Keep the installer and all assertions intact.

WINBRAT preflight recorded eight logical CPUs at 0% load, 13,596 MiB
available RAM, no pagefile use, 24.25 GiB free, no competing job, and SDK
10.0.404. Five standalone patched runs passed. The normal hook passed
with 546 tests and seven skips. The Release solution build and standard
Windows suite passed with 5,613 tests, 47 skips and zero failures.
The optional native-runtime Schannel fixture remains open.

## Android HTTPUpgrade device verification

WINBRAT built the test-signed x86_64 APK from exact `de945dfb` using SDK
10.0.404, the installed API 36 workload manifests and packs, and JDK 17.
The isolated lab build used JIT. Preflight recorded eight logical CPUs at
1% load, 13,625 MiB available RAM, no pagefile use, 24.09 GiB free, and
no competing job. The installed APK SHA-256 was
`79fb6ad0d6f8604a0835139990e544123cf5f3e9945f865fd3ce73255c030d61`.
Its only native ABI was x86_64. Its libbox matched the pinned
`1.14.7-vpnctl.1` AAR byte for byte.

Android 16 fetched the synthetic Clash VLESS row again on the new APK.
The VPN connected through a relay that accepted only HTTPUpgrade.
The HTTPS probe verified the independent origin certificate and hostname,
HTTP 200, and the expected body. The UDP probe received the origin echo.
The relay attributed both exact requests to its VLESS inbound.
Each origin counter incremented once while connected. Both counters
stayed fixed with VPN off before and after the run. The HTTPS runner
printed its validated result and remained alive until the wrapper timeout.
The production-signed ARM64 upgrade remains a separate prepublication gate.

## Windows CLI and Service rejection

WINBRAT built the real CLI and Service binaries from exact `9e32332f`
using SDK 10.0.404. Preflight recorded eight logical CPUs at 3% load,
12,763 MiB available RAM, no pagefile use, 23.95 GiB free and no competing
VPN or build process.

An isolated legacy single-feed file contained an unpinned Hysteria2 row
in the feed cache and generated fallback. A CLI dry-run against an HTTP
503 resolved that row before rejection. The loopback feed then returned
an explicit unsupported pin. Real CLI Start refused and persisted the
unversioned journal marker. Fresh CLI and Service console processes each
refused the cached row when the same feed subsequently returned 503.
A second fixture reversed roles. Service started in console mode,
recorded the rejection and skipped VPN autostart. The test stopped the
console process. A new CLI Start then refused its marker on 503. Both fixture files retained their
original hashes. A WMI observer detected a sing-box version control
process and zero sing-box starts during the entry-point scenarios.
No system TUN was created. This covers console-path startup admission.
Live SCM settings, watcher, and nested rollback scenarios remain open.

## Windows Desktop legacy migration rejection

WINBRAT built exact `3a3d5497` with SDK 10.0.404 and a scratch-only
Avalonia headless probe. Preflight recorded eight logical CPUs at 1%
load, 13,611 MiB available RAM, no pagefile use, 23.95 GiB free and no
competing job. Each case used its own test process, data directory and
loopback port.

The actual Desktop view model loaded a legacy single-feed file. Its
normal shutdown saved the generated registration via the real settings
store, with the cached row and no refresh timestamp. A CLI dry-run
resolved that cache on 503. A fresh CLI Start in one case and the
Service console autostart in the other rejected the unsupported option
on HTTP 200 and wrote the zero-byte marker for the exact unversioned
feed. The opposite entry point refused the marker on 503. Both files
kept their migrated hashes through the native consumer checks. Fresh
headless Desktop instances refused to probe or launch the same saved
row on a subsequent 503. Each feed received 503, 200, 503 and 503 in
order. WMI observed its positive process-start control and zero
sing-box starts in either case. The live SCM cases remain open.

## Windows Auto-pick revocation before replacement

WINBRAT built the CLI and an isolated Avalonia headless fixture from exact
`9a2db81c` with SDK 10.0.404. Preflight recorded eight logical CPUs at
0% load, 12,708 MiB available RAM, no pagefile use, 23.94 GiB free, and
no competing job.

The fixture exercised Desktop Auto-pick with the real settings store and
VpnEngine, a deterministic probe and a simulated core process. It held the
engine lifecycle gate after Desktop confirmed and saved the second row.
The real CLI ran in a separate process, fetched an unsupported option on
loopback, and persisted the exact rejection marker before the gate reopened.
The engine kept the original accepted tunnel and its config, started no
replacement, and Desktop cleared the verification badge while retaining the
saved row identity. The matched control released the gate without revocation
and replaced the original handle with the selected row. Both cases passed.

## Windows SCM continuity and guarded cold start

WINBRAT ran the exact `84da4336` App, CLI, Core and Service with SDK
10.0.404 and the pinned `1.14.7-vpnctl.1` Windows runtime. Preflight
recorded eight logical CPUs at 2% load, 12,775 MiB available RAM, no
pagefile use, 23.94 GiB free, and no competing job.

A transient LocalSystem SCM service launched the real sing-box and brought
up TUN from isolated settings. The exact Avalonia Desktop ran in a separate
headless process and adopted the running tunnel through runtime polling.
After CLI rejected the feed, the Home routing radio saved full mode without
an Apply stamp. The service logged the deferred write and emitted no Apply
receipt. The Desktop background timer fetched an HTTP 503. Each action
retained the SCM manager, the sing-box PID and creation time, the generated
tunnel config, and the Up adapter.

The real CLI Start and the SCM autostart each reached the guarded cold
spawn with a staged config. The separate fixture process published the
rejection marker under the spawn-order lock. Both launchers refused, removed
the staged config, and produced zero sing-box process starts. WMI recorded
each matching version control. For nested pre-start failover, the exact
engine received a synthetic dead outbound config. A separate CLI process
wrote the rejection before the nested start, which refused and preserved
the original selection. A matched control launched real sing-box with the
replacement row.

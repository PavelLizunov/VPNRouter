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

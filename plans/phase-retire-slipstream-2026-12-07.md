# Retire the legacy Slipstream transport

- Base: `57d6cd361c176249dfc4313da7f5fec709f00ab3`
- Branch: `dsh/retire-slipstream-20261207`
- Risk: Saved legacy selections and clean upgrades can reach different paths.
- Rollback: Revert the retirement. Preserve persisted configuration needed for a rollback.
- Core: Official `sing-box-vpnctl 1.14.7-vpnctl.1`, with platform-specific artifacts and the existing pinned checksums.

## Why

The owner explicitly retired legacy Slipstream and asked to remove obsolete
tests and package the new core. The r4 Windows CI log reports that the binary
was not bundled, but the app can still import its links and attempt to start it.
The separate native DNSTT and Soar transports remain in use.

## What

Remove Slipstream imports, launch and config-generation paths, Android
JNI plumbing, build options, and current packaging claims. Keep the minimal
compatibility checks needed to detect a legacy selected profile or upgrade an
installation with an owned old helper. Loading an old file should preserve
usable supported profiles. An explicitly selected legacy route must yield a
clear unsupported error before opening a tunnel or choosing another server.
Mixed subscriptions should keep supported rows without turning a legacy
selection into a different route. Keep the normal update and rollback
contracts and all independent transports.

Delete tests whose sole subject is the retired implementation. Preserve
shared leak protection, stop, rollback, and subscription regression coverage.
The separately reviewed duplicate Stop/Dispose tests are removed by PR #782.

Build exact-commit artifacts with the pinned core on hosted or approved
workers. Check the signed Android and platform-specific core identities, the
absence of the retired helper, and supported transport tags. The Arch
candidate must compare newer than `0.1.0.r137.g57d6cd3-1` and preserve
existing backend capabilities when paired with the Omarchy plugin.

## Verification

1. Build: Release solution and Android CI on the exact branch SHA.
2. Tests: Full Linux and Windows CI, focused legacy import and persisted
   selection cases, and existing DNSTT and Soar contracts.
3. Docs: Reconcile the affected runtime and package descriptions. Record the
   source, build receipts and intentionally retained compatibility checks.
4. Review: Independently check config fallback, lifecycle and packaging.
5. UI/runtime: On authorized test targets confirm the old route is refused
   and a supported route can connect. Record actual evidence and any gaps.
6. Integration: Inspect package payloads and verify SHA-256, exact source,
   core version and capability set. Keep release publication separate.

## Outcome

The Core, Desktop, Android, and Windows packaging patches are integrated.
Source inspection found no remaining caller of the retired manager, JNI
bridge, or helper startup. Desktop and Android use the same legacy row
classifier and exclude retired rows from server selection. Saved identities
remain readable for upgrade and rollback.

`git diff --check`, PowerShell syntax parsing, and Android project XML
inspection passed. The Windows ZIP guard runs before checksum and installer
creation. The Windows packaging fixtures still check that core archive
verification precedes extraction. Android retains the native DNSTT readiness
probe and the descriptor and engine retirement barrier. Android compile and
Windows update CI passed at `f0624ba7`. The downloaded Android CI APK contains
arm64 `libbox.so` and contains no Slipstream library. The test job reported
one obsolete Slipstream grouping assertion, removed in `965f9afe`. The
required test and source checks passed at `965f9afe`.

The platform pins match the official `1.14.7-vpnctl.1` release. The
[Omarchy backend Arch package run](https://github.com/PavelLizunov/VPNRouter/actions/runs/47712547300)
verified `0.1.0.r138.g1f8a59f-1` through installation and offline smoke testing.
That package is from Omarchy Auto-select PR #778. The
[retirement Arch run](https://github.com/PavelLizunov/VPNRouter/actions/runs/47716437723)
verified `0.1.0.r140.gf0624ba-1`. The download matched its SHA-256 sidecar,
contained the pinned core and omitted the retired helper. The follow-up
revision requires its own package run.

## Review follow-up

Independent source review of `33d8c772` confirmed three P1 cases. Resolve
the retired Android name-only pin before publishing another feed's refresh.
Allow a deliberate Desktop subscription change to replace the retired pin.
Check the current Android selection before a Quick Settings start restores
the previous working route. Keep the existing Stop and permission behaviors
for supported profiles.

Cover the Android stale-URL and same-name collision, Desktop save and Connect
after a replacement, and Quick Settings with a supported last-good cache and
a retired current selection. Verify all three on the implementation head.

The Headless follow-up keeps the retired selection through a rejected feed
refresh, filters retired rows from server RPCs, and reports a fixed error for
retired-only imports. An explicit supported selection remains available.

The combined follow-up includes regression cases for the Android refresh
transaction and tile ownership, Desktop replacement and Connect, and the
Headless list, import, rejected refresh, and replacement. The Android Java
fixtures model a selection change during preflight. Static checks passed.
Exact-head compiled checks and installed-client verification are pending.

## Second review

Source review of `6f5b52c0` confirmed two additional P1 cases and one P2.
Check retired selections before capturing a chain for rebinding. Check a
tile restore inside the command transaction that establishes the TUN. In a
rejected feed, an unrelated retired row must neither suppress a supported
selection fallback nor increase the Headless server count.

Added Headless checks for a successful unrelated refresh beside a same-name
chain and for the independent manual fallback after a rejected refresh. The
Java fixture checks that retirement rejects the TUN builder call and that a
supported selection can establish the TUN under the same command monitor.
Android compile, Windows update, the required checks, and the
[Arch package run](https://github.com/PavelLizunov/VPNRouter/actions/runs/47718144560)
passed on `6f5b52c0`. The second-review fixes need a fresh run.

## Reset and manual fallback

Review of `19138b97` confirmed the Headless chain and listing fixes and
identified the remaining Android reset and Headless mirror cases. Update
the Android selection and invalidate the reserved start in one preference
commit under the service monitor. Choose the Headless fallback from usable
manual rows and keep the retired mirror available for rollback.

The reset and the direct subscription-input save each commit their selection
fields under the existing service monitor. Reset also invalidates old refresh
results. The Android fixtures check the reserved command and legacy single-feed
cache. The Headless fixture covers both an independent manual row and a
same-name retired mirror. `git diff --check` passed. Compiled checks for this
follow-up are pending.

Review of `d28734d5` confirmed Android reset ownership and found that Headless
cache eviction could set a retired fallback before reconciliation. Use the
same supported manual fallback after eviction, reconciliation, and removal
of a selected manual server. The rejected-refresh fixture also starts with a
manual copy of the evicted feed row.

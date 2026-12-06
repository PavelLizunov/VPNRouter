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
probe and the descriptor and engine retirement barrier. Compiled tests,
installed-client verification, and independent review are pending.

The platform pins match the official `1.14.7-vpnctl.1` release. The
[Omarchy backend Arch package run](https://github.com/PavelLizunov/VPNRouter/actions/runs/47712547300)
verified `0.1.0.r138.g1f8a59f-1` through installation and offline smoke testing.
That package is from Omarchy Auto-select PR #778. Build and inspect a
separate package from the integrated Slipstream retirement revision.

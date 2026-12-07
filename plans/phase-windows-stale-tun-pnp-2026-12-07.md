# Verify Windows TUN cleanup when connection metadata is incomplete

- Issue: #765
- Branch: dsh/windows-tun-pnp-765-20261207
- Base: c4a5bf6ac67221a26604058a42cdb7f7f4a26392
- Risk: medium. Windows pre-start adapter inventory and removal.
- Rollback: revert the Windows cleanup change.

## Why

The reporter's Windows 11 build 26300.9457 has a VPNRouter-TUN Network
Connections entry with no PnpInstanceID. netsh lists no adapter and the
Get-NetAdapter path falls back to native lookup. The fallback treats the
incomplete record as a lookup failure and throws before launching sing-box.

## What

Resolve the exact owned Wintun device independently when the registry record
lacks its PnP identifier. A missing value alone is insufficient evidence of
device absence. Use a read-only native inventory and verify that the interface
is absent before skipping cleanup. Keep foreign, ambiguous, inaccessible, and
live unmatched devices fail-closed. Retain exact ID removal, bounded settle
checks, and the existing primary lookup paths.

## Verification

1. Build the Release solution in hosted Linux and Windows CI.
2. Exercise a registry-only stale record, an exact Wintun device, a foreign or
   ambiguous live match, lookup errors, and the start boundary.
3. Record scope, tested environment, and residual evidence here.
4. Independently review adapter ownership, native API errors, and tests.
5. Verify Windows behavior on an authorized worker. Confirm the reported
   26300.9457 environment separately if available.
6. Preserve existing Windows cleanup and exact PnP settle tests.

## Outcome

Pending implementation and validation.

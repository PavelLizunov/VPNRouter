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

The fallback resolves incomplete entries by matching the Network Connections
GUID against the Wintun driver's NetCfgInstanceId. SetupAPI inventories both
present and phantom devices. The live network interface inventory checks
the alias and GUID before removal or a successful absence result. The existing
exact Wintun ID validation and bounded removal checks still apply.

Independent review found that unrelated Wintun devices with incomplete driver
data could prevent cleanup. When a device lacks an interface GUID, the fallback
uses Wintun's registered name to establish whether it belongs to another tunnel.
A possible match with an unavailable interface GUID still fails closed. A
confirmed match continues to require a valid device and interface mapping.

Regression cases cover absence, exact phantom recovery, live name or GUID
conflicts, ambiguous devices, incomplete unrelated records, and lookup errors.
A Windows pre-start fixture
exercises the reported command fallback and verifies no removal attempt for
an already absent adapter. A separate Windows test invokes the two native
inventories with a synthetic input row. Hosted CI and field validation on
build 26300.9457 are pending. [Wintun source](https://git.zx2c4.com/wintun/tree/api/adapter.c?h=0.14.1)

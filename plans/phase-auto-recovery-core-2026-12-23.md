# Verified subscription recovery and sing-box 1.14.10

- Owner is the Standard connectivity team.
- Branch `dsh/auto-recovery-core-20261223` starts at `774847024a055d0d3796a9fb102f70d654e97a8d`.
- Risk is high for live selection and medium for the runtime update. The affected surfaces are Linux Headless, Android and the Standard packaging scripts.
- Roll back selection changes independently of the bundled payload. Revert the pins and hashes as a unit to 1.14.7-vpnctl.1. Keep the existing manual selection and the last confirmed settings on failure.

## Why

A verified choice made by Home can become a manual pin. If its network path dies, the same provider may still have usable alternatives. Two addresses for one entry offer little redundancy on an IPv4-only uplink.

## What

Preserve explicit automatic intent through Home connection and verified replacement. Keep manual selections, one-time actions, revocation, strict modes and ownership rules intact. Never infer a successful replacement from a listening socket alone. Preserve reporting consent and never attribute an automatic replacement to the previous route. Check network invalidation and pre-connect verification on Android. Adopt the full numeric 1.14.10 release and its legacy Android binding. No beta transports or changes to reporting policy.

## How

Use the existing Core recovery and verified apply paths. Exercise start, failed replacement, same-row recheck, stop and concurrent edits. Check Android network changes against the existing path monitor and install the compatible platform method. Only update package pins from verified release assets. A live mobile carrier measurement requires a physical phone.

## Verification

1. Build pending. Release solution, Headless and Android package.
2. Tests pending. Focused recovery checks, full applicable suites and packaging contracts.
3. Docs pending. Record automatic versus manual behavior and update this outcome.
4. Review pending. Inspect correctness, test coverage, privacy and lifecycle safety independently.
5. UI not applicable to unchanged layouts. Exercise switching through the relevant client and report unavailable network conditions.
6. Characterization not applicable. This is a behavior change without a mechanical split.

## Outcome

The first implementation commit keeps the previous release pin so the
selection changes can be tested independently. Home opts into the existing
Core monitor. The commit reserves the final apply against ordinary requests,
checks subscription ownership and revocation when publishing, and carries
a restored process identity back to Headless after a rollback. A missing
or unverified child reports connection loss. Android waits for a physical
interface, invalidates a previous verification during handoff and checks
the network revision again after selecting a route.

Review covered lifecycle races, rollback and competing writes, privacy,
network loss and Android interface registration. The new tests exercise
the backend with a real session and controlled engine, plus the Core and
Android state machines. CI and device results follow separately.

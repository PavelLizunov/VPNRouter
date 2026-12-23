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

1. All 12 checks passed at `5eda8f67` with the previous core. They include the Android Release build, Linux packages and Windows characterization.
2. The main test run passed 6,072 tests, Windows passed 6,351 and the Headless contract passed 42. The Android 9 and 14 leak suites observed HTTP and DNS traffic from the allowed probe and zero hits from the excluded probe.
3. The Headless and Arch guides describe persistent automatic selection and manual pins.
4. Independent reviews covered competing writes, loss of ownership, restored process identity, consent boundaries and Android network events.
5. The layouts did not change. The Linux package and Android baseline measurements are recorded below.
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
Android state machines.

## Measurements before changing the core pin

The previous Arch package at `a1034c8a` stored the automatic choice as
manual. It kept the blocked route throughout a 42-second observation.
In an isolated network namespace the package at `5eda8f67` switched twice
under forced endpoint outages. The verified replacements took 45.1 and
70.7 seconds. HTTPS worked after each switch. The selected row, the
stored preference and the reconnect agreed. A manual selection stayed
pinned for 42 seconds and resumed after the block was lifted. The working
configuration was unchanged and each lab TUN was removed.

The Android baseline used the x86_64 test artifact from the exact
`v2.53.3-r1` tag (`77484702`, Actions run `51271145377`). The test
workflow retains the development version label. The official ARM64 APK
could not run through the emulator's native translation layer (SIGILL).
On an Android 16 AVD, six IPv4 probes matched the controlled exit on
Wi-Fi, simulated cellular data and Wi-Fi again. Successful IPv6 probes
also matched. Some IPv6 checks timed out or failed. The local paired
fixture used a reachable primary and an unavailable IPv6 alternative.
This establishes a baseline for the published source. It does not
exercise the changes in this PR or a physical mobile carrier.

The one-time selection stayed offline and manual. With all three
endpoints unavailable, both automatic actions failed without replacing
the saved choice. Reconnecting and switching that same row to automatic
mode worked. Stopping during an outage left no tunnel.

## Core integration

The second commit pins the full release `v1.14.10-vpnctl.2` at
`fb52f9a067a0989d941ddb1281fa58da9bad149e`. Check the release provenance,
archive digests and Linux executable separately. Android uses the legacy
binding on both ARM64 and x86_64. Repeat the Linux outage, manual pin and
one-time selection tests against the resulting package. Compare the
embedded Android libraries with the verified AAR and run the Android 9
and 14 leak tests. Keep the published app unchanged during validation.

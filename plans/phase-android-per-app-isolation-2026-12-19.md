# Android per-app tunnel isolation

- Branch: `dsh/android-per-app-isolation-689-20261219`
- Base: `d0b17dee0f96a347d681aa53a111bb8d5303758f` (v2.53.0-r4)
- Risk: high. Incorrect admission can either expose the VPN exit or interrupt selected applications.
- Rollback: revert the implementation and publish a new candidate if necessary. Keep saved profiles and selections intact.

## Why

The [reporter of #689](https://github.com/PavelLizunov/VPNRouter/issues/689#issuecomment-7871264223)
still sees both addresses from an excluded Android app. Earlier work isolated
the local control and verification sockets. The Android VPN builder applies the
package list, but the running tunnel has no independent socket-owner check.
The reporter's exact Android version, client build and transport are unknown.

## What and how

Enforce the active per-app policy when admitting flows to the Android tunnel.
Use the platform's connection ownership information and the pinned libbox
contract. Check both picker and profile selection, Include and Exclude, DNS,
unavailable ownership, shared UIDs, reconnect and restored starts. Preserve
ordinary direct access outside the selected apps, the existing listener
restrictions and full-tunnel behavior. Do not special-case a diagnostic app,
collect live addresses or change desktop routes.

## Verification

1. Build: exact-revision Release solution and Android APK on hosted workers.
2. Tests: deterministic owner and configuration cases, Android lifecycle
   checks, full regression suite, and an allowed versus excluded app scenario.
3. Documentation: record results, limits, defect status and release scope.
4. Review: independent correctness, lifetime, policy and test coverage review.
5. Runtime: verify selected traffic still works and excluded traffic stays
   outside the VPN. Verify the published candidate on fixed WINBRAT.
6. Characterization: N/A for mechanical splits. Check the pinned core and
   ensure ordinary unfiltered tunnels and private verification are unchanged.

## Outcome

Pending implementation and verification.

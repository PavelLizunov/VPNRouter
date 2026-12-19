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

## Acceptance scenarios

| Scenario | Expected result and recovery |
| --- | --- |
| Only Chrome selected | Chrome uses the lab relay. A second app can open the same site directly without a relay request. |
| Exclude Chrome instead | The other app uses the relay. Chrome has ordinary direct connectivity. Apply changes on reconnect. |
| Unknown owner | Reject without an exception for system UIDs. In a lab-only deny control, selected TCP and DNS must stop while excluded apps still work. Reinstall the unmodified build to recover. |
| Duplicate, missing or shared apps | Resolve the accepted packages once per TUN. Keep shared UID semantics and preserve Android user boundaries. Retain the existing empty allowlist rejection. |
| Restore, stop and late callbacks | Retire the previous session. Recompute the owner policy when the next TUN is established. No migration of stored settings. |
| No app list or a profile-provided list | Leave unfiltered traffic unchanged. Enforce profile selectors even when the picker is off. Preserve rule order and internal DNS. |

## Evidence

- The Android builder already receives the persisted selection. Its active
  package groups are the source for the new check. AOSP ConnectivityService
  can return INVALID_UID for connections outside this VPN even when the
  system knows the actual owner. Do not treat an unknown UID as unlisted.
- Matched the native ARM64 library in the published r4 APK to the pinned
  AAR. Verified that the corresponding 1.14.7-vpnctl.1 core (12e8aa8e)
  accepts both tagged and untagged TUNs with both minimal and existing
  route and DNS rules. Configuration parsing alone does not test admission.
- The coverage review identified missing SDK sandbox endpoints. AOSP maps
  app IDs 10000 through 19999 to 20000 through 29999 within the same user.
  The separate emulator supplies Chrome and the isolated relay counts.
  The hosted lab only produces disposable APKs and test evidence.
- Independent review confirmed inverted user matching, guard order and
  virtual DNS dispatch in the pinned source. Its per-router 200 ms lookup
  cache is not configurable. Reuse of a result across Android owners has
  not been demonstrated. Track this upstream limitation separately. The
  Android builder still restricts traffic at the system boundary.
- The API 36 x86_64 image advertises ARM translation. The signed r4 APK
  installed but exited with SIGILL in the translation path at startup.
  This is not evidence about native ARM64 startup. Use the matching x86_64
  builds for functional checks. Before the attempt the host had 32 CPUs,
  load 1.66/1.94/2.15, 42239 MiB available, 756 MiB swap used, 670 GiB
  free, no build jobs and adb 37.0.3. The clean AVD had 8.4 GiB free.
- [Policy run 50531648522](https://github.com/PavelLizunov/VPNRouter/actions/runs/50531648522)
  on the isolated lab branch at 3e2e2c5b passed the Java tests and 18
  prepare/check/format/re-prepare round trips with the pinned core. Policy
  and test SHA-256 prefixes a6269e8811cb and c65781c27d70 matched the task
  sources. The worker had 4 CPUs, load 0.15/0.09/0.03, 14 GiB available,
  no swap used, 87848 MiB free, no build processes, JDK 17.0.21.1 and
  SDK 10.0.405 under the repository's latestPatch setting.

- At 3c1a316a the Android compile gate passed. The Linux report for
  50544994720 showed 5799 passes including all 383 Android cases and one
  failure at VerificationProxyLoopbackTests.cs:40 before any IPv6 switch.
  The proxy binding is not the controller's ready signal. Wait up to five
  seconds for its first non-null answer, retaining all path assertions.
  This affects only the desktop test fixture.

## Outcome

Pending Android runtime, independent service review and hosted release gates.

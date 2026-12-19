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

## Runtime results

[Run 50545005002](https://github.com/PavelLizunov/VPNRouter/actions/runs/50545005002)
built x86_64 Release APKs from d0b17dee and 3c1a316a. The third APK
changed only the owner verdict to always deny. All three had the same
temporary signing certificate, valid v2 and v3 signatures and verified
checksums. None included the test receiver. These are disposable test
builds. The release uses its own signing key and ARM64 build.

The isolated Android 16 emulator used Chrome and a separate Route Check
app. The latter read the active network and made one HTTPS request to a
numeric address and one by name to the project site. Each row below
compares the site's connection count on a host-side test relay before and
after requests. The clients used the same network and server.

| Step | Android VPN membership among the two apps | Observed site connections at the relay |
| --- | --- | --- |
| r4, select only Chrome | Chrome | Chrome 0 to 1. Route Check went direct and left it at 1. |
| Upgrade in place to r5 | Chrome | Chrome 1 to 2. Direct Route Check left it at 2. First installation time, server and selection were preserved. |
| Save Exclude Chrome while connected | Chrome until reconnect | The picker showed the old active mode and the change for the next connection. |
| Reconnect | Route Check | Route Check 2 to 3. Chrome opened the site directly and left it at 3. |
| Deny every owner in the control APK | Route Check | Both its requests timed out. Zero new relay connections. Direct Chrome still opened the site. |
| Reinstall unchanged r5, reconnect | Route Check | Both requests succeeded again. Site count 3 to 4. |
| All traffic | Both | Route Check 4 to 5 and Chrome 5 to 6. |
| Re-select only Chrome, reconnect | Chrome | Chrome 6 to 7. Direct Route Check left it at 7. Stop removed the VPN interface. |

The successful Route Check responses were HTTP 301 and 200 respectively.
The IPv4 and IPv6 socket accounting snapshots showed no listening TCP
sockets for VPNRouter in either filtered mode. This test covers ordinary
HTTPS, an unknown or rejected owner at the admission boundary, and the
upgrade path. It does not reproduce the reporter's diagnostic, compare
public IPs, or exercise a native ARM64 device. The previous version also
passed the ordinary two-app check. The one-line deny control distinguishes
enforcement by the new code from the operating system's package filter.

## Worker evidence and outcome

- Emulator host before testing had 32 CPUs, load 4.44/4.95/5.07,
  40477 MiB available, 778 MiB swap in use, 666 GiB free disk, no
  competing builds, adb 37.0.3 and 8.4 GiB free on the device.
- Hosted APK worker had 4 CPUs, SDK 10.0.405, zero swap usage and no
  competing builds. Load, available RAM in GiB and free disk in MiB
  were 0.65/0.32/0.13, 13, 83662 for r4, 4.84/2.74/1.12, 14, 81865
  for r5 and 4.54/3.93/1.85, 14, 81159 for the deny control.
- The Windows worker in 50545005002 had 4 CPUs at 1 percent, 13926040
  KiB available, no pagefile use, 225088 MiB free disk and SDK 10.0.405.
  The clean Release solution built at 3c1a316a. The focused suite passed
  439/439. In the full suite 6204 passed, 53 were not run and none failed.
  This included 383 Android cases, 26 page screenshots, 3 visual comparisons
  and 9 headless GUI tests.
- All eight PR checks passed at 318039ca. The
  [Linux suite](https://github.com/PavelLizunov/VPNRouter/actions/runs/50545953216)
  passed 5800 tests including all 383 Android cases. The Windows
  characterization and Android compile jobs also passed.
- The remaining release checks apply to the accepted commit, published
  packages and the fixed Windows verification machine. The Android app
  has no changed UI strings or settings migration.

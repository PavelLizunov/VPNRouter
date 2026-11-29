# Android subscription navigation and per-app startup

Standard 2.51.1 on Android 17 displayed the missing-exclusions error with 66 saved exceptions. Entering advanced settings from subscription mode opened an empty manual-server page. The subscription server list omitted protocol categories.

## Work

- Trace saved per-app policy through Android package registration and runtime verification. Preserve saved user choices, reject an ineffective allow-list, and avoid broadening access on unexpected platform errors.
- Open advanced settings on the active configuration source. Keep explicit tab navigation available and avoid changing the connection by opening a page.
- Group subscription exits using the shared protocol categories. Preserve row identity, selection, probes, refresh, localization and detour handling.
- Use synthetic regression fixtures for mixed protocols, stale packages and switching between sources. The diagnostics archive does not identify an individual missing package.

## Verification

Check the Release Android build, Java policy tests and relevant .NET tests in hosted CI. Review source and interactions against the three reported screens. Record exact results and device coverage separately. Desktop and Business behavior are outside this change. Revert the implementation commit to roll back. There is no mechanical source split.

## 2.51.2 hotfix

The owner prioritized selected applications for 2.51.2. PR #756 handles picker exclusions during policy preparation and again when the system registers the TUN. A removed package cannot prevent other selected packages from being applied. The requested set is retained for future connections, including after reinstall. The active snapshot continues to contain the packages accepted by Android. Empty effective allow-lists, explicit profile exclusions and unexpected platform errors retain their checks.

JVM regression cases cover mixed and entirely unavailable selections, package removal between validation and TUN creation, restoration after reinstall, and propagation of a platform permission error. The exact-head Android build and tests run in PR CI. Navigation and subscription categories remain separate follow-up work.

The Android 14 ARM64 emulator reproduced the stable failure. At `0564104b` the surviving app and control UID were routed correctly, but the active snapshot still included the uninstalled package in both picker modes. Verify installation in the service before registering a package with the Android VPN builder, which can silently accept an unknown package. Repeat the baseline, both exclusions, mixed exclusions, reinstall, mixed inclusions, and empty effective inclusions against the new APK.

## Release outcome

PR #756 merged as `b93af639`. The signed r2 APK passed the six scenarios above on an Android 14 ARM64 emulator, including the system UID ranges and the saved and active package sets (78 assertions). Reinstalling a selected app restored its exclusion on reconnect. It shipped in [Standard v2.51.2](phase-stable-2.51.2-2026-11-29.md).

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

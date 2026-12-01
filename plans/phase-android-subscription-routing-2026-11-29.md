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

### Release outcome

PR #756 merged as `b93af639`. The signed r2 APK passed the six scenarios above on an Android 14 ARM64 emulator, including the system UID ranges and the saved and active package sets (78 assertions). Reinstalling a selected app restored its exclusion on reconnect. It shipped in [Standard v2.51.2](phase-stable-2.51.2-2026-11-29.md).

## Advanced navigation follow-up

Use Standard main `448ffcc356f082ae3d778cd3ee525e67df46d701` as the base. Both general Advanced entry points should open the saved source's page on every entry. Preserve direct links to specific tabs and the visible tab during refresh. Resolve the landing page without selecting a server or persisting a source.

Use the desktop protocol names, ordering and disclosure defaults for enabled subscription exits. Keep each row bound to its original registration, keep TurnRelay hops in the resolver's feed cache, and retain the existing selection, probe, refresh, import and auto-selection paths. The change is limited to the Android Advanced UI and shared desktop picker presentation rules. Revert the implementation commit to roll back.

1. Build - Hosted Release solution build and exact-head Android ARM64 APK.
2. Tests - Hosted regression suite including saved-source and mixed-protocol fixtures.
3. Docs - Record the result here and update the matching P2 ledger item.
4. Review - Parent coordinates independent review against the exact head.
5. UI - Parent verifies the hosted APK on an authorized Android device with synthetic subscriptions. Desktop visual evidence is the reference.
6. Characterization - No mechanical split. Check the existing desktop picker and Android subscription refresh tests in CI.

### Outcome

The general Advanced entry points resolve the saved source again on each open. Android renders an expandable section for each nonempty protocol category and keeps its disclosure state during refresh. The grouped rows retain the original feed and server selection callbacks. Synthetic regression fixtures cover source resolution, duplicate names across registrations, protocol ordering and labels, and exclusion of standalone hops from the picker.

All eight hosted checks passed at `c02438b0174d9c098e85da6f1e0606d8da4776dd` on PR #762, including the Android Release build and ARM64 device artifact. Independent review identified four follow-ups.

### Review follow-up

Open an explicitly chosen feed in the Servers subtab. Clear its context when a general entry opens the manual or custom source. Verify on the exact-head Android APK by opening Custom JSON, tapping a feed name from the subscription page, returning home, and entering Advanced with the manual source. Check that the saved source and its selection are preserved throughout navigation.

Clear finished aggregate test status on subscription re-entry and preserve progress during active tests. Use the existing neutral empty state for ambiguous aggregates. Pin all eight category names in both languages and cover the single hop-only feed condition with synthetic fixtures. Repeat the hosted checks and record device acceptance separately.

The follow-up separates the explicit feed view from the general source landing, restores the active probe count after a view rebuild and ignores progress callbacks from finished tests. The existing hop-only hint is shown for a single enabled feed whose rows are all valid hops. The bilingual and hop-only fixtures are ready for hosted CI. The device scenario remains pending on the follow-up APK.

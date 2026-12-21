# Verify subscription connectivity for 2.53.2

## Why and scope

The Windows 2.53.1 report shows a split subscription accepting startup while the selected proxy times out. The delayed check kept that exit. The diagnostic does not record how the server was chosen. The original retention policy in 82db7456 prevents a single false alarm from disconnecting a working route.

## Approach and invariants

Check subscription startup and live replacement through the actual proxy. Reuse verified selection and bounded retry for automatic choices. Keep explicit pins, chains, cancellation, rollback, custom profiles and strict-mode constraints intact. Review StartupPipeline, AcceptedTunnelInfo, VpnEngine, desktop selection and their regression tests. No changes to subscription data, user rules or public UI bindings. Roll back by reverting the scoped change and cutting a fresh patch.

## Verification and outcome

All release gates passed on the accepted tree. Record the release, check public distribution, and keep the limits of the original report explicit. See the final verification below.

The report confirms a bad readiness decision. It does not prove a specific network outage cause or a particular picker action.

## Source review

The first retained stable tag containing the retention rule is v2.45.0. Neon independently traced the Advanced legacy pool bypass, cold-start false positive and missing check on Apply. The archive alone cannot prove which picker action occurred. A separate narrow review request exceeded its provider message limit.

The fix uses the installed proxy for subscription startup and before replacement commit, with the dedicated DNS tunnel probe retained. Eligible legacy Auto selections enter the verified retry and recovery path. Manual pins stay scoped. Tests cover two failed HTTPS targets despite a working direct connection, cancellation, recovery through the second target, unavailable pools and rollback. Source checks and diff whitespace passed. The first hosted run and subsequent verification are recorded below.

## PR 830 follow-up

All twelve checks passed at f5c0da27. Linux passed 5808 with 125 skipped, Windows passed 6085 with 53 skipped. WINBRAT preflight had 8 logical CPUs at 0% load, 3331 MiB free RAM, 619 MiB pagefile used, 129 GiB free disk, no competing compiler or test jobs and an existing isolated SDK 10.0.404. Clean Release build and all 52 focused, headless and visual tests passed.

Independent review found an additional service and CLI case. SubscriptionResolver flattens legacy subscriptions into generated settings while preserving their origin in the session snapshot. Check that origin after resolution for startup and live replacement. Regressions use the actual resolver, the session copy and an unrelated manual profile. The next run included these regressions.

## Windows fixture cleanup

At 6dd66bb5 all 12 hosted checks passed, including Windows 6088 passed / 53 skipped and Linux 5810 passed / 126 skipped plus the isolated screenshot. Neon found no remaining blocker in the product diff. WINBRAT had 8 logical CPUs at 3%, 3368 MiB RAM free, pagefile 687 MiB used, 128 GiB disk free, no conflicting jobs and SDK 10.0.404. The Release build passed. Full run had 6217 passes, 53 skips and one failure at the final recursive cleanup of Test-WindowsUpdatePublisher.ps1. The maintenance subset reproduced the failure. Three isolated fixture runs all printed the final success marker before the cleanup failure and left empty directories. Limit the change to transient directory-not-empty failures in the two fixture cleanups. Retain all publication checks and propagate persistent cleanup failures. Repeat the fixture and full tests.

The first retry at 6893c0da still failed twice on WINBRAT. The already disappearing release subdirectory reported access denied, leaving only an empty root. Limit retries to these two observed Windows errors, with a final hard failure. No product or assertion changes.

At 982f67c1 two seconds of retries and an additional three seconds of observation still left the release subdirectory inaccessible in the same process. Collection and waiting for pending finalizers immediately released it. The fixture intentionally interrupts recursive enumeration on a corrupt copy. Replace retries with finalization in the isolated test process before deleting the installation tree. Leave the failure-relaunch fixture, production code and strict delete unchanged.

## Final verification

PR #830 at 22cf2fdd passed 12 checks. Hosted Windows passed 6088 and skipped 53. Linux passed 5810 and skipped 126, plus one isolated screenshot. Three separate publisher fixture runs succeeded with no leftovers. WINBRAT passed 6218 tests with 53 skips, including all 29 screenshot and visual tests, 9 headless GUI tests and 6 maintenance cases. Preflight showed 8 logical processors, CPU 1%, 3906 MiB available RAM, 717 MiB pagefile used and 126 GiB disk free.

The squash commit `acc8084165184d013bbde536d0fb2b051b031ce3` has the same tree. All 9 main checks passed. A clean Release build with SDK 10.0.404 and a second full WINBRAT run on that commit passed 6218 with 53 skipped. Preflight showed CPU 9%, 3893 MiB free RAM, 732 MiB pagefile used and 125 GiB disk free. No conflicting jobs were running. Neon independently reviewed the accepted tree and candidate evidence. No release blocker remained.

Both immutable tags point to that commit. The candidate (491287822) went public at 14:26:22 UTC and stable (491354709) became Latest at 15:07:51 UTC on 2026-12-21. Each passed the exact-tag strict checks before and after publication, all 18 asset checks including both True Split driver bundles, and both Android emulator leak scenarios on API 28 and 34.

| GitHub Actions run | v2.53.2-r1 | v2.53.2 |
| --- | --- | --- |
| macOS | 50818279619 | 50824521547 |
| Linux | 50815362810 | 50824529167 |
| Android APK | 50815370237 | 50824536804 |
| Android leak suite | 50815384991 | 50826617300 |
| Windows packages and update | 50815392778 | 50824557603 |
| Tests | 50818291805 | 50824544135 |
| Draft integrity | 50821718107 | 50829679197 |
| Published integrity | 50822012293 | 50830083282 |
| APT and Pages | 50822012240 | 50830083832 |

Candidate runs 50815353966 and 50815377236 needed fresh runs after macOS capacity exhaustion and the Windows job time limit. In stable run 50824550634 the API 28 emulator did not expose a tunnel within 35 seconds. The unchanged suite passed both API levels on the next run. No assertions were relaxed.

WINBRAT used the documented on-VM post-ship script. Visual, strict CI and release inventory checks ran separately. Preflight for candidate, update and stable found no competing jobs, CPU 0/0/2%, available RAM 3867/3567/3756 MiB, pagefile usage 732/732/771 MiB and free disk 123/124/123 GiB. Both clean installs passed two cold cycles each. The 2.53.1 ZIP matched its sidecar and release digest. The installed updater reached 2.53.2-r1 with helper completion, exact version, relaunch and receipt consumption. Two more cycles passed after the update. All six cycles passed proxy HTTPS and attributed UDP probes. Lifecycle scans found zero errors. UI Automation confirmed Auto-select on connect after the update and on stable. Cleanup confirmed no tunnel or core process. Baseline downloads and the task workspace were removed and the worker released.

All 18 public download URLs returned HTTP 200. The Android page resolves the Latest ARM64 APK. APT served 2.53.2 with the expected DEB digest. Homebrew notification 50830083356 and tap update 50830184518 succeeded. The cask version and DMG digest matched stable. Both build guides use version placeholders.

The failure and recovery cases used controlled tests. The live checks used the lab subscription. They do not establish which server the reporter selected, why it stopped responding, or whether the same outage still exists on the original network.

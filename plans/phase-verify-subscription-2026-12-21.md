# Verify subscription connectivity for 2.53.2

## Why and scope

The Windows 2.53.1 report shows a split subscription accepting startup while the selected proxy times out. The delayed check kept that exit. The diagnostic does not record how the server was chosen. The original retention policy in 82db7456 prevents a single false alarm from disconnecting a working route.

## Approach and invariants

Check subscription startup and live replacement through the actual proxy. Reuse verified selection and bounded retry for automatic choices. Keep explicit pins, chains, cancellation, rollback, custom profiles and strict-mode constraints intact. Review StartupPipeline, AcceptedTunnelInfo, VpnEngine, desktop selection and their regression tests. No changes to subscription data, user rules or public UI bindings. Roll back by reverting the scoped change and cutting a fresh patch.

## Verification and outcome

1. Release build pending on hosted CI.
2. Loopback proxy failures, automatic retries, live replacement and full suite pending.
3. Documentation and ledger in progress.
4. Independent source review requested. Check concurrency, cancellation, failure handling and coverage.
5. Fixed Windows candidate deployment, update, connection and lifecycle verification pending.
6. No mechanical extraction. Check existing binding and integration gates.

The report confirms a bad readiness decision. It does not prove a specific network outage cause or a particular picker action.

## Source review

The first retained stable tag containing the retention rule is v2.45.0. Neon independently traced the Advanced legacy pool bypass, cold-start false positive and missing check on Apply. The archive alone cannot prove which picker action occurred. A separate narrow review request exceeded its provider message limit.

The fix uses the installed proxy for subscription startup and before replacement commit, with the dedicated DNS tunnel probe retained. Eligible legacy Auto selections enter the verified retry and recovery path. Manual pins stay scoped. Tests cover two failed HTTPS targets despite a working direct connection, cancellation, recovery through the second target, unavailable pools and rollback. Source checks and diff whitespace passed. Hosted build, runtime tests and release checks remain pending.

## PR 830 follow-up

All twelve checks passed at f5c0da27. Linux passed 5808 with 125 skipped, Windows passed 6085 with 53 skipped. WINBRAT preflight had 8 logical CPUs at 0% load, 3331 MiB free RAM, 619 MiB pagefile used, 129 GiB free disk, no competing compiler or test jobs and an existing isolated SDK 10.0.404. Clean Release build and all 52 focused, headless and visual tests passed.

Independent review found an additional service and CLI case. SubscriptionResolver flattens legacy subscriptions into generated settings while preserving their origin in the session snapshot. Check that origin after resolution for startup and live replacement. Regressions use the actual resolver, the session copy and an unrelated manual profile. Repeat verification on the new revision.

## Windows fixture cleanup

At 6dd66bb5 all 12 hosted checks passed, including Windows 6088 passed / 53 skipped and Linux 5810 passed / 126 skipped plus the isolated screenshot. Neon found no remaining blocker in the product diff. WINBRAT had 8 logical CPUs at 3%, 3368 MiB RAM free, pagefile 687 MiB used, 128 GiB disk free, no conflicting jobs and SDK 10.0.404. The Release build passed. Full run had 6217 passes, 53 skips and one failure at the final recursive cleanup of Test-WindowsUpdatePublisher.ps1. The maintenance subset reproduced the failure. Three isolated fixture runs all printed the final success marker before the cleanup failure and left empty directories. Limit the change to transient directory-not-empty failures in the two fixture cleanups. Retain all publication checks and propagate persistent cleanup failures. Repeat the fixture and full tests.


The first retry at 6893c0da still failed twice on WINBRAT. The already disappearing release subdirectory reported access denied, leaving only an empty root. Limit retries to these two observed Windows errors, with a final hard failure. No product or assertion changes.

At 982f67c1 two seconds of retries and an additional three seconds of observation still left the release subdirectory inaccessible in the same process. Collection and waiting for pending finalizers immediately released it. The fixture intentionally interrupts recursive enumeration on a corrupt copy. Replace retries with finalization in the isolated test process before deleting the installation tree. Leave the failure-relaunch fixture, production code and strict delete unchanged.

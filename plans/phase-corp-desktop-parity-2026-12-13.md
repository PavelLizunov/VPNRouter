# Corp desktop parity and coordinated releases

## Why and what

The owner requested parity with Standard on Windows, Linux and macOS, and
coordinated releases alongside Standard Windows, Linux, macOS and Android.
Business fac70605 still reports 2.51.2, the version already offered on
November 25. Standard 48a664fb contains later runtime and packaging fixes.
The last broad Business sync used 6538682b. There is no Corp Android target.

## How

Integrate current Standard runtime changes into the Business source. Preserve
BusinessWindow, signed policy, server selection, separate settings, Windows
updates and external provisioning. Exercise all three desktop targets in CI.
Coordinate the Standard release tooling separately on main. Bind the seven
builds to one version and verified source, gate publication on all artifacts,
keep employee credentials out of build inputs and preserve historical releases.

## Risk and rollback

High risk in firewall lifetime, transport parsing, provisioning, permissions,
package identity and cross-edition upgrades. Revert the integration and release
tooling separately if needed. Preserve the existing feed and immutable tags.
No production deployment, tag, merge or release is requested here.

## Verification

1. Build - pending exact-source hosted jobs for desktop and Android.
2. Tests - pending shared runtime, Corp policy and package checks.
3. Documentation - pending supported targets, provisioning and release guide.
4. Review - pending correctness, lifetime, tests and security self-review.
5. UI - pending isolated rendering and dedicated WINBRAT availability.
6. Integration - pending version, platform, asset and failure-path checks.
   Mechanical split characterization is inapplicable.

## Outcome

Planning only. The existing public Windows Business archive matches its
manifest SHA-256. Its native core is 1.14.4-vpnctl.3. This work needs the
Standard 1.14.7-vpnctl.1 pin. Runtime acceptance is separate from compilation.

## First implementation submitted to hosted CI

PR #816 ports bounded caches and telemetry (02b72c44), Wintun recovery
(9be9b00a), pre-retirement Windows protection (b7d343b1) and VLESS URI
rejection from e02b6e2d. Preserve Business policy ownership across these
changes. Adopt the managed macOS helper, launch-bound stop, isolated settings
and launch-specific acknowledgement. Align the desktop native runtime with
Standard 48a664fb. Add three native package jobs with synthetic release
stamping, PE edition/resource checks and SHA-256 sidecars. The Windows public
feed is unchanged. Unix delivery uses administrator-managed archives.

Baseline 7e4600a5 passed nine checks. Static verification covers YAML, XML,
Python syntax, shell syntax, native pin equality and whitespace. Independent
review is unavailable under the owner routing rule. Self-review found the
old macOS path assumed a user-writable log file for acknowledgement. The
managed launch consumes only a marker from the owned launcher instead.
Package CI, full runtime acceptance and the Standard publication gate remain
pending. No physical device or live deployment is claimed.

## CI repair for 11aa620c

All three native package jobs finished successfully, including the two
Windows package identity checks. The Windows policy job passed 736 tests.
Ubuntu reported one policy failure outside the available log tail. The
equal-length test still selected the old binary on non-Windows Business,
contrary to the new content check. Align its expected startup and probe paths
with the actual edition and retain a TRX on future policy failures.

The full suite TRX recorded 4,785 passes, two failures and 96 skipped cases.
Port Standard fixture correction 3679fd82 for the unbalanced nested array and
refresh the Windows cache key. The update exercise attempted a NaiveProxy
outbound that core 1.14.7-vpnctl.1 explicitly rejects. Remove the retired
Cronet download and use Standard's archive comparison, native feature checks
and rejection control. Preserve both Business native configuration tests.

Local syntax checks passed for YAML, the 12 PowerShell scripts and snippets,
and the three-entry JSON fixture. The cache key matches the build pin.
Recheck all affected jobs on the next exact source before promotion.

## Native launch verification

All 21 checks reported green for 54ca8bb1, including the repaired Ubuntu
policy and Windows update checks. Review of the exact upstream tag showed
that file logging and stderr use different prefixes. Cover the real packaged
core with a synthetic empty configuration on each native runner, without a
TUN, listeners or employee data. Match only the pinned elapsed-time format
on macOS and retain exact file matching elsewhere. Exercise stale, partial,
malformed and unrelated lines. This test runs unprivileged and does not
establish live VPN, OS helper authorization or hardware acceptance.

## Receiver retry fixture

The inbox retry test at cfc473b4 unexpectedly returned a new report ID.
Generating identical ZIP contents with file timestamps two seconds apart
reproduced distinct archive hashes. Reuse the same bytes for each retry
and assert duplicate status and receipt identity in both affected scenarios.
Keep production hashing and retention unchanged. Check the two local
synthetic HTTP fixtures and run the full receiver gate in CI.

Both focused tests passed locally. With a simulated two-second advance per
ZIP generation, both tests failed on the original source and both passed
after the change. The whitespace check passed. Hosted verification pending.

## macOS replacement launch test

The macOS package job at f98d5b44 passed the native startup exercise. Its
only failure was the simulated replacement with an identical configuration.
The SHA-256 of the empty fixture with stderr output matches the reported
digest. Prove that the first process cannot acknowledge the next launch
with either an unchanged or changed configuration, even with PID reuse.
Verify the distinct launch IDs, handles and private paths in both cases.
Keep production launch ownership and digest generation unchanged.

The four synthetic digest combinations and whitespace checks passed.
The replacement must also acknowledge its own fresh marker after the
canceled wait. Native tests run in hosted CI on the new revision.

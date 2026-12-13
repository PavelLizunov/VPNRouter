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

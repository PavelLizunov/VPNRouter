# Coordinated Standard and Corp releases

- Branch: dsh/coordinated-desktop-releases-20261213
- Base: 48a664fbc5cb3ad4d62e657309045dab4ce4f3e5
- Dependency: [Corp packaging PR #816](https://github.com/PavelLizunov/VPNRouter/pull/816)
- Risk: HIGH. Tag immutability, release integrity, public archives and update channels.
- Rollback: stop at the draft on any discrepancy. Revert the tooling before a
  new candidate if needed. Never rewrite existing tags or replace assets.

## Why

The owner needs one release for Standard Windows, Linux, macOS and Android
and Corp Windows, Linux and macOS. The Standard coordinator currently
accepts only its own 18 files. The separate Windows Business distribution
has lagged behind. A complete release must require both editions together.

## What

Extend .github/scripts/prepare_release.py, build and integrity workflows,
tools/post-ship-verify.ps1, contract tests and the release procedures.
Keep the 18 Standard files and add three shared Corp archives with their
three SHA-256 sidecars. Preserve the ability to verify historical releases
with their original inventory. Retain the existing Standard updater names,
signing gates, private enrollment and stable-only Windows Business feed.
Exclude Corp Android, employee data, live deployment and tag or release
creation during development. A public package and an installed update are
separate milestones.

## How

1. Resolve the accepted business commit before a new candidate. Bind it to
   the Standard source in the annotated tag. Reuse that immutable pair for
   resumption and stable rebuilds. Reject missing tooling or core pin drift.
2. Dispatch the three native Corp builds at the same time as the Standard
   jobs. Use a read-only workflow, exact source and full tag version.
   Reject unrelated runs, mismatched attempts and incorrect archives.
3. Stage only verified shared packages into the same GitHub draft. Require
   exactly 24 files for new releases. Verify names, contents, hashes and
   source binding before handoff and after publication. Fail closed on any
   missing variant. Preserve previous tags and the separate updater policy.
4. Exercise success, failure, retry and promotion paths with synthetic data
   and no release writes. Document the seven targets, current update paths
   and prerequisites. Inspect how the separate feed consumes stable builds.

## Verification

1. Build - BLOCKED pending hosted CI. Native Windows x64, Linux x64 and
   macOS arm64 Corp package checks passed at 184c7d45 in #816.
2. Tests - BLOCKED pending release contracts, mocked coordination, exact
   inventory, integrity, post-ship checks and the hosted solution suite.
3. Documentation - BLOCKED pending release strategy and procedure updates.
4. Review - BLOCKED pending correctness, exposure and recovery review.
   Independent delegation is unavailable under the owner routing rule.
5. UI - N/A. No client UI change or authorized ship in this phase.
6. Integration - BLOCKED pending dry runs with no production mutations.
   Mechanical extraction characterization is inapplicable.

## Outcome

Planning only. The dependency passed all 21 reported checks at 184c7d45.
It is ready for review and has not merged into business. Release preparation
must refuse an unaccepted Corp revision. No merge or publication performed.

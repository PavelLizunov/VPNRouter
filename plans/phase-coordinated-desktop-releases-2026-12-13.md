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

1. Build - PASS for the hosted Standard build at 4036cee6. Native Corp packaging
   passed in #816 at 184c7d45 for Windows x64, Linux x64 and macOS arm64.
2. Tests - PASS for 42 focused release tests, 15 PowerShell inventory
   cases and three strict gate cases. Hosted follow-up pending.
3. Documentation - PASS for release strategy, skills, guides, checklist,
   zone and signing instructions. Parsed the updated skill frontmatter.
4. Review - PASS for local correctness, artifact exposure and retry checks.
   Independent review unavailable under the owner routing rule.
5. UI - N/A. No client UI change or authorized ship in this phase.
6. Integration - PASS for offline fixtures and native archive inspection.
   Live publication and hosted tag dispatch have not been performed.

## Outcome

Partial pending hosted verification. [PR #817](https://github.com/PavelLizunov/VPNRouter/pull/817)
binds the accepted Business commit in the Standard tag, verifies the native
pins and stages three verified pairs into the existing release draft. Strict
CI checks every platform job. Publication and post-ship inventory now cover
24 assets. Existing tagged scripts retain their historical inventory.

The integrity reader passed on the three real 0.0.0-r1 smoke archives and
sidecars from #816. The synthetic coordinator refused Standard-only staging,
missing or replaced Corp bytes, an incorrect tag binding and mismatched
receipt data. Windows inventory checks caught the missing platform and
wrong event. Updated timestamp handling preserves the exact GitHub text on
PowerShell 7. Workflow YAML, embedded Python, shell syntax, PowerShell parsing
and whitespace checks passed.

The provisioned Windows Business client accepts only a stable manifest and
same-origin package. Its separate server has not changed. Unix delivery is
administrator-managed. No private input, live feed update, remote install,
merge, tag or release was used. Merge #816 before using this coordinator.
Check the actual tag dispatch during the next authorized candidate.

## Implementation baseline

All seven checks passed on 5efd6c97. The Windows post-ship downloader uses
VPNRouter-* and the strict CI script has a fixed workflow registry. Update
both alongside preparation and integrity to avoid an unverified Corp path.
Historical releases use the verification scripts from their tagged trees.

## Stable Windows Business feed

All seven checks passed at 4036cee6. The public Windows Business manifest
still offers 2.51.2 and ten older stable versions. The client admits only
same-origin downloads. Coordinate the approved stable publication and its
feed update in one operator command. Bind it to the verified draft inventory
and check access before publication. Require public Latest and the same
verified bytes before atomically switching the feed. Retain rollback entries
and refuse overwrites, concurrent changes, version downgrades and candidates.
Test with synthetic releases and a temporary directory on the local machine.
No production release, SSH deployment or infrastructure change is authorized
in this development phase.

The stable preparation command prints a fingerprint of the verified release
ID, both sources and the asset inventory. The stable publication command
rechecks it before publication and before advancing the feed. It checks
public HTTPS content, preserves up to 12 rollback offers and refuses to
replace an existing archive or publish over a newer or withdrawn release.
The feed host receives only the static file operation and the verified
public payload via an operator-supplied SSH alias.

All 42 focused release tests passed. Linux fixtures executed the actual
file operations in temporary directories with simulated GitHub and HTTPS
responses. An interrupted run kept the old manifest and converged on retry
with one publication. Concurrent changes, corrupt transfers, missing or
changed assets, candidate versions and stale drafts failed closed. A
read-only HTTPS fetch of the current public manifest parsed 10 previous
offers. An in-memory example retained those and added the current offer.
No live SSH connection, host write or tag dispatch was attempted.
The combined command requires the existing trusted SSH alias and write
access at the next authorized stable cut. The two systems cannot commit
atomically. A delivery failure after publication requires the same command
to be retried with the original fingerprint.

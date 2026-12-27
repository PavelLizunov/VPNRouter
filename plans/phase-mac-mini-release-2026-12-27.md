# Standard releases on the Mac mini

- Owner: VPNRouter maintainers
- Branch: dsh/mac-mini-release
- Base: 11e05b20556bceca9567bd800455e09421fa95b6
- Roadmap: release preparation latency
- Risk: high. Published binaries and release provenance depend on this path.
- Blast radius: Standard release preparation, macOS packaging and operator guidance.
- Rollback: select hosted macOS before staging. Preserve immutable tags. Resume
  only matching drafts and reconcile partial uploads before any further writes.
  Revert through a reviewed PR for subsequent releases.

## Why

The first 2.54.1 candidate took 22 min 42 s from initial command to public
release. A hosted macOS run was cancelled while waiting for capacity. The
owner requested a Mac mini build and the same measurement for 2.54.1-r2.
The owner also wants one request to cover the whole requested delivery.

## What

Prefer the enrolled Mac on the release controller. Keep a hosted path,
an exact tag and accepted commit, all workflow checks, the 18-file contract
and the previous Latest stable. Never run public PR jobs on the private
worker. Keep credentials off the worker. No client changes or stable cut.
Unknowns include private SDK availability, packaging in isolation, transfer
time, queueing and draft visibility. Preserve stop points in owner requests.

## How

1. Align project guidance with the requested outcome, including its merge.
2. Provision a private pinned SDK alongside the existing Mac SDK. Isolate
   per-run files, check resources and run the native checks on that Mac.
3. Bind evidence to the tag, SHA and draft. Check failures, recovery, hosted
   fallback and visibility lag. Never repeat an ambiguous write.
4. Review, check and merge. Time the first command through public visibility,
   including retries. Record post-publication checks separately.

## Verification

1. Build: Release solution in CI and packages at the accepted tag.
2. Tests: orchestration regressions, native Mac tests, full hosted suite,
   independent integrity and published downloads.
3. Docs: linked guidance, scoped authority, fallback and recovery.
4. Review: independent correctness, test coverage and worker isolation.
5. UI: no changed screens. Run the shipped WINBRAT connection and log checks.
6. Characterization: no mechanical split. Compare the complete asset contract
   and elapsed wall time with the first candidate.

## Outcome

In progress. Base CI passed 12 checks. No open P0 or P1. Mac preflight at
18:47 UTC on 2026-12-27 found 10 CPUs, load 1.25/2.06/2.16, 16 GiB RAM,
59% available by memory pressure, 1536/3072 MiB swap used, 12691 MiB free
on APFS, no competing build jobs, Apple SDK 26.5 and .NET 8.0.125 only.

The private .NET 10.0.404 SDK matched the SHA-512 from Microsoft's release
metadata. The system default stayed on 8.0.125. Before the private restore
at 18:57 UTC on base 11e05b20, the 10-core Mac showed load 1.80/1.80/1.92,
69% available by memory pressure, 1588 MiB free plus 3733 MiB inactive,
2627/3072 MiB swap used, 26304 MiB free APFS and no competing build jobs.
Apple SDK 26.5 and the isolated .NET 10.0.404 were available.

The direct public fetch on the Mac ended early. A single Git snapshot from
the controller checked out the expected 11e05b20 in the sandbox. Before
that restore the Mac reported load 1.08/1.42/1.68 on ten CPUs, 70% free by
memory pressure, free/inactive/speculative 70/5570/91 MiB, 2547 of 3072 MiB
swap used and 26302 MiB free on disk. No competing jobs. SDKs unchanged.
Four large downloads ended early during restore. Retained complete packages
only and obtained the four from the official feed through the controller.
The interrupted restore was not counted as a pass.

Fresh restore at 19:16 UTC, same SHA and SDKs, load 1.62/1.59/1.63, 70% by
memory pressure, free/inactive/speculative 451/5293/53 MiB, 2499 of 3072
MiB swap used, 36949 MiB free, no competing jobs. A new checkout restored
Core in 2.77 s and App in 5.69 s. Checked the generated project assets file.
The private feed now has 34 packages. The bundled runtime matched the
packager pin. A second preflight during restore reported busy as intended.

The local orchestration suite passed 80 checks with one dpkg-only skip.
The previous public ZIP matched its sidecar, bundle identity and version.
A simulated failed hosted test caught the original poll order before the
fix. Replay with the test checked first prevented staging. Native release
build, CI and publication evidence will follow on the exact revision.

At 19:18 UTC the same base and SDKs on the Mac passed the helper contract,
eight installer transaction cases and an isolated ARM64 publish (129 MiB).
Preflight on ten CPUs gave load 2.53/2.12/1.84, 70% free by memory pressure,
3831 MiB free plus 3562 MiB inactive, 2499/3072 MiB swap used, 36953 MiB
free APFS and no competing jobs. The first image fixture failed when
hdiutil attempted to access /Volumes. On the same host, load
2.03/1.98/1.83, 69% free, 2483/3072 MiB swap used and 36931 MiB free, a
mount-free HFS+ conversion passed verification. Read-only mounting of
that synthetic image confirmed executable bytes, mode and symlink target.
The test mount was removed. No access to external volumes was granted.

Three independent reviews of tree 6db10979 confirmed preflight timeout,
cancellation, temporary path, interrupted staging, draft and run identity
issues. See the MAC entries in the ledger. The new uploader addresses
the original draft ID and retains local evidence on ambiguous results.
The Mac now observes controller EOF. A test with an isolated sleeping
child through both SSH hops at 19:24 UTC left no process or job directory
and the build lock was free. Ten CPUs, load 1.59/1.80/1.78, 69% free,
2475/3072 MiB swap used, 36931 MiB disk and no other build jobs.
The controller's repository-local builder preference is mini.

Recheck of tree 2c755687 confirmed the timeout and partial-upload fixes.
Aligned the candidate skill with the preflight fallback. The final local
orchestration suite passed 82 tests with the dpkg-only skip. Seven deliberate
changes in isolated copies were caught, including a changed draft ID,
partial staging loss, release substitution and stale workflow selection.
Workflow and shell syntax, documentation links, skill metadata and the
open-defect gate passed. The methodology scan still reports the same 16
Android category omissions recorded on the base. No Android test was
changed. Exact revision CI, publication and VM results belong in the PR.

CI on 5cff7c94 failed two release contracts in run 52160114536. The Linux
test result names the same stamp and macOS upload contracts as the two
Windows groups. The combined Windows job reports their failure. Restore
the explicit guards, distinguish the hosted upload from a mini import
and verify that a mismatched checkout cannot reach the version file.

PR #884 now checks the receipt exclusion on the hosted upload and the
paired checkout and tag on GitHub. The orchestration suite passed 83 cases
with only the dpkg skip. Three isolated changes removing the tag or either
checkout check failed the intended assertion. A shell fixture exercised
the actual upload step. Only the matching draft accepted all four files.
Failed fetch, moved tag, published release and absent draft all stopped.

## Follow-up on the first private image

PR #884 passed 14 checks. On b4a3a348 the accepted main passed 13 checks.
The first preparation started at 22:25:21 UTC on 2026-12-27. The private
Mac built and transferred the packages in 100.3 s. Hosted integrity run
52181863516 stopped the draft of v2.54.1-r2. The image contains the correct
library, but 7-Zip exposes the versioned HFS+ volume in its member path.

In dsh/mac-dmg-integrity change the reader and its regression fixture only.
Check both real layouts, ambiguity, wrong paths, different bytes and missing
or wrong versions. Keep inventory and hash checks first. Do not mount, write
archive members or bypass verification. Leave the failed draft and tag intact.
Use v2.54.1-r3 for the corrected workflow. Report that candidate's elapsed
time and the total from the first attempt separately. Verify the published
files, Latest stable, APT and WINBRAT after publication.

The original reader accepted r1 and reproduced the r2 failure. The updated
workflow read both real DMG/ZIP pairs with 7-Zip 26.06. A rehashed ZIP with
different bytes and a wrong version were rejected. The embedded fixture
caught four deliberate changes to the path and equality checks. Independent
review reproduced both layouts and checked missing and duplicate entries.
The preparation suite passed 83 tests with one Debian-only skip. Workflow
syntax, diff and open P0/P1 checks passed. CI and release results will be
recorded on the PR. No app code, screens or public API changed.

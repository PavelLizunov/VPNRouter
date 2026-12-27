# Verify release artifacts while other jobs finish

- Branch: dsh/release-prep-latency
- Owner: Standard release maintainers
- Base: a41cb1a7418bce724f14f345d5a8bae99b5c658a
- Risk: high. Stale results or losing a download failure could approve an incorrect draft.
- Scope: `.github/scripts/prepare_release.py`, its tests in
  `.github/scripts/tests/test_release_preparation.py`, the release strategy
  and the task records. No changes to packages, CI job definitions or the app.
- Recovery: resume a transient failure from the clean, original tagged
  commit. If that is unsafe, stop for reviewed recovery. A revert applies
  to future tags only. Never move a tag or replace an uploaded file.

## Why

On v2.54.0 the [last test](https://github.com/PavelLizunov/VPNRouter/actions/runs/52009429639)
finished at 21:40:08 UTC. [Draft integrity](https://github.com/PavelLizunov/VPNRouter/actions/runs/52013123172)
started at 21:44:34. The 266 s gap includes other preparation and possible
operator delays. It is not a measurement of download time. The command
currently waits until every job has passed before downloading three large
platform artifacts one by one.

## What

Start bounded, read-only work for macOS, Linux and Android on successful
completion of each exact build. Keep the Windows upload in the foreground.
Do not change user-facing commands, permissions, tag and signing checks,
the required test set, workflow triggers, product code or publication.
Verify all 18 files including checksums against a fresh draft before
dispatching the independent integrity check. Reject invalid, failed, stale
or missing evidence. Keep staging, retries and temporary files isolated.

## How

1. Measure the existing read-only verification of retained v2.54.0 artifacts.
   Do not dispatch workflows or upload, execute, or publish a package.
2. Overlap independent reads with waiting for tests and compare results.
   Inspect exact-run identity, signing, cancellation and the last draft read.
3. Exercise out-of-order completion, failures, retries and draft substitution
   in a controlled test harness. Measure the new downloads on the same input.
   Separate timings from estimates for a future release.

## Verification

1. Build: BLOCKED until the PR commit runs the hosted Release build.
2. Tests: PASS for the focused orchestration checks below. Full Linux and
   Windows suites and release contracts depend on the hosted PR run.
3. Documentation: PASS. Updated the [release strategy](../docs/release-strategy.md)
   and recorded measured limitations below.
4. Review: PASS. Three independent reviewers checked correctness,
   concurrency and tests, then rechecked the fixes.
5. UI: N/A. No user interface or live deployment changes.
6. Characterization: PASS for the four retained artifacts on the same
   successful attempts and published files. No live release exercise.

## Outcome

The command checks macOS, Linux and Android in two download slots and
reserves a third for Windows while it monitors the other jobs. Only the
foreground path stages Windows files. Download errors stop preparation.
A fresh draft snapshot must match the exact inventory and all verified
bytes before dispatching integrity. Check the run attempts before and
after integrity to reject retries that invalidate the collected results.

Read-only measurements used the retained first attempts of
[macOS](https://github.com/PavelLizunov/VPNRouter/actions/runs/52009416278),
[Linux](https://github.com/PavelLizunov/VPNRouter/actions/runs/52009421321)
and [Android](https://github.com/PavelLizunov/VPNRouter/actions/runs/52009425395)
from v2.54.0. All 12 files matched their sidecars and the published digests.
With all three attempts already available, the old code took 240.703 s.
The first concurrent prototype took 138.016 s. With cancellation enabled
it took 157.597 s. These are individual transfer and verification timings
on the same network. They exclude API polling, Windows staging and publication.
An actual release can overlap these reads with tests. Network speed,
workflow queues and the order of completion will affect the total.

Two separate read-only runs also included the
[Windows artifact](https://github.com/PavelLizunov/VPNRouter/actions/runs/52009439094).
The first took 139.081 s with a foreground Windows download, the second
145.447 s with a dedicated Windows slot. Both matched all 18 published
files. The timed code used captured successful runs and an in-memory
draft with the published digests. Only the four named downloads were
allowed. Rechecked the tag, six real run attempts and published inventory
outside the timed block. No release assets or GitHub state were changed.

The read-only control had 32 logical CPUs, load 0.38/0.29/0.26, 50 GiB
available RAM, no swap used of 19 GiB and 248 GiB free disk. No conflicting
builds or downloads. Python 3.14.10 and GitHub CLI 2.106.0 were available.
No SDK, build, package or application run was needed for these probes.
An interrupted real download stopped after 1,276,901 bytes. The child
exited and its private directory and partial ZIP were removed.

Sixteen focused orchestration checks passed, including failure, cancellation,
overlapping downloads, signing, replaced bytes, retry and resume cases.
In an isolated copy the checks detected all ten intentional changes to the
retry, transfer, cleanup, checksum, draft comparison and concurrency guards.
Three reviewers examined the staged changes. Reproduced and fixed a late
test retry reporting success, a blocked poll during a Windows download and
an interrupt returning before child exit. Corrected the recovery guidance.
The second review covered all seven attempts, concurrent failures, timeouts
and process exit before cleanup. The interruption checks used Linux.
Windows and macOS were not used as hosts for the preparation command.
See the RELEASE-PREP entries in the [ledger](OPEN-DEFECTS.md).
Record the final SHA and full hosted results in the pull request.

## Live measurement on 2026-12-27

Measure the first preparation command through GitHub publication of
[v2.54.1-r1](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.54.1-r1)
at `fdb852da981810648a6f62d7dcd968e136a0fd92`. Include retries, keep the tag
and all uploaded files, and count concurrent work once. Times below use UTC.

Preparation started at 16:47:25.514. The first draft lookup failed. The
command resumed against the same draft 59 s after the initial launch.
Windows, Linux and Android had all 14 files uploaded by 16:57:01.
GitHub cancelled the first [macOS job](https://github.com/PavelLizunov/VPNRouter/actions/runs/52140189882/attempts/1)
after 15 min without a runner. Only macOS needed a second attempt. Its
first step started at 17:04:16, 7 min 15 s after the other files were ready.
The workflow finished at 17:06:38. [Draft integrity](https://github.com/PavelLizunov/VPNRouter/actions/runs/52142668059)
started at 17:08:36. The gap was 118 s, down from 266 s on v2.54.0.
These two observations include network and operator delays.

GitHub published at 17:10:07, about 22 min 42 s after launch. All 18 public
files matched. Strict checks passed before (15) and after (17) publication
without waivers. [Integrity](https://github.com/PavelLizunov/VPNRouter/actions/runs/52142860848)
and [APT validation](https://github.com/PavelLizunov/VPNRouter/actions/runs/52142860782)
finished by 17:11:06. Latest and both signed APT indexes stayed on 2.54.0.

The separate WINBRAT check took 6 min after worker setup. The screenshot
test, all hashes, both True Split bundles, two HTTPS and UDP connection
cycles and cleanup passed. No errors in 155 entries. Released the worker.

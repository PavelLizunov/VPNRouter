# Verify platform archives in parallel

- Branch: dsh/ci-release-downloads
- Base: a7316a96b0fc90284ea7259736f2ff6cfecb50da
- Risk: medium. This is a release gate. Three simultaneous downloads need more peak disk space and share bandwidth.
- Rollback: revert this PR to restore the sequential loop.

## Why

The draft helper downloads the macOS, Linux and Android workflow artifacts in series
after waiting for the builds. A read-only replay of the three v2.54.0-r4 archives
took 273.52 seconds in series and 185.67 seconds with three transfers. This measured
network time including metadata, sizes and archive digests, without extracting or running the payloads.

## What

Limit changes to verify_platform_assets in .github/scripts/prepare_release.py and its tests.
Keep each artifact tied to its successful run and attempt. Preserve the exact expected
file set, sidecars, draft digests, tag, signing and inventory checks. Do not parallelize
writes, change Windows staging, create a tag or start a release.

## How

Verify the three independent downloads in separate temporary directories. Join all work
and propagate failures before any later step. Use a synchronization barrier in fixtures
to prove concurrent progress and check cleanup for success and partial failure.

## Verification

1. Build - existing Release solution check on GitHub.
2. Tests - focused Python fixtures, release contracts and hosted suites.
3. Documentation - record measurements, test outcomes and rollback here.
4. Review - check failure propagation, cleanup, identity, and scope.
5. UI - N/A. No UI or shipped binary changes.
6. Characterization - compare the same three inputs, including the existing single-platform case.

## Outcome

The three platform checks now run in a bounded pool. The enclosing function
joins them before returning and raises on any failure. The existing GitHub
command, timeout, run identity, attempt, per-file verification and draft
comparison are unchanged. No release writes run in the pool.

A read-only replay used the same published v2.54.0-r4 workflows (51868250703,
51868255604, 51868260403) and all twelve published digests. The old function
took 303.46 s and the new one 162.32 s, including download, extraction,
sidecars, per-file verification and cleanup. This is one paired measurement
on this connection, independent of the earlier transfer-only measurement.
It excludes staging, signing and the final release workflow.

The new overlap test failed on the serial loop. The platform tests passed,
including interruption of each individual transfer, separate directories,
and rejection of missing or substituted assets. Independent review tested
each of the twelve digest mismatches and ordinary process-group Ctrl+C with
stubs. A signal directed at Python alone can still wait for a worker up to
the existing timeout. The CLI is normally interrupted as a process group.
Keep the established download command and cleanup behavior in this change.

See [PR #874](https://github.com/PavelLizunov/VPNRouter/pull/874) for the
hosted checks, final revision, timings and 30-day projection. No production
deployment or release is part of this comparison.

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

Control run pending. This branch only measures and verifies existing artifacts.

# Run the .NET suites on isolated parallel workers

- Branch: dsh/ci-test-shards
- Base: a7316a96b0fc90284ea7259736f2ff6cfecb50da
- Risk: medium. Incorrect partitioning or a skipped worker could hide a failing release check.
- Rollback: revert this PR independently to restore the previous scheduling and checks.

## Why

The last 50 successful first attempts of dotnet test took a median 845.5 seconds. The Windows job took 838 seconds, including 772 seconds for a single test invocation. Linux took 325 seconds. See Actions run 51979817446.

## What

Partition test.yml by observed test costs. Give heavy groups separate hosted machines. Keep a complementary group for all new tests. Run the CLI and installer check outside the test bottleneck. Keep per-machine xUnit serialization, both operating systems, the existing screenshot exclusion, Linux fixture, HTTPS check, test reports, Windows screenshots, hang protection and release job names. Do not change the product, release scripts or runner provider.

## How

Use a single definition of the partitions in .github/scripts. Check inclusion, disjointness, new tests, missing groups and failure propagation. Compare pre/post per-platform discovery and results on the same test tree. Inspect the final checks, artifacts, queue and runner time. Reassess group sizes if one dominates.

The four unpinned rollback cases failed together in run 51987784767 and passed in three controls with the same tests. The fixture calls the real rollback code with the ambient configuration. Give that fixture a private empty data directory under its existing temporary root and restore the prior location on every exit. Leave the separate pinned scenarios and application checks intact.

## Verification

1. Build - hosted Release check on the head of #870.
2. Tests - targeted checks below and hosted suites on #870.
3. Documentation - brief and CI-TEST-SHARDS recorded.
4. Review - check correctness, failure paths, concurrency and coverage before handoff.
5. UI - N/A. No user interface change or release. Preserve existing screenshot gates.
6. Characterization - compare the original checks, artifacts and measured timings with the new run.

## Outcome

Split the slow Windows suite across seven independent machines and Linux across
three. Dispatch the Windows installer checks separately. The original required
job names now require the success of all their dependencies. Each shard validates
its matrix position and size and rejects an empty or skipped-only run. The
unnamed remainder runs all new cases by default. The unpinned rollback fixture
now owns an empty data directory and restores the previous one on every exit.

In the second attempt of 51987784767, four UpdateBackupTests cases also
stopped at the same protection before reaching the intended move or
compensation. Run 51993278523 reproduced those four failures and rejected
the Windows shard. Give each test a separate empty data directory, restore
the previous path on teardown and preserve the explicit config fixtures for
the pinned, unreadable, malformed and missing config scenarios.

The control passed 6,297 of 6,351 Windows cases and 6,122 of 6,252 Linux cases.
The remaining cases were existing skips. Compare the exact per-OS case and
outcome lists against a control with the same main test tree if main advances.
Check all seven screenshot files, the combined TRX report, HTTPS and the installer.

Three focused Python tests, actionlint and the scoped diff check passed.
Independent reviews covered partitioning, fixture prerequisites, screenshot
producers, required checks, and retry behavior. Both reviewers found the same
retention issue. Keep all Linux reports for 30 days and publish available
reports before enforcing a complete successful set. This duplicates the small
compressed Linux reports. Extra machines also increase total compute time.
The separate stress-test change in #871 overlaps this improvement.

See [PR #870](https://github.com/PavelLizunov/VPNRouter/pull/870) for the
hosted checks, final revision, timings and 30-day projection. No production
deployment or release is part of this comparison.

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

## Verification

1. Build - pending hosted Release checks at the PR revision.
2. Tests - pending targeted checks and the existing hosted suites.
3. Documentation - brief and CI-TEST-SHARDS recorded. Update the outcome with observed evidence.
4. Review - check correctness, failure paths, concurrency and coverage before handoff.
5. UI - N/A. No user interface change or release. Preserve existing screenshot gates.
6. Characterization - compare the original checks, artifacts and measured timings with the new run.

## Outcome

Baseline only. No implementation in this commit. The PR will distinguish measured elapsed
time from a 30-day projection and disclose any outstanding checks.

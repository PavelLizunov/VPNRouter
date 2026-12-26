# Start every stop and disposal stress participant without starving the thread pool

- Branch: dsh/ci-stress-barriers
- Base: a7316a96b0fc90284ea7259736f2ff6cfecb50da
- Risk: low. Changes the scheduling of two tests only. Preserve contention and cancellation.
- Rollback: revert this PR independently to restore the previous scheduling and checks.

## Why

In three recent main runs the two synchronized tests spent 62, 83 and 107 seconds on Windows, and 67, 80 and 104 on Linux. Pending thread-pool work cannot reach the barrier while existing workers wait. See Actions run 51981583326.

## What

In SingBoxManagerConcurrentStopTests and SingBoxManagerCleanupPathTests only, use dedicated long-running workers for the synchronous barrier. Keep all 100 stop and 50 disposal callers, shared manager, simultaneous release, exception propagation and final checks. Do not change production or global pool settings.

## How

Check the barrier and worker cancellation paths. Compare timings and outcomes of both tests on the hosted Linux and Windows jobs. Verify the rest of the suite and the installer and screenshot checks still pass.

## Verification

1. Build - pending hosted Release checks at the PR revision.
2. Tests - pending targeted checks and the existing hosted suites.
3. Documentation - brief and CI-STRESS-BARRIERS recorded. Update the outcome with observed evidence.
4. Review - check correctness, failure paths, concurrency and coverage before handoff.
5. UI - N/A. No user interface change or release. Preserve existing screenshot gates.
6. Characterization - compare the original checks, artifacts and measured timings with the new run.

## Outcome

Baseline only. No implementation in this commit. The PR will distinguish measured elapsed
time from a 30-day projection and disclose any outstanding checks.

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

1. Build - hosted Release check on the head of #871.
2. Tests - targeted checks below and hosted suites on #871.
3. Documentation - brief and CI-STRESS-BARRIERS recorded.
4. Review - check correctness, failure paths, concurrency and coverage before handoff.
5. UI - N/A. No user interface change or release. Preserve existing screenshot gates.
6. Characterization - compare the original checks, artifacts and measured timings with the new run.

## Outcome

Moved only the two synchronous barriers off the shared thread pool. The tests
still use one manager each, 100 simultaneous Stop calls and 50 Dispose calls,
followed by the state assertion and final disposal. A failed worker launch
cancels pending waits and all started workers are joined before cleanup.

The unchanged control (run 51987771547) passed both suites. The two tests
took 80 s and 27 s on Windows and 66 s and 2 ms on Linux. Independent review
checked cancellation, launch failure, cleanup and error propagation. The scoped
diff check passed. Compare these tests separately from the overall workflow
because they can move off the critical path once #870 is applied.

See [PR #871](https://github.com/PavelLizunov/VPNRouter/pull/871) for the
hosted checks, final revision, timings and 30-day projection. No production
deployment or release is part of this comparison.

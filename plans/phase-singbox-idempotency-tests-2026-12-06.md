# Consolidate idle sing-box lifecycle tests

- Base: `57d6cd361c176249dfc4313da7f5fec709f00ab3`
- Branch: `dsh/consolidate-singbox-idempotency-tests-20261206`
- Risk: Low. Preserve the existing assertions and shorten the Windows xUnit fixture by two facts.
- Rollback: Revert the test consolidation to restore the standalone facts.

## Why

The standalone idle `Stop` and `Dispose` facts repeat the first calls in the corresponding idempotency facts. The retained facts need to assert `Stopped` immediately after the first call to preserve that coverage.

## What and how

In `VPNRouter.Tests/SingBoxManagerStateMachineTests.cs`, move each first-call assertion into its idempotency fact, keep both second-call assertions, and remove the two standalone facts. Preserve the Windows guards, manager setup, implicit `Stop` cleanup and explicit `Dispose` calls. Leave the distinct leak-protection configurations outside this change.

## Verification

1. Build. Await the Release build in GitHub CI for the PR head.
2. Tests. Check the Windows CI suite for the two idempotency facts and inspect the Linux suite result. The Windows guard skips the lifecycle calls on Linux.
3. Documentation. Record the audit finding and the observed outcome in `plans/`.
4. Independent review. N/A for this scoped test-only consolidation. The lead supplied the audit evidence.
5. UI. N/A for these lifecycle fixtures.
6. Characterization. Compare both original call-and-assert sequences with the retained facts and verify every other test is identical.

## Outcome

Implementation and CI evidence pending.

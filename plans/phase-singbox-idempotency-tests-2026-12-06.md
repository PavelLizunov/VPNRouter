# Consolidate idle sing-box lifecycle tests

- Base: `57d6cd361c176249dfc4313da7f5fec709f00ab3`
- Branch: `dsh/consolidate-singbox-idempotency-tests-20261206`
- Risk: Low. Preserve the existing assertions and shorten the Windows xUnit fixture by two facts.
- Rollback: Revert the test consolidation to restore the standalone facts.

## Why

The standalone idle `Stop` and `Dispose` facts repeat the first calls in the corresponding idempotency facts. The retained facts need to assert `Stopped` immediately after the first call to preserve that coverage.

## What and how

In `VPNRouter.Tests/SingBoxManagerStateMachineTests.cs`, move each first-call assertion into its idempotency fact, keep both second-call assertions, and remove the two standalone facts. Preserve the Windows guards, manager setup, `using` cleanup in the `Stop` fact and explicit `Dispose` calls. Leave the distinct leak-protection configurations outside this change.

## Verification

1. Build. GitHub CI will run the Release build after the PR opens.
2. Tests. The GitHub Windows job exercises the two retained facts. The Windows guard skips the lifecycle calls in the Linux job.
3. Documentation. PASS. The ledger and this brief record the finding and its disposition.
4. Independent review. N/A for this scoped test-only consolidation. The lead supplied the audit evidence.
5. UI. N/A for these lifecycle fixtures.
6. Characterization. PASS. A source comparison verified each original single-call sequence is an exact statement prefix of its retained fact, with a second call and the original second-call assertion appended. All source outside the four original targeted facts matches the accepted base.

## Outcome

The fixture went from eight facts to six. The two retained lifecycle facts each assert `Stopped` after both calls. `git diff --check` passed. Build and test results will be recorded by GitHub CI on the PR. Reverting the test consolidation restores both standalone facts.

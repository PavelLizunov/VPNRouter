# Return CI capacity when a newer pull request revision arrives

- Branch: dsh/ci-cancel-superseded
- Base: 3024d18edcf016bf0580e9268a9b94f9e5928999
- Risk: low. Superseded revisions lose their unfinished reports. The current revision must still run every check.
- Rollback: revert the workflow concurrency block.

## Why

Within 30 days ending 2026-12-26 17:30 UTC, 48 completed first attempts across
29 identified PRs continued after a replacement SHA started its own workflow.
They consumed 14,584 worker seconds after the newer event. Examples include
runs 50809168417 and 50809431559 on PR #830. Thirteen further candidate pairs
lacked a conclusive same-PR match and were excluded.

## What

Change only the concurrency group in .github/workflows/test.yml. A first
attempt on a pull request may supersede a previous first attempt on that PR.
Keep different PRs, push runs, workflow dispatches, tags and explicit reruns
separate. Never group by branch name alone. No permission or job changes.

## How

Follow the per-PR cancellation pattern in T3 Code. Use a workflow-specific
prefix, PR number and an isolated fallback for other events and attempts.
Test representative event combinations, check the original job definitions
and verify the current PR revision on GitHub.

## Verification

1. Build - hosted Release solution check on this PR.
2. Tests - hosted suites and focused checks of event isolation.
3. Documentation - record observed overlap, estimate and limits here.
4. Review - check cancellation boundaries and last-revision behavior.
5. UI - N/A. No application or UI change.
6. Characterization - compare the complete jobs and triggers before and after.

## Outcome

Control only. Model cancellation with a 30 second delay and never count the
replacement's full duration as a saving.

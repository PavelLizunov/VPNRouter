# Desktop Auto-select tries the eligible subscription pool

Base: `957e9452`. Risk: medium. Desktop Simple and Advanced Connect share verified subscription selection and tunnel teardown.

## Why

The owner wants one Connect action to keep trying until a server connects or
the eligible subscription pool is exhausted. PR #787 permits only one
replacement after a verified server fails TUN readiness. Its shared
pre-verification batch deadline can also miss candidates later in a large pool.

## What and how

- Track failed start endpoints for the duration of one Connect action. Try a
  different verified endpoint only after Phase B and confirmed tunnel teardown,
  while the captured selection and routing settings still apply.
- Keep per-candidate probe deadlines. Automatic Connect can reach the end of
  its pool without a shared test deadline. Keep ordinary picker and category
  check budgets, manual pins, local startup errors and release scope intact.
- Keep candidate exhaustion, stale status events and rollback recording correct.
  One successful start ends the cycle. Roll back with a revert.

## Verification

- Hosted Release build and full CI on the exact PR head.
- Regression cases cover several TUN timeouts, success on a later candidate,
  exhaustion, duplicate endpoints, per-candidate bounds and a local failure.
- Review cancellation and stop ownership. Check Home status and 360 px
  screenshots in Windows CI. Live acceptance uses an authorized candidate.

## Outcome

The per-click retry loop shares a case-insensitive host and port exclusion
set. It reports subscription exhaustion separately from failed pre-connect
verification. The regression covers success on the fourth distinct endpoint,
four readiness failures, duplicate exclusion and a Phase A stop. Static
checks passed. Hosted verification is pending.

Hosted CI passed all eight checks at `d20cdf44`, including 5,414 Linux and
5,669 Windows tests. Independent review confirmed finite progress and kept
the rollback assessment scoped to one Connect action. An unconfirmed
teardown already completes that assessment and blocks another start. The
review follow-up distinguishes network interruption during verification from
pool exhaustion. The regression triggers a network change on the first
replacement check and expects the interruption message with no second start.

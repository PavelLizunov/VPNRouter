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

## Review remediation

The owner requested fixes for the four findings at `9fd949d8` and a release
after verification. Continue on PR #795. Risk is medium for Desktop start
ownership. Roll back the remediation commit if needed.

- Keep the Desktop retry loop the sole replacement owner during its verified
  startup attempts. Other callers and normal runtime recovery retain their
  existing behavior.
- Deduplicate equivalent outbound configurations, preserving distinct
  protocols and transports at a shared host and port.
- Reuse completed probe outcomes in one Connect click and one network epoch.
  Keep per-candidate deadlines. Do not cache probes canceled by early success.
- Revalidate the probe's network at the existing process admission point.
  An interrupted attempt must display the localized interruption state.
- Add regressions for overlapping Core/desktop retries, equivalent mirrors
  and distinct same-port routes, ranked probe reuse, and a network switch
  after a successful probe but before admission.

The six gates are exact-head Release build, focused and full tests, this outcome
and defect ledger, independent review of the patch, Windows visual and live
acceptance, and connection-lifecycle integration. A stable build follows the
verified candidate, asset, signing, and updater gates. Gate results are pending.

The owner authorized the merge of PR #795 after review and CI, publication
of `v2.52.0-r4` for verification, and the subsequent stable release after
the release gates. Published baseline assets confirm the same Android
package and embedded leaf signer in `v2.51.3` and `v2.52.0-r3`. Their
SHA256 sidecars match, and the APK manifests report version codes 2051003
and 205200003. Both payloads contain only arm64-v8a native libraries.
This is static eligibility evidence. The signed in-place ARM64 test with
settings retained stays open and must use the next candidate.

Independent review of `9fd949d8` confirmed the host-and-port exclusion and
repeated ranked verification. The planned fix retains full coverage of
eligible routes and reuses completed probe outcomes. A separate P2 records stale
connection status after the user changes intent mid-retry. A report about
adopting a new tunnel while a rollback assessment is pending has no confirmed
production event sequence yet.

The integrated patch releases Core selection ownership permanently at typed
readiness, keeps the post-start health check, and reports guarded launch
rejection through the existing stop path. It also clears the deferred
retry status when the intent changes and covers that path in the existing
Connect theory. Static diff checks and 18 release-preparation unit tests
passed. The independent patch review and hosted C# gates are pending.

The patch review found that localized status text did not identify a lost
retry and that caller-owned startup needed a retry after pre-start
rejection. The attempt now reports interruption at the invalidated intent
check. A typed Core rejection advances to the next eligible route only
after a confirmed stop. The regressions cover both transitions. The Windows
process-runner fixture now also exercises a network epoch change at the
actual final spawn admission and asserts no runner start.

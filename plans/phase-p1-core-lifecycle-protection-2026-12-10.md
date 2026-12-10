# Wave 2A core lifecycle protection

- Branch `dsh/fix-p1-core-lifecycle-protection-20261210`
- Base `a0d1d70257f4b6b9ad9d60833aa17928042a840e`
- Risk is high because runtime replacement and teardown share machine policy and a TUN lease.
- Rollback is a revert of the scoped changes after verifying the pre-change runtime behavior.

## Why

The v2.52.0 audit found that CLI and Service paths can mutate another session's policy, a preview can overwrite the rollback document, and a failed Apply can strand recovery or Headless readiness.

## What

Scope covers CLI start, Service watcher shutdown and firewall sweep, Core runtime replacement and committed policy, and Headless Apply. The Service settings loader, installer, diagnostics, conflict resolver, Android, and workflows are outside this wave.

## How

1. Hold an exclusive reservation for orphan firewall sweeps and use owned-session shutdown in watcher mode. Store previews at a distinct path.
2. Record confirmed retirement before the next launch attempt. Keep the lease through Apply and use the previous runtime's independent admission for rollback. An uncertain stop must not trigger a second launch.
3. Update Windows executable rules and DNS lockdown from accepted settings. Rejected candidates leave the previous policy intact.
4. Give Headless a typed Apply result. Preserve the readiness guard for an unchanged runtime, refresh it after rollback, and surface a lost tunnel through session state.

## Verification

1. Build and test via GitHub Actions at the PR head. No workstation build or test commands.
2. Exercise ownership, rollback, policy, and Headless transitions with fake processes, stores, and controllers.
3. Record verification evidence and defect disposition here and in the ledger.
4. Review lifecycle, concurrency, policy, and test coverage locally. Independent review belongs to the parent thread.
5. UI and live deployment gates are N/A for this task.
6. Check the public boolean Apply callers and typed Headless ABI against their existing contracts.

## Outcome

Pending implementation and hosted verification.

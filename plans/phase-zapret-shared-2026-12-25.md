# Share Zapret action, timer and refresh code

- Branch: dsh/zapret-shared-20261225
- Base: 97febad19f9138eeb9985458546a45cd81dbbc28
- Risk: A late tick or a changed restart guard could affect the other screen. Keep per-owner state, order and separate guard conditions.
- Rollback: revert this extraction alone. No data migration is required.

## Why

Both Zapret view models repeat the action loop, one-second timer and summary refresh.

## What and how

Extract the action loop first, then the elapsed timer and shared refresh logic in VPNRouter.App/ViewModels. Keep each screen, property name, platform guard, error, busy check, dispatcher and disposal path. Do not change strategies, services or the IPSet guard.

## Verification

1. Build - BLOCKED pending Release CI on the implementation.
2. Tests - BLOCKED pending focused and full CI results. Check both command paths, timer reset/disposal and the five summary notifications against the original code. Run Zapret and view model tests and the existing headless screenshot.
3. Documentation - PASS. No screen or setup changes.
4. Review - PASS. Independent review of tree ab7ace68 found no regressions.
5. UI - BLOCKED pending CI. Check binding names and the headless screen. No layout changes.
6. Characterization - PASS. Both sets of public members, commands, platform guards and cache lookups match the base.

## Outcome

[PR #848](https://github.com/PavelLizunov/VPNRouter/pull/848) shares the
action runner, per-owner elapsed timer, strategy formatting and summary refresh.
Each screen retains its own state, restart checks, logs and cache selection.
The timer ignores delayed updates from stopped probes, including after restart.

The planning revision passed all seven checks. Verified the binding names,
refresh order and platform branches by source comparison. Existing tests
exercise the two pages and their caches. A delayed timer callback was checked
by inspection only. See the implementation CI on the PR for runtime checks.
The cleanup ledger references the four separate changes in this release batch.

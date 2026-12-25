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
3. Documentation - BLOCKED pending outcome. No public contract change planned.
4. Review - BLOCKED pending independent review of the implementation.
5. UI - BLOCKED pending CI. Check binding names and the headless screen. No layout changes.
6. Characterization - BLOCKED pending comparison against the base.

## Outcome

Planning only. Rechecked the duplication on the accepted main revision.
Record the implementation and source comparison here and final checks on the PR.

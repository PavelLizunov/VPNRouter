# Desktop Home Auto-select parity

- Base: `57d6cd361c176249dfc4313da7f5fec709f00ab3`
- Branch: `dsh/desktop-home-autoselect-parity-20261207`
- Risk: Medium. The desktop view owns picker focus, scan cancellation, and saved-selection display.
- Rollback: Revert the desktop picker change and its corresponding regression assertions.

## Why

The owner reported that the Windows `v2.51.4-r4` Home screen still shows the
older server picker. The screenshot shows a repeated manual selection summary
and a clipped Auto-select checking line. In the released desktop tree the
entire picker, including Auto-select, is hidden when the list is collapsed.
Android commit `4c9db372` already separates that action from the disclosure.

## What

Bring the Simple Home picker in the shared desktop App up to the Android
interaction. Display one eligible Auto-select action directly below the source
row with the manual list both closed and open. Give its status room to wrap in
a narrow window. Keep the saved source visible and avoid its redundant second
summary in the manual panel. Preserve useful selection-unavailable feedback,
search, explicit manual selection, keyboard focus and Advanced picker behavior.
Keep the existing verified probe and persistence path, with no changes to the
network engine, Android, installer, Windows tools, or Omarchy shell plugin.

## How

Keep one owner for the Auto-select row and request. Separate its visibility
from manual list visibility and exercise the existing guard paths when search,
candidate eligibility, or the active view changes. Follow the Android reference
for disclosure, active states, and status, using desktop theme resources.

## Verification

1. Build: Release solution build on an authorized GitHub runner.
2. Tests: Cover eligible and ineligible collapsed Home, one row when expanded,
   successful and pending states, and unchanged exact manual selection. Run full PR CI.
3. Docs: Record the Android-to-desktop scenario and exact evidence here.
4. Review: Check eligibility, the request lifecycle, Advanced behavior, and focus.
5. UI: Compare a synthetic narrow Windows Home to Android in the same disclosure
   and checking states. Verify hosted Windows headless rendering. Use WINBRAT
   for a live build under the authorized verification procedure.
6. Characterization: Preserve the existing public ViewModel surface.

## Outcome

The desktop source fix and its verification are pending.

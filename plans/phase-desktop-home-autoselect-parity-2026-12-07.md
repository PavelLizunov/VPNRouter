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

The Desktop patch is based on brief head
`fa9794285fab0d568dd1da380f245d355d38e7cc` for PR #783. All seven checks
passed on the brief. Hosted implementation checks are pending.

Simple Home moves the shared Auto-select button directly below the source
row. An in-flight check remains visible when the manual list opens. Closing
the manual list, filtering, or leaving the picker cancels the check. The status
and winner use a full-width text line below the title and badge that can wrap
as needed. The manual header keeps Selection unavailable and the selection
summary when the source row describes the running connection.

`SimpleConnectStatusTests` exercises collapsed clicks, the same single button
when expanded, the checking state across disclosure changes, and wrapped
winner and pending text inside the button at 360, 380, 450 and 500 px. Additional
assertions cover an empty pool, a custom source with a populated subscription,
an unsupported row, a missing pin with an eligible alternative, Advanced
ordering and labels, Escape and focus return, cancellation on collapse,
filtering or leaving before a late probe can save, and exact manual selection
of a second same-name result.

Static AXAML structure, binding and action names, source scope, exact base,
hosted test routing and `git diff --check` passed. Build, test execution,
headless image review, independent review, and WINBRAT release verification
are pending. The existing Windows PR job includes these fixtures and uploads
their offscreen images to `simple-desktop-windows`. To run the focused suite
on hosted Windows at the integrated revision, use the SDK from `global.json`.

```powershell
dotnet test VPNRouter.Tests/VPNRouter.Tests.csproj -c Release --filter "FullyQualifiedName~SimpleConnectStatusTests|FullyQualifiedName~MainWindowViewModelCharacterizationTests"
```

### Narrow startup viewport

Windows characterization at `090f1e6a` passed the new Auto-select
interaction, text-fit, cancellation and eligibility cases. The existing
Russian light Home fixture at 380 by 660 failed because the bottom of the
autostart action was two logical pixels outside the viewport. Reduce the
margin below the Home picker by four pixels to preserve that startup
viewport contract and the original touch targets. The fixture's assertions
are unchanged. Exact-head CI is pending.

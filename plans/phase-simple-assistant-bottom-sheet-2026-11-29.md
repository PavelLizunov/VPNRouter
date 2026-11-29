# Standard desktop Simple Home assistant sheet

- Owner: Pavel Lizunov
- Branch: `dsh/simple-assistant-bottom-sheet-20261129`
- Base: `314ca0c7684384feb0c30c37b2579d7007551bce`
- Roadmap: owner-selected desktop design refinement
- Risk: medium. Modal input, async confirmations, and short-window layout share the Home view.
- Blast radius: Standard desktop Simple Home and its assistant UI fixtures.
- Rollback: revert the implementation commit to restore the inline assistant. Settings and persisted data require no migration.

## Why

The expanded assistant takes space in the primary connection view before users choose it. The approved design gives it one row and keeps its controls in a sheet opened on demand.

## What

- In `SimplePage.axaml` and its code-behind, put a localized Assistant row between routing and Autostart. Match Home's theme and keep the position of its primary controls. Overlay dimmed Home with a bottom-anchored surface, rounded upper corners, a grip, a title, a close button, and Settings and Diagnostics tabs.
- Reuse `AssistantSetupPanel` for the composer, local and online notices, eligibility, actions, undo, diagnostic previews, consent, cancellation, and existing automation IDs. Keep all actions reachable at narrow widths and short heights.
- Cover pointer, keyboard, Escape, focus restoration, background inactivity, reopening, and mode transitions through Home. Preserve the assistant's own handling of pending confirmations and requests, including actions that change mode.
- Update the affected panel, Home, route-recipe and screenshot tests. Keep the reference and private captures out of the repository. Existing hosted screenshot artifacts contain only synthetic test data.
- Keep Android, assistant backend behavior, other Home content, installation, merge, and release outside this task.

## How

1. Keep the launcher in Home's normal layout. Place the sheet in a sibling layer spanning the Home grid so its body does not contribute to Home's scroll extent. Reuse the desktop surface, border, type, icon, and segmented-control styles.
2. Give the sheet a bounded scrollable body, keep its header and tabs reachable, and route focus and dismissal with the active operation's consent and cancellation behavior in mind. Recheck eligibility and lifetime on subscription and mode transitions.
3. Exercise the real Home entry and both tabs with headless pointer and keyboard events. Update narrow route-recipe tests to locate the confirmation in the sheet's scroll area. Capture synthetic closed, Settings, and Diagnostics views through hosted Windows tests.
4. Review the exact scoped diff with the lead. Check focus and layout across themes and viewport sizes, request lifetime, diagnostics consent, and automation compatibility. Record observed CI evidence in this brief.

## Verification

1. Build - BLOCKED pending the implementation and its hosted Release solution build.
2. Tests - BLOCKED pending the implementation. Run hosted regression and characterization suites, including assistant panel, route recipes, Home interaction, and screenshot fixtures. Record the tested revision, counts, and any platform exclusions.
3. Docs - PASS for the brief-only block. Update Outcome with implementation and observed results before handoff.
4. Review - BLOCKED pending the implementation diff and independent DeepSeek review coordinated by the lead.
5. UI - BLOCKED pending synthetic closed and open captures and headless layout and interaction checks. Exact installed scenario on WINBRAT follows a separately authorized candidate ship.
6. Characterization - N/A for a mechanical split. Check existing automation IDs, generated bindings, action guards, and consumers as part of the integration review and hosted suite.

## Outcome

- Status: PARTIAL. Brief-only block opens the required PR check gate.
- Checks: accepted base checks completed without failures. No build or full test run was started on the development workstation.
- Follow-up: after the brief's exact-head PR checks finish, implement the Home sheet and update the fixtures.

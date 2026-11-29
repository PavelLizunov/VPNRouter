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

1. Build - PASS on the first implementation head `622ec898`. Hosted Release solution build is pending for the focus correction.
2. Tests - FAIL on `622ec898`. Linux reported 4,825 passes and Windows reported 5,037 passes and 41 skips. Both reported the same seven failures. The correction is pending hosted regression and characterization. The default CI filters exclude the standalone screenshot and visual-diff classes.
3. Docs - PASS. This record captures the implementation, evidence, and remaining gates.
4. Review - BLOCKED pending independent DeepSeek review coordinated by the lead.
5. UI - BLOCKED pending the implementation head's Windows CI captures and visual inspection. Exact installed scenario on WINBRAT follows a separately authorized candidate ship.
6. Characterization - N/A for a mechanical split. Check existing automation IDs, generated bindings, action guards, and consumers as part of the integration review and hosted suite.

## Outcome

- Status: PARTIAL until hosted CI and the lead's review are available.
- Implementation: Home now has an eligible, compact Assistant entry above Autostart. The separate sheet keeps the Home layout and scroll extent independent of the assistant. It starts on Settings, preserves the draft, disables Home input, and restores launcher focus when dismissed. Escape cancels an active request or dismisses an idle sheet. An outside click declines a pending confirmation and leaves the sheet open.
- Tests: Home fixtures exercise pointer and keyboard navigation, modal focus, mode changes, eligibility, layout and narrow scrolling. Route recipes test real confirmation clicks and the outside-decline path. Existing automation IDs are carried forward.
- Synthetic visuals: the Windows `simple-desktop-windows` artifact is configured to collect `simple-home-assistant-{closed,settings,diagnostics}-ru-{380,520}.png` and route preview captures. The failing Windows job skipped upload. The fixtures use in-memory or isolated test settings and synthetic subscription data.
- Git: [PR #761](https://github.com/PavelLizunov/VPNRouter/pull/761) targets `main`. The brief head `6ee583a89700f4b3885d28f28e6d80b691fd01a9` passed all seven hosted checks before product edits.
- Checks: static diff, XAML parse, and automation ID preservation checks ran locally. Hosted CI owns compilation and tests.
- First CI correction: four assertions read effective visibility on controls that the closed overlay had never attached to the visual tree. Closed-state checks now require the overlay hidden and the composer out of the rendered and focusable tree. Three real opening-focus assertions showed the close button was focused before its visual attachment. The sheet now transfers focus after layout, with an attachment and visibility guard.
- Follow-up: verify exact-head CI, download and inspect the synthetic captures, and record independent review findings. No build, SDK installation, or installed VPN scenario ran on the development workstation.

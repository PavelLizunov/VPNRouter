# Desktop UI feedback: simple screen and compact advanced views

- Owner: Pavel, session 3b792b45241a4228bc250a1a0d4f4971
- Branch: dsh/ux-feedback-20261231
- Base: afa00ba8b44858eb8a34ed634face8250e3d0c50
- Roadmap: N/A; user-reported UI issues
- Risk: medium; presentation, keyboard access and menu navigation
- Blast radius: desktop XAML, window layout and server-picker tooltip
- Rollback: revert this branch's UI commit, without touching VPN routing state

## Why

Screenshots of a Windows desktop session show repeated routing captions on Simple, cluttered secondary links, advanced tabs without readable labels, an oversized subscription picker, and a long overflow menu with a tiny scrollbar. A small blank tooltip appears over a server row; its exact source remains unconfirmed.

## What

Keep the VPN, Zapret and TG chips, VPN control, server selector, routing control and all advanced commands. Do not change connection or subscription semantics. Limit changes to presentation: declutter Simple, make advanced tabs named and reachable, make subscription controls usable in a short window, avoid empty tooltip content and improve overflow scrolling. No real subscription data, addresses or screenshots are committed.

## How

Use current XAML and bindings as the source of truth; retain all commands and automation IDs. Inspect recent behavior, make focused edits, add regression coverage where feasible, and verify via CI on the task branch. Do not build/test/run on this development workstation.

## Verification

1. Build: PASS on initial PR CI for App/tests; recheck after follow-up commit. No workstation build.
2. Tests: PASS at 9cc1bbe after correcting four menu-action tests to expand the new section. The new screenshot test was excluded by the CI filter and is now added to the screenshot step; recheck pending.
3. Docs: PASS for scope and tracking; screenshots are not added to the repository.
4. Review: PENDING; independent review not yet run, inspect CI feedback.
5. UI: PENDING headless screenshot CI after workflow inclusion; live Windows server hover requires authorized WINBRAT session and a sanitized fixture, not a real user subscription.
6. Characterization: N/A; no mechanical split.

## Outcome

- Status: PARTIAL pending exact-SHA CI and Windows hover confirmation.
- Changed files: desktop Simple, subscription picker/page, main window shell, headless page captures, defect ledger.
- Verified now: all touched AXAML parses as XML; diff has no whitespace errors; commands/IDs retained in source. CI at 9cc1bbe passed all 11 checks after correcting four old direct-menu-control tests. Headless screenshots for this PR were not exercised until the CI filter was extended.
- Unverified: actual rendered menu/tab/subscription layout and exact empty-tooltip origin. Headless captures will be reviewed after CI.
- Follow-up: inspect the selected-server tooltip under a sanitized fixture on the approved Windows worker before marking the user's popup fixed. Do not release based on this static assessment.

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

1. Build: PASS in GitHub CI at 72b108d; no workstation build.
2. Tests: PASS in GitHub CI at 72b108d (all 11 checks green); four old direct-menu-control tests now expand the diagnostics section before invoking its commands. Linux headless captures run at 380/520 px.
3. Docs: PASS for scope, ledger and outcome; screenshots remain CI artifacts, not repository files.
4. Review: BLOCKED; no independent bug-hunt was run. Source reviewed locally and CI checked, but neither substitutes for independent review.
5. UI: PASS for headless Simple, Subscribe and MainWindow advanced tabs at 380/520 px (isolated empty-fixture captures inspected); live Windows server hover and real subscription layout remain BLOCKED pending approved WINBRAT scenario with a sanitized fixture.
6. Characterization: N/A; no mechanical split.

## Outcome

- Status: PARTIAL: CI green, Windows hover and independent review not yet verified.
- Changed files: desktop Simple, subscription picker/page, main window shell, headless page captures, defect ledger.
- Verified now: all touched AXAML parses as XML; diff has no whitespace errors; commands/IDs retained in source. CI at 72b108d passed all 11 checks after correcting four old direct-menu-control tests. Headless screenshots at 380 and 520 px show named advanced tabs and reduced blank space in empty subscriptions.
- Unverified: rendered open/expanded menu, subscription layout with a populated sanitized fixture on Windows, and exact empty-tooltip origin. Tabs were captured only on Linux, where the Windows-only Tools tab is hidden.
- Follow-up: inspect the selected-server tooltip and six-tab layout under a sanitized fixture on the approved Windows worker; complete independent review before treating this as fully verified. No release authorized.

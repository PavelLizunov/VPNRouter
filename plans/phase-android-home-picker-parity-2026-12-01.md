# Phase - Android Home and server picker visual parity

## Why

The released Android and Windows 2.51.3 frames show different home card spacing
and substantially different server pickers for the same three-row subscription.
Use the Windows Simple Home as the visual reference rather than altering the
Windows reference to match the phone.

## What

- Base: `5ebc42e7959e0ef154976ac8412242c9328b6a6e` in an isolated detached worktree.
- Match the app header divider, Home surfaces and the collapsed and expanded
  server picker at default font scale. Reuse the Windows flag assets and country
  resolver. Match row geometry, search disclosure, radio marker, and probe badges.
- Preserve Android VPN lifecycle, selection and persistence, QR, safe areas,
  Back, scrolling and font scale. Do not show an Auto action without the desktop
  category-selection policy. Advanced screens and Assistant logic are out of scope.

## How

Keep the source-card toggle and saved-selection boundary. Render compact groups
without native Expander chrome. Match name/country filtering and display cached
probe state without issuing new probes. Check the equivalent Windows fixture and
fresh Android captures at matched logical width, locale, theme, and VPN state.

Risk is confined to presentation and bundled read-only resources. Rollback is
reverting this isolated patch. Build the patched APK in PR CI for the requested device capture.
WINBRAT preflight: 8 CPUs at 7%, 12.37 GiB RAM available, 0 MiB swap in use,
13.73 GiB free disk and no build processes. Private SDK 10.0.301 and shared
SDK 10.0.400 do not satisfy the pinned 10.0.404 SDK.

## Gates

| Gate | Status |
| --- | --- |
| Patch applies to the stated base | Passed via `git apply --cached --check` on an isolated index |
| Static validation | Passed `git diff --check`, XML parsing, asset path inventory and gzip integrity |
| Release Android build | Not run; no committed patch revision on a worker with the pinned SDK and Android workload |
| Focused and full tests | Not run; same build prerequisite |
| Independent review | Reference audit and static implementation review completed. No compile blocker found by inspection; follow-up fixes are in the patch. |
| Matched captures and picker interaction | Not run; requires a patched ARM64 APK |
| Mechanical characterization | N/A: intentional UI behavior change, not a mechanical split |

## Outcome and device acceptance

The Android picker now uses Windows-style category headers, on-demand search,
flag and endpoint rows, selected-state radios and cached latency badges. It still
selects a server through `ApplyServerSelection`. The existing Android routing,
VPN consent and global automatic selection were not changed. The main screen
uses the desktop card and input dimensions where the layouts overlap. Android
retains its 48 dp CTA, at least 44 dp picker targets, and Manage subscriptions
shortcut. The selected row announces selection, not a live connection. A regular
empty subscription uses neutral text; a feed of only hops has a separate warning.
The Windows flag assets and compressed country tables are reused offline; the
tables add 4.43 MB before APK packaging and are loaded lazily by address family.
Changes to linked desktop resources and helper sources trigger Android compile CI.

Use the same synthetic feed and a disconnected tunnel on both platforms. Use a
360 logical-pixel viewport with default text scale; capture both themes in the
same locale. Compare the app content only, excluding Android system bars and
the window frame. Capture the configured Home, tap **Show servers**, open search,
filter by country, clear the query, collapse and expand a group, and select a
different server. Verify Back closes the picker and selection persists when
reopened. Include a hop-only feed and an empty search result. Do not treat the
archived release screenshots as evidence of the patched APK.

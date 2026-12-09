# Differentiate Zapret 1 and Zapret 2 UI and simplify Zapret 2 flow

- Branch: `dsh/windows-zapret2-ux-20261209`
- Base: `c9c503671f2dcc671dc8699318a90d10806e9e40`
- Risk: LOW. Pure UI/ViewModel/localization ergonomics refinement on Windows Tools pages (`DpiBypassPage`, `DpiBypass2Page`, `ToolsPage`). Zero changes to Core DPI bypass execution, ACLs, WinDivert ownership, or installer scripts.
- Blast radius:
  - `VPNRouter.Core/Localization/Strings*.cs`, `VPNRouter.Core/AppVersion.cs`
  - `VPNRouter.App/Localization/Strings.cs`
  - `VPNRouter.App/ViewModels/{MainWindowViewModel.Zapret,MainWindowViewModel.LocalizedLabels,Zapret2ViewModel}.cs`
  - `VPNRouter.App/Views/Pages/{ToolsPage,DpiBypassPage,DpiBypass2Page}.axaml`
  - `VPNRouter.Tests/Zapret2Tests.cs`
- Rollback: Revert branch; no config schema or runtime file format changes.

## Why

After shipping `v2.52.0-r1`, the owner tested `Zapret` and `Zapret2` side-by-side on Windows and reported that the two pages looked nearly identical, making it unclear which engine was active, and that `Zapret2` should feel immediately recognizable to existing `Zapret` users while offering an even simpler primary flow.

## What

1. Clear edition identity on both pages:
   - `ToolsPage` sub-tabs labeled `Zapret 1` and `Zapret 2` with engine tooltips (`1.10.4 / winws` vs `2.0 / winws2 + Lua + YouTube WS`).
   - `Zapret 1` (`DpiBypassPage`): keeps shield emblem (`shield-bolt`), adds neutral edition pill (`Zapret 1 · Classic · v1.10.4`), clear title/button copy, and a live cross-edition auto-switch notice when `Zapret 2` is running.
   - `Zapret 2` (`DpiBypass2Page`): uses lightning emblem (`zap`), accent-tinted edition pill (`Zapret 2 · Next-gen · v2.0.0`), install-aware CTA (`Install & Enable Zapret 2` before download -> `Enable Zapret 2` -> `Stop Zapret 2`), and live cross-edition auto-switch notice when `Zapret 1` is running.
2. Simplified `Zapret 2` flow:
   - First-run screen shows only the emblem, edition pill, concise lede, one primary install+enable CTA, and a collapsed `Advanced settings & diagnostics` disclosure row.
   - Once installed, a single `Quick control` card exposes Strategy selector + Run + Reverify (`↻`), inline Custom Args (when `custom` is selected), and the `YouTube WS` selector directly on the main screen without tab-hunting.
   - Eliminates the redundant `Strategy` tab; secondary tools live behind the collapsible `Advanced settings & diagnostics` disclosure in 3 focused tabs (`Filters & hosts`, `Package & service`, `Diagnostics`).
3. Preserves all existing `Zapret` v1 test contracts (`MainWindowViewModelZapretProbeTests`, `MainWindowViewModelCharacterizationTests`).

## Verification

- Hosted GitHub CI (`test`, `characterization-windows`, `compile`, `grep`, `headless-publish`, `headless-contract`, `packaging-arch`, `go-test-windows`, `test-update`).
- New unit and Avalonia headless assertions in `VPNRouter.Tests/Zapret2Tests.cs` covering edition badges, install-aware CTA copy, cross-edition notice reactivity, disclosure toggle, and 3-tab switching.
- Release `v2.52.0-r2` prerelease and live deployment on owner's Omarchy Windows VM.

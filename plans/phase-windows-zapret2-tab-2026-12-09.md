# Add dedicated Zapret2 page using Flowseal 2.0.0 (winws2)

- Branch: `dsh/windows-zapret2-tab-20261209`
- Base: `79b599a84cfabe74a2d1fa173e6cdf5abc1c0347`
- Risk: MEDIUM. Introduces a second Windows DPI bypass runtime (`zapret2` / `winws2.exe` with Lua scripts and WinDivert) alongside the existing `Zapret` (`1.10.4` / `winws.exe`) integration. Both share WinDivert on Windows and must remain mutually exclusive at runtime while preserving all existing v1 security, ACL, installer and service-ownership invariants.
- Blast radius:
  - `VPNRouter.Core`: `ZapretEdition`, `ZapretUpdater`, `ZapretManager`, `ZapretActions`, `ZapretAutoStrategy`, `ZapretProbeCache`, `ZapretRuntimeDirectory`, `ZapretServiceOwnership`, `RuntimeStatusDetector`, `AppConfig`, `Localization/Strings*.cs`.
  - `VPNRouter.App`: `MainWindow.axaml`, `ToolsPage.axaml`, new `DpiBypass2Page.axaml{,.cs}`, new `Zapret2ViewModel.cs`, `MainWindowViewModel.{cs,Zapret,RuntimeStatus,Settings,LocalizedLabels,TgProxy}.cs`, `Internals/ToolTabAvailability.cs`, `Localization/Strings.cs`.
  - `packaging/windows/installer/`: `stop-vpnrouter.ps1`, `zapret-maintenance.ps1`.
  - `VPNRouter.Tests`: `Zapret2*` parser/updater/manager/actions/VM tests and `ToolTabAvailabilityTests`.
- Rollback: Revert this task branch. Existing `Zapret` (`1.10.4`) settings, package path (`zapret`), probe cache (`zapret_probe.json`), and behavior remain intact; new `AppConfig` keys (`zapret2_*`) are optional with safe defaults.

## Why

Upstream `Flowseal/zapret-discord-youtube` `2.0.0` switched from `zapret` (`winws.exe`) to `zapret2` (`winws2.exe` + Lua scripts + `Youtube WS` mode). The existing `Zapret` tab stays pinned to proven `1.10.4` (`winws.exe`) so working users are not disrupted. The owner requested duplicating the Zapret page as `Zapret2` so users can install, probe, and run `Flowseal 2.0.0` (`winws2.exe`) independently while keeping `Zapret` (`1.10.4`) intact.

## What

1. Core multi-edition support (`ZapretEdition.V1` and `ZapretEdition.V2`):
   - `V1` stays pinned to Flowseal `1.10.4` (`winws.exe`, `zapret/`, `zapret_probe.json`) with zero behavioral regressions.
   - `V2` targets Flowseal `2.0.0` (`winws2.exe`, `zapret2/`, `zapret2_probe.json`, `zapret2-probe-*.log`) inside the same ACL-protected `VPNRouter Zapret Runtime` root and `.install.lock`.
   - Validate `V2` PE32+ images (`bin/winws2.exe`, `bin/cygwin1.dll`, `bin/WinDivert.dll`, `bin/WinDivert64.sys`), required `lists/list-general.txt`, and required `lua/` scripts (`blobs.lua`, `zapret-lib.lua`, `zapret-antidpi.lua`, `wssize-compensate.lua`, `wssize-retry.lua`).
   - Parse Flowseal `2.0.0` `general*.bat` commands: locate `winws2.exe`, continue across blank lines after `^` (matching Flowseal `service.bat`), expand `%BIN%`, `%LISTS%`, `%LUA%`, `%GameFilter*`, `%YoutubeWSOptions%`, and `%YoutubeWSProfile%`, and validate referenced files including `@%LUA%...`.
   - Support `Youtube WS` mode persisted in `zapret2/utils/youtube_ws.enabled` (`disabled`, `ws-disorder` default, `ws-disorder2`, `ws-fake`), preserved across package updates.
   - Prepend `--chdir` when registering `winws2.exe` in the Windows `zapret` SCM service so `lua/blobs.lua` loads `.bin` payloads from `zapret2/bin`.
   - Recognize both protected `zapret\bin` and `zapret2\bin` in `ZapretServiceOwnership` and Windows installer maintenance/stop scripts so switching editions never triggers false WinDivert ownership conflicts or orphans a running `winws2.exe`.
   - Keep `V1` and `V2` mutually exclusive at runtime (`AnyHelperRunning` checks both `winws` and `winws2`; starting one edition cleanly stops an owned process of the other edition first).
2. UI duplication (`Zapret2` page and navigation):
   - Add `Zapret2` chip in `MainWindow.axaml` header (`VPN | Zapret | Zapret2 | TG`) with live `winws2` status indicator and `NavigateToZapret2Command`.
   - Add `Zapret2` sub-tab in `ToolsPage.axaml` (`Zapret | Zapret2 | Telegram`) rendering `DpiBypass2Page` bound to `MainWindowViewModel.Zapret2Vm`.
   - Duplicate `DpiBypassPage.axaml` layout as `DpiBypass2Page.axaml` (with distinct `GroupName="Zapret2Tabs"` and `Youtube WS` selector in Filters), backed by `Zapret2ViewModel` with full OneTap, strategy selection, probe cache, diagnostics, hosts, filters, service actions, and folder/GitHub actions.
   - Persist `zapret2_enabled`, `zapret2_strategy`, and `zapret2_custom_args` in `AppConfig`.
   - Cleanly release both `_zapret` and `Zapret2Vm` on shutdown/dispose.
3. Out of scope: Android (uses sing-box `tls_fragment`), macOS/Linux runtime execution, changing v1 `1.10.4` behavior, releasing or tagging.

## How

1. Introduce `ZapretEdition` and edition-aware overloads across `ZapretRuntimeDirectory`, `ZapretUpdater`, `ZapretManager`, `ZapretActions`, `ZapretAutoStrategy`, `ZapretProbeCache`, `ZapretServiceOwnership`, and `RuntimeStatusDetector`, keeping every existing v1 signature default-compatible.
2. Add `Zapret2ViewModel` + `DpiBypass2Page.axaml{,.cs}`, wire into `ToolsPage.axaml`, `MainWindow.axaml`, `MainWindowViewModel`, `AppConfig`, and localization strings.
3. Update `packaging/windows/installer/stop-vpnrouter.ps1` and `zapret-maintenance.ps1` to recognize protected `zapret2\bin\winws2.exe` and `zapret2\bin\WinDivert*.sys`.
4. Add focused unit/parser/updater/ownership/ViewModel tests covering Flowseal `2.0.0` archives, blank-line `.bat` parsing, `%LUA%`/`%YoutubeWS*%` expansion, `youtube_ws.enabled` preservation, V1/V2 coexistence, and `Zapret2ViewModel` UI flows.

## Verification

1. Build: hosted GitHub CI Release build (`compile`, `characterization-windows`).
2. Tests: hosted Linux and Windows CI full test suites, including all existing Zapret v1 tests, Windows installer PowerShell contract tests (`Test-ZapretMaintenance.ps1`), and new Zapret2 tests.
3. Docs: record outcome, CI run URLs, and live test evidence in this brief.
4. Review: inspect edition isolation, ACL/ownership invariants, mutual exclusion, custom argument validation, and clean shutdown.
5. UI & live Windows verification: test `Zapret2` download (`2.0.0`), strategy probe/OneTap, `winws2.exe` launch/stop, and coexistence with `Zapret` (`1.10.4`) on the owner's Windows VM (and/or WINBRAT when authorized for candidate release).
6. Characterization: verify `MainWindowViewModelCharacterizationTests` and existing `Zapret` v1 tests stay green unchanged.

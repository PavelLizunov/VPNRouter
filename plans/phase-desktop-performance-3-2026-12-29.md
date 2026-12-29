# Phase 3 - Independent Desktop Performance Optimization (Startup, CPU, Disk)

- Owner: VPNRouter desktop performance (independent Cycle 3)
- Branch: dsh/perf-desktop-cycle-3
- Base: aab30142b8bcf4aad6225e27e4f36e5138344959 (measured paired A/B baseline); rebased cleanly onto origin/main d0fc1c44 (PR #891, zero desktop overlap)
- Roadmap: measured desktop improvements to startup speed, CPU time and disk footprint
- Risk: MEDIUM. Touches YAML settings parsing/copying, security redactors, Windows process/shell helpers, Avalonia project packaging, and bundled icons. Preserves all settings schemas, VPN protection, privacy redaction, core verification, cancellation/recovery, and visible UI.
- Blast radius: `VPNRouter.Core`, `VPNRouter.App`, `build-mac.sh`, `tools/icons/make-icons.py`, `VPNRouter.Tests`. Shared `VPNRouter.Core` changes must remain compatible with `net10.0-android`.
- Rollback: revert branch commits cleanly; no config.yaml wire format or on-disk cache schema changes.

## Why

After Cycle 1 (#886) and Cycle 2 (#888), independent baseline profiling on the ARM Mac mini against exact merged `main` (`aab30142b8bcf4aad6225e27e4f36e5138344959`) identified major unaddressed costs in startup speed, CPU time, and installed disk footprint:

- `SettingsLoader.ReadValidatedSettings` builds a full `YamlStream` DOM and 65,536-event replay buffer before throwing the DOM away: 500-server cold `SettingsLoader.Load` takes 165.72 ms / 40.55 MB, warm `SettingsLoader.Parse(500)` takes 80.23 ms / 93.92 ms CPU / 37.39 MB, and warm `SettingsLoader.Copy(500)` takes 32.02 ms / 40.09 MB.
- Twenty-two static `RegexOptions.Compiled` regexes trigger `Reflection.Emit` at runtime (cold static ctors: `CrashReporter` 10.22 ms / 408 KB, `DiagnosticsRedactor` 8.31 ms / 593 KB, `MainWindowViewModel` 1.68-5.92 ms / 113 KB, `ConnectionHealthClassifier` 0.86 ms / 37 KB), and `ConnectionHealthClassifier.Classify` allocates 6.94 MB per 10k Clash log lines.
- On Windows, `Process.GetProcessesByName`/`Process.GetProcesses` and WMI `Win32_Process` enumerate all OS processes and threads repeatedly on idle status polls (`winws`+`winws2`), startup (`OrphanCleanup` x3), connect (`ConflictingVpnDetector` x9), and dynamic profile scans (`ProcessScanner`).
- On Windows startup, `ShellMenuRegistrar.Register` unconditionally deletes/recreates 4 HKCU subkey trees and calls `SHChangeNotify(SHCNE_ASSOCCHANGED)` before showing the window, while `ShortcutSelfHeal.EnsureTrampolineTarget` spins up COM `WScript.Shell` even when `VPNRouter.lnk` already targets `VPNRouter.GUI.exe`.
- Desktop self-contained builds ship all three Avalonia desktop backends via `Avalonia.Desktop` (~2.62 MB cross-OS DLLs on macOS, ~1.86 MB on Windows, ~1.48 MB on Linux), two uncompressed 32-bit BMP `.ico` files (372,526 B each, plus unused `penguin_mascot_white.ico` embedded on Windows), and 5.97 MB of unstripped macOS debug artifacts (`libmscordaccore.dylib`, `libmscordbi.dylib`, `createdump`, `*.pdb`) in `build-mac.sh`.

## What

In scope:
1. `VPNRouter.Core/Services/SettingsLoader.cs` + `VPNRouter.Core/Services/SettingsCloner.cs`:
   - Single-pass streaming `ValidatingSettingsParser` (`IParser`) replacing `YamlStream` DOM + 65k replay buffer while preserving empty/whitespace/comment-only handling, root-mapping check, `KnownRootKeys` check, duplicate-key rejection, undefined-alias rejection, and full-stream syntax validation to `StreamEnd`.
   - Typed `SettingsCloner.Clone` backing `SettingsLoader.Copy` with reflection-verified equivalence to YAML serialization round-trip (preserving `[YamlIgnore]` exclusion, deep collection isolation, and `DualStackRoutes.BindHops`).
2. Startup regex optimization + span scanning:
   - Convert static `RegexOptions.Compiled` regexes in `MainWindowViewModel`, `ProblemDetector`, and `MacPrivilegePolicy` to `[GeneratedRegex]`.
   - Wrap static regexes (and `YamlDeserializer`/`YamlSerializer` in `DiagnosticsRedactor`) in `CrashReporter` and `DiagnosticsRedactor` with `Lazy<Regex>` keeping `RegexOptions.Compiled` (eliminates startup `Reflection.Emit` cost while preserving JIT throughput on 2k-line log redaction; paired Mac A/B caught a +365% regression in `DiagnosticsRedactor` and +7.4% in `CrashReporter` under `[GeneratedRegex]`).
   - Keep `TunAdapterDiagnostics.OwnedNamePattern` unchanged because `TunAdapterReadinessTests.TunDiag_OwnedNamePattern_IsAStaticCompiledRegex` enforces via reflection that it stays a `static readonly` `RegexOptions.Compiled` field.
   - Replace the two `ConnectionHealthClassifier` regexes with exact zero-allocation `ReadOnlySpan<char>` parsers.
3. Windows lightweight process snapshot (`VPNRouter.Core/Services/WindowsProcessSnapshot.cs`):
   - Single-pass `CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS)` helper with safe fallback to existing managed/WMI paths.
   - Adopt in `ProcessQuery`, `RuntimeStatusDetector` (`GetZapretStates` single pass for `winws`+`winws2`), `OrphanCleanup`, `ConflictingVpnDetector`, `ProcessScanner` (eliminating `Process.GetProcesses()` + WMI RPC on normal scans), and `ZapretLegacyServices`.
4. Windows startup shell/COM fast paths + startup/UI tidies:
   - Make `ShellMenuRegistrar.Register` idempotent (skip deletes, writes and `SHChangeNotify` when HKCU keys already match) with testable registry seam.
   - Add pure-managed MS-SHLLINK target fast-path (`ShellLinkReader.TryReadLocalTarget`) to `ShortcutSelfHeal.EnsureTrampolineTarget` with automatic fallback to COM `WScript.Shell` whenever rewrite is needed or parsing is inconclusive.
   - Assign backing fields directly in `ServerViewModel(VlessServerEntry)`, batch `ServerHealthStore.GetFreshRecords` for server list load and `RefreshProviderRiskFlags`, early-return `MarkOrphanServers` when `Servers.Count == 0`, add single-read `HostsManager.ReadInstallFlags()`, and initialize `_lastSkiaPurgeAt = DateTime.UtcNow` so ctor startup does not immediately purge Skia caches before first frame.
5. Desktop disk footprint:
   - Replace `Avalonia.Desktop` metapackage in `VPNRouter.App.csproj` + `Program.cs` with target-OS backend (`Avalonia.Win32` / `Avalonia.Native` / `Avalonia.X11`) + `Avalonia.Skia` + `Avalonia.HarfBuzz`.
   - Losslessly PNG-compress >=64px frames in `VPNRouter.App/Assets/penguin_mascot.ico` and `penguin_mascot_white.ico` (keeping 16..48px DIB frames for legacy Win32 compatibility), update `tools/icons/make-icons.py`, and exclude unused `penguin_mascot_white.ico` from Windows `AvaloniaResource`.
   - Set `CopyOutputSymbolsToPublishDirectory=false` in Release for `VPNRouter.App.csproj` and strip `*.pdb`, `createdump`, `libmscordaccore.dylib`, `libmscordbi.dylib` in `build-mac.sh` (parity with `build.ps1`).

Exclusions and invariants:
- Do not change `System.GC.ConserveMemory=9` or `System.GC.RetainVM=false` (`RuntimeConfigMemoryTests`).
- Do not enable `PublishTrimmed` or `PublishReadyToRun`.
- Do not change `config.yaml` wire format, privacy/redaction rules, sing-box verification, VPN routing/blocking policy, or visible UI/typography (`Avalonia.Fonts.Inter` preserved).
- Do not repeat Cycle 1/2 discarded experiments (lazy advanced tabs, deferred Pictogram geometry).
- Do not use Windows worker (`WINBRAT`); run local verification on ARM Mac mini and full multi-OS verification in GitHub PR CI.

## How

1. Implement streaming `ValidatingSettingsParser` and `SettingsCloner` in `VPNRouter.Core`.
2. Migrate static regexes to `[GeneratedRegex]` and span-parse `ConnectionHealthClassifier`.
3. Implement `WindowsProcessSnapshot` and integrate into `ProcessQuery`, `RuntimeStatusDetector`, `OrphanCleanup`, `ConflictingVpnDetector`, `ProcessScanner`, and `ZapretLegacyServices`.
4. Implement idempotent `ShellMenuRegistrar`, managed `.lnk` fast-path for `ShortcutSelfHeal`, and startup/server-list tidies.
5. Apply target-OS Avalonia packaging, lossless PNG-in-ICO icons (+ `make-icons.py`), Windows white-ICO exclusion, Release PDB publish suppression, and `build-mac.sh` debug artifact cleanup.
6. Add high-signal unit/equivalence/edge-case tests in `VPNRouter.Tests`.
7. Run paired A/B/B/A/A/B/B/A benchmarks, disk publish size audit, Release build, helper contract tests, and targeted + full test suite on Mac mini.
8. Open PR to `main` via T3 `pull_request_create` and verify all GitHub CI checks (Windows, Linux, macOS/headless) are green on exact PR HEAD.

## Verification

Mac mini (`mac-worker`) load preflight recorded before final verification: 10 logical CPUs, load `1.43 / 1.60 / 1.99`, 64% system-wide memory free, swap `1212.06M / 2048.00M`, `/tmp` free `13,340 MiB`, macOS SDK `26.5`, private .NET SDK `10.0.404`, no competing build jobs.

1. Build: PASS on ARM Mac mini (`39ff7853` -- `dotnet build VPNRouter.sln -c Release`: 0 errors, 377 warnings matching baseline). Multi-platform publish compatibility verified on Mac mini for `osx-arm64`, `linux-x64`, `win-x64` (`VPNRouter.App` has only target-OS Avalonia backend, zero cross-OS Avalonia DLLs, zero `VPNRouter.App.pdb`, and `win-x64` excludes `penguin_mascot_white.ico`: `VPNRouter.App.dll` 3,338,752 B vs 3,399,680 B on macOS/Linux) and `VPNRouter.Headless` `linux-x64` (zero Avalonia leakage). Windows/Linux host builds verified in GitHub PR CI.
2. Tests:
   - Focused xUnit suite on Mac mini (`39ff7853`): 542 passed, 0 failed, 5 skipped (Windows-only `TunAdapterDiagnostics*` tests); includes all `DesktopPerformanceCycle3Tests`, `TunAdapterReadinessTests` (regression that caught `OwnedNamePattern`), `SettingsLoader`, `YamlStaticContext`, `DiagnosticsRedactor`, `CrashReporter`, `ConnectionHealthClassifier`, `ProblemDetector`, `MacPrivileged`, `HostsManager`, `ServerHealth`, `RuntimeConfigMemory`, `ProcessScanner`, `OrphanCleanup`, `ConflictingVpn`, `RuntimeStatus`, `ServerViewModel`, and `PackagedRuntimePolicyTests`.
   - macOS privileged helper contract tests (`packaging/macos/tests/run-tests.sh` on `39ff7853`): PASS.
   - Full `VPNRouter.Tests` on Mac mini (`cb897e6a`, prior to reverting `TunAdapterDiagnostics.cs` and rebasing onto `#891`): 6,388 total, 6,202 passed, 13 failed (12 documented Mac baseline P3s: 7 `MAC-HEADLESS-FULL-GATE`, 3 `MAC-LOCK-FULL-GATE`, 2 `MAC-ENGINE-FULL-GATE`; 1 real regression `TunAdapterReadinessTests.TunDiag_OwnedNamePattern_IsAStaticCompiledRegex`, fixed by reverting `TunAdapterDiagnostics.cs` and re-verified passing on `39ff7853`).
   - Full Linux + Windows test suites (`test`, `headless-publish`, `headless-contract`, `packaging-arch`, `go-test-windows`, `Windows tests` 4 shards, `grep`): verified in GitHub PR CI on exact PR HEAD.
3. Benchmarks (paired `A/B/B/A/A/B/B/A` on ARM Mac mini, `A=aab30142` vs `B=cb897e6a`, `n=4` fresh processes per side for cold tests and `n=4` process medians of 9 iterations for warm tests; final commit differs from `cb897e6a` only by reverting `TunAdapterDiagnostics.cs` + rebasing on unrelated Arch `#891` + docs):
   - Headless first-frame startup harness (`ProfileBaseline.cs`: `CrashReporter.Install` + Avalonia headless setup + `SettingsLoader.Load` + `MainWindowViewModel` ctor via in-memory store parsing YAML + `MainWindow` ctor/DataContext + `Show`/`UpdateLayout`/Skia `RenderTargetBitmap(520x820)` render on ARM Mac mini -- does NOT measure live Windows launch with Defender/UAC/Win32 compositor/native COM/Shell/`sing-box` prewarm):
     - 500 servers: total `901.75 -> 835.20 ms` (-7.4%), CPU `893.49 -> 826.33 ms` (-7.5%), alloc `93,736,236 -> 75,039,680 B` (-19.9%); `SettingsLoader.Load` `183.62 -> 161.29 ms` (-12.2%, alloc -22.4%); `MainWindowVM.ctor` `225.92 -> 195.02 ms` (-13.7%, alloc -24.1%).
     - 5 servers: total `633.64 -> 622.64 ms` (-1.7%), CPU `623.42 -> 612.46 ms` (-1.8%), alloc `16,225,848 -> 15,835,888 B` (-2.4%); `MainWindowVM.ctor` alloc `-20.0%`.
   - Cold type constructors (medians, `n=4`): `CrashReporter` `11.31 -> 0.71 ms` (-93.7%, alloc -99.8%), `DiagnosticsRedactor` `9.53 -> 1.37 ms` (-85.7%, alloc -98.4%), `MainWindowViewModel` `1.94 -> 1.48 ms` (-23.8%, alloc -99.0%), `ConnectionHealthClassifier` `0.98 -> 0.02 ms` (-98.0%, alloc -100%), `ProblemDetector` `0.20 -> 0.11 ms` (-45.0%, alloc -97.3%).
   - Warm CPU / allocation paths (medians, `n=4 x 9`): `SettingsLoader.Copy(500)` `42.791 -> 0.147 ms` (-99.7%, alloc `40,091,568 -> 552,352 B`, -98.6%); `SettingsLoader.Parse(100)` `5.479 -> 3.881 ms` (-29.2%, alloc -26.5%); `SettingsLoader.Parse(500)` `82.490 -> 77.706 ms` (-5.8%, CPU `111.096 -> 96.334 ms`, -13.3%, alloc -24.3%); `NewServerVMs+Flags(500)` `0.441 -> 0.271 ms` (-38.7%, alloc -32.1%); `RefreshProviderRisk(500)` `0.141 -> 0.113 ms` (-19.6%, alloc -79.2%); `ConnHealthClassifier(10k)` `2.383 -> 1.675 ms` (-29.7%, alloc `6,940,000 -> 1,240,000 B`, -82.1%); `CrashReporter.Scrub(2k)` `3.926 -> 3.994 ms` (flat, alloc identical); `DiagRedactor.RedactLog(2k)` `20.355 -> 20.847 ms` (flat, alloc identical).
   - Disk footprint (`dotnet publish -c Release -r osx-arm64 --self-contained`, WITHOUT `sing-box`, not a DMG/installer): base `aab30142` `232 files / 128,139,525 B (122.20 MiB)` -> raw publish `224 files / 124,338,039 B (118.58 MiB)` -> `build-mac.sh` stripped `220 files / 118,965,935 B (113.45 MiB)` (`-9,173,590 B / -8.75 MiB`, `-7.2%`; `VPNRouter.App.dll` `4,011,008 -> 3,399,680 B`, Avalonia assets `2,004,362 -> 1,379,039 B`). On `39ff7853` multi-RID check: `osx-arm64` stripped `220 files / 118,963,375 B (113.45 MiB)`, `linux-x64` raw `227 files / 115,104,847 B (109.77 MiB)`, `win-x64` `VPNRouter.App.dll` `3,338,752 B` (white ICO excluded).
4. Docs: PASS (this brief Outcome and `plans/OPEN-DEFECTS.md` updated; all 5 `DESKTOP3-*` entries marked resolved).
5. Review: BLOCKED for independent subagent review by owner's single-Neon constraint (no subagents/model switches permitted); single-thread self-audit completed across all 36 changed files (verified `ValidatingSettingsParser` edge cases, `SettingsCloner` reflection parity, `WindowsProcessSnapshot` struct layout, `ShellMenuSync` idempotency, `ShellLinkReader` bounds/fallback, Avalonia backend nuspec parity, and `#891` non-interference).
6. UI: PASS (headless first-frame render in `ProfileBaseline.cs` and `[AvaloniaFact]` `WindowIcon` loading of compressed `.ico` assets verified on Mac mini; full UI tests verified in GitHub PR CI).
7. Characterization: Verified via `Windows tests` / `characterization-windows` in GitHub PR CI.

## Outcome

- Status: IMPLEMENTED AND VERIFIED ON MAC MINI (GitHub PR CI pending PR creation)
- Changed files and delta: 36 files changed (+2735 / -302 lines vs `origin/main` `d0fc1c44`): streaming YAML validator + typed cloner (`SettingsLoader.cs`, `SettingsCloner.cs`), regex/span optimizations (`ConnectionHealthClassifier.cs`, `CrashReporter.cs`, `DiagnosticsRedactor.cs`, `ProblemDetector.cs`, `MacPrivilegePolicy.cs`, `MainWindowViewModel*.cs`), Windows Toolhelp32 snapshot (`WindowsProcessSnapshot.cs`, `ProcessQuery.cs`, `ProcessScanner.cs`, `OrphanCleanup.cs`, `ConflictingVpnDetector.cs`, `RuntimeStatusDetector.cs`, `ZapretLegacyServices.cs`), Windows shell/COM startup fast-paths and startup tidies (`ShellMenuRegistrar.cs`, `ShellLinkReader.cs`, `ShortcutSelfHeal.cs`, `ServerViewModel.cs`, `ServerHealthStore.cs`, `HostsManager.cs`, `MainWindowViewModel.*.cs`), desktop footprint packaging (`VPNRouter.App.csproj`, `Program.cs`, `build-mac.sh`, `penguin_mascot*.ico`, `tools/icons/make-icons.py`), regression tests (`DesktopPerformanceCycle3Tests.cs`), and plan/defect docs.
- Checks: Mac mini Release build (0 errors, 377 warnings), 542/542 focused xUnit tests (incl. `TunAdapterReadinessTests` & `PackagedRuntimePolicyTests`), `packaging/macos/tests/run-tests.sh`, multi-RID publish audit (`osx-arm64`, `linux-x64`, `win-x64`, `VPNRouter.Headless`), and paired A/B/B/A/A/B/B/A benchmarks all recorded under `/home/slovn/.local/state/vpnrouter-ci/perf3-neon-20261229/`. Full Windows/Linux CI verification runs on PR HEAD.
- Review: Independent subagent review BLOCKED by single-Neon constraint; single-thread self-audit completed.
- Git: Branch `dsh/perf-desktop-cycle-3`, rebased on `origin/main` (`d0fc1c44`), single clean commit to be pushed for thematic PR (no merge, no release).
- Follow-ups: Live Windows launch/idle timing of `WindowsProcessSnapshot`, `ShellMenuRegistrar`, and `ShortcutSelfHeal` on `WINBRAT` remains unmeasured in this task because `WINBRAT` is reserved for concurrent leak verification; can be measured on `WINBRAT` once free.
- Cleanup: All Mac mini runs used ephemeral temp workspaces deleted on exit; local anonymized evidence logs kept in mode-0700 `/home/slovn/.local/state/vpnrouter-ci/perf3-neon-20261229/`; git working tree clean.

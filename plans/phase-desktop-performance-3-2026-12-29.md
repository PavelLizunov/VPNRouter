# Phase 3 - Independent Desktop Performance Optimization (Startup, CPU, Disk)

- Owner: VPNRouter desktop performance (independent Cycle 3)
- Branch: dsh/perf-desktop-cycle-3 (PR #893)
- Base: aab30142b8bcf4aad6225e27e4f36e5138344959 (initial baseline); updated cleanly with `origin/main` `82cfd6eb` (PR #891 and PR #890 integrated without altering prior changes)
- Roadmap: measured desktop improvements to startup speed, CPU time and disk footprint
- Risk: MEDIUM. Touches YAML settings parsing/copying, security redactors, Windows process/shell helpers, Avalonia project packaging, and bundled icons. Preserves all settings schemas, PR #890 AWG profile fidelity, VPN protection, privacy redaction, core verification, cancellation/recovery, and visible UI.
- Blast radius: `VPNRouter.Core`, `VPNRouter.App`, `build-mac.sh`, `tools/icons/make-icons.py`, `VPNRouter.Tests`. Shared `VPNRouter.Core` changes remain compatible with `net10.0-android`.
- Rollback: revert PR commits cleanly; no config.yaml wire format or on-disk cache schema changes.

## Why

After Cycle 1 (#886) and Cycle 2 (#888), independent baseline profiling on the ARM Mac mini against merged `main` identified major unaddressed costs in startup speed, CPU time, and installed disk footprint:

- `SettingsLoader.ReadValidatedSettings` builds a full `YamlStream` DOM and 65,536-event replay buffer before throwing the DOM away: 500-server cold `SettingsLoader.Load` takes ~175-184 ms / 40.5 MB, warm `SettingsLoader.Parse(500)` takes ~82-110 ms / 36-37 MB, and warm `SettingsLoader.Copy(500)` takes ~40-43 ms / 40.1-40.6 MB.
- Static `RegexOptions.Compiled` regexes trigger `Reflection.Emit` at runtime (cold static ctors: `CrashReporter` ~10-11 ms / 408 KB, `DiagnosticsRedactor` ~8.4-9.5 ms / 599 KB, `MainWindowViewModel` ~1.7-1.9 ms / 113 KB, `ConnectionHealthClassifier` ~0.9-1.0 ms / 37 KB), and `ConnectionHealthClassifier.Classify` allocates 6.94 MB per 10k Clash log lines.
- On Windows, `Process.GetProcessesByName`/`Process.GetProcesses` and WMI `Win32_Process` enumerate all OS processes and threads repeatedly on idle status polls (`winws`+`winws2`), startup (`OrphanCleanup` x3), connect (`ConflictingVpnDetector` x9), and dynamic profile scans (`ProcessScanner`).
- On Windows startup, `ShellMenuRegistrar.Register` unconditionally deletes/recreates 4 HKCU subkey trees and calls `SHChangeNotify(SHCNE_ASSOCCHANGED)` before showing the window.
- Desktop self-contained builds ship all three Avalonia desktop backends via `Avalonia.Desktop` (~2.62 MB cross-OS DLLs on macOS, ~1.86 MB on Windows, ~1.48 MB on Linux), two uncompressed 32-bit BMP `.ico` files (372,526 B each, plus unused `penguin_mascot_white.ico` embedded on Windows), and 5.97 MB of unstripped macOS debug artifacts (`libmscordaccore.dylib`, `libmscordbi.dylib`, `createdump`, `*.pdb`) in `build-mac.sh`.

## What

In scope:
1. `VPNRouter.Core/Services/SettingsLoader.cs` + `VPNRouter.Core/Services/SettingsCloner.cs`:
   - Single-pass streaming `ValidatingSettingsParser` (`IParser`) replacing `YamlStream` DOM + 65k replay buffer for standard configs, with an exact `ReadValidatedSettingsWithDom` (`YamlStream`) compatibility fallback whenever the stream contains YAML aliases, complex mapping keys, or a deserialization error before `StreamEnd` (added per independent review `DESKTOP3-REVIEW-YAML-ALIAS`).
   - Typed `SettingsCloner.Clone` backing `SettingsLoader.Copy` with reflection-verified equivalence to YAML serialization round-trip across all 26 `YamlStaticContext` types (preserving `[YamlIgnore]` exclusion, deep collection isolation, `DualStackRoutes.BindHops`, and PR #890's `ActiveSubscriptionSuggested`, `RandomTrailersExplicitFalse`, and `DisableCookiesExplicitFalse`).
2. Startup regex optimization + span scanning:
   - Convert static `RegexOptions.Compiled` regexes in `CrashReporter`, `DiagnosticsRedactor._urlKeepHost`, `MainWindowViewModel`, `ProblemDetector`, and `MacPrivilegePolicy` to `[GeneratedRegex]` (`CrashReporter` moved from `Lazy<Regex>` to `[GeneratedRegex]` per review `DESKTOP3-REVIEW-CRASH-OOM` so neither startup nor an `OutOfMemoryException` crash report invokes `Reflection.Emit`).
   - Keep `DiagnosticsRedactor`'s two complex log-scanning regexes (`_logQuotedSecret`, `_logUnquotedSecret`) as `Lazy<Regex>` with `RegexOptions.Compiled` and `LazyThreadSafetyMode.PublicationOnly` (preserving JIT speed after `[GeneratedRegex]` regressed `DiagnosticsRedactor` +365%, ensuring a transient OOM is never cached, and keeping crash-path allocation strictly below baseline because `_urlKeepHost` and YAML serializers are not constructed during log redaction).
   - Keep `TunAdapterDiagnostics.OwnedNamePattern` unchanged because `TunAdapterReadinessTests.TunDiag_OwnedNamePattern_IsAStaticCompiledRegex` enforces via reflection that it stays a `static readonly` `RegexOptions.Compiled` field.
   - Replace the two `ConnectionHealthClassifier` regexes with exact zero-allocation `ReadOnlySpan<char>` parsers.
3. Windows lightweight process snapshot (`VPNRouter.Core/Services/WindowsProcessSnapshot.cs`):
   - Single-pass `CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS)` helper with pinned-handle live process identity verification (`VerifyProcessIdentity`/`VerifyPidIdentity`), `.exe`-exact `MatchesProcessName` matching `Process.GetProcessesByName`, `NormalizeToExeName` matching `Process.ProcessName + ".exe"`, `Pid <= 0` exclusion, cycle-safe `CollectDescendantNames`, and automatic fallback to existing managed/WMI paths (hardened per review `DESKTOP3-REVIEW-PID-IDENTITY` and `DESKTOP3-REVIEW-SCANNER-CASE`).
   - Adopt in `ProcessQuery` (cache, single, and `AnyAlivePairWindows`), `RuntimeStatusDetector` (`GetZapretStates`), `OrphanCleanup`, `ConflictingVpnDetector`, `ProcessScanner`, and `ZapretLegacyServices`.
4. Windows startup shell idempotency + server-list/startup tidies:
   - Make `ShellMenuRegistrar.Register` idempotent via testable `ShellMenuSync` (skip deletes, writes, and `SHChangeNotify` when HKCU keys already match).
   - Keep `ShortcutSelfHeal.EnsureTrampolineTarget` on its baseline Windows Shell COM path (the earlier `ShellLinkReader` prototype was removed per review `DESKTOP3-REVIEW-LNK` because `LinkTargetIDList`, `ForceNoLinkInfo`, `HasExpString`, and `PreferEnvironmentPath` can diverge from `LinkInfo`).
   - Assign backing fields directly in `ServerViewModel(VlessServerEntry)`, batch `ServerHealthStore.GetFreshRecords` (preserving PR #890 per-AWG-profile keys) across list load and `RefreshProviderRiskFlags`, early-return `MarkOrphanServers` when `Servers.Count == 0`, add single-read `HostsManager.ReadInstallFlags()`, and initialize `_lastSkiaPurgeAt = DateTime.UtcNow`.
5. Desktop disk footprint:
   - Replace `Avalonia.Desktop` metapackage in `VPNRouter.App.csproj` + `Program.cs` with target-OS backend (`Avalonia.Win32` / `Avalonia.Native` / `Avalonia.X11` via `_DesktopTargetOs`) + `Avalonia.Skia` + `Avalonia.HarfBuzz`.
   - Losslessly PNG-compress >=64px frames in `VPNRouter.App/Assets/penguin_mascot.ico` (`372,526 -> 58,835 B`) and `penguin_mascot_white.ico` (`372,526 -> 60,894 B`) while keeping 16..48px 32-bit DIB frames for Win32 compatibility, update `tools/icons/make-icons.py`, and exclude unused `penguin_mascot_white.ico` from Windows `AvaloniaResource`.
   - Set `CopyOutputSymbolsToPublishDirectory=false` in Release for `VPNRouter.App.csproj` and strip `*.pdb`, `createdump`, `libmscordaccore.dylib`, `libmscordbi.dylib` in `build-mac.sh` (parity with `build.ps1`).

Exclusions and invariants:
- Preserve `System.GC.ConserveMemory=9` and `System.GC.RetainVM=false` (`RuntimeConfigMemoryTests`).
- Do not enable `PublishTrimmed` or `PublishReadyToRun`.
- Preserve `config.yaml` wire format, privacy/redaction rules, sing-box verification, VPN routing/blocking policy, PR #890 AWG profile fidelity, and visible UI/typography (`Avalonia.Fonts.Inter` preserved).
- Do not repeat Cycle 1/2 discarded experiments (lazy advanced tabs, deferred Pictogram geometry).
- Windows worker (`WINBRAT`) was not occupied during this cycle; local verification ran on ARM Mac mini and full multi-OS verification runs in GitHub PR CI.

## Verification

ARM Mac mini (`mac-worker`) load preflights recorded before verification runs on `1d3dcc28`:
- Full build/test/publish preflight: 10 CPUs, load `1.09 / 1.20 / 1.25`, 65% free memory, swap `1212.06M / 2048.00M`, `/tmp` free `13,296 MiB`, macOS SDK `26.5`, private .NET SDK `10.0.404`, no competing build jobs.
- Paired control A/B preflight: 10 CPUs, load `1.49 / 2.13 / 1.77`, 65% free memory, swap `1204.06M / 2048.00M`, `/tmp` free `13,304 MiB`, macOS SDK `26.5`, private .NET SDK `10.0.404`, no competing build jobs.

1. Build: PASS on ARM Mac mini (`1d3dcc28` -- `dotnet build VPNRouter.sln -c Release`: 0 errors, 377 warnings matching baseline). Multi-platform publish audit (`ALL_PUBLISH_AUDITS_PASSED` on `1d3dcc28`):
   - `osx-arm64` raw: 224 files / `124,392,387 B` (118.63 MiB), `VPNRouter.App.dll` `3,400,704 B`, `VPNRouter.Core.dll` `3,466,752 B`, target backend only, dark+white ICO present.
   - `osx-arm64` post-`build-mac.sh` strip: 220 files / `118,994,607 B` (113.48 MiB), zero PDBs, zero cross-OS Avalonia DLLs.
   - `linux-x64` raw: 227 files / `115,164,559 B` (109.83 MiB), `Avalonia.X11` + `Avalonia.FreeDesktop` + `Tmds.DBus.Protocol` only, zero Win32/Native/Desktop DLLs, dark+white ICO present.
   - `win-x64` raw: 228 files, `Avalonia.Win32` only, zero X11/FreeDesktop/DBus/Native/Desktop DLLs, `VPNRouter.App.dll` `3,339,776 B` (-60,928 B, `penguin_mascot_white.ico` excluded, `penguin_mascot.ico` present).
   - `VPNRouter.Headless` `linux-x64`: 11 files / `5,395,160 B`, zero Avalonia leakage.
2. Tests:
   - Focused xUnit suite on Mac mini (`1d3dcc28`): **584 passed, 0 failed, 5 skipped** (Windows-only `TunAdapterDiagnostics*` tests); includes all `DesktopPerformanceCycle3Tests`, PR #890 `AwgSubscriptionTests`, `ServerHealthStoreTests`, `TunAdapterReadinessTests`, `PackagedRuntimePolicyTests`, and all touched Core/App slices.
   - macOS privileged helper contract tests (`packaging/macos/tests/run-tests.sh` on `1d3dcc28`): **PASS**.
   - Full `VPNRouter.Tests` on Mac mini:
     - Earlier published snapshot `2927b945`: **6,391 total, 6,206 passed, 12 failed, 173 skipped**.
     - Fixed post-review + PR #890 snapshot `1d3dcc28`: **6,433 total, 6,248 passed, 12 failed, 173 skipped**.
     - All 12 failures match PR #888 base (`de873e7a`) 100% by test name and error cause: 7 `HeadlessRuntimePolicyTests` (`MAC-HEADLESS-FULL-GATE`), 3 `UpdateBackupTests` (`MAC-LOCK-FULL-GATE`), 1 `SingBoxManagerRestartTunLockTests.StartWithJson_FailedConfigWrite_ReleasesLeaseBeforeAnyChildStarts` + 1 `VpnEngineApplyStructuralChangeTests.ApplyAsync_FailedGenerationOrReload_PreservesActiveTunnel(scenario: "damaged-built-in")` (`MAC-ENGINE-FULL-GATE`). Zero new failures.
   - `VPNRouter.Headless.Tests` (`dotnet run`):
     - On Mac mini unmodified `origin/main` (`82cfd6eb`): **40 passed, 2 failed** (`RuntimePolicyChecks` macOS trust path; `LinuxMetadataChecks` host macOS config path).
     - On Mac mini `2927b945` and `1d3dcc28`: **40 passed, exact same 2 failures**.
     - On GitHub Linux CI (`headless-contract` on `2927b945`): **PASS** (re-verified on updated PR #893 HEAD).
   - GitHub PR #893 CI on `2927b945`: 16 checks passed (Linux `test`, all 4 `Windows tests` shards, Android `compile` & `build-apks` & `Leak test: Android 14`, `headless-contract`, `headless-publish`, `packaging-arch`, `go-test-windows`, `grep`, `helper-contract`); `macos-privileged-system` hit a GitHub hosted-runner allocation cancellation and was retried separately. Updated HEAD will run full PR CI.
3. Paired Control Benchmarks (`A/B/B/A/A/B/B/A` on ARM Mac mini, `A=82cfd6eb` `origin/main` vs `B=1d3dcc28`, `n=4` fresh processes per side for cold tests and `n=4` process medians of 9 iterations for warm tests):
   - **Methodology boundary**: The headless first-frame startup harness (`ProfileBaseline.cs`) runs on ARM Mac mini with `Avalonia.Headless` + Skia `RenderTargetBitmap(520x820)` measuring `CrashReporter.Install` + Avalonia headless setup + `SettingsLoader.Load` + `MainWindowViewModel` ctor (via in-memory store parsing YAML) + `MainWindow` ctor/DataContext + `Show`/`UpdateLayout`/first-frame render. It does **not** measure live full Windows launch (OS process spawn, Defender, UAC, Win32 compositor, native COM/Shell, `sing-box` prewarm, orphan cleanup). Disk sizes measure self-contained `dotnet publish` output **without** `sing-box`, plus the `build-mac.sh` strip step (not DMG/Inno/AppImage installers).
   - Cold headless first-frame (500 servers): wall `819.75 -> 779.52 ms` (-4.9%), CPU `812.02 -> 771.48 ms` (-5.0%), alloc `93,754,708 -> 75,063,272 B` (-19.9%); `SettingsLoader.Load` `174.87 -> 153.50 ms` (-12.2%, alloc -22.4%); `MainWindowVM.ctor` `204.94 -> 187.47 ms` (-8.5%, alloc -24.1%).
   - Cold headless first-frame (5 servers): wall `567.66 -> 562.79 ms` (-0.9%), CPU `558.84 -> 553.93 ms` (-0.9%), alloc `16,234,936 -> 15,844,992 B` (-2.4%); `MainWindowVM.ctor` alloc `-20.0%`.
   - Cold type constructors (`n=4`): `CrashReporter` `10.03 -> 0.21 ms` (-97.9%, alloc `407,992 -> 0 B`, -100%), `DiagnosticsRedactor` `8.35 -> 1.54 ms` (-81.6%, alloc -98.5%), `MainWindowViewModel` `1.67 -> 1.31 ms` (-22.1%, alloc -99.0%), `ConnectionHealthClassifier` `0.89 -> 0.02 ms` (-97.8%, alloc -100%), `ProblemDetector` `0.18 -> 0.10 ms` (-44.4%, alloc -97.3%).
   - Warm CPU / allocation paths (`n=4 x 9`): `SettingsLoader.Copy(500)` `39.590 -> 0.135 ms` (-99.7%, alloc `40,642,196 -> 552,352 B`, -98.6%); `SettingsLoader.Parse(100)` `4.835 -> 3.381 ms` (-30.1%, alloc -27.6%); `SettingsLoader.Parse(500)` `109.917 -> 69.897 ms` (-36.4%, CPU `127.730 -> 89.507 ms`, -29.9%, alloc -20.9%); `NewServerVMs+Flags(500)` `0.408 -> 0.289 ms` (-29.2%, alloc -32.1%); `RefreshProviderRisk(500)` `0.122 -> 0.117 ms` (-3.7%, alloc -79.2%); `ConnHealthClassifier(10k)` `2.328 -> 1.627 ms` (-30.1%, alloc `6,940,000 -> 1,240,000 B`, -82.1%); `CrashReporter.Scrub(2k)` `3.929 -> 3.962 ms` (+0.8%, identical alloc); `DiagRedactor.RedactLog(2k)` `19.759 -> 22.931 ms` (+3.2 ms / +16.1% across 2,000 per-line calls to `CrashReporter.ScrubSecrets`, identical alloc -- accepted trade-off for eliminating OOM `Reflection.Emit` compilation in `CrashReporter`).
   - Disk footprint (`osx-arm64` self-contained publish without `sing-box`): base `82cfd6eb` `232 files / 128,150,469 B (122.21 MiB)` -> raw publish `224 files / 124,392,367 B (118.63 MiB)` -> `build-mac.sh` stripped `220 files / 118,994,607 B (113.48 MiB)` (`-9,155,862 B / -8.73 MiB`, `-7.1%`).
4. Review: PASS (independent Neon review of `cb897e6a`/`2927b945` identified 5 defects -- `DESKTOP3-REVIEW-LNK`, `DESKTOP3-REVIEW-PID-IDENTITY`, `DESKTOP3-REVIEW-SCANNER-CASE`, `DESKTOP3-REVIEW-YAML-ALIAS`, `DESKTOP3-REVIEW-CRASH-OOM`; all 5 logged in `plans/OPEN-DEFECTS.md`, fixed in `1d3dcc28`, and verified by regression tests and re-benchmarking).
5. Docs: PASS (this brief Outcome and `plans/OPEN-DEFECTS.md` updated; personal operator paths removed).
6. UI & Characterization: `[AvaloniaFact]` `WindowIcon` ICO load check and headless first-frame render verified on Mac mini; full UI and Windows characterization shards verified in GitHub PR CI.

## Outcome

- Status: READY FOR INDEPENDENT RE-REVIEW AND PR CI (no merge, no release)
- Changed files and delta: `VPNRouter.Core` (`SettingsLoader.cs`, `SettingsCloner.cs`, `WindowsProcessSnapshot.cs`, `ProcessQuery.cs`, `ProcessScanner.cs`, `OrphanCleanup.cs`, `ConflictingVpnDetector.cs`, `RuntimeStatusDetector.cs`, `ZapretLegacyServices.cs`, `ConnectionHealthClassifier.cs`, `CrashReporter.cs`, `DiagnosticsRedactor.cs`, `ProblemDetector.cs`, `MacPrivilegePolicy.cs`, `HostsManager.cs`, `ServerHealthStore.cs`), `VPNRouter.App` (`VPNRouter.App.csproj`, `Program.cs`, `ShellMenuRegistrar.cs`, `ServerViewModel.cs`, `MainWindowViewModel*.cs`, `Assets/penguin_mascot*.ico`), `build-mac.sh`, `tools/icons/make-icons.py`, `VPNRouter.Tests/DesktopPerformanceCycle3Tests.cs`, `plans/OPEN-DEFECTS.md`, and this plan.
- Checks: Mac mini `1d3dcc28` Release build (0 errors, 377 warnings), 584/584 focused xUnit tests (incl. PR #890 `AwgSubscriptionTests`), full `VPNRouter.Tests` (6,248 passed, exact 12 baseline Mac P3s), `VPNRouter.Headless.Tests` baseline parity on Mac (40 passed / 2 macOS-only failures identical to `82cfd6eb`), `packaging/macos/tests/run-tests.sh`, multi-RID publish audit (`osx-arm64`/`linux-x64`/`win-x64`/`VPNRouter.Headless`), and paired control A/B (`82cfd6eb` vs `1d3dcc28`). Anonymized logs archived in private operator state outside the repository.
- Review: Independent Neon review completed on `cb897e6a`/`2927b945`; all 5 findings resolved in `1d3dcc28` and ready for re-check.
- Git: Branch `dsh/perf-desktop-cycle-3` updated with `origin/main` (`82cfd6eb`) and pushed to PR #893 without merge or release.
- Follow-ups: Live Windows launch/idle timing of `WindowsProcessSnapshot` and `ShellMenuRegistrar` on `WINBRAT` remains unmeasured in this task because `WINBRAT` was not used; can be measured separately if desired.
- Cleanup: All Mac mini runs used ephemeral temp workspaces deleted on exit; anonymized logs stored in private mode-0700 state outside the repository; git working tree clean.

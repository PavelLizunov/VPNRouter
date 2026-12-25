# Phase: Prune low-signal tests and compact VPNRouter.Tests

Date: 2026-12-25
Branch: `dsh/prune-compact-test-suite-2026-12-25`
Base: `origin/main` (`7fe456a8077b4b06028499c75d823b8734992024`)
Reference (not merged): PR #841 (`origin/dsh/core-test-suite` @ `abd8e6f1`)

## Goal

Reduce agent context footprint and CI runtime of `VPNRouter.Tests` (baseline on `main`: 474 `.cs` files, 3,742 tests, 106,853 lines, 4.21 MB) by:
1. Deleting genuinely low-signal tests (cosmetic UI layout/icons/strings/pictograms/screenshots/pixel-diffs, obsolete migration/one-off probe tests, redundant Assistant UI glue, source-grep tests).
2. Preserving 100% of high-value behavioral coverage: security, privacy/consent, DNS leak protection, firewall rules, process/driver ownership, Unix file permissions (plus porting PR #841's `AppPathsUnixPermissionsTests.cs`), rollback/updater safety, memory/perf regressions, Android core policy/storage/recovery, and all CI/release workflow contracts.
3. Compacting the largest remaining test files (removing cosmetic UI test blocks inside mixed files, deduplicating verbose fixture/builder boilerplate, folding repetitive `[Fact]` permutations into compact `[Theory]` cases) to cut total test code size roughly in half without losing distinct safety assertions.
4. Fixing the `.github/workflows/test.yml` Windows filter bug (`|FullyQualifiedName~VPNRouter.Tests` matched every test on Windows) while ensuring all Windows-specific, security, firewall, DNS, service, updater, rollback, and contract suites continue to run on Windows CI.
5. Updating `VPNRouter.Tests/AGENTS.md` with concise compactness and signal rules so future PRs do not re-bloat the suite.

## Protected Invariants and Workflow Contracts

- Keep every test referenced by `.github/workflows/`:
  - `.github/workflows/test.yml`: `PageScreenshotTests.NetworkPage_SuperStrict_Russian`, `PostShipVerifierContractTests`, `ReleaseToolingContractTests`, `ReleaseDefectGateTests`, `ReleaseSafetyBehaviorTests`, `ReleaseIntegrityWorkflowTests`, `AptReleaseWorkflowTests`, `PlatformReleaseWorkflowTests`.
  - `.github/workflows/test-windows-update.yml`: `Native_MigratedFakeIp`, `Native_DnsttImport`, `Native_Transport`.
  - `.github/workflows/macos-privileged-system.yml`: `MacStop_NeverSpawnedLauncher`, `ReloadConfigJsonWithResult_UnixFailedExactStop`, `ApplyAsync_FailedGenerationOrReload_PreservesActiveTunnel`.
- Keep all security, privacy/consent, DNS, firewall, ownership, rollback, updater, perf/memory, dual-stack, and Android core suites that PR #841 mistakenly deleted (~80 files protected).
- Port PR #841's `AppPathsUnixPermissionsTests.cs` (`0600`/`0700` Unix permission + symlink rejection).

## Scope

- `VPNRouter.Tests/` (delete ~195 low-signal test files + unused fixtures/baseline PNGs; compact top oversized remaining files; trim `PageScreenshotTests.cs` to the single workflow-required test; update `PostShipVerifierContractTests.cs` references to removed `VisualDiffTests.cs`/`BratVerifierContractTests`; add `AppPathsUnixPermissionsTests.cs`; update `VPNRouter.Tests.csproj` and `VPNRouter.Tests/AGENTS.md`).
- `.github/workflows/test.yml` (fix Windows filter; remove deleted class filters).
- `.github/workflows/AGENTS.md` and `docs/agent-contract.md` (remove deleted `BratVerifierContractTests` from contract filter hint).
- No production runtime code changes.

## Verification Plan

- No local `dotnet build` / `dotnet test` (forbidden on development workstation by `AGENTS.md`).
- Local static verification: XML check on `VPNRouter.Tests.csproj`, YAML check on `.github/workflows/test.yml`, cross-file C# symbol reference check across `VPNRouter.Tests/`, workflow `--filter` existence verification, `git diff --check`, and exact before/after file/test/line/byte metrics.
- Full compile + test + platform CI verification on GitHub Actions PR targeting `main` (`compile`, `test`, `characterization-windows`, `headless-contract`, `headless-publish`, and all required checks green at HEAD SHA).

## Pass 2 (Addressing Independent Review Findings)

Following independent review of Pass 1 (`9eb94884`..`659f1236`), applied a second pass on PR #843:
1. **Closed CI filter and post-ship gaps**:
   - Removed stale `FullyQualifiedName!~Headless` exclusion from Linux `test` job in `.github/workflows/test.yml` (restoring all 27 tests of `HeadlessRuntimePolicyTests` and `ConfigGeneratorTests.Tun_NativeDnsIsPreservedOutsideHeadless`).
   - Updated Windows `characterization-windows` job to `--filter "FullyQualifiedName!~PageScreenshot"` so zero Windows-only or Windows-critical tests (`IProcessRunnerContractTests`, `SettingsLoaderRobustnessTests`, `Leak*`, `CrashReporterScrubberTests`, `CustomConfigInjectorTests`, `NightDnsPrivacyRegressionTests`, `PostShipVerifierContractTests`, `BratVerifierContractTests`) are dropped.
   - Removed dead Windows artifact globs (`simple-picker-*.png`, `connection-reports-*.png`) from `.github/workflows/test.yml`.
   - Updated `tools/post-ship-verify.ps1` and `VPNRouter.Tests/PostShipVerifierContractTests.cs` to report `VisualGate = 'PageScreenshotTests'` without phantom `VisualDiffTests`, and restored full driver bundle/CI-job assertions.
   - Updated stale test filter references in `docs/agent-contract.md` and `.github/workflows/AGENTS.md`.
2. **Restored unique high-signal behavioral coverage**:
   - Restored 39 focused behavioral suites (privacy/consent, rollback confirmation & update safety, host-reflection & leak/route verification, real Linux sing-box imported schema check, process/service ownership & failover races, 5 Android session/network/summary suites, ReDoS/streaming/UDP cancellation/failover bounds, and `BratVerifierContractTests`). Moved `SeedPinnedRuntime` into `TgProxyUpdaterRuntimeTests`.
   - Restored focused safety subsets (stripped of cosmetic/UI-glue bloat) for `AssistantSetupPanelTests.cs` (+ `Fixtures/AssistantAbstention.json`), `MainWindowViewModelZapretProbeTests.cs`, `ZapretActionsTests.cs`, and `PictogramTextTests.cs` (WeakReference leak checks only).
   - Restored minor assertion gaps in `VpnctlFakeIpMigrationTests.cs`, `NaiveProxySupportTests.cs`, and 5 behavioral scenarios in `SimpleConnectStatusTests.cs`.
3. **Removed dead helpers and compacted repeated setup boilerplate**:
   - Extracted `VpnEngineTestHarness` into `VPNRouter.Tests/Fakes/VpnEngineStubs.cs`, eliminating ~500 lines of verbatim settings/TUN-cleanup/spawn/cleanup boilerplate across 4 `VpnEngine*Lifecycle*Tests.cs` files.
   - Removed unused private helper methods across `VpnEngineApplyStructuralChangeTests.cs`, `VpnEngineConnectedEventTests.cs`, `MainWindowViewModelAppsModeTests.cs`, `SimpleConnectStatusTests.cs`, `TgProxyOwnershipCharacterizationTests.cs`, `RuntimeStatusAdoptionTests.cs`, `ZapretActionsTests.cs`, and `MainWindowViewModelZapretProbeTests.cs`.
   - Compacted `CustomConfigInjectorTests.cs` (reused existing `AssertSingBoxCheckPasses`), `ConfigGeneratorStrictDnsOverrideTests.cs` (`[Theory]`), `BackgroundProbeShutdownTests.cs` (`CreateProbes`), `SimpleConnectStatusTests.cs` (`CreateVm` overloads), `DnsttGeneratedRefreshTests.cs` (`SaveStore`), `DeepOptimizationRegressionTests.cs`, and `VpnTileLogicTests.cs`.

### Pass 2 Metrics (`VPNRouter.Tests/*.cs`)
- `main` (`7fe456a8`): 474 `.cs` files | 3,743 test methods | 106,853 lines | 4.21 MB
- Pass 2 HEAD: 318 `.cs` files | 2,803 test methods | 82,719 lines | 3.32 MB
- Net reduction: -156 files (-32.9%), -940 test methods (-25.1%), -24,134 lines (-22.6%), -0.89 MB (-21.2%)

## Pass 3 (Closing All Round 2 Independent Review Findings)

Addressed every remaining P1 and P2 finding from Astra Round 2 (`e2e98ed0`):
1. **Instance-scoped Linux capability test seam**:
   - Replaced global `SingBoxRuntimePolicy.HasNetAdminCapabilityOverrideForTests` with an instance-scoped, non-packaged-only parameter `ForTestFile(..., bool assumeNetAdminCapability = false)` + `AssumesNetAdminCapabilityFor(exePath)` checked in `SingBoxManager.Lifecycle.cs` (always `false` for `DefaultProduction` / packaged runtimes, strictly bound to the fixture's exact path, zero cross-test leakage).
   - Removed the stray 3rd assignment on `VlessDeepVerifier_ConstructedOutsidePolicy_UsesFixturePathInsideScope` and added negative test `SingBoxManager_WithoutNetAdminCapability_FailsClosedWithPrerequisiteUnavailable_OnLinux`.
2. **Restored all remaining unique P1 and P2 behavioral suites (24 files + missing cases)**:
   - Privacy/consent/routing: `ConfigPipelineTests`, `ZapretAutoStrategyR4Tests`, `AssistantRouteRecipeViewModelTests`, `AssistantRoutePolicyTests`, `AssistantRouteRecipeTests`, `AssistantApplicationTargetTests` (+ `Fixtures/AssistantAppTargets.jsonl`), `AssistantRepairCandidateTests`.
   - Updates/rollback/process ownership: `ConnectionAttemptClassifierTests`, `ZapretEditionSwitchTests`, `VlessDeepVerifierProcessRunnerTests`, `TunAdapterDiagnosticsHappyPathTests`, `VpnEngineOrchestratorTests`, plus legacy-Python/stale-source/`.activating` `IsInstalledAt` checks in `TgProxyUpdaterRuntimeTests`.
   - Android (6 files): `TunnelStatePromotionTests`, `TunnelStateResyncTests`, `AndroidSimpleHomeSourcesTests`, `AndroidServerPickerListTests`, `SingBoxFeaturesEmbeddedCoreTests`, `PerAppFilterModeTests`.
   - Release & recovery P2: `PostShipLocalContractTests`, `CacheRecoveryTests`, `FreeConfigCacheMigrationTests`, `FreeConfigRecheckMergeTests`, `CustomConfigInjectorForkGateTests`, `VlessPacketEncodingTests`, `VpnTileLogicTests` (`Disconnecting -> Off`), and `NaiveProxySupportTests.Generate_NaiveServer_PassesSingBoxCheck`.
   - Restored missing behavioral tests in `AssistantSetupPanelTests` (3), `MainWindowViewModelZapretProbeTests` (4), and `ZapretActionsTests` (2 safe `UpdateHosts` tests).
3. **Post-ship contracts, skill docs, and leftover dead helpers**:
   - Restored all remaining `post-ship-verify.ps1` contract tokens in `PostShipVerifierContractTests.cs`.
   - Removed stale `VisualDiffTests` references from `.dsh/skills/post-ship-mcp-verify/SKILL.md`, its 6 checklists, `.dsh/skills/audit-overflow-fix/SKILL.md`, and `.dsh/skills/phase-task-launcher/references/brief-template.md`.
   - Removed remaining unused private helpers (`ZapretActionsTests.ScQueryRunning`, `VpnEngineLifecycleTests.SetHealthMonitorField`, `Fakes/VpnEngineStubs.RaiseDummy`).

### Pass 3 Metrics (`VPNRouter.Tests/*.cs`)
- `main` (`7fe456a8`): 474 `.cs` files | 3,743 test methods | 106,853 lines | 4.21 MB
- Pass 3 HEAD: 342 `.cs` files | 2,969 test methods | 87,488 lines | 3.51 MB
- Net reduction: -132 files (-27.8%), -774 test methods (-20.7%), -19,365 lines (-18.1%), -0.70 MB (-16.5%)

## Pass 4 (Closing All Round 3 Independent Review Findings)

Addressed every remaining P1, P2, and documentation finding from Astra Round 3 (`f0e22e9e`):
1. **Restored all 6 remaining P1 behavioral files intact from `origin/main`**:
   - `MacHelperNameExpansionTests`, `ShellVerbRoutingTests`, `ScrubRoutingForAppBridgeTests`, `NetworkInterfaceDetectorTests`, `SingBoxFeaturesGateTests`, `CliStopHandleCharacterizationTests`.
2. **Restored all remaining P2 behavioral checks without cosmetic bloat**:
   - Restored `AwgLimitTests`, `VlessDeepVerifierBehaviourTests`, `VlessDeepVerifierProtocolSupportTests`.
   - Restored `Repair_explains_disabled_auto_route_without_asking_the_model_or_changing_settings` in `AssistantSetupPanelTests.cs`.
   - Ported exact 5-field disclosure contract checks into `BackgroundProbeConsentTests.cs` and `ConnectionReportConsentTests.cs`, and interactive quick-disable / failed-revocation retry checks (without screenshot/layout assertions) into `BackgroundProbesViewModelTests.cs` and `ConnectionReportsViewModelTests.cs`.
3. **Eliminated all stale doc, checklist, and script references (0 remaining)**:
   - Updated all 6 `.dsh/skills/post-ship-mcp-verify/references/checklist-*.md` files so none claim `PageScreenshotTests` captures removed page cases.
   - Updated `VPNRouter.App/AGENTS.md`, `VPNRouter.Core/AGENTS.md`, `VPNRouter.Service/AGENTS.md`, `VPNRouter.Tools/AGENTS.md`, and `tools/watch-after-push.ps1` to remove all references to deleted test classes.

### Pass 4 Metrics (`VPNRouter.Tests/*.cs`)
- `main` (`7fe456a8`): 474 `.cs` files | 3,743 test methods | 106,853 lines | 4.21 MB
- Pass 4 HEAD: 351 `.cs` files | 3,028 test methods | 88,744 lines | 3.56 MB
- Net reduction: -123 files (-25.9%), -715 test methods (-19.1%), -18,109 lines (-16.9%), -0.65 MB (-15.5%)

## Pass 5 (Final Honest & Safe Restoration — Zero Behavioral Loss)

Following Astra Round 4 (`f8dc8743`) and a full audit of all 124 previously deleted `.cs` files, restored **every** remaining real behavioral, defect-regression, security, routing, migration, serialization, probe, cancellation, and ViewModel-logic suite (87 `.cs` files restored byte-for-byte from `origin/main`):
1. **All 11 Astra Round 4 findings restored**:
   - P1 defect regressions (8): `AutoSelectServerPoolTests`, `DnsttSelectionRefreshTests`, `SharedConfigSelectionTests`, `YamlStaticContextRoundTripTests`, `DeepVerifyProbeCancellationTests`, `ServerHealthPhaseMapperTests`, `FreeConfigMultiProtocolParseTests`, `ConflictingVpnDetectorTests`.
   - Compact behavioral suites (3): `PsProcessLineParserTests`, `MergeUserCustomizationTests`, `SetupWizardViewModelTests`.
2. **All 76 remaining behavioral/regression suites restored from full audit**:
   - Including `BratYamlReproTests`, `NightBaselineRegressionTests`, `NightConnectionsFreshnessTests`, `ViewModelTests`, `Phase3StjJsonRoundTripTests`, `Phase4StjRoundTripTests`, `AwgJsonContextRoundTripTests`, `SettingsMigratorMtuTests`, `CustomRulesV2_30_MigrationTests`, `SingBoxManagerStateMachineTests`, `SingBoxManagerCleanupPathTests`, `SingBoxManagerSuppressExitedEventTests`, `TgProxyOneButtonMvpTests`, `TunMtuPersistenceTests`, `TunAdapterDiagnosticsProcessRunnerWireShapeTests`, `ServerHealthClassifierTests`, `ServerHealthClassifierEdgeTests`, `ServerHealthProbeVerifiedTests`, `ServerViewModelHealthVerdictTests`, `SimpleConnectPolicyTests`, `SimpleInputDetectorTests`, `ProfileApplicationTests`, `ProblemDetectorTests`, `ZapretModesTests`, `ZapretProbeCacheTests`, `ZapretFlowsealParserTests`, `HysteriaBrutalCalibrationTests`, `HysteriaSoleProxyTests`, `NaivePairingUdpLivenessTests`, `DnsTunnelLabelTests`, `AutostartHelperShapeTests`, and all other non-cosmetic behavioral suites.
3. **Only 37 `.cs` files + 6 binary PNGs remain deleted** (zero non-screenshot entries in `plans/OPEN-DEFECTS.md`, zero broken code refs):
   - Screenshots / VisualDiff / Headless GUI / UiProbe (6 `.cs` + 6 `.png`): `VisualDiffTests`, `VisualDiffHelper`, `PageScreenshotDesignTests`, `DesktopPictogramScreenshotTests`, `HeadlessGuiTests`, `UiProbeHeadlessTests`, `screenshots/baseline/*.png`, `screenshots/page-*.png`.
   - Test-fake self-tests, orphaned hash helper, brittle doc-linter, reflection binder, covered duplicate (8 `.cs`): `AgentContextContractTests`, `AndroidAppSourceSurfaceHashHelper`, `AssistantWindowAutomationTests`, `Fakes/AssistantWindowAutomation`, `IFileSystemContractTests`, `ISettingsStoreContractTests`, `AutostartContractTests` (covered in `TgProxyUpdaterRuntimeTests`), `MainWindowViewModelCharacterizationTests`.
   - Pure UI cosmetic / layout / window size / icons / fonts / flags / themes / strings / badges / subtitles (23 `.cs`), with all embedded consent/disclosure/retry invariants explicitly preserved in `BackgroundProbeConsentTests`, `BackgroundProbesViewModelTests`, `ConnectionReportConsentTests`, and `ConnectionReportsViewModelTests`.
4. **Cleaned final stale references**:
   - Updated `.gitignore` (removed stale `VisualDiffTests` / `page-*.png` exceptions), `.githooks/post-push` and `docs/agent-contract.md` (removed stale `.git-suggested-hash-bump.txt` references). `VPNRouter.Core/VPNRouter.Core.csproj` comment now matches restored `Phase3StjJsonRoundTripTests` + `Phase4StjRoundTripTests`.

### Final Pass 5 Metrics (`VPNRouter.Tests/*.cs`)
- `main` (`7fe456a8`): 474 `.cs` files | 3,742 test attrs | 106,853 lines | 4.21 MB
- Pass 5 HEAD: 438 `.cs` files | 3,487 test attrs | 98,396 lines | 3.89 MB
- Net reduction: -36 `.cs` files (-7.6%), -6 binary PNGs, -255 test attrs (-6.8%), -8,457 lines (-7.9%), -323 KB (-7.5%), with 100% of real behavioral, security, privacy, routing, migration, and defect-regression coverage preserved plus fixed Linux/Windows CI filters and shared test harnesses.

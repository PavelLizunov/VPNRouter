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

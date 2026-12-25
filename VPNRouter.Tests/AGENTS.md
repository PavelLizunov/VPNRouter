# VPNRouter.Tests

xUnit test suite covering `VPNRouter.Core`, `VPNRouter.App` (Avalonia headless), `VPNRouter.Headless`, and shared `VPNRouter.Android` / `VPNRouter.CLI` / `VPNRouter.Service` logic.

## Quick Verification

Do not run local builds or test runs on the development workstation (see root `AGENTS.md`). Run on a trusted worker or in GitHub CI:

```powershell
dotnet build VPNRouter.sln -c Release
dotnet test VPNRouter.Tests/VPNRouter.Tests.csproj -c Release --no-build
```

## Keep Tests Compact and High-Signal

Keep `VPNRouter.Tests` small enough that agents can read relevant files without wasting context:

- **Write behavioral tests** for security boundaries, privacy/consent gates, leak and DNS protection, firewall/routing rules, process/driver ownership, updater/rollback safety, memory/perf regressions, parsers, and release contracts.
- **Do not add low-signal tests** for cosmetic UI layout, copy/localization strings, icon glyphs, pixel/screenshot diffs, trivial getter/setter round-trips, or brittle source-grep checks of implementation lines.
- **Keep code concise**: collapse input/edge-case permutations into `[Theory]` with `[InlineData]` or compact `TheoryData`, reuse helpers in `Fakes/` instead of duplicating fixture builders, and avoid multi-hundred-line setup boilerplate.

## Structure & Layout

- Keep one test class per correspondingly named `.cs` file; established suffixes include `Tests`, `Test`, and `Fact`.
- `TestAppBuilder.cs`: Assembly-level Avalonia AppBuilder (`[assembly: AvaloniaTestApplication(...)]`).
- `PageScreenshotTests.cs`: Minimal headless render gate for `.github/workflows/test.yml` (`NetworkPage_SuperStrict_Russian`).
- `AppConfigDetourTests.cs`: Pins `detour-v1` request header, opaque URI metadata, active-chain selection, exact `chain-entry`/`proxy.detour` output, and fail-closed invalid-chain behavior.
- `DeepVerifierDnsPrivacyTests.cs`: Pins encrypted direct bootstrap DNS in transient VLESS and free-config verification configs.
- `AppPathsUnixPermissionsTests.cs`: Pins owner-only Unix permissions (`0700` dir, `0600` file) and symlink rejection.
- `Fakes/`: Reusable in-memory stores and process/network/state seams for deterministic tests.

## Critical Patterns & Execution Invariants

### Test Framework Selection
- Use `[Fact]` for one-case pure unit tests and `[Theory]` for data-driven variants.
- Use `[AvaloniaFact]` / `[AvaloniaTheory]` when instantiating ViewModels, Windows, or Avalonia dispatcher components.

### sing-box Binary Integration
- Integration tests calling `sing-box check` must gracefully return/skip when the binary is absent (`if (!File.Exists(path)) return;`).

### Testhost Locking
- Avoid running parallel `dotnet build` while `dotnet test` or `testhost.exe` is active to prevent DLL lock errors.

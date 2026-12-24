# VPNRouter.Tests

xUnit test suite covering `VPNRouter.Core` business logic and `VPNRouter.App` Avalonia UI (headless mode).

## Quick Verification

```powershell
dotnet build VPNRouter.sln -c Release
dotnet test VPNRouter.Tests/VPNRouter.Tests.csproj -c Release --no-build
```

## When to add a test

The suite is intentionally small. An ordinary change adds no test. Add one only when
the failure would harm people, money, data, privacy or access, or stop the service,
and no existing test would catch it. Prefer extending an existing test.
Before keeping a new test, break the protected behavior and confirm the test fails.
Do not add tests that only search source or documentation text.
This rule overrides broader "behavior changes require tests" wording elsewhere.

## Structure & Layout

- Keep one test class per correspondingly named `.cs` file; established suffixes include `Tests`, `Test`, and `Fact`.
- `TestAppBuilder.cs`: Assembly-level Avalonia AppBuilder (`[assembly: AvaloniaTestApplication(...)]`).
- `UiProbeHeadlessTests.cs` & `PageScreenshotTests.cs`: Headless rendering of every surface and PNG rendering (`screenshots/`).
- `VisualDiffHelper.cs` & `VisualDiffTests.cs`: SkiaSharp pixel regression testing against pinned baselines (`screenshots/baseline/`).
- `AppConfigDetourTests.cs`: Pins the `detour-v1` request header, opaque URI metadata, active-chain selection, exact `chain-entry`/`proxy.detour` output, and fail-closed invalid-chain behavior.
- `DeepVerifierDnsPrivacyTests.cs`: Pins encrypted direct bootstrap DNS in transient VLESS and free-config verification configs.
- `Fakes/`: Reusable in-memory stores and process/network/state seams for deterministic tests.

## Critical Patterns & Execution Invariants

### Test Framework Selection
- Use `[Fact]` for one-case pure unit, data, or converter tests and `[Theory]` for data-driven variants.
- Use `[AvaloniaFact]` when instantiating ViewModels, Windows, or Avalonia dispatcher components.

### sing-box Binary Integration
- Integration tests calling `sing-box.exe check` must gracefully return/skip when binary is absent (`if (!File.Exists(path)) return;`).

### Testhost Locking
- Avoid running parallel `dotnet build` while `dotnet test` or `testhost.exe` process is active to prevent DLL lock errors.

### Visual Baseline Diff Strategy
- Visual diff tests run on Windows as pre-ship verification gates. Regenerate and update `screenshots/baseline/` when layout changes are intentional.

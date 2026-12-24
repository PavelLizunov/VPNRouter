# Phase: Refresh Direct NuGet Dependencies, Dependabot Coverage, and Go Toolchain

- **Date:** 2026-12-24
- **Branch:** `dsh/deps-refresh-2026-12-24`
- **Base snapshot:** `main` @ `b20ed6a9` (`v2.54.0-r1`)
- **Supersedes:** Conflicting PR #766 (`build(deps): refresh stable packages and Go toolchain`)

## Why

Several direct package pins lagged behind the rest of the solution and current stable NuGet releases, and `.github/dependabot.yml` did not watch `VPNRouter.Android` or `VPNRouter.Tools/*`:
- `VPNRouter.Android` still pinned Avalonia `12.0.3` (desktop/tests already use `12.2.2`), Serilog `3.1.1` (Core/CLI/Service use `4.4.2`), and `Xamarin.AndroidX.Core` `1.17.0.2`.
- `VPNRouter.Core` Windows-only references pinned `Microsoft.Diagnostics.Tracing.TraceEvent` `3.2.2`, `System.Management` `10.0.0`, and `Microsoft.Win32.SystemEvents` `10.0.0`.
- `VPNRouter.Tests` pinned `Microsoft.Extensions.Hosting.WindowsServices` `10.0.12` while `VPNRouter.Service` already uses `11.0.1`.
- `VPNRouter.Tools/PoolAggregator` pinned `Serilog.Sinks.Console` `6.1.1` and `MaxMind.GeoIP2` `5.2.0`.
- Windows launcher CI workflows pinned mismatched Go versions (`1.21` and `1.26.1`).

## What

1. **`VPNRouter.Android/VPNRouter.Android.csproj`**:
   - `Serilog`: `3.1.1` -> `4.4.2`
   - `Avalonia`, `Avalonia.Android`, `Avalonia.Themes.Fluent`, `Avalonia.Fonts.Inter`: `12.0.3` -> `12.2.2`
   - `Xamarin.AndroidX.Core`: `1.17.0.2` -> `1.19.1` paired with explicit `Xamarin.AndroidX.Core.Core.Ktx` `1.19.1` (avoids D8 duplicate classes observed in PR #766 when transitive `Core.Ktx` stayed on `1.17.0.2`).
2. **`VPNRouter.Core/VPNRouter.Core.csproj`** (Windows-only `ItemGroup`):
   - `Microsoft.Diagnostics.Tracing.TraceEvent`: `3.2.2` -> `4.0.2`
   - `System.Management`: `10.0.0` -> `11.0.1`
   - `Microsoft.Win32.SystemEvents`: `10.0.0` -> `11.0.1`
3. **`VPNRouter.Tests/VPNRouter.Tests.csproj`** (Windows-only `ItemGroup`):
   - `Microsoft.Extensions.Hosting.WindowsServices`: `10.0.12` -> `11.0.1`
4. **`VPNRouter.Tools/PoolAggregator/PoolAggregator.csproj`**:
   - `Serilog.Sinks.Console`: `6.1.1` -> `6.1.2`
   - `MaxMind.GeoIP2`: `5.2.0` -> `6.2.0`
5. **`.github/dependabot.yml`**:
   - Add `/VPNRouter.Android`, `/VPNRouter.Tools/UiProbe`, and `/VPNRouter.Tools/PoolAggregator` to `nuget` directories.
6. **`.github/workflows/sign-windows.yml`, `.github/workflows/test.yml`, `.github/workflows/test-windows-update.yml`**:
   - Align `go-version` to stable `"1.27.5"`.

### Intentionally Held Pins (Verified via NuGet `.nuspec`)
- `SkiaSharp` remains `3.119.4` because `Avalonia.Skia 12.2.2` depends on `SkiaSharp 3.119.4` and its matching `3.119.4` native assets.
- `xunit.v3` remains `3.2.2` because `Avalonia.Headless.XUnit 12.2.2` requires `xunit.v3.extensibility.core [3.2.2, 4.0.0)`.

## Risk and Rollback

- **Risk:** Medium — `Avalonia.Android` 12.2.2, `AndroidX.Core` 1.19.1, and `TraceEvent` 4.0.2 change runtime library versions on Android and Windows. Mitigated by full GitHub CI verification (Linux, Windows characterization + auto-update, Android compile + Play AAB + Android 9 & 14 leak tests) and follow-up live device checks before stable release.
- **Rollback:** Revert the single dependency commit or close the PR without merging.

## Verification Gates

1. Isolated branch `dsh/deps-refresh-2026-12-24` from `main`, XML/YAML syntax validated locally, no local builds or SDK installs.
2. GitHub CI `dotnet test` workflow green on exact HEAD SHA (Linux full suite, Headless, Arch, Go `1.27.5`, Windows characterization + installer).
3. GitHub CI `Android compile check` green (Java tests, `android-arm64` APK, Play AAB, D8 dexing clean).
4. GitHub CI `Android split-tunnel leak test` (Android 9 API 28 and Android 14 API 34) green.
5. GitHub CI `Auto-Update Integration Test (Windows)` green.
6. Review transparency: single-thread self-review (no Neon subagents per owner policy).

## Outcome

- Pending GitHub CI verification.

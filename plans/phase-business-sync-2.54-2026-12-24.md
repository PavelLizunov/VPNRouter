# Sync 2.54.0-r2 core, security, leak fixes, and core bugfixes into business

## Why and authority

The owner requested porting the applicable `main` updates (`v2.54.0-r2`, commit `7fe456a8`) into the `business` (Corp) branch after upgrading the workstation Omarchy `vpnrouter-headless` installation.

`business` is a separate long-lived Corp client line (`origin/business` @ `fac70605`, last synced for Super-strict in PR #815 and for r4 core/Neon UI in PR #745). Blindly merging `main` would import consumer-only surfaces and break Corp contracts. Following the documented precedent in `plans/phase-business-sync-r4-neon-2026-11-26.md` and `plans/phase-super-strict-corp-2026-12-13.md`, this PR selectively ports all Corp-applicable core, security, performance, packaging, and platform updates onto `origin/business`.

## Scope and inclusions

1. **Core engine `sing-box 1.14.10-vpnctl.2` pins and packaging** (from `#837`):
   - Bump `packaging/windows/business-core.ps1`, `build.ps1`, `build-mac.sh`, `.github/workflows/build-linux.yml`, `.github/workflows/build-android.yml`, `.github/workflows/android-compile.yml`, `.github/workflows/test-windows-update.yml`, `.github/SECRETS.md`, `packaging/arch/*`, `tools/native-deps.md`, and guides/tests from `1.14.4-vpnctl.3` to `1.14.10-vpnctl.2`.
   - Remove deprecated `libcronet.dll` / `libcronet.so` bundling where `1.14.10-vpnctl.2` dropped Cronet (`build.ps1`, `build-linux.yml`, `test-windows-update.yml`, `packaging/arch/*`, `VpnctlPackagingCharacterizationTests.cs`).
   - Update Business core pin contract tests (`BusinessUpdatePackagingContractTests.cs`, `BusinessPilotValidationTests.cs`) while preserving `SingBoxFeatures.ReadDesktopVersion()` and `X-VPNRouter-Core-Version` negotiation.
2. **Security, NuGet, AndroidX, Dependabot, and Go `1.27.5`** (from `#834`, `#839`, `#718`, `#719`):
   - Close `CVE-2026-142212`: bump `YamlDotNet` and `Vecc.YamlDotNet.Analyzers.StaticGenerator` to `18.1.2` in Core and Android.
   - Align `Avalonia*` to `12.2.2` across App, Android, Tests, and UiProbe.
   - Bump `Serilog` to `4.4.2`, `Serilog.Sinks.Console` to `6.1.2`, `Serilog.Sinks.File` to `8.0.0`, `Serilog.Extensions.Hosting` to `11.0.1`, `Microsoft.Extensions.Hosting*` to `11.0.1`, `Microsoft.Diagnostics.Tracing.TraceEvent` to `4.0.2`, `System.Management` / `Microsoft.Win32.SystemEvents` to `11.0.1`, `Xamarin.AndroidX.Core` and `Xamarin.AndroidX.Core.Core.Ktx` to `1.19.1`, `Spectre.Console.Cli` to `0.57.2`, `MaxMind.GeoIP2` to `6.2.0`, `Microsoft.NET.Test.Sdk` to `18.13.0`, and `xunit.runner.visualstudio` to `4.0.2`.
   - Align `.github/dependabot.yml` (add `VPNRouter.Android`, `VPNRouter.Tools/PoolAggregator`) and Go `1.27.5` (`test.yml`, `sign-windows.yml`, `test-windows-update.yml`) plus pinned CI actions from `#834`.
3. **Deep optimizations, memory/timer/event leak fixes, and I/O hotspots** (from `#838` + `#750`):
   - Port `#750` (`HealthMonitor.cs` background process rescan must not restart `sing-box`, preserving Business policy guards and `TryHotReloadViaApi`).
   - Port all applicable `#838` fixes across `VPNRouter.Core` (`BoundedProcessOutput.cs`, `ClashLogStream.cs`, `DiagnosticsRedactor.cs`, `FirewallEndpointExtractor.cs`, `HealthCheck.cs`, `HealthMonitor.cs`, `MacProcessMonitor.cs`, `PortOwnerResolver.cs`, `ProcessImagePath.cs`, `ProcessScanner.cs`, `RemoteVersionChecker.cs`, `ServerHealthStore.cs`, `SettingsLoader.cs`, `TcpTlsProbe.cs`, `VpnEngine.TrueSplit.cs`, `ZapretProbeCache.cs`, `Strings.cs`, `AppJsonContext.cs`), `VPNRouter.App` (`Program.cs` 50 MB Serilog rolling, `Converters.cs`, `WindowsServiceHelper.cs`, `MainWindowViewModel.*`, `ServerViewModel.cs`, `SubscriptionViewModel.cs`, `AboutWindow.axaml.cs`, `ApplicationsPage.axaml.cs`, `ServersPage.axaml.cs`, `Localization/Strings.cs`), `VPNRouter.CLI/Program.cs`, `VPNRouter.Service/*`, and `VPNRouter.Android` (`VpnRouterService.java`, `AndroidApp.axaml.cs`, `AndroidApp.VpnLifecycle.cs`, `AndroidApp.FreeConfigs.cs`, `AndroidApp.SubscribePage.cs`, `AndroidConfigBuilder.cs`, `Localization.cs`).
   - Port regression tests (`DeepOptimizationRegressionTests.cs`, Android lifecycle test additions).
4. **Core DNS, Windows TUN PnP, and Android per-app isolation bugfixes**:
   - `#829`: resolve direct custom rules and Russian geo-bypass via `local-dns` (`ConfigGenerator.Rules.cs` + tests, preserving `BusinessDefaults.ApplyDns` custom-rule tracking).
   - `#788`: `WindowsPnpDeviceManager.cs` stale TUN PnP cleanup + tests.
   - `#825`: Android per-app VPN isolation (`AndroidTunnelPolicy.java`, `AndroidTunnelSession.java`, `VpnRouterService.java` + Java tests, preserving Slipstream sidecar support).

## Deliberate exclusions (Standard-only or protocol-coupled surfaces)

- `#837` `Help the project` (`BackgroundProbes` to `ninitux.com`): Standard opt-in consumer telemetry, incompatible with Corp network/privacy policy.
- `#832` Voluntary `ConnectionReports` (`ninitux.com`): Standard-only; Corp keeps its authorized `BusinessDiagnostics` / `BusinessSupportReply` channel.
- `#836` Pinned Hysteria2 `hy2-spki-v1` capability header and native transport subscription pipeline (`#746`/`#749`/`#810`): Corp `BusinessClientHttpTests` explicitly pin `X-VPNRouter-Capabilities` to `detour-v1[, dnstt-v1]` and Corp subscription protocol has not yet migrated to the native-transport capability set.
- Standard Simple-mode Assistant, Zapret2 consumer tab, consumer Simple-mode picker/flags, Google Play-only AAB packaging, and Standard release-prep scripts (`prepare_release.py`).
- `AppVersion.cs` stays at `2.51.2` (no Business release tag is cut by this PR).

## Invariants preserved

- `ProductEdition.IsBusiness`, `BusinessConnectionFile` build guards, `BusinessWindow`, Corp policy/portal transport, Corp support upload, Corp update verification (`UpdateChecker.Business.cs` / `BusinessUpdatePackage`), and Super-strict Corp behavior remain authoritative.
- Standard mode compiled from the `business` tree continues to build and pass all unit/packaging/Arch/Android CI jobs.
- `process_name` casing is preserved; no emoji in code/config/docs; no secrets or real endpoints committed.

## Verification

- No local SDK install, restore, build, or test run on the workstation.
- All build, unit, Business policy, Business core attestation (`verify-business-core.ps1`), Android compile, Arch headless package, and Windows update integration checks must pass in GitHub CI at the exact PR head SHA.
- Local static validation: `git diff --check`, XML/JSON/YAML/Python syntax verification, full diff audit.

## Outcome

Pending implementation and GitHub CI verification.

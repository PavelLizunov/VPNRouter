# Phase: Pre-2.54.0 Deep Optimization and Leak Audit

- **Date:** 2026-12-24
- **Branch:** `dsh/deep-optimization-audit-2026-12-24`
- **Base snapshot:** `main` @ `b20ed6a9` (`v2.54.0-r1`)
- **Owner request:** Perform a deep codebase-wide optimization and memory/handle/concurrency leak audit before cutting stable `v2.54.0`, fix verified high-impact issues cleanly, and verify on GitHub CI.

## Why

A full static index and manual review of 553 production source files (~138.7k LOC across Core, App, Android, Headless, Service, CLI, and GUI) at `b20ed6a9` identified concrete memory/event/timer leaks, UI-thread blocking OS queries, disk-I/O write amplification during bulk server testing, redundant YAML/JSON serializer construction, and hot-path UI allocations.

## What (Verified Findings in Scope)

### P1 Findings
1. **Android `VpnRouterService` leak on restart (`VPNRouter.Android/VpnRouterService.java`)**: `installJavaUncaughtHandler()` registers a new anonymous `Thread.UncaughtExceptionHandler` capturing `VpnRouterService.this` and chaining `previous` on every `onCreate()`, forming an unbounded static reference chain and multiplying crash reports.
2. **Desktop 1 Hz UI-thread Windows NIC enumeration (`VPNRouter.App/ViewModels/MainWindowViewModel.SimpleMode.cs`, `VPNRouter.App/Views/Pages/SubscriptionServerPicker.axaml.cs`)**: `_autoPickResultTimer` reads `vm.AutoPickResult` every second on the UI thread, calling `NetworkInterfaceDetector.GetUnambiguousProbeInterface` synchronously on every tick; `RefreshAutoPicker` also evaluates `vm.AutoPickResult` twice.
3. **Desktop bulk-ping disk-I/O storm (`VPNRouter.Core/Services/ServerHealthStore.cs`, `VPNRouter.App/ViewModels/MainWindowViewModel.ServerTesting.cs`)**: Every server ping/deep-verify callback triggers full `server_health.json` serialization and atomic file replacement on the UI thread (up to 400 full rewrites per 200-server test), and `PruneInPlace` allocates `map.Keys.ToList()` even when nothing is expired.
4. **Zapret UI repeated disk reads (`VPNRouter.Core/Services/ZapretProbeCache.cs`)**: 5 getters in `MainWindowViewModel.Zapret.cs` and 5 in `Zapret2ViewModel.cs` each call `ZapretProbeCache.TryLoad`, doing synchronous `File.ReadAllText` + JSON deserialization on every getter read; `WriteAtomic` allocates `new JsonSerializerOptions` per write.
5. **Repeated YamlDotNet / System.Text.Json serializer graph construction (`VPNRouter.Core/Services/SettingsLoader.cs`, `DiagnosticsRedactor.cs`, `RemoteVersionChecker.cs`, `FirewallEndpointExtractor.cs`, `VPNRouter.Android/AndroidConfigBuilder.cs`)** + **`SettingsLoader` watcher race/timer leak**: `SettingsLoader` rebuilds `StaticDeserializerBuilder`/`StaticSerializerBuilder` and `knownKeys` on every call and lacks locking around `_watcher`, `_debounceTimer`, and `_reloadCallback` (enabling `EnableRaisingEvents` before attaching handlers and leaking overwritten debounce timers).

### P2 Findings
6. **Android insets/scaling handler leak (`VPNRouter.Android/AndroidApp.axaml.cs`)**: `view.AttachedToVisualTree` subscribes 3 anonymous handlers (`insetsMgr.SafeAreaChanged`, `topLevel.ScalingChanged`, `topLevel.PropertyChanged`) with no `DetachedFromVisualTree` cleanup.
7. **Desktop inactive page unsubscription (`VPNRouter.App/Views/Pages/ApplicationsPage.axaml.cs`, `ServersPage.axaml.cs`)**: Missing `AttachedToVisualTree`/`DetachedFromVisualTree` cleanup (`Bind(null)`) when `TrayMemoryTrimmer` unloads inactive `DeferredPage` views.
8. **HealthMonitor debounce timer race (`VPNRouter.Core/Services/HealthMonitor.cs`)**: `OnNewProcessDetected` can race `StopCore()` and leave a newly created `Timer` undisposed after stop.
9. **ClashLogStream restart CTS leak & double UTF-8/UTF-16 encoding (`VPNRouter.Core/Services/ClashLogStream.cs`)**: `Start()` overwrites `_cts` without disposing prior instance; `ReceiveLoopAsync` decodes UTF-8 to `string` then re-encodes in `JsonDocument.Parse(string)`.
10. **ViewModel & Service disposal gaps (`MainWindowViewModel.cs`, `MainWindowViewModel.Problems.cs`, `VPNRouterService.cs`)**: `_resetDisarmCts` not cancelled/disposed on `Dispose()`; `ScheduleMtuMeasurement` runs uncancelled `Task.Delay` and `HealthCheck.ProbePathMtuPayload()` after `Dispose()`; `VPNRouterService.Dispose()` does not cancel `_reloadLifetime` if `StopAsync` was not called.
11. **ProcessScanner unguarded `p.ProcessName` crash & O(R*N) loop (`VPNRouter.Core/Services/ProcessScanner.cs`)**: Second loop accesses `p.ProcessName` outside `try/catch`, throwing `InvalidOperationException` when a process exits mid-scan.
12. **TcpTlsProbe unsynchronized NIC cache (`VPNRouter.Core/Services/TcpTlsProbe.cs`)**: Concurrent `FreeConfigTester` probes race on unsynchronized `DateTime`/`bool`/`int?` statics and trigger thundering-herd `NetworkInterface.GetAllNetworkInterfaces()` calls.
13. **MacProcessMonitor per-tick `HashSet` allocations (`VPNRouter.Core/Platform/macOS/MacProcessMonitor.cs`)**: `Except` + `ToHashSet` allocate 3 temporary sets every 2 seconds.
14. **Desktop 2s UI-thread OS process scan (`VPNRouter.App/ViewModels/MainWindowViewModel.RuntimeStatus.cs`)**: `_runtimeStatusTimer` invokes `RuntimeStatusDetector.IsVpnRunning/IsZapretRunning/IsZapret2Running` synchronously on the UI thread every 2 seconds.
15. **UI hot-path allocations and O(N^2) chain resolution (`ServerViewModel.cs`, `ServerCountryFlags.cs`, `Converters.cs`, `MainWindowViewModel.cs`, `MainWindowViewModel.ConnStats.cs`, `AndroidApp.VpnLifecycle.cs`, `AndroidApp.FreeConfigs.cs`)**: O(N^2) `RefreshChainFlags`, repeated IP-country lookups per row render, per-keystroke `new RegionInfo`, uncompiled regex + dictionary in `ParseStatsShort`, per-call brush/array allocations, and redundant 1 Hz `BindToken`/icon updates on Android.
16. **Windows True Split `where.exe` startup overhead (`VpnEngine.TrueSplit.cs`)**: Replaced per-app `ProcessImagePath.ResolveNameToPath` (`where.exe`, 50-300 ms each) with in-process `ProcessImagePath.ResolveNameOnPath`.
17. **Unbounded child-process `ReadToEnd()` before `WaitForExit(timeout)` (`BoundedProcessOutput.cs`, `ProcessImagePath.cs`, `PortOwnerResolver.cs`, `HealthCheck.cs`, `ServiceInstaller.cs`, `WindowsServiceHelper.cs`, `AboutWindow.axaml.cs`)**: Concurrent stdout/stderr reads bounded by `WaitForExit(timeoutMs)` with process-tree kill on timeout.
18. **Log rolling & UI polish (`Program.cs` in App/CLI/Service, `MainWindowViewModel.cs`, `ApplicationsPage.axaml.cs`, `MainWindowViewModel.CustomRules.cs`, `SubscriptionViewModel.cs`, `AndroidApp.SubscribePage.cs`, `MainWindowViewModel.LocalizedLabels.cs`, `MainWindowViewModel.ConnStats.cs`, `AndroidApp.VpnLifecycle.cs`, `Strings.cs`)**: Added 50 MB Serilog size rolling (`rollOnFileSizeLimit: true`), removed `.Take(60)` running-process truncation, switched all-files picker pattern to `*` for Linux, used `SmpKindServers` Russian pluralization on subscription cards, and localized remaining `conn`, prerelease channel, and rule import filter labels. Note: `ProcessOwnership.ReadConfiguredExecutablePath` was intentionally kept uncached due to `RuntimeStatusAdoptionTests.ConfigReader_EqualLengthSameTimestampRewrite_IsReadFreshEveryCall`, and NuGet dependency bumps (Avalonia Android 12.0.3->12.2.2, TraceEvent 3.2->4.0, System.Management 10->11) are deferred to a post-2.54.0 PR.

## How

- Keep all public APIs, XAML bindings, `process_name` casing, and existing test contracts unchanged.
- Fix each leak with idempotent lifecycle cleanup or synchronization guards without introducing `ObjectDisposedException` races.
- Add targeted unit tests in `VPNRouter.Tests/DeepOptimizationRegressionTests.cs` and a Java contract check in `VPNRouter.Tests/Android/AndroidTunnelLifecycleTest.java`.

## Risk and Rollback

- **Risk:** Medium surface area (multiple subsystems), mitigated by surgical, self-contained edits that preserve every existing contract and public signature.
- **Rollback:** Revert the PR commit(s) or drop branch `dsh/deep-optimization-audit-2026-12-24` before merge.

## Verification Gates

1. Branch isolated (`dsh/deep-optimization-audit-2026-12-24`), no local SDK installs or local builds.
2. GitHub CI `dotnet test` workflow green at exact PR HEAD SHA (Linux tests, Headless publish + contract, Arch packaging, Go test, Windows characterization + installer).
3. GitHub CI `Android compile check` workflow green at exact PR HEAD SHA (Java tests including `AndroidTunnelLifecycleTest`, `android-arm64` APK + Play AAB).
4. GitHub CI `Android split-tunnel leak test` and `grep placeholder fingerprints` green if triggered.
5. `plans/OPEN-DEFECTS.md` updated cleanly with all resolved items marked `[x]`.
6. Review transparency: single-thread self-review performed (no Neon subagents per owner policy; independent multi-agent review not run).

## Outcome

- Pending implementation and CI verification.

# VPNRouter.Core

Core business logic library for VPNRouter (pure C#, UI-free). Shared across `VPNRouter.App`, `VPNRouter.CLI`, and `VPNRouter.Service`.

## Build Targets & Frameworks

- Targets `net10.0` by default. Multi-targeting with `net10.0-android` is opt-in via `/p:EnableAndroidTarget=true`.
- Defines platform compilation constants: `PLATFORM_WINDOWS` and `PLATFORM_ANDROID`.
- Internal helper visibility to unit tests (`VPNRouter.Tests`) and CLI (`VPNRouter.CLI`) is configured via `InternalsVisibleTo` in `VPNRouter.Core.csproj`.

## Quick Verification

Run the canonical Core test oracle:

```powershell
dotnet test VPNRouter.Tests/VPNRouter.Tests.csproj -c Release --filter "FullyQualifiedName~ConfigGeneratorTests|FullyQualifiedName~VpnEngineStartAsyncSeamTests|FullyQualifiedName~SingBoxManagerProcessRunnerTests"
```

## Directory & Subdirectory Map

- `Models/`: Data transfer objects, settings schema, profile structures, engine settings, and sing-box JSON configuration models (`AppSettings`, `Profile`, `ProcessRule`, `VPNConfig`, `AppConfig`, `TunSettings`, etc.).
- `Services/`: Core service implementations and orchestration logic (see [Services/AGENTS.md](Services/AGENTS.md) for subsystem entry points and lifecycle caveats):
  - `VpnEngine.cs` (with `VpnEngine.Failover.cs`, `.TrueSplit.cs`, `.ProfileSources.cs`, `.StartupHost.cs`): Central VPN lifecycle orchestrator (`StartAsync`, `ApplyAsync`, `Stop`). Coordinates profile resolution, process scanning, config generation, firewall management, ETW monitoring, health checks, and true-split driver engagement.
  - `SingBoxManager.cs`: sing-box process lifecycle and restart-only config apply. `PUT /configs` is a 1.14.4 no-op, so `ReloadConfigJsonWithResult` always restarts and then checks `/proxies` for the applied outbound tags within a 2.5s budget.
  - `ConfigGenerator.cs`: JSON generator for sing-box routing, DNS, and outbounds.
  - `CustomConfigInjector.cs` (with `.Routing.cs`, `.Dns.cs`, `.Geo.cs`, `.Compat.cs`): Injects process routing and adjusts DNS/route settings in custom sing-box JSON; inspect the mode-specific branches and validation limits.
  - `LeakProtection.cs`: Safety validation for generated sing-box JSON configs (missing proxy outbounds, DNS strategy, strict routing).
  - `HealthMonitor.cs`: Periodic VPN connectivity health check and automatic restart/backoff logic.
  - `ConnectionHealthClassifier.cs`, `ConnectionHealthState.cs`, `ClashLogStream.cs`: Observe-only connection health telemetry parser, aggregator, and WebSocket subscriber.
  - `VlessServersResolver.cs`: Aggregates subscription endpoints to VLESS server lists (single source of truth).
  - `SubscriptionResolver.cs`, `SubscriptionFetcher.cs`, `VlessUriParser.cs`: Subscription fetching, base64/URI parsing, and configuration mode switching.
  - `ProcessScanner.cs`: Resolves running processes by profile rules and wildcard patterns.
  - `EtwProcessMonitor.cs`: Real-time process event monitor (Windows ETW).
  - `ProcessQuery.cs`: Safe `GetProcessesByName` wrappers (`AnyAlive`, `CountAlive`) ensuring `Process[]` handles are disposed.
  - `RoutingAppListEditor.cs`: App routing list manager for split-tunnel configuration (`TryAddProcessName`, `TryRemoveProcessName`, `IsStillRoutedByAnother` survivor-guard).
  - `FirewallManager.cs`: Windows Firewall manager (`netsh.exe`).
  - `SplitTunnelDriverProtocol.cs`, `SplitTunnelDriverInterop.cs`, `SplitTunnelDriverManager.cs` (with `.Service.cs`, `.Wfp.cs`, `.Device.cs`, `.Pump.cs`, `.NetChange.cs`): True-split kernel driver protocol, P/Invoke interop, and lifecycle manager (`ISplitTunnelDriver`).
  - `ProfileManager.cs`: Merging and source priority resolution for profiles (GitHub > Local > Built-in).
  - `SettingsLoader.cs`, `SettingsMigrator.cs`: YAML settings loading/saving (YamlDotNet) and schema migrations.
  - `ZapretProbeCache.cs`: Zapret probe cache persistence (`%ProgramData%\VPNRouter\cache\zapret_probe.json`).
- `Services/FreeConfigs/`: Free config aggregator pipeline (`FreeConfigAggregator`, `FreeConfigCache`, `FreeConfigTester`, `FreeConfigDeepVerifier`, `FreeConfigGeoIp`, `FreeConfigPoolFetcher`, `FreeConfigSources`).
- `Services/Diagnostics/`: Log export and diagnostic redaction helpers (`DiagnosticsExporter`, `DiagnosticsRedactor`).
- `Services/UpdateSources/`: Update-source contracts and GitHub/sideload implementations.
- `Interfaces/`: Core contracts (`IFirewallManager`, `IProcessScanner`, `IProcessMonitor`, `IProfileSource`). The Windows split-driver contract is declared with its manager in `Services/SplitTunnelDriverManager.cs`.
- `Platform/`: OS-specific platform adapters (see `Platform/AGENTS.md` for cross-platform firewall matrix and DNS hardening):
  - `Platform/Linux/`: `LinuxFirewallManager.cs` (nftables kill-switch) and Linux DNS hardening.
  - `Platform/macOS/`: `MacFirewallManager.cs` (pf kill-switch), macOS DNS hardening, process scanning, and monitoring.
  - `Platform/Android/`: `AndroidSingBoxRuntime.cs` and Android platform helpers.
  - `Platform/Unix/`: Shared parsers for Unix process and DNS command output.
- `Yaml/`: Source-generated YAML context and custom converters.
- `Localization/`: Shared localized string tables (`Strings.cs`, `Strings.FreeConfigs.cs`, etc.).
- `Json/`: `System.Text.Json` source generation context (`AppJsonContext.cs`).
- `AppPaths.cs`: Cross-platform root data directory resolution (`%ProgramData%\VPNRouter` on Windows, `~/Library/Application Support/VPNRouter` on macOS, `~/.config/vpnrouter` on Linux; overrideable via `OverrideDataDir` for Android).
- `AppVersion.cs`: Default development version. Release builds stamp `AppVersion.Version` from their verified tag.

## Critical Invariants & Execution Rules

### Process Casing & Matching (Case-Sensitive)
- Windows `QueryFullProcessImageName` returns exact filesystem casing (e.g. `Discord.exe`).
- Do NOT use `ToLowerInvariant()` when processing `process_name` in `ConfigGenerator.cs`, `ProcessScanner.cs`, or `HealthMonitor.cs`.
- Deduplicate process lists using `StringComparer.OrdinalIgnoreCase`, but preserve original casing to maintain compatibility with sing-box Go map lookups.

### SingBoxManager Lifecycle & Graceful Stop
- Before calling `Kill()` or disposing a sing-box process handle, call `IProcessHandle.SuppressExitedEvent()` (it sets `EnableRaisingEvents = false` in `ProcessRunner.cs`).
- This prevents process exit callbacks (`Exited`) from executing on the thread pool as unexpected crash events during intentional stops or restarts.

### sing-box DNS Direct Route Constraint
- In sing-box routing, `detour: "direct"` causes a fatal launch error when the `direct` outbound is empty.
- Always generate a `dns-direct` outbound with `udp_fragment: true` so non-proxy detour DNS servers point to a valid outbound.

### Subscription to VLESS Aggregation Flow
- In subscription mode, `app.subscriptions[0].servers` stores subscription endpoint sources while `vless.servers` is empty in settings storage.
- Callers of `ConfigGenerator.Generate` MUST call `VlessServersResolver.Resolve` prior to generation to hydrate `Vless.Servers` in memory (handled automatically by `VpnEngine`).

### Capability-gated App-config Detours
- Subscription requests advertise `X-VPNRouter-Capabilities` in this order: `detour-v1`, optional `dnstt-v1`, optional `turnrelay-v1`, `vmess-v1`. The optional entries require HTTPS and the matching `SingBoxFeatures` capability; `outbound` and `detour` URI fields are opaque identifiers and must not be derived from labels or endpoint addresses.
- DualStackRoutes folds adjacent matching VLESS REALITY or TLS gRPC rows within one registration. Only exits get selectors. The original chain keeps its own entry hop, and a paired hop never changes another exit's route. RowKey keeps the original pin while RouteKey includes the exit alternative.
- A selected chained VLESS/VMess target must resolve exactly one usable upstream: VLESS or a complete `turnrelay://` hop. `GetActiveServers` includes that upstream and `ConfigGenerator` emits `chain-entry` as the original exit outbound's detour. For an unpaired chain the exit itself is `proxy`.
- TurnRelay rows are hops only. Their `OutboundId` is the exact `id` from the URI JSON (never prefixed), stay out of normal and auto-select pools, and are rejected as standalone exits. Missing, duplicate, nested, unsupported, or platform-filtered upstreams fail closed; never fall back to a direct target connection.

### Routing & DNS source navigation
- `CustomConfigInjector.cs` adjusts `route.final` and DNS selection by routing mode and strict-DNS settings. Inspect `EnsureSynthesizedRemoteDns` and its stamping helper for fallback resolver output; helper names/comments can lag the emitted values.
- `ConfigGenerator.Dns.cs`, `ConfigGenerator.Route.cs` and `LeakProtection.cs` own generated routing/DNS and validation. Read their mode-specific branches with the startup/apply callers; validation is not a blanket guarantee that every DNS or failure path remains proxy-only.

### Safe Process Query Handles
- All process enumeration in Core must use `ProcessQuery` wrappers (`AnyAlive`, `CountAlive`) or handle `Process[]` arrays inside `try...finally` blocks to explicitly dispose process handles and prevent OS handle leaks.

### Split-Tunnel Driver Seam (Windows)
- True-split tunnel integration on Windows relies on `ISplitTunnelDriver` (`SplitTunnelDriverManager`).
- `VpnEngine.StartAsyncInternal` engages the split driver hook when in exclude mode with non-empty routed lists; `ApplyAsync` re-engages upon process restarts.
- Driver disengagement occurs during `TeardownInternal` after sing-box stops. If the driver is absent or fails, the engine safely fails open to post-capture process rules.

### Firewall Kill-Switch Invariants
- Firewall behavior is mode- and platform-specific. Windows uses per-executable `netsh` rules, not a global full-host block. Linux/macOS arm only when the explicit `isFullTunnel` argument is true, regardless of process-list emptiness. See [Platform/AGENTS.md](Platform/AGENTS.md) for source entry points and failure/cleanup boundaries.
- Missing privilege prerequisites (for example a Linux sudo grant) must be surfaced explicitly; do not describe an unarmed firewall as fail-closed.

## Test Strategy

- Internal methods and helpers (e.g. `SubscriptionFetcher.ParseBody`, `FreeConfigAggregator.PreservePreviousValidation`) are directly testable thanks to `InternalsVisibleTo` declarations in `VPNRouter.Core.csproj`.
- Core test targets in `VPNRouter.Tests` include:
  - `ConfigGeneratorTests`: Validates DNS rules, routing rules, and outbound generation.
  - `VlessServersResolverScopeGuardTests`: Validates subscription aggregation and scope isolation.
  - `ConfigGeneratorEmptyServersGuardTests`: Pin for empty server guard throwing behavior.
  - `LeakProtectionTests`: Protocol-aware dispatch and DNS strategy leak protection.
  - `CustomConfigInjectorTests`: Custom JSON validation, injection, and fail-closed DNS configuration.
  - `ScrubRoutingForAppBridgeTests`: App list additions/removals and survivor-guard process routing.
  - `ProcessOwnershipTests`: Process ownership verification and handle safety.
  - `SubscriptionFetcherParserTests`: Multi-format subscription payload parsing.
  - `FreeConfigAggregatorPreserveTests`: Cache validation merging.

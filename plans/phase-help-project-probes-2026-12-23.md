# Phase - desktop opt-in "Help the project" background probes

- Owner: T3 thread `b235bb16-4326-4dad-9eb5-d155cbe19d67`
- Branch: `dsh/help-project-probes`
- Base: `774847024a055d0d3796a9fb102f70d654e97a8d` (`origin/main`, #832)
- Roadmap: N/A
- Risk: HIGH for privacy, network independence, and trust. The feature performs periodic background HTTPS verification through eligible VLESS REALITY servers and posts aggregate probe outcomes to `https://ninitux.com/api/v1/vpnrouter/probes`. Controls: separate device-local explicit opt-in off by default (independent of #832 manual connection reports), Windows-only physical IPv4 interface binding (`IP_UNICAST_IF` + `route.default_interface`), direct control HTTPS pre- and post-failure verification, strict official-subscription direct VLESS REALITY IPv4 filtering (no relays, no third-party profiles, no arbitrary commands/targets), zero mutations to user VPN/TUN/DNS/firewall/settings/autostart, bounded sequential budget, immediate cancellation on disable/dispose, and fail-closed skips on ambiguity or internal errors.
- Blast radius: `VPNRouter.Core` background probe consent, target allowlist, `VlessDeepVerifier` isolated background HTTPS check, physical-NIC transport, scheduler and fixed HTTP sender; desktop `MainWindowViewModel`, menu, Diagnostics/Support, main-window active banner with quick disable, and dedicated consent window; bilingual strings; privacy/public docs; unit, ViewModel, and headless layout tests.
- Rollback: revert the task branch commits. The feature is off by default and stores no fields in `AppSettings`/`config.yaml`. Deleting the separate device-local consent marker `background-probes.v1` removes its only persisted state. Manual connection reports (#832), subscriptions, servers, active tunnel, routing, DNS, firewall, and autostart are untouched.

## Why

Manual connection reports (#832) only observe servers when a user manually connects to them. To detect ISP-level blocking of direct VLESS REALITY IPv4 servers across volunteer networks without asking volunteers to manually switch servers or disrupt their active VPN, VPNRouter desktop needs a strictly separate, voluntary, low-cost "Help the project" mode (primarily Windows).

Volunteers must explicitly opt in on each device after reading plain RU/EN explanations of traffic cost, recipient, source IP handling, and exact 5-field payload. Turning it on must remain independent from #832 manual reports, must never survive update/import silently, must never configure OS autostart, and must never alter the user's active VPN, TUN, DNS, firewall, or saved server choice.

## What

### Scope

1. **Separate device-local consent (`VPNRouter.Core/Services/BackgroundProbeConsent.cs`)**
   - Separate per-user marker file `background-probes.v1` with distinct content `opt-in-probes-v1`, stored under `%LocalAppData%\VPNRouter` on Windows (rejected under LocalSystem) and `AppPaths.DataDir` on Unix.
   - Completely separate from `connection-reports.v1` (#832) and excluded from `AppSettings`, `config.yaml`, profile exports, subscription imports, updates, and diagnostics exports.
   - Off by default even when #832 connection reports are enabled.
   - Cleared on full reset (`Program.ResetConfigAndExit` `--reset` and desktop `MainWindowViewModel.ResetConfig`), failing closed if deletion fails.

2. **Strict target allowlist (`VPNRouter.Core/Services/BackgroundProbeTarget.cs`)**
   - Official owner subscriptions only (`SubscriptionAssistantClient.IsEligible(feed.Url)`, enabled, non-rejected feeds in `AppSettings.App.Subscriptions`).
   - Direct VLESS REALITY IPv4 profiles only:
     - `protocol == "vless"`, plain TCP transport (`""` or `"tcp"`), `security == "reality"`, `reality.enabled == true`, valid Reality public key / short ID / SNI, valid UUID, passes `PlaceholderDefense`.
     - Canonical public IPv4 literal address (`AddressFamily.InterNetwork`, `address.ToString() == row.Server`, `ConnectionReportTarget.IsPublicIPv4`), port `1..65535`.
     - Rejects any relay/detour (`!string.IsNullOrEmpty(row.DetourVia)` or `row.PairHop != null`), TurnRelay, retired DNS tunnels, `UseAsSingleOutbound`, placeholders, manual `Vless.Servers`, custom configs, and Free Configs.
     - Clones via `row.OriginalRoute()` so dual-stack `DirectIpv6` alternates are never dialed for a `"route":"direct"` IPv4 check and live `AppSettings` rows are never mutated.
   - Deduplicates by canonical `node` hash (lowercase hex SHA-256 of canonical public IPv4 UTF-8).

3. **Safe isolated HTTPS verification (`VPNRouter.Core/Services/VlessDeepVerifier.cs`)**
   - Adds `VerifyForBackgroundProbeAsync` reusing existing `VerificationProxy` (ephemeral loopback TLS-authenticated HTTP CONNECT proxy) and `BuildSingleOutboundConfig` (`route.default_interface = uplink.Name`, no TUN, no DNS/firewall/settings changes, `GOMEMLIMIT = 32MiB`, strict temp-file private creation and guaranteed child-tree kill + temp-file cleanup in `finally`).
   - Lightweight HTTPS-only transfer verification: `https://www.gstatic.com/generate_204?probe=<nonce>` (exact 204 + empty body) and `https://www.cloudflare.com/cdn-cgi/trace?probe=<nonce>` (valid non-local public IP, not reflecting host IP). No bandwidth download, no YouTube/Discord canaries, no UDP STUN.
   - Strict outcome separation:
     - `Verified`: both proxied HTTPS checks succeed while child process stays alive.
     - `Failed`: local proxy bound cleanly, child stayed alive, and both proxied HTTPS requests timed out. An HTTP error or expired overall budget alone cannot confirm a failed route.
     - `Unverified`: local proxy bound cleanly, child stayed alive, but proxied HTTPS checks were partial/ambiguous (e.g. one passed and one failed, or unexpected HTTP body/status).
     - `Skipped`: missing/untrusted sing-box, spawn/bind failure, child exited early, precondition/unsupported, host-IP reflection, or unexpected internal exception (never reported as `failed`).

4. **Physical-route verified scheduler and sender (`VPNRouter.Core/Services/BackgroundProbes.cs`)**
   - Supported on Windows (`OperatingSystem.IsWindows()`), where `NetworkInterfaceDetector.GetUnambiguousProbeInterface(tunName)` confirms a single unambiguous physical Ethernet/Wi-Fi IPv4 interface (`Index > 0`, `HasV4Gateway`, `V4 != null`, no other active TUN/VPN/multi-homed adapter) and `IP_UNICAST_IF` (`SocketOptionLevel.IP`, `(SocketOptionName)31`) forces direct IPv4 TCP sockets onto that physical NIC without using proxies, cookies, redirects, or connection pooling across rounds.
   - On non-Windows desktop OSes, fails closed as unsupported (cannot enable, never writes opt-in marker, never probes or sends; UI states Windows-only limitation honestly).
   - Skips rounds whenever `SafeMode`, `AppAutomationDriver`, `SuperStrictMode`, active Full Tunnel, active connect/apply transition, Zapret/Zapret2, or conflicting/coexisting VPN processes are active, or when the physical uplink or OS network generation changes.
   - Runs sequentially (concurrency = 1) while the app is running: initial grace delay 15s, cadence 15 minutes, max 3 unique nodes per round with round-robin rotation, 45s overall round budget, 5s control timeout, 10s candidate budget (6s HTTP timeout), 8s POST timeout.
   - Requires healthy direct physical control HTTPS (`https://www.gstatic.com/generate_204` -> exact HTTP 204 + empty body) before probing; before reporting `failed`, requires a second healthy post-failure control HTTPS check and unchanged physical route/network generation.
   - Direct HTTPS POST to `https://ninitux.com/api/v1/vpnrouter/probes` over the same physical IPv4 interface (`UseProxy = false`, `UseCookies = false`, `AllowAutoRedirect = false`, `AutomaticDecompression = None`, no auth/tokens, no retries, no offline queue).
   - Exact 5-field JSON body (`application/json`):
     `{"schema":1,"node":"<64 lowercase hex>","protocol":"vless","route":"direct","result":"verified|failed|unverified"}`
   - Success on HTTP 204; all errors/non-204 dropped silently; payload buffer zeroed in `finally`.
   - Disable or dispose immediately cancels the in-flight round, control check, transient sing-box child, and POST with zero queue and zero OS autostart.

5. **Desktop UI and ViewModel (`VPNRouter.App`)**
   - `MainWindowViewModel.BackgroundProbes.cs` + constructor/dispose/settings-snapshot/reset wiring.
   - `BackgroundProbesWindow.axaml` / `.axaml.cs`: dedicated consent modal with plain RU/EN explanation (traffic budget, recipient, IP/ASN/daily UTC memory aggregation with >=5 threshold, 5-field scope, zero IDs/logs/configs, immediate stop, Windows-only notice when unsupported), verbatim endpoint display, collapsed-by-default JSON example, Close focused by default (accidental Enter/Escape never enables), explicit Enable / Turn off action.
   - Visible status banner (`BackgroundProbesBanner`) in `MainWindow.axaml` (shared across Simple and Advanced modes) when enabled or on save error, with a direct one-click quick-disable button (`QuickDisableBackgroundProbesButton`) and click-to-open details.
   - Accessible from the overflow menu Diagnostics section (`BackgroundProbesMenuItem`) and Settings -> Support (`NetworkBackgroundProbesButton`).
   - Manual connection reports (#832) remain untouched.

6. **Documentation and tests**
   - Update `PRIVACY.md`, `docs/guide/privacy-and-trust.md`, `docs/guide/ru/privacy-and-trust.md`, `README.md`, `README.ru.md`.
   - Add unit, ViewModel, and headless Avalonia layout tests covering consent isolation, target filtering, physical-route/control-HTTPS/network-change/failure semantics, 5-field payload & HTTP 204 contract, instant cancellation, reset clearing, non-Windows honesty, and RU/EN Simple/Advanced/narrow UI states.

### Exclusions

- No changes to Android, CLI, Windows Service, or OS autostart.
- No changes to #832 manual connection report behavior or `/api/v1/vpnrouter/quality`.
- No local builds/tests on the control-plane workstation; no pushes, PR creation, merges, or releases (handed off to parent thread).

## How

1. Commit this brief first on `dsh/help-project-probes`.
2. Implement Core services (`BackgroundProbeConsent`, `BackgroundProbeTarget`, `ConnectionReportTarget` internal visibility for `IsPublicIPv4`/`NodeFor`, `VlessDeepVerifier.VerifyForBackgroundProbeAsync`, `BackgroundProbes`, `Strings.BackgroundProbes`).
3. Implement Desktop ViewModel, localization pass-throughs, `BackgroundProbesWindow`, `MainWindow` banner/menu wiring, `NetworkPage` Support button, and `Program.cs` `--reset` marker cleanup.
4. Add focused Core, ViewModel, characterization, and Avalonia headless layout tests.
5. Update `PRIVACY.md`, `README.md`, `README.ru.md`, `docs/guide/privacy-and-trust.md`, `docs/guide/ru/privacy-and-trust.md`.
6. Perform thorough static code/XAML/binding/security self-audit, update brief Outcome honestly (marking station-prohibited builds/tests and unavailable independent review as BLOCKED/deferred for parent CI), and commit cleanly on `dsh/help-project-probes`.

## Verification

1. Build: BLOCKED on control-plane workstation (station build guard prohibits local `dotnet build`; deferred to parent GitHub CI on push/PR).
2. Tests: BLOCKED on control-plane workstation (station build guard prohibits local `dotnet test`; authored unit, ViewModel, characterization, and headless Avalonia layout tests for CI execution).
3. Docs: PASS (`PRIVACY.md`, `README.md`, `README.ru.md`, `docs/guide/privacy-and-trust.md`, `docs/guide/ru/privacy-and-trust.md`, and this brief updated without emojis or secrets).
4. Review: BLOCKED (single-agent execution per task instructions; independent review deferred to parent).
5. UI: BLOCKED on control-plane workstation (headless `BackgroundProbesLayoutTests` authored for CI; WINBRAT verification requires an explicitly authorized candidate ship).
6. Characterization: PASS (28 new Desktop ViewModel bindings pinned in `MainWindowViewModelCharacterizationTests.cs`; all existing #832 and shell bindings preserved; static binding/resource/XAML audit passed with 0 missing bindings, 0 missing resources, 0 hex colors, 0 emojis).

## Outcome

- Status: PARTIAL (implementation, tests, and documentation complete on local branch `dsh/help-project-probes`; build/test/CI/review/push deferred to parent per station build guard and task handoff)
- Changed files and delta:
  - Core: `VPNRouter.Core/Services/BackgroundProbeConsent.cs`, `VPNRouter.Core/Services/BackgroundProbeTarget.cs`, `VPNRouter.Core/Services/BackgroundProbes.cs`, `VPNRouter.Core/Services/VlessDeepVerifier.cs`, `VPNRouter.Core/Services/ConnectionReportTarget.cs`, `VPNRouter.Core/Localization/Strings.BackgroundProbes.cs`
  - Desktop App: `VPNRouter.App/Localization/Strings.cs`, `VPNRouter.App/Program.cs`, `VPNRouter.App/ViewModels/MainWindowViewModel.BackgroundProbes.cs`, `VPNRouter.App/ViewModels/MainWindowViewModel.cs`, `VPNRouter.App/ViewModels/MainWindowViewModel.Settings.cs`, `VPNRouter.App/Views/BackgroundProbesWindow.axaml`, `VPNRouter.App/Views/BackgroundProbesWindow.axaml.cs`, `VPNRouter.App/Views/MainWindow.axaml`, `VPNRouter.App/Views/MainWindow.axaml.cs`, `VPNRouter.App/Views/Pages/NetworkPage.axaml`
  - Tests: `VPNRouter.Tests/BackgroundProbeConsentTests.cs`, `VPNRouter.Tests/BackgroundProbeTargetTests.cs`, `VPNRouter.Tests/BackgroundProbeStringsTests.cs`, `VPNRouter.Tests/BackgroundProbesTests.cs`, `VPNRouter.Tests/Fakes/BackgroundProbesContext.cs`, `VPNRouter.Tests/BackgroundProbesViewModelTests.cs`, `VPNRouter.Tests/BackgroundProbesLayoutTests.cs`, `VPNRouter.Tests/MainWindowViewModelCharacterizationTests.cs`
  - Docs: `PRIVACY.md`, `README.md`, `README.ru.md`, `docs/guide/privacy-and-trust.md`, `docs/guide/ru/privacy-and-trust.md`, `plans/phase-help-project-probes-2026-12-23.md`
- Checks:
  - XAML XML parse check: PASS (`BackgroundProbesWindow.axaml`, `MainWindow.axaml`, `NetworkPage.axaml`)
  - Static binding/resource/name/characterization/emoji/xUnit2017 audit: PASS (23 modal bindings, 26 design tokens, 28 characterization pins, 0 missing, 0 emojis)
  - `gitleaks` branch scan: verified clean after commit
  - `dotnet build` / `dotnet test`: NOT RUN on station (prohibited by station build guard; to be run by parent / GitHub Actions CI)
- Review: deferred to parent (no delegation permitted)
- Git: local branch `dsh/help-project-probes` based on `774847024a055d0d3796a9fb102f70d654e97a8d`; not pushed (`origin/main` unchanged)
- Follow-ups: parent review, push/PR to `main`, GitHub Actions Linux + Windows CI verification, and optional WINBRAT verification after an authorized candidate ship
- Cleanup: none required (no temporary files left in repo)

### Acceptance review

The consent dialog identifies both external check hosts and describes direct IP exposure. No measured traffic ceiling is available. Tests distinguish dual HTTPS timeouts from server responses and local HTTP errors. The test theory uses outcome names to avoid exposing an internal type. Independent review of 17d6032e is in progress.

Neon consent review confirmed the three initial findings and identified a saved split mode preceding Apply. An active tunnel now requires both live routing modes to confirm split. Skip service-managed, unknown and transitioning tunnels. Added a route matrix and a cancellation test during a blocked fake upload including payload clearing. Runtime verification still needs CI.

### PR #837 CI follow-up

GitHub Actions test on 305ba5aa reported 6202 passed, 126 skipped and two failures. Both TRX failures were the narrow overflow menu icon list in Simple and Advanced mode. Added the new globe to the expected sequence and verified its status and command. A static check matched all 13 actions to XAML. The other route and restart findings remain open pending the next green build.

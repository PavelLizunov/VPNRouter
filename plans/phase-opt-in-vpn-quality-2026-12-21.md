# Phase - opt-in VPN connection quality reports

- Owner: T3 thread `b235bb16-4326-4dad-9eb5-d155cbe19d67`
- Branch: `dsh/opt-in-vpn-quality-2026-12-21`
- Base: `bbb35961a7ceb238a966af13be606bdbc21389c7` (`origin/main`, #831, verified)
- Roadmap: N/A
- Risk: HIGH for privacy and trust. The feature sends a network request about a connection. Controls: explicit opt-in off by default, fixed payload and endpoint, no extra probes, no connection-path dependency, fail-closed consent.
- Blast radius: `VPNRouter.Core` report policy, consent, tracker and fixed HTTP sender; desktop ViewModel, menu and diagnostics UI; Android storage, menu, diagnostics and lifecycle observers; bilingual strings; privacy/public docs; focused, VM, screenshot and Android tests.
- Rollback: revert the implementation commits and ship a replacement build. The feature is off by default and keeps no user profile data. Deleting the device-local consent file (desktop) or preference key (Android) removes its only state. Subscription, server, tunnel and routing settings are untouched.
- Phase status: Desktop and Android integrated. All 12 checks passed at `3e1a3c15`. Final documentation and runner restoration await CI.

## Why

The owner wants voluntary, privacy-minimal connection quality reports from VPNRouter
Standard clients. Users must see the state plainly and choose to enable it on each
device after reading a plain Russian/English explanation and an exact payload
preview. Reports give aggregate evidence about official subscription routes
(protocol and route outcomes) without identifying a person, subscriber, server
name, browsing, or credentials. Existing products were considered: crash/report
collection and diagnostics export are support artifacts, not opt-in aggregate
connection outcome counters. No existing repository mechanism sends this schema
and none may be reused without broadening what it collects.

## What

Implementation scope after the approved brief:

### Client policy and privacy contract

- Add a dedicated device-local consent store, not a field in `AppSettings`,
  `AppConfig`, `config.yaml`, or `ConfigShareDocument.ExportedSettings`.
  - Desktop (`VPNRouter.Core`, used by `VPNRouter.App`): a versioned per-user
    marker under LocalAppData on Windows and AppPaths.DataDir on Unix,
    atomic replace via the `SettingsLoader` temp/fsync/rename pattern and
    `AppPaths` private file helpers where applicable. Missing, unreadable,
    malformed or unsupported content reads as OFF.
  - Android (`VPNRouter.Android/AndroidStorage.cs`): a boolean key in the
    existing app-private `vpnrouter_settings` preferences (proposed
    `quality_reports_opt_in`), missing defaults to false. Do not add it to
    `AndroidConfigShare.BuildSnapshot` or `ApplySnapshot`; leave it out of
    profile import, subscription import, reset selection and settings share.
  - Upgrade, new install, config recovery, settings import and Android share
    import keep it OFF or preserve the device's prior explicit choice. A full
    configuration/reset action that clears local app preferences sets it OFF.
- Add a shared Core model and tests with exact field names, no free-form
  extension fields and no logging of request contents:
  - Fixed endpoint: `https://ninitux.com/api/v1/vpnrouter/quality`
  - Method: `POST`
  - Content type: `application/json`, UTF-8 JSON object with exactly:
    `{"schema":1,"node":"<64 lowercase hex>","protocol":"...","route":"...","result":"..."}`
  - `schema`: integer `1`.
  - `node`: SHA-256 of the UTF-8 bytes of the canonical public IPv4 string of
    the selected official subscription server, lowercase hex. Canonicalize
    through `IPAddress` parsing/formatting, never raw label or hostname text.
    Reject non-IPv4, non-public/reserved, loopback, private, CGNAT, link-local,
    multicast, unspecified and broadcast values. Use only an IPv4 already known
    in the selected accepted server metadata (including the paired IPv4 of a
    dual-stack pair). Do not start a new DNS lookup, TCP probe, HTTP test or
    tunnel test. If the canonical public IPv4 is not already known, send no
    report instead of guessing.
  - `protocol`: `vless|grpc|ws|xhttp|hysteria2|tuic|wireguard|other`. Map
    `grpc`, `ws`, `xhttp` transports first; map `hysteria2`/`hy2`, `tuic`,
    `wireguard` protocol families to their exact tokens; map VLESS over plain
    TCP/TLS/REALITY to `vless`; map every other protocol/transport (VMess,
    Shadowsocks, AmneziaWG/other, DNSTT, TurnRelay-only and unknown) to `other`.
  - `route`: `direct|relay|ipv6`. `ipv6` when the accepted selected member uses
    the paired IPv6 route; otherwise `relay` when the selected exit has a
    non-empty `DetourVia`/chain hop; otherwise `direct`. Unknown selection or
    unknown member mapping suppresses the report.
  - `result`: `verified|failed|unverified`.
    - `verified`: existing HTTPS verification through this exact tunnel succeeded.
      Background traffic and aggregate counters alone do not prove success.
    - `failed`: the user-started connection attempt ended in a known network
      failure, not a user cancel.
    - `unverified`: connection was confirmed established but transfer cannot be
      known or no matching HTTPS verification was observed.
- Official subscriptions only: eligibility requires the accepted selected exit
  to come from a recognized official HTTPS subscription URL on ninitux.com
  and an enabled configured `SubscriptionEntry` feed (feed id and row
  key ownership must resolve to that selected exit). Exclude manual VLESS,
  custom JSON, Free Configs/public pool/`UseAsSingleOutbound`, generated/manual
  mode, retired/placeholder rows, disabled feeds, service-managed or external
  tunnels with no known accepted lineage, and auto-group members that cannot be
  mapped to one feed row.
- No extra probes or side effects:
  - Do not add a test button, reachability check, DNS query, statistics poll or
    any new network operation except the one fixed report POST after a known
    manual connection result.
  - Reuse only existing observed lifecycle and traffic signals:
    - Desktop: `MainWindowViewModel.ToggleConnectionAsync`,
      `TwoPhaseStartCoordinator` outcomes, `DisplayedTunnel`/`AcceptedTunnelInfo`
      and existing `MainWindowViewModel.ConnStats` samples from
      `ClashSingBoxApi.GetConnectionsAsync`; no accelerated or new polling.
    - Android: user `OnConnectClicked`, `MainActivity` tunnel-state broadcasts,
      `AndroidApp.VpnLifecycle` `IntentChanged`/`OnStatsReported`; no new
      service, foreground work or polling. Observations are in-memory only and
      are not persisted across process death.
  - Report only manual user-initiated connect attempts when the outcome is
    known. Do not report automatic reconnect, failover, autostart/restore,
    quick-settings tile, CLI/service starts, or a canceled/superseded connect.
    Never emit a cancellation event. Never delay, cancel, retry or change the
    VPN connection for reporting.
  - At most one pending/in-flight report per device. Sending runs off the
    connection path, catches and drops all failures, and has a bounded timeout
    (proposed 10 seconds), no retries, no offline queue, no response-body
    handling. A newer attempt supersedes an older pending report; disable
    cancels both pending and in-flight work immediately.
- HTTP privacy hardening:
  - Fixed HTTPS URI only, certificate validation enabled, no configurable host,
    query or headers.
  - Use an explicit handler/client with cookies disabled and automatic redirects
    disabled; a 3xx is not followed and is treated as a dropped report. Send
    only `Content-Type: application/json` (clear incidental headers); no
    cookies, authorization, bearer/token, user id, device id, names, server
    address, subscriber address, credentials, logs or browsing fields.
  - Ignore response content. Do not log the payload, node hash, server identity
    or response. Diagnostics/log redaction must stay intact.
- Server-side disclosure contract (backend lives outside this repository):
  - State in the explanation, preview and `PRIVACY.md` that the server
    inherently sees the request source address, derives approximate region and
    network ASN locally, keeps only aggregate counters in memory, and that the
    visible network may be the VPN rather than the device's home ISP.
  - No server persistence, raw request logs, identifiers, cookies or auth from
    the client. No backend code or automatic publication in this task.

### Visible UI and consent flow (desktop and Android, simple and advanced)

- Plain RU/EN explanation and exact payload preview before enabling:
  - Show current state (`Off` by default / `On`), fixed endpoint, allowed fields
    and values, a representative payload template with no user data and a
    synthetic documentation-only server hash, what is never sent, server source-address/region/ASN/in-memory
    disclosure, no effect on connection, and "turning off cancels pending and
    in-flight reports".
  - Opening the preview performs no network request. Enable requires an explicit
    confirmation action in that view; Cancel leaves OFF. If persisting ON fails,
    remain OFF and show an error. Disable works from the same view and from the
    main Diagnostics section, cancels pending/in-flight work and persists OFF.
- Desktop (`VPNRouter.App`):
  - Put a persistent text status on the main connection surface in both modes,
    opening the explanation without changing consent. Also add an entry to the
    shared header overflow menu in `MainWindow.axaml` (visible in Simple and
    Advanced modes), plus the Diagnostics/support block in
    `NetworkPage.axaml` for Advanced mode.
  - Add a small dialog/panel (new view + `MainWindowViewModel.QualityReports`
    partial) with the explained preview and enable/disable actions. Bind state
    to the consent store and expose localized strings through
    `VPNRouter.Core/Localization/Strings.cs`,
    `VPNRouter.App/Localization/Strings.cs`,
    `MainWindowViewModel.Localization.cs` and the new partial. Do not hardcode
    RU/EN text in XAML.
  - Keep existing binding contracts and update
    `MainWindowViewModelCharacterizationTests` for any added public bindings.
- Android (`VPNRouter.Android`):
  - Keep a tappable status visible on both home surfaces outside the menu.
    Add a status/control entry next to Export diagnostics in the kebab menu
    Diagnostics section built in `AndroidApp.axaml.cs` (the same popup is
    reachable from Simple home and Advanced shell via `PrepareKebabMenu`).
  - Add a new partial (`AndroidApp.QualityReports.cs`) using the existing
    sheet/overlay patterns (similar to SimpleAssistant / settings overlays) for
    the RU/EN explanation, preview, enable confirmation and disable action.
    Update language refresh and automation ids. No raw strings in code; add
    Core strings and `Android.AndroidApp.Localization` pass-throughs.
  - Show the visible ON/OFF state in the menu row and sheet; update both simple
    and advanced entry points atomically after a successful store write.

### Implementation sequence and stop points

1. This brief-only commit, push and draft PR.
2. Core pure policy/consent/payload/tracker/sender with fakes and tests; verify
   no connection-path changes and no extra probes. Stop for CI green.
3. Desktop VM integration and UI dialog/menu/NetworkPage controls with tests and
   headless screenshots RU/EN narrow. Stop for CI green.
4. Android storage key, menu/sheet UI, manual-intent and lifecycle observers,
   ConfigShare exclusion and tests. Stop for CI green.
5. Docs (`PRIVACY.md`, `README.md`, `README.ru.md`, this Outcome), independent
   review fixes, full worker gates. Stop at review readiness; no merge, tag,
   release or deployment.

Material unknowns and assumptions:
- Verified the receiver contract against vpnctl PR #439 at `45e556a0`.
  It applies a temporary keyed rate limit, keeps daily UTC aggregates in memory
  and suppresses per-network groups below five reports. Check the public
  gateway and retention behavior before rollout. No live requests in tests.
- Selected official servers whose address is a hostname or non-public IPv4 are
  intentionally skipped rather than resolved/probed.
- Android reports only while the app process can observe the existing service
  state/stats; process death drops pending work without spooling.

## Verification

The initial brief passed CI; implementation gates remain pending and
must be executed on an authorized preflighted worker or in exact-SHA CI. Never
run builds/tests on `harness-test` or the development workstation.

1. Build: PENDING implementation. Gate: clean Release solution build on an
   authorized preflighted worker, plus Android Release APK build from
   `VPNRouter.Android/AGENTS.md` (workload and local AAR). Record worker CPU,
   load, RAM/swap, disk, jobs, SDK and exact SHA. No build in this brief phase.
2. Tests: PENDING implementation. Add pure Core tests for consent default/
   corruption/atomicity and independence from `AppSettings`, `SettingsMigrator`,
   recovery and ConfigShare; node canonicalization/hash vectors and rejection of
   private/non-IPv4/hostname; exact JSON keys and enum mappings; official-feed
   eligibility/exclusions; tracker state machine for failed, verified, unverified,
   manual cancel, automatic reconnect, disable, timeout, duplicate and no-report
   paths; sender tests using injected handler for fixed URI/method/headers,
   cookies/redirect/retry/timeout/cancellation behavior and thrown errors not
   affecting connection. Add desktop VM tests (OFF default, preview no request,
   confirm ON, persistence failure stays OFF, disable cancels, RU/EN text,
   characterization bindings), Android storage/ConfigShare exclusion tests,
   headless screenshot tests for simple/advanced/narrow RU/EN, and run focused
   suites plus the full discovered suite. Never send test reports to production.
3. Docs: PENDING implementation. Gate: `PRIVACY.md`, `README.md` and
   `README.ru.md` accurately state opt-in off-by-default, data sent/not sent,
   fixed endpoint, no effect on connection, disable cancellation and server
   source-address/region/ASN/in-memory disclosure. Bilingual UI strings exist in
   the Core table only. Complete this Outcome and run link/diff checks and PR CI.
4. Review: PENDING implementation. Gate: independent `bug-hunt` with distinct
   correctness/connection-safety, privacy/protocol, test-coverage and UI/Android
   lenses. Source-verify findings; fix in-scope blockers; record surprises,
   follow-ups and any unavailable review as BLOCKED, never self-approved.
5. UI and runtime: PENDING implementation. Gate: deterministic headless
   screenshots and binding checks for simple/advanced desktop and Android
   representative viewport, RU/EN, narrow width, preview and OFF/ON states.
   After an explicitly authorized ship, verify the user scenario on fixed
   WINBRAT only via repository tools; live POST to production requires explicit
   owner authorization. No developer-machine fallback.
6. Characterization: N/A for mechanical splits. Existing public ViewModel
   binding characterization must remain green and be extended only for new
   bindings. Preserve existing connection, diagnostics, localization and
   Android menu behavior; tests pin OFF/default and non-reporting paths so the
   feature cannot alter connection handling.

Acceptance scenario matrix to implement and verify:

| Scenario | Expected result and recovery |
| --- | --- |
| Fresh install or upgrade | Reports visibly OFF on desktop and Android in simple and advanced modes; no report request. Existing settings/profiles intact. |
| Open explanation/preview | Shows RU/EN plain explanation and representative payload template; no network request and still OFF until explicit confirm. |
| Confirm enable, then disable | State persists device-locally; disabling immediately removes pending work and cancels in-flight HTTP; no retries. |
| Import/export Android settings or recover config | Consent unchanged by imported settings; new/upgraded/corrupt device state reads OFF; no profile data lost. |
| Manual official subscription connect | One known result: `verified` only with matching HTTPS verification, `failed` on a confirmed network failure, `unverified` on connected with unknown/absent transfer. |
| Manual cancel, automatic reconnect, failover, tile/autostart | No report and no cancellation event; connection behavior unchanged. |
| Non-official or unknown source | Manual/custom/Free Configs/placeholder/unknown node/route/protocol sends no report; no extra DNS or probe. |
| Privacy inspection | Request is fixed HTTPS POST with exactly five schema fields, no cookies/auth/redirects/names/ids/logs; response ignored, failures silent. |

## Outcome

- Partial. Brief commit `092c4416` passed all seven checks in draft PR #832.
  The Core change adds device-local desktop consent, a bounded sender, strict
  official-feed and node selection, passive dual-stack observations, bilingual
  explanations and tests. The release-facing docs describe the intended full
  client. Keep the PR in draft until desktop and Android are integrated.
- Local checks cover the synthetic payload and SHA-256 vectors, documentation
  links, staged whitespace and secret scan. Builds, .NET tests, Android compilation,
  screenshots and live checks were not run on the workstation.
- Independent Core review found a coverage gap in the primary path observation.
  Added cases for a network change before and after selection, a failed switch,
  UDP and nested groups and unknown paths. Aligned the on-hold signing draft
  with the privacy policy. Independent source review of consent generation,
  cancellation, payload and feed eligibility found no confirmed defect. An
  observation about non-public IPv6 addresses matches the existing selector's
  policy. A report requires evidence of the route actually selected and never
  contains the IPv6 address. The test reviewer identified missing in-flight
  supersession and forwarding coverage. Added those tests, a shared start signal,
  precise HTTPS wording and the desktop marker location.
- Core CI passed 12/12 at `c52dd8f0`. GitHub cancelled three macOS allocations
  on `e68162b5` before execution. The temporary macOS 15 ARM64 selector should
  return to macos-latest during final acceptance.
- Desktop adds an always-visible status in both modes, a Diagnostics entry and
  an explanation with a synthetic example. Only the explicit dialog action
  writes consent. Closing, opening and changing UI modes have no such effect.
  A failed OFF write stops the current session and keeps the retry action on
  reopening. A full reset revokes before reserving restart. An external reset
  also removes the marker, checked again on the background send path.
- Consent review at `e14bd23e` confirmed the stale menu test already addressed.
  Added a persistent reset failure message for both modes, narrow-window tests,
  explicit in-flight cancellation wording and a marker deletion fallback for
  startup without a sender.
- UI review at `32332f4a` independently confirmed the reset findings. Added
  fault injection with a temporary marker and no sender, tests using the actual
  main-window modal, a 380 px Diagnostics page, and a 320 x 360 error state.
- Desktop static checks parsed all three changed views and the workflow, found
  the dialog theme resources and mapped 17 new bindings to characterization
  cases. The Windows CI artifact includes the connection report screenshots.
  The desktop candidate still needs exact-revision tests and visual inspection.
- A manual desktop Connect attempt carries a single consent generation through
  retries. Only the matching accepted process and subscription row can report.
  The existing proxy HTTPS check provides success evidence. A terminal warmup
  timeout requires two gateway timeouts before counting it as a failed route.
  Service, assistant, automated starts, ambiguous selectors and cancellations are
  skipped. The separate automatic picker action is excluded. No new probe runs.
  Loopback cases cover successful fallback, two timeouts and controller errors.
- Lifecycle review at `a87909d0` found a skipped timeout when a manual click
  exhausted the verified pool. Keep only the sanitized target until the picker
  reports exhaustion. Clear it before another launch. A successful alternative
  can report the winning route only. Added first-process tests and loopback
  coverage for a local controller error followed by a gateway timeout.
- Independent lifecycle re-review at `6b466ed8` found no remaining defect
  in the change. This was a source check only. Execution is pending on CI.
- Added offline Simple-mode retry cases with separate fake processes for
  exhaustion, a successful fallback, user cancellation, a network change and
  a local launch timeout. An isolated fake lease exercises teardown without
  acquiring the system lock. The assertions check the last reported route.
- Linux Release at `7a4ceb96` built with 6,032 tests passed, 126 skipped and two failed.
  The TRX for job 157062684896 showed both failures in the keyboard
  consent test. Escape and Enter closed the modal on key down. Guard the
  synthetic key release and keep the consent, persistence and HTTP assertions.
  No application code changed in this fix.
- Desktop `c45b39e0` passed 12/12 checks. The Linux TRX recorded 6,034 passed,
  126 skipped and zero failed. All 199 connection report cases passed, including
  both keyboard actions and the five manual retry scenarios. Reviewed 16 Windows
  headless images from run 50885423450 in both languages. The status is visible
  in both modes. The narrow modal keeps confirmation and dismissal visible,
  with long text scrollable. The 320 px warning and retry fit. These are
  synthetic screenshots. A live client and production POST were not exercised.
- Android uses one process-wide sender across Activity recreation. Its private
  boolean is absent by default and written with a checked commit. A failed
  enable removes the in-memory preference, and a failed disable still revokes
  permission for the current session. Server selection reset leaves the choice
  alone. Clearing app data removes consent. Tests cover a missing or invalid
  preference, failed writes and profile imports with a foreign consent field.
- Android places the status under Connect in Simple mode and above the
  Advanced connection controls. The shared Diagnostics menu opens the same
  disclosure. Back dismisses it before the underlying screen. The action uses
  a dedicated double-tap guard. Failed revocation keeps a retry label on both
  screens. The Android sample shows an unverified connection. The keyboard
  temporarily hides the status rows to leave room for the editor.
- The Android UI review at `da080994` found a missing retry label after a
  theme change. Rebuilt controls now use the same state as the visible sheet.
- A manual Android click starts a report only with prior consent. The existing
  config build matches a single generated proxy to its bound subscription
  entry. The Activity retains no extra server entry. Paired paths, selectors,
  multiple proxy routes, errors, selection changes and retries are skipped.
  The same live service command, state event and tunnel session are required
  for an unverified result. Android does not infer transfer or failure from
  an established tunnel, shared counters or a local network outage.
- Independent Android source review at `d2289f10` found no remaining
  blocking issue. Importing a new or edited subscription URL can also start
  a connection after the asynchronous refresh. This shared import/QR path
  intentionally stays silent. A subsequent explicit Connect on the saved
  subscription is eligible. Static checks covered XML, 34 source-order
  groups, profile export isolation, whitespace and the staged secret scan.
- At `3e1a3c15` all 12 checks passed. Linux recorded 6,067 passed and 126
  skipped in the TRX, with 232 passing report cases. Android compiled and the
  Android 9 and 14 leak tests passed. The Windows job was cancelled during
  diagnostic export tests and passed on a single rerun of the same revision.
- The x86_64 APK artifact matched the workflow digest. Interactive QA could
  not start. The Android 16 lab emulator failed to boot through the Device
  panel after a refresh and retry (exit 1). The live consent screen and
  persistence across app restarts remain unverified on Android.
- The final documentation records the platform differences. Restored the
  original macos-latest runner. The final revision needs its own CI result.
- The corresponding server PR #439 passed all 15 checks at `45e556a0`.
  The public proxy and deployment remain unverified. No live report was sent.
- Outstanding before rollout are Android device QA and gateway verification.
  No merge, release or deployment.
- 2026-12-23 UI polish (synced with `main` including #834):
  - Hide the main-screen reports strip when reports are off and there is no save
    error (entry points remain in the overflow menu and Support/Diagnostics).
  - Always show a highlighted green active indicator with a live dot on the main
    screen (both Simple and Advanced modes on Desktop and Android) whenever
    reports are enabled, or a red warning banner if saving revocation fails.
  - Keep the recipient URL visible above the fold in the consent modal/sheet,
    collapse the raw JSON sample behind an explicit toggle (still 0 network
    requests), and use a calm outlined button for turning reports off.

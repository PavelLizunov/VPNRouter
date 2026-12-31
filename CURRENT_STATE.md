# Current state

Canonical live-facts summary. For contract and architecture rules see `docs/agent-contract.md`
and `AGENTS.md`; for worker details see `docs/test-workers.md`; for history see `git show 6491be4c:plans/<file>`.
When release or platform facts change, update this file.

## Releases

- **Current stable** [v2.54.2](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.54.2)
  became Latest on 2026-12-31 at 23:17:39 UTC. The release and its verified
  [r2 candidate](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.54.2-r2)
  share `bab96bfe8a7c74d94ff986efe9dcb1418f205d7b`. No candidate is pending.
  The desktop editor and settings fit shorter windows. Android keeps Cancel
  visible during a reset and distinguishes manual lists from subscriptions.
  Each release passed verification of 18 files, including both True Split
  bundles. Windows 11 passed updates from 2.54.1 to r2 and from r2 to stable.
  APT and Homebrew serve 2.54.2.
  [Release verification](plans/phase-integration-2542-2026-12-31.md#release-results).
- **Omarchy Quattro** distributes its panel and Headless package through
  [separate releases](https://github.com/PavelLizunov/omarchy-vpnrouter/releases/latest).
  [Check both installed versions](docs/guide/install.md#omarchy-quattro)
  before replacing the service.
- **Previous stable** [v2.54.1](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.54.1)
  became Latest on 2026-12-30 at 21:37:18 UTC. The release and its verified
  [r5 candidate](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.54.1-r5)
  share `4aad49a0b3611db19c8791e1046b4e5f88d17d98`.
  Desktop startup and server list refreshes are faster. The app preserves
  distinct AmneziaWG profiles and protects saved Android profiles after a
  failed write. The Android 6 launch fix and macOS 12 helper target are included.
  All 18 files passed verification for each release. Windows 10 passed the
  update from 2.54.0 to r5 and from r5 to stable. APT and Homebrew served 2.54.1.
  [Compatibility and release checks](plans/phase-stable-2541-2026-12-30.md#release-results).
- **Earlier stable** [v2.54.0](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.54.0)
  became Latest on 2026-12-26 at 21:45:56 UTC. Stable and the verified
  [r5 candidate](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.54.0-r5)
  share `e1de67e7ae0302d0da71f795f9c159c62cdf4f54`.
  Auto checks fresh routes, handles removed servers and can use short-lived
  provider hints. Reports and Windows background checks are off by default.
  Both releases passed verification of all 18 files, including True Split.
  The Windows upgrades from 2.53.2 to r5 and from r5 to stable passed.
  [Release verification](plans/phase-stable-2.54.0-2026-12-26.md).
- **Earlier stable** [v2.53.2](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.53.2)
  shipped from `acc80841` on 2026-12-21.
  [Release verification](plans/phase-verify-subscription-2026-12-21.md).
- **Earlier stable** [v2.53.1](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.53.1)
  shipped from `a1034c8a` on 2026-12-21.
- **Earlier stable:** v2.52.0 (2026-12-09), published as Latest at 19:36:19 UTC
  from `7e1407e29b6b2a7b49df13cbfb0970a3c2893733` (release ID `475703818`, 18
  verified assets), promoted from verified candidate `v2.52.0-r4` (release ID
  `475378016`, same commit). Highlights since
  `v2.51.3`: parallel Windows Zapret 2 (`winws2.exe` + Lua + `YouTube WS`)
  alongside untouched Zapret 1, clearer Zapret 1 vs Zapret 2 UX, explicit
  two-step Zapret conflict detection/resolution banner (`ZapretConflictResolver`),
  full-pool Desktop Auto-select retries with `AutoPickProbeLedger` reuse and
  cancellable flicker-free Simple Mode connect, Windows TUN PnP record recovery,
  `sing-box-vpnctl` `1.14.7-vpnctl.1`, Slipstream retirement, and Android
  pre-connect UDP isolation + installer signer guard. All 6 canonical workflows,
  post-publish integrity/APT/Homebrew workflows, native ARM64 in-place upgrade
  (`v2.51.3` -> `v2.52.0-r4`, `2051003` -> `205200004`, prod cert, settings
  retained), and WINBRAT `v2.52.0-r4` post-ship, `2.51.3 -> 2.52.0-r4`
  live-update + 2 cold cycles, and final `v2.52.0` post-ship (2 cold cycles,
  0 errors) passed.
  [Release and assets](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.52.0),
  [Release verification](plans/phase-stable-2.52.0-2026-12-09.md).
- **Previous stable:** v2.51.3 (2026-11-30), published at 10:15:56 UTC
  from `5ebc42e7959e0ef154976ac8412242c9328b6a6e`, the same commit as the
  v2.51.3-r2 candidate. GitHub lists all 18 release assets. Android Simple Home
  adds the grouped server picker, routing controls, and an Assistant sheet.
  Android Advanced opens to the saved configuration source. Desktop Simple Home
  opens Assistant in a bottom sheet with Settings and Diagnostics tabs.
  [Release and assets](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.51.3).
- **Previous stable:** v2.51.2 (2026-11-29), published from `314ca0c7`, the
  same commit as the accepted v2.51.2-r2 candidate. It fixed Android startup
  after removal of an excluded app and reconnecting while the previous tunnel
  stopped. All 18 assets were published. Homebrew and APT served v2.51.2
  after publication. [Release verification](plans/phase-stable-2.51.2-2026-11-29.md).
- **Earlier stable:** v2.51.1 (2026-11-29), cut from verified v2.51.1-r8
  (commit `d0bb6283`), published as Latest at 10:20:42 UTC. All 18 assets, both
  True Split bundles, canonical platform/update/test workflows, integrity, APT
  and strict checks passed; Homebrew and APT served 2.51.1 at the cut. Linux suite:
  4,822 passed, 0 failed; Windows visual slice 28/28. Windows transport tests
  passed TrustTunnel HTTP/2 and HTTP/3, Mieru TCP and UDP, and both
  generated-config checks using local loopback endpoints. Installed update
  checks on the Omarchy Windows 11 guest passed for 2.50.5 -> r8 and r8 ->
  2.51.1. Accepted two-cycle gates passed HTTPS and all five UDP sizes with
  zero lifecycle errors and clean bounded log scans. Some subscription
  endpoints timed out at the upstream VLESS layer; accepted cycles used a
  reachable entry without relaxed assertions. No candidate was in flight at
  that cut.
  Evidence: `plans/phase-stable-2.51.1-2026-11-29.md`.
- **v2.51.1 candidate provenance:** v2.51.1-r8 (2026-11-28, tag `af019f84`), the exact
  commit promoted to stable `d0bb6283`. It ships sing-box-vpnctl
  1.14.5-vpnctl.1 with TrustTunnel HTTP/2 and HTTP/3, Mieru TCP and UDP, and
  TurnRelay chain selection from subscriptions; NaiveProxy and Cronet are
  excluded. Candidate CI, the 18-asset inventory, integrity and APT checks
  passed. Evidence is recorded in the stable receipt above.
  Not verified on real macOS, Linux or Android devices.
- **Earlier stable:** v2.50.5 (2026-10-20), cut from verified v2.50.5-r3
  after explicit owner approval; tag `097393a7`, was Latest until v2.51.1.
  All 18 assets and True Split bundles, canonical platform/update/test workflows,
  integrity, APT and strict checks passed. Homebrew cask and APT served 2.50.5.
  Exact-tag Windows suite: 3459 passed, 19 skipped; visual/protocol slice 26/26.
  Previous-stable 2.50.4 -> r3 updater and stable post-ship each passed two cold
  connection cycles with zero lifecycle errors. No candidate was in flight at
  that cut.
  Evidence: `plans/phase-stable-2.50.5-2026-10-20.md`.
- **Earlier stable:** v2.50.4 (2026-10-19), cut from the candidate v2.50.4-r2
  (same tree; `AppVersion` only loses the suffix) after the owner tested r2 and
  approved the release (tag on main `8ccffed4`). The tray icon is registered again: since v2.50.0 (Avalonia
  12.1.3 creates the icon only for a `TrayIcon.Icons` entry) there was no tray icon and a
  closed window was unreachable. On Windows a `TrayGuard` checks the icon before hiding
  and minimizes to the taskbar when it cannot be shown; a one-time balloon says where the
  icon is. Also after v2.50.3: the home problems card with a one-button fix, the MTU
  probe fix and video guides (v2.50.4-r1). Evidence of the candidates:
  `plans/phase-tray-icon-guard-2026-10-18.md` and
  `plans/phase-home-problems-fix-2026-10-17.md`; the cut:
  `plans/phase-stable-2.50.4-2026-10-19.md`.
  Not verified anywhere: the tray on Linux, macOS and Windows 11.
- **Before that:** v2.50.3 (2026-10-11), cut from the candidate v2.50.3-r1
  (same tree; `AppVersion` only loses the suffix) on the owner's order for a quick
  fix release. One fix after v2.50.2: a geo rule-set file that is damaged on disk
  but keeps its size (`geosite-ru.srs`, `geoip-ru.srs`; used by "Russian traffic
  direct") no longer makes the core exit on every connect. `RuleSetFile.IsValidBinary`
  checks the content, `GeoDataDownloader` downloads a fresh copy and never installs
  a damaged one; without a good copy the config is generated without the bypass.
  Reproduced on WINBRAT with v2.50.2 and verified there with the candidate,
  including the live update from v2.50.2 with a zeroed file. Evidence of the
  candidate: `plans/phase-geo-ruleset-selfheal-2026-10-11.md`; the cut:
  `plans/phase-stable-2.50.3-2026-10-11.md`.
  Not verified anywhere: macOS, Linux and Android on real devices for this fix.
- **Before that:** v2.50.2 (2026-10-06), cut from the candidate v2.50.2-r1
  (same tree; `AppVersion` only loses the suffix) on the owner's order to release
  without further checks: the live update from v2.50.1 and the live scenarios were
  NOT run for this stable. Android fixes after v2.50.1: the release APK is
  arm64-only (45.3 MB instead of 174.9 MB), AmneziaWG and XHTTP subscription
  entries are accepted on Android (`SingBoxFeatures.EmbeddedCore`), the keyboard no
  longer hides the Home field or collapses the page below Android 15, the
  Subscription tab is one column, an in-app About overlay shows the embedded core
  version, the kebab menu results are visible in the Advanced screens, Export
  diagnostics opens the share sheet. Evidence of the candidate:
  `plans/phase-android-abi-awg-keyboard-about-2026-10-06.md`; the cut:
  `plans/phase-stable-2.50.2-2026-10-06.md`. Not verified anywhere: a real Android
  phone (Android 15+), a real AWG or XHTTP tunnel on Android.
- **Before that:** v2.50.1 (2026-10-06), cut from the candidate v2.50.1-r1
  (same tree; `AppVersion` only loses the suffix). v2.50.1 moves the
  program to the core `sing-box-vpnctl` v1.14.2-vpnctl.2 on desktop and Android
  (Android on `libbox-legacy`, API 21 build without naive; the engine start code
  uses the libbox 1.14 `CommandServer` API in `LibboxRuntime.java`). The evidence
  of the cut, including the live update from v2.50.0, is in
  `plans/phase-stable-2.50.1-2026-10-06.md`; the core update itself in
  `plans/phase-core-1.14.2-vpnctl2-2026-10-05.md`.
- **Earlier:** v2.50.0 (2026-10-04), cut from the candidate v2.50.0-r29.
  The evidence of that cut is in `plans/phase-stable-2.50.0-2026-10-04.md`.
- **Last candidate of the v2.50.0 line:** v2.50.0-r29 (prerelease, 2026-10-04). Its Windows binary passed the cold-cycle post-ship check
  on WINBRAT on the first attempt (`tools/post-ship-local.ps1`), the live
  scenarios of `tools/live` (cycles, per-server connects, ping with the VPN off
  and on, mode switches, auto-select, Other versions, all tabs, 600 fast
  clicks), the full Windows test suite (3355 passed, 0 failed) and a headless
  audit of 468 screen cells; macOS, Linux and Android on real devices were not run (see
  `plans/phase-r29-release-2.50.0-r29-2026-10-04.md`). r29 changes no
  connection behavior: it hides `usersecret`, `userpassword`, `authsecret` and
  `authtoken` in logs and crash reports, scrubs the About window error log and
  refuses a malformed host, secret or port for the Telegram proxy link; the
  READMEs were rewritten. r28 fixes what the live runs on r27 found: no pre-connect probe for a selected
  Hysteria2/TUIC/AmneziaWG server (connect 3.7-4.1 s from the home screen),
  auto-select works for a selected Hysteria2/TUIC server (urltest group of the
  same-protocol servers), the Other versions list always offers the three newest
  stable releases next to the newest candidates. r27 is the first block of the night pool: connect 3.6-3.9 s to a chosen
  server and 7.7 s from the home screen (r26: 7-12 s), stop 4.3-4.5 s, honest
  pings with the VPN on, failover that picks a reachable server, IPv6-only and
  AmneziaWG servers reported as "not probed", the Other versions list with
  older candidates on the experimental channel. r26 only fixed the cut-off round badge under the status emblem of the Zapret and Telegram pages. r25 replaced the
  outlined "Simple" pill with a "Home" button (house icon and the word on a
  quiet tint) on desktop and Android, and fits the home screen into its window
  (tighter spacing, default height 820 px). r24 redid the Zapret and Telegram
  proxy pages in the look of the home screen (`Styles/HomeKit.axaml`,
  `StatusEmblem`) and put one segmented strip on the Tools, Servers, Public and
  Applications pages. Earlier candidates: r23, r22, r21 (connection fixes from
  the tester's report on r20), r20, r19, r18. The owner's next real update is
  the check of the driver-lock fix.
- Release policy: rolling `-rN` candidates, stable cut on explicit maintainer
  command after verification and a live-update gate. See `docs/agent-contract.md`
  and the native release skills under `.dsh/skills/`.
- Publication order: accepted main commit -> immutable tag with verified SHA ->
  draft (`--verify-tag --latest=false`, also `--prerelease` for candidates) ->
  all platform staging and tag tests/update -> exact 18 assets/all hashes ->
  explicit tag-ref integrity dispatch with `auto_draft_on_failure=false` ->
  publication in the requested channel. APT and full fixed-WINBRAT verification
  follow publication; dispatch missing integrity/APT runs at the release tag.
  Stable Homebrew notification is explicit after publication because draft
  staging suppresses it. Published corrections require a new version/tag.

## Platforms and how each is built

| Platform | Built by | Notes |
|---|---|---|
| Windows (x64 ZIPs and installer) | `test-windows-update.yml` builds unsigned packages from the tag | [Release preparation](docs/release-strategy.md) verifies the artifacts and stages them in the draft. SignPath configuration disables the unsigned fallback. |
| macOS (DMG / ZIP) | [Private Mac mini or hosted macOS](docs/release-strategy.md#macos-on-the-private-worker), checked by `build-mac.yml` at the exact tag | Apple Silicon; not Developer ID signed or notarized yet |
| Omarchy Quattro (Arch x86_64) | [Arch workflow](.github/workflows/arch-headless.yml) builds the system package | [The plugin and Headless](docs/guide/install.md#omarchy-quattro) update separately |
| Linux desktop (.deb / AppImage / tar.gz) | GitHub Actions `build-linux.yml` on a `v*` tag | `.deb` postinst applies `setcap` for passwordless TUN |
| Android (ARM64 APK) | GitHub Actions `build-android.yml` on a `v*` tag | built and signed in CI; shipped to Releases and `vpn.ninitux.com/android` |

## Known limitations (current)

- **Fail-closed leak protection differs by platform.** Windows has a
  per-process firewall kill-switch and DNS hardening. macOS and Linux have
  default-off, full-tunnel-only global kill-switches (`pf` / `nftables`) plus
  best-effort DNS pinning. Their packet filters cannot implement the Windows
  per-process `block_on_vpn_fail` semantics in split mode.
- **Desktop binaries are unsigned** — no Windows Authenticode or macOS
  notarization. Integrity is verified with `.sha256` sidecars. The fail-closed
  SignPath workflow is prepared, but Windows signing remains owner-blocked on
  OSS enrollment, five repository secrets and the expected-signer variable; see
  `docs/code-signing-signpath-runbook.md`.
- **Android is ARM64-only** and distributed by direct APK download; there is no
  Play Store package yet. The in-app updater (`AndroidApp.AutoUpdate.cs`)
  delivers later signed APKs.

## One-liner install

- Debian, Ubuntu and Mint: `curl -fsSL https://vpn.ninitux.com/install.sh | sudo sh`
- macOS: `brew install --cask pavellizunov/vpnrouter/vpnrouter`
- Windows: `iwr -useb https://vpn.ninitux.com/install.ps1 | iex`
- Android: download the APK from `https://vpn.ninitux.com/android`

# Stable release v2.53.0 (2026-12-20)

## Release identity

- **Stable tag:** `v2.53.0` (release ID `489581111`, `draft: false`, `prerelease: false`, `Latest`, published `2026-12-20T01:26:05Z`).
- **Exact commit:** `acd314bc3432b4d565596066e945fe9f4db54ac4` (promoted from published candidate `v2.53.0-r5`, release ID `489529882`).
- **Release URL:** https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.53.0
- **Assets:** 18 canonical assets (6 Windows, 4 macOS, 6 Linux, 2 Android ARM64), all uploaded with non-zero sizes and verified SHA-256 sidecars.

## Canonical workflows at exact tag `v2.53.0` (`acd314bc`)

- `build-mac.yml`: https://github.com/PavelLizunov/VPNRouter/actions/runs/50560234378 (`success`)
- `build-linux.yml`: https://github.com/PavelLizunov/VPNRouter/actions/runs/50560237511 (`success`)
- `build-android.yml`: https://github.com/PavelLizunov/VPNRouter/actions/runs/50560240608 (`success`)
- `test.yml`: https://github.com/PavelLizunov/VPNRouter/actions/runs/50560243783 (`success`)
- `test-windows-update.yml`: https://github.com/PavelLizunov/VPNRouter/actions/runs/50560246760 (`success`)
- `verify-release-integrity.yml` (draft): https://github.com/PavelLizunov/VPNRouter/actions/runs/50564739448 (`success`)
- `verify-release-integrity.yml` (post-publish): https://github.com/PavelLizunov/VPNRouter/actions/runs/50564862004 (`success`)
- `publish-pages.yml` (post-publish): https://github.com/PavelLizunov/VPNRouter/actions/runs/50564861999 (`success`)
- `notify-homebrew.yml` (post-publish): https://github.com/PavelLizunov/VPNRouter/actions/runs/50564861986 (`success`)
- Homebrew tap `update-cask.yml`: https://github.com/PavelLizunov/homebrew-vpnrouter/actions/runs/50564881910 (`success`, cask `version "2.53.0"`, `sha256 "c5b7fb254ba55a40863bd81106a5f67a60c01a64fa4f0fa91d9bed7bbeee1572"`)
- Live APT index (`https://vpn.ninitux.com/apt/dists/stable/main/binary-amd64/Packages`): `vpnrouter` `2.53.0` (`00e22243631f2e54630cfa4a07cf62145946de7af3cf1c2ab043614035174f5d`)

## Android #689 verification with real `RKNHardering v2.11.0`

Verified on local Android 16 emulator (`VPNRouter_API36_x86_64`, API 36, host preflight: 32 CPUs, load `2.37/3.08/3.28`, `41,122 MiB` available RAM, `456 GiB` free disk) using real `RKNHardering-v2.11.0.apk` (SHA-256 `77d64f300534f9068fb8441fc62d8baa97698d2cf5e7b04e5133f0736399fc59`) and the matching x86_64 lab builds of `v2.53.0-r4` (`d0b17dee`) and `v2.53.0-r5` (`3c1a316a`, identical Android source to `acd314bc`):

1. **Baseline reproduction on `v2.53.0-r4` (`Selected only: Chrome`, `RKNHardering` excluded, `Bypass Russian traffic: ON`):**
   - `RKNHardering v2.11.0` reported verdict `Bypass detected`.
   - `Split tunnel bypass` reported `Detected. VPN network binding: the app can reach both the default non-VPN path and VPN Network` with both the external VPN IP and the direct IP via `SO_BINDTODEVICE(tun0)`.
   - `Xray gRPC API: not found`, `Clash/sing-box REST API: not found`.
2. **In-place upgrade `v2.53.0-r4` -> `v2.53.0-r5` (`versionCode` `205300004` -> `205300005`, preserved `firstInstallTime`, server, and app selection):**
   - **`Selected only: Chrome` (`Bypass Russian traffic: ON`):** `RKNHardering v2.11.0` no longer detected a bypass. Both RU and Non-RU TUN active probes failed (`Android Network binding failed: EPERM`; `SO_BINDTODEVICE(tun0) failed: Connection timed out after 5002ms / 5001ms`), `Split tunnel bypass` reported `VPN IP: unavailable`, and Chrome opened `https://api.ipify.org` over HTTPS through the VPN IP.
   - **`Exclude selected: RKNHardering` (`Bypass Russian traffic: ON`):** `RKNHardering v2.11.0` again reported `VPN IP: unavailable` with both `SO_BINDTODEVICE(tun0)` probes timing out and `EPERM` on Android network binding; Chrome opened `https://api.ipify.org` over HTTPS through the VPN IP.
   - **`All traffic` and clean stop:** Chrome resolved and opened `https://ifconfig.me/ip` through the VPN IP. Disconnect cleanly removed `tun0` from `/sys/class/net`. Zero crashes or unhandled exceptions in `logcat`.
3. **Published signed ARM64 release APK (`VPNRouter-v2.53.0-android-arm64.apk`):**
   - SHA-256 matched sidecar (`sha256sum -c` OK); HTTP 200 confirmed on GitHub release URL.
   - Verified DEX bytecode contains `vpnrouter-approved`, `AndroidTunnelPolicy$Owners`, `getConnectionOwnerUid`, and `findConnectionOwner`, and `libbox.so` is bundled.
   - Note: runtime execution on a physical ARM64 phone or ARM64 emulator was not run in this session (T3 Device hub exposed only local x86_64 Android 16 emulators).

## WINBRAT verification gates (`WINBRAT @ 100.115.182.0`)

1. **Candidate `v2.53.0-r5` clean post-ship (`request_id: vpnrouter-689-r5-verify-20261220`, preflight: 8 CPUs at 20%, `1.85 GiB` free / `6.29 GiB` total RAM, `139 GiB` free on `C:`, console session `tester` Active):**
   - `VPNRouter-v2.53.0-r5-win.zip` SHA-256 verified (`8fa34d4febe0db345832d909fb0d58ebe82281a7c1bbc14bd584c18f753b4c7c`).
   - Result: `POSTSHIP-LOCAL: PASS (version 2.53.0-r5, commit acd314bc3432b4d565596066e945fe9f4db54ac4, 2 cold cycles)`.
   - Lifecycle: `CoreStarted: 2, MonitorStarted: 2, TunReady: 2, HealthRecovered: 2, ErrorCount: 0, FatalCount: 0, UnknownErrorCount: 0`.
2. **Mandatory previous-stable -> candidate live-update gate (`2.52.0 -> 2.53.0-r5`):**
   - Baseline `VPNRouter-v2.52.0-win.zip` SHA-256 verified (`465e2441d34ede814c3a5a6fd1e807aae967174f35e7d36856708c07e9ea1c6d`), deployed.
   - `brat-verify.ps1 -Action liveupdate -Version 2.53.0-r5`: `PASS` (`Lifecycle: Completed`, `HelperDone: true`, `XcopyExitZero: true`, `CopiedCountSane: true`, `ReceiptPresent: true`, `FailedMarkerAbsent: true`, `AppStarted: true`, `InstalledVersionMatches: true`, `ReceiptConsumed: true`).
   - `brat-stability.ps1 -Mode ColdCycles -Version 2.53.0-r5 -Cycles 2`: `PASS`.
   - Lifecycle: `CoreStarted: 2, MonitorStarted: 2, TunReady: 2, HealthRecovered: 2, ErrorCount: 0, FatalCount: 0, UnknownErrorCount: 0`.
   - Cleanup: `brat-stability.ps1 -Mode Cleanup` returned `PASS`; task-owned files removed and mutex released cleanly.
3. **Final stable `v2.53.0` post-ship (`request_id: vpnrouter-stable-2530-post-20261220`, preflight: 8 CPUs at 2%, `1.79 GiB` free / `6.29 GiB` total RAM, `139 GiB` free on `C:`, console session `tester` Active):**
   - `VPNRouter-v2.53.0-win.zip` SHA-256 verified (`6003be669c245c9ae42616e99d367d1a6c4aa276e22c955ed9ee6d6f0be329a4`).
   - Result: `POSTSHIP-LOCAL: PASS (version 2.53.0, commit acd314bc3432b4d565596066e945fe9f4db54ac4, 2 cold cycles)`.
   - Post-cycle state: `GuiCount: 1, CoreCount: 0, TunState: Absent, RouteScope: Direct, WorkingSetMb: 174.3`.
   - Lifecycle: `CoreStarted: 2, MonitorStarted: 2, TunReady: 2, HealthRecovered: 2, ErrorCount: 0, FatalCount: 0, UnknownErrorCount: 0`.
   - Cleanup: task-owned paths (`C:\android-build\post-2.53.0`, `C:\android-build\stable2530-tools`, `C:\android-build\post-2.53.0.log`) removed and mutex `vpnrouter-stable-2530-post-20261220` released cleanly.

## Open defects and exclusions

- Zero open P0/P1 items in `plans/OPEN-DEFECTS.md`.
- Note: `post-ship-local.ps1` does not run the local headless `PageScreenshotTests` gate (tracked separately under `PAGESCREENSHOT-RENDER-INVALIDATION`); full Windows visual/unit tests passed in hosted CI `test.yml` (`50560243783`).

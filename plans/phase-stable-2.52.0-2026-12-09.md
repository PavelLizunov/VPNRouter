# Stable release v2.52.0 (2026-12-09)

## Release identity

- **Stable tag:** `v2.52.0` (release ID `475703818`, `draft: false`, `prerelease: false`, `Latest`, published `2026-12-09T19:36:19Z`).
- **Exact commit:** `7e1407e29b6b2a7b49df13cbfb0970a3c2893733` (promoted from published candidate `v2.52.0-r4`, release ID `475378016`).
- **Release URL:** https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.52.0
- **Assets:** 18 canonical assets (6 Windows, 4 macOS, 6 Linux, 2 Android ARM64), all uploaded with non-zero sizes and verified SHA-256 sidecars.

## Canonical workflows at exact tag `v2.52.0` (`7e1407e2`)

- `build-mac.yml`: https://github.com/PavelLizunov/VPNRouter/actions/runs/48385338807 (`success`)
- `build-linux.yml`: https://github.com/PavelLizunov/VPNRouter/actions/runs/48385347103 (`success`)
- `build-android.yml`: https://github.com/PavelLizunov/VPNRouter/actions/runs/48385355820 (`success`, manifest `versionCode=205200099`, `versionName=2.52.0`, `libbox.aar` `v1.14.7-vpnctl.1` SHA-256 and attestation verified, production signing identity verified)
- `test.yml`: https://github.com/PavelLizunov/VPNRouter/actions/runs/48385366232 (`success`)
- `test-windows-update.yml`: https://github.com/PavelLizunov/VPNRouter/actions/runs/48385377490 (`success`)
- `verify-release-integrity.yml` (draft): https://github.com/PavelLizunov/VPNRouter/actions/runs/48387613223 (`success`)
- `verify-release-integrity.yml` (post-publish): https://github.com/PavelLizunov/VPNRouter/actions/runs/48387874523 (`success`)
- `publish-pages.yml` (post-publish): https://github.com/PavelLizunov/VPNRouter/actions/runs/48387874599 (`success`)
- `notify-homebrew.yml` (post-publish): https://github.com/PavelLizunov/VPNRouter/actions/runs/48387874820 (`success`)

## Android ARM64 in-place upgrade

Verified signed production ARM64 in-place upgrade closing the P1 entry in `plans/OPEN-DEFECTS.md`:

- **Production signing certificate (both `v2.51.3` and `v2.52.0-r4` APKs):**
  - `Subject: C=RU, O=VPNRouter, CN=VPNRouter`
  - `SHA-256 Fingerprint: 6E:50:AF:0F:51:FF:02:1D:B3:08:83:EC:A9:FD:5D:4E:66:C1:8D:7D:64:FA:B3:B1:B3:46:94:2B:F0:45:A2:21`
- **Target device:** Native Apple Silicon ARM64 Android 14 emulator on `mac-worker` (`127.0.0.1:5701`, `sdk_gphone64_arm64`, `ABI=arm64-v8a`), after preflight (`load avg 1.46/1.52/1.40`, `36 GiB` free on `/`, `143 GiB` free on `/Volumes/ssd_512gb`).
- **Baseline:** Official `VPNRouter-v2.51.3-android-arm64.apk` (`shasum -a 256 -c` OK, `versionCode=2051003`, `versionName=2.51.3`, `primaryCpuAbi=arm64-v8a`, `signatures:[4021146e]`). Launched cleanly (`PID=22121`), granted notification permission, switched `Route through VPN` from default `All traffic` to `Apps` in UI, persisted `<string name="per_app_mode">include</string>` and `post_notif_prompt_shown=true` in `shared_prefs/vpnrouter_settings.xml`.
- **In-place upgrade:** `adb install -r VPNRouter-v2.52.0-r4-android-arm64.apk` (`shasum -a 256 -c` OK) returned `Success` without uninstall. Package dump confirmed `versionCode=205200004`, `versionName=2.52.0-r4`, `primaryCpuAbi=arm64-v8a`, identical `signatures:[4021146e]`, preserved `firstInstallTime=2026-12-09 22:12:51`, updated `lastUpdateTime=2026-12-09 22:16:22`.
- **Post-upgrade launch & retention:** Cold launch `MainActivity` succeeded (`TotalTime: 876ms`, `PID=22522`, zero crashes in crash buffer). `vpnrouter_settings.xml` retained `<string name="per_app_mode">include</string>` and `post_notif_prompt_shown=true`, and UI hierarchy confirmed `Apps` `RadioButton` remained `checked="true" selected="true"` with no permission re-prompt.
- **Stable manifest check:** `build-android.yml` (`48385355820`) verified `VPNRouter-v2.52.0-android-arm64.apk` with `versionCode=205200099` (`> 205200004 > 2051003`), `versionName=2.52.0`, and matching production signing identity.
- **Cleanup:** Removed `/tmp/vpnrouter-v2520-arm64-gate` and `/sdcard/ui-*.xml` on `mac-worker` and `/tmp/vpnrouter-arm64-upgrade-check` locally.

## WINBRAT verification gates (`WINBRAT @ 100.115.182.0`)

Acquired `VM 100` via sanctioned Proxmox mutex (`request_id: vpnrouter-v2520-r4-gate-20261209`); read-only preflight recorded `4.0 GiB` free / `6.0 GiB` total RAM, `11.2 GiB` free on `C:`, interactive `console` session `tester` (`ID 1 Active`).

1. **Candidate `v2.52.0-r4` clean post-ship (`tools/post-ship-local.ps1 -Version 2.52.0-r4 -Cycles 2`):**
   - `VPNRouter-v2.52.0-r4-win.zip` SHA-256 verified (`ede2a8669c50ad6d4fedb929ccc81615b4a21378f37ffee90934c0595c7adee5`).
   - Result: `POSTSHIP-LOCAL: PASS (version 2.52.0-r4, commit 7e1407e29b6b2a7b49df13cbfb0970a3c2893733, 2 cold cycles)`.
   - Lifecycle: `CoreStarted: 2, MonitorStarted: 2, TunReady: 2, HealthRecovered: 2, ErrorCount: 0, FatalCount: 0, UnknownErrorCount: 0`.
2. **Mandatory previous-stable -> candidate live-update gate (`2.51.3 -> 2.52.0-r4`):**
   - Baseline `VPNRouter-v2.51.3-win.zip` SHA-256 verified (`8475ac90f5d99c933f4f90d9f5faa8efc572ddca5fc6951ba1c60286c4e86476`), deployed (`VPNRouter.App.exe PID 2300`).
   - `brat-verify.ps1 -Action liveupdate -Version 2.52.0-r4`: `PASS` (`Lifecycle: Completed`, `HelperDone: true`, `XcopyExitZero: true`, `CopiedCountSane: true`, `ReceiptPresent: true`, `FailedMarkerAbsent: true`, `AppStarted: true`, `InstalledVersionMatches: true`, `ReceiptConsumed: true`).
   - `brat-stability.ps1 -Mode ColdCycles -Version 2.52.0-r4 -Cycles 2`: `PASS`.
   - Lifecycle: `CoreStarted: 2, MonitorStarted: 2, TunReady: 2, HealthRecovered: 2, ErrorCount: 0, FatalCount: 0, UnknownErrorCount: 0`.
   - Cleanup: `brat-stability.ps1 -Mode Cleanup` returned `PASS`; baseline `VPNRouter-v2.51.3-win.zip` and `.sha256` verified removed.
3. **Final stable `v2.52.0` post-ship (`tools/post-ship-local.ps1 -Version 2.52.0 -Cycles 2`):**
   - `VPNRouter-v2.52.0-win.zip` SHA-256 verified (`465e2441d34ede814c3a5a6fd1e807aae967174f35e7d36856708c07e9ea1c6d`).
   - Result: `POSTSHIP-LOCAL: PASS (version 2.52.0, commit 7e1407e29b6b2a7b49df13cbfb0970a3c2893733, 2 cold cycles)`.
   - Post-cycle state: `GuiCount: 1, CoreCount: 0, TunState: Absent, RouteScope: Direct, WorkingSetMb: 186.9`.
   - Lifecycle: `CoreStarted: 2, MonitorStarted: 2, TunReady: 2, HealthRecovered: 2, ErrorCount: 0, FatalCount: 0, UnknownErrorCount: 0`.
4. **Mutex release:** Released `vpnrouter-v2520-r4-gate-20261209` on `pve-ninitux` (`status: released`, `VM 100` stopped cleanly).

# Android split-tunnel leak gates and legacy-emulator CI verification

- Date: 2026-12-21
- Branch: `dsh/android-leak-release-gate-20261221`
- Issue context: #689 / PR #825 (`v2.53.0` Android per-app socket-owner isolation)

## Intent

Ensure Android split-tunnel leak regressions (like #689) cannot pass PR checks or ship in automated releases, and verify both Android 6-9 (`Libbox.findConnectionOwner`) and Android 10+ (`ConnectivityManager.getConnectionOwnerUid`) runtime paths on real KVM Android emulators in CI.

## Scope

1. **Release build & integrity gates**:
   - Run `AndroidTunnelPolicyTest`, `AndroidPathPolicyTest`, `AndroidTunnelCloseTest`, and `AndroidTunnelLifecycleTest` in `.github/workflows/build-android.yml` before publishing any signed release APK.
   - Verify compiled `classes*.dex` / `base/dex/classes*.dex` owner-guard markers (`vpnrouter-approved`, `AndroidTunnelPolicy`, `AndroidTunnelPolicy$Owners`, `getConnectionOwnerUid`, `findConnectionOwner`) in `.github/scripts/verify_android_distribution.py` (with unit tests in `.github/scripts/tests/test_android_distribution.py`) and `.github/workflows/verify-release-integrity.yml`.
2. **Automated Android emulator leak suite (`tools/android-leak-test/` + `.github/workflows/android-leak-test.yml`)**:
   - Builds the real production (no-testhook) Release `android-x64` APK and two unprivileged probe APKs (`com.vpnrouter.leakprobe.allowed`, `com.vpnrouter.leakprobe.excluded`) with JNI `SO_BINDTODEVICE("tun0")` TCP + UDP DNS and `ConnectivityManager` VPN `Network.bindSocket()` probes.
   - Runs a deterministic, offline host-side relay (pinned `sing-box` VLESS server + Python HTTP marker + Python UDP DNS responder with hit counters).
   - Executes both `Include` and `Exclude` split-tunnel scenarios on **API 28 (Android 9)** and **API 34 (Android 14)** KVM emulators: verifies `allowed` succeeds (TCP + UDP DNS positive control), `excluded` fails all leak vectors with 0 relay hits, `com.ninitux.vpnrouter` exposes 0 listening sockets, and `ACTION_STOP` cleanly removes `tun0`.
3. **Automated release wiring**:
   - Dispatch and require `android-leak-test.yml` in `.github/scripts/prepare_release.py` alongside `test.yml` and platform builds, with unit tests in `.github/scripts/tests/test_release_preparation.py`.

## Verification

- Local lightweight Python unit tests (`unittest` on `.github/scripts/tests/`) and `sing-box check` on generated leak-harness configs (no local .NET/Android builds).
- Full CI run on PR: `dotnet test`, `Android compile check`, and `Android split-tunnel leak test` across both API 28 (Android 9) and API 34 (Android 14).

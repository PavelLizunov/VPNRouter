# Build from source

Part of the [VPNRouter README](../../README.md).

## Build from source

Install the .NET SDK specified by [`global.json`](../../global.json). The solution's default build excludes the Android app. Android packaging also requires the Android workload, SDK, JDK and local native libraries; see [Android build instructions](../../VPNRouter.Android/AGENTS.md).

```bash
git clone https://github.com/PavelLizunov/VPNRouter.git
cd VPNRouter
dotnet build VPNRouter.sln
dotnet run --project VPNRouter.App
```

Release build + packaging:

```powershell
# Windows (PowerShell) — produces both full + update ZIPs plus their .sha256
powershell -ExecutionPolicy Bypass -File build.ps1 -Version "{version}"
```

```bash
# macOS DMG — runs on any Mac with .NET 10 SDK
./build-mac.sh {version}
```

```bash
# Linux — .deb + .AppImage + .tar.gz via the same GitHub Actions pipeline
# locally: dotnet publish -c Release -r linux-x64 --self-contained -o out/
```

The [release preparation command](../release-strategy.md) creates the draft and starts the exact-tag builds for Windows, macOS, Linux and Android in parallel. macOS can build on the private Mac mini or GitHub. The Windows workflow builds the unsigned installer and tests the update ZIP. Configured Windows signing uses [SignPath](../code-signing-signpath-runbook.md). A release request covers publication after the builds, tests and verification of all 18 files. Candidates remain prereleases and stable releases update APT and Homebrew. See [the current platform matrix](../../CURRENT_STATE.md).

## Android distribution

Install NDK `27.2.12479018` under the Android SDK with `sdkmanager "ndk;27.2.12479018"`.
Set `ANDROID_HOME`, `ANDROID_SDK_ROOT` or pass `AndroidSdkDirectory` to MSBuild. The build uses the
NDK to compile the Android 6 frame clock bridge for each requested ABI.

Android builds default to the GitHub APK with in-app updates. On a prepared
Android build worker, opt in to the Play App Bundle with the same SDK and
`VPNRouter.Android/Lib/libbox.aar` prerequisites.

```bash
dotnet build VPNRouter.Android/VPNRouter.Android.csproj -c Release \
  -p:RuntimeIdentifier=android-arm64 -p:VpnRouterDistribution=Play
```

Play builds use `bin/Play/` and `obj/Play/` under the Android project. The
Play channel accepts Release and Android arm64 only and excludes the test hook
and in-app updater. Both channels use `com.ninitux.vpnrouter`, the same version
mapping and a FileProvider for diagnostic ZIP sharing.

The AAB build is preparation for Play submission. Play App Signing and upgrade
compatibility, package visibility, prominent VPN disclosure and affirmative
consent, encryption to the tunnel endpoint for all admitted configs including
arbitrary imports, 16 KB page support on-device, and organization, privacy and
account declarations still require verification.
[Verification plan](../../plans/phase-android-google-play-2026-12-12.md#verification).

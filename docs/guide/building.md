# Build from source

Part of the [VPNRouter README](../../README.md).

## Build from source

Install the .NET SDK specified by [`global.json`](../../global.json) (10.0.301, with patch roll-forward). The solution's default build excludes the Android app. Android packaging also requires the Android workload, SDK, JDK and local native libraries; see [Android build instructions](../../VPNRouter.Android/AGENTS.md).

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

**macOS (DMG)**, **Linux** (.deb/.AppImage/.tar.gz) and the **Android ARM64 APK** were built automatically by GitHub Actions on every `v*` tag push. Those workflows were removed from this branch with the tree half-cut; restore them from Git at `git show b3091884:.github/workflows/` before expecting an automatic build. The local **Windows** path is `build.ps1`. See [`CURRENT_STATE.md`](../../CURRENT_STATE.md) for the live build and platform matrix.

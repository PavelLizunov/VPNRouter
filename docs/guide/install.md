# Install and download

Part of the [VPNRouter README](../../README.md).

## Install

<table>
<tr>
<td width="80" align="center"><b>Linux (.deb)</b></td>
<td>

```bash
curl -fsSL https://vpn.ninitux.com/install.sh | sudo sh
```
Debian / Ubuntu / Mint / Pop / elementary. Adds the signed apt repo, installs `vpnrouter`, sets up passwordless VPN via POSIX capabilities. Updates: `sudo apt upgrade`.
</td>
</tr>
<tr>
<td align="center"><b>macOS</b></td>
<td>

```bash
brew install --cask pavellizunov/vpnrouter/vpnrouter
```
Apple Silicon. Auto-strips Gatekeeper quarantine. First Connect offers a one-time privileged-helper setup; no Terminal command, then passwordless. Updates: `brew upgrade --cask vpnrouter`.
</td>
</tr>
<tr>
<td align="center"><b>Windows</b></td>
<td>

```powershell
iwr -useb https://vpn.ninitux.com/install.ps1 | iex
```
Windows 10/11 x64. Auto-elevates via UAC. Registers Start Menu + Add/Remove Programs. Updates: re-run the same command. Uninstall: Settings → Apps → VPNRouter.

Prefer a regular setup wizard? Download `VPNRouter-Setup-v{version}.exe` from [Releases](https://github.com/PavelLizunov/VPNRouter/releases). It asks for administrator rights, installs to `Program Files`, adds a Start Menu entry and an uninstaller; desktop icon, autostart, the background service and Defender exclusions are optional checkboxes, all off by default. The installer is not code-signed, so Windows SmartScreen may warn: compare its hash with the `.sha256` file first.
</td>
</tr>
<tr>
<td align="center"><b>Android</b></td>
<td>

```
Download VPNRouter-v{version}-android-arm64.apk from Releases
```
Android 6.0+ (API 23), ARM64. Install the APK outside the Play Store. Supports QR scanning, subscription paste and an in-app update prompt. Permissions cover VPN operation, network state, notifications, app enumeration, APK installation, camera and power management; see the [Android manifest](../../VPNRouter.Android/AndroidManifest.xml).

On Home, tap **+** to add a server or subscription. Paste a link or scan a QR code, review it and tap **Add**. Cancelling a scan keeps the draft. Adding a link keeps your current selection and leaves the VPN connection unchanged. If a subscription fails to download, you can refresh the saved entry in Advanced.

**Updating from 2.51.3.** The old updater can miss the renamed APK.
Download the ARM64 APK from the [latest stable release](https://github.com/PavelLizunov/VPNRouter/releases/latest)
and choose **Update**. Keep the app installed and retain its data. If Android blocks the installation,
stop and keep Play Protect enabled. For later updates, use **Check for updates** in the menu.
</td>
</tr>
</table>

Prefer manual install? See [**Manual download**](#manual-download) below for ZIPs / DMG / AppImage / deb / tar.gz.

## Omarchy Quattro

For the **panel widget** on Arch x86_64, follow the [plugin installation guide](https://github.com/PavelLizunov/omarchy-vpnrouter#install).
An administrator first installs the trusted [Headless system package](../../packaging/arch/README.md#first-installation-and-approval).
The plugin and service have separate versions. Check both before updating.

```bash
grep '"version"' ~/.config/omarchy/plugins/io.github.pavellizunov.vpnrouter/manifest.json
pacman -Q vpnrouter-headless
```

Compare the results with the [plugin release notes](https://github.com/PavelLizunov/omarchy-vpnrouter/releases).
Disconnect before replacing the service. An administrator must approve the new package independently.
See [upgrade steps](https://github.com/PavelLizunov/omarchy-vpnrouter/blob/main/docs/guide.md#upgrading-an-existing-installation).

For a **standalone desktop window**, use the Linux x86_64 AppImage below.
Installing it leaves the panel and its VPN service unchanged.

## Manual download

For desktop installation commands and Android APK instructions, see [Install](#install). Download the latest stable build from [Releases](https://github.com/PavelLizunov/VPNRouter/releases/latest); rolling candidates are listed under [all releases](https://github.com/PavelLizunov/VPNRouter/releases).

Published version tags are permanent source references; older candidate downloads may be retired separately. See [tag and release retention](../../docs/tag-retention-policy.md) for preservation rules and service exceptions.

| File | Platform | What it is |
|---|---|---|
| `VPNRouter-v{version}-win.zip` | Windows | Full installer (first install) |
| `VPNRouter-update-v{version}-win.zip` | Windows | DLL-only update (if you're already on a recent version) |
| `VPNRouter-Setup-v{version}.exe` | Windows | Setup wizard (Inno Setup, not code-signed): installs the same files as the install zip, with an uninstaller and optional autostart/service checkboxes |
| `VPNRouter-*-win.zip.sha256` | Windows | SHA256 companion file — auto-updater verifies the download against this before extracting (v2.15.8+) |
| `VPNRouter-v{version}-mac.dmg` | macOS | Drag-install DMG (Apple Silicon) with `InstallGuide.html` for one-time privileged-helper setup |
| `VPNRouter-v{version}-mac.zip` | macOS | Raw `.app` bundle (for manual install) |
| `VPNRouter-v{version}-linux-amd64.deb` | Linux | Debian/Ubuntu package (desktop entry + `setcap` for passwordless TUN; no systemd service). Install with `sudo apt install ./VPNRouter-v{version}-linux-amd64.deb` so APT also installs libcap2-bin. |
| `VPNRouter-v{version}-linux-x86_64.AppImage` | Linux | Portable single-file build. `chmod +x`, run, no install needed |
| `VPNRouter-v{version}-linux.tar.gz` | Linux | Raw tarball (for manual install or packaging into other formats) |
| `VPNRouter-v{version}-android-arm64.apk` | Android | Signed ARM64 APK, API 23+. Built and signed by `build-android.yml` for every release tag, then published at Releases and [`vpn.ninitux.com/android`](https://vpn.ninitux.com/android). An in-app updater delivers future APKs. |
| `*.sha256` companion files | All | SHA256 hash sidecars — auto-updater + CI integrity check verify before extracting. Every binary above ships with a `<file>.sha256` sidecar (Windows `*-win.zip` + `*-update-win.zip` + `*-Setup-*.exe`, macOS `*-mac.dmg` + `*-mac.zip`, Linux `*.deb` + `*.AppImage` + `*.tar.gz`). Compare `sha256sum <file>` on Linux, `shasum -a 256 <file>` on macOS, or `Get-FileHash -Algorithm SHA256 <file>` on Windows with the 64-character hash in its sidecar. Some sidecars contain only the hash and cannot be used directly with `sha256sum -c`. |

The scheduled pool job publishes this separate artifact when it succeeds:

| File | What it is |
|---|---|
| [`free-pool-latest/pool.json`](https://github.com/PavelLizunov/VPNRouter/releases/tag/free-pool-latest) | Public VLESS configurations and GeoIP metadata; pool size varies. Consumed by the in-app Free Configs tab. |

Run `VPNRouter.App.exe` as Administrator on Windows (required for TUN adapter + ETW process monitor + Firewall rules). On macOS, open the app and click Connect; approve the one-time privileged-helper prompt so TUN comes up without a password prompt each time. On Linux, the `.deb` applies `setcap cap_net_admin,cap_net_bind_service` to the bundled sing-box so TUN comes up without root or a password (no systemd service is installed); an unsandboxed read-only `AppImage` falls back to a host `pkexec` password prompt. AppImages wrapped in bubblewrap or a user namespace (including NixOS `appimageTools.wrapType2`) cannot acquire permission to create the host TUN interface even when `getcap` shows the file capability. Use a native distro package outside that sandbox.

For Debian package updates, use APT. If you installed the `.deb` directly without adding a repository, download the new package and install it with the same APT command. For a manual system-wide installation from a `.tar.gz` archive, an older installation without a trusted update helper needs one manual update from the new archive. Keep a copy of your settings, profiles and subscriptions before updating.

## Requirements

[Release checks for 2.54.2](../../plans/phase-integration-2542-2026-12-31.md#release-results)
cover the four platforms and the Windows 11 update paths. The earlier
[2.54.1 compatibility checks](../../plans/phase-stable-2541-2026-12-30.md#release-results)
distinguish tested systems from package targets. Windows 10 build 17763
passed updates and tunnel checks. All three Linux packages launched on
Ubuntu 22.04. The Android 6 launch test used an x86_64 emulator. The macOS
12 minimum was checked in the binaries, with live tests on newer systems.

- **Windows 10/11 x64** — Administrator rights (TUN, firewall, ETW)
- **macOS 12+** — Apple Silicon (arm64). Intel is not currently packaged. First-run privileged-helper setup required (guided in the app)
- **Linux x86_64** — kernel 5.6+ (TUN/wireguard), `glibc` 2.31+. Tested on Ubuntu 22.04 / 24.04 and Debian 12. `nftables` (`nft`) for the kill switch.
- **Android 6.0+** (API 23+), ARM64. Uses Android's `VpnService` API (no root required). Camera permission is only requested when scanning a QR code.
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) — bundled in the desktop installer
- A VLESS+Reality server, or use the Free Configs tab for a public one

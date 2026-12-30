<p align="center">
  <img src="VPNRouter.App/Assets/penguin_logo.png" width="96" alt="VPNRouter logo"/>
</p>

<h1 align="center">VPNRouter</h1>
<p align="center"><b>Virtual Penguin Network</b> — a split-tunnel VPN router: you choose which apps use the VPN. Windows, macOS, Linux and Android.</p>

<p align="center">
  <a href="README.md"><b>English</b></a> · <a href="README.ru.md">Русский</a>
</p>

<p align="center">
  <b><a href="https://github.com/PavelLizunov/VPNRouter/releases/latest">Download the latest stable release</a></b> ·
  <a href="https://github.com/PavelLizunov/VPNRouter/releases">All releases, including experimental candidates</a> ·
  <a href="#install">Install</a>
</p>

<p align="center">
  <img src="docs/images/home-connected-dark-en.png" width="46%" alt="VPNRouter main screen, connected, dark theme"/>
  <img src="docs/images/home-ready-light-en.png" width="46%" alt="VPNRouter main screen, ready to connect, light theme"/>
</p>
<p align="center"><sub>Examples of the VPNRouter interface on Windows, rendered with fictional servers and accounts.</sub></p>

<p align="center">
  <a href="https://github.com/PavelLizunov/VPNRouter/releases/latest"><img src="https://img.shields.io/github/v/release/PavelLizunov/VPNRouter?color=7C3AED" alt="Latest stable release"/></a>
  <a href="https://github.com/PavelLizunov/VPNRouter/releases"><img src="https://img.shields.io/github/downloads/PavelLizunov/VPNRouter/total?color=22C55E" alt="Downloads"/></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/PavelLizunov/VPNRouter?color=2563EB" alt="License"/></a>
  <img src="https://img.shields.io/badge/platform-Win%20%7C%20macOS%20%7C%20Linux%20%7C%20Android-lightgrey" alt="Platforms"/>
</p>

**[Stable v2.54.1](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.54.1)** speeds up desktop startup and server list updates. It keeps AmneziaWG profiles distinct when they share an address and port. This release also fixes startup on Android 6 and restores the macOS 12 target for the tunnel helper. [Compare release channels](CURRENT_STATE.md#releases).

## Install

**Windows 10/11 (x64)**, in PowerShell:

```powershell
iwr -useb https://vpn.ninitux.com/install.ps1 | iex
```

Or use the setup wizard `VPNRouter-Setup-v{version}.exe` from the [latest stable release](https://github.com/PavelLizunov/VPNRouter/releases/latest). Windows builds are not code-signed, so compare a download with its `.sha256` file ([why](docs/guide/privacy-and-trust.md)).

**macOS (Apple Silicon)**:

```bash
brew install --cask pavellizunov/vpnrouter/vpnrouter
```

**Debian, Ubuntu, Mint** (signed apt repository):

```bash
curl -fsSL https://vpn.ninitux.com/install.sh | sudo sh
```

**Omarchy Quattro (Arch x86_64)** has a [panel plugin and a separate VPN service](docs/guide/install.md#omarchy-quattro). For the standalone desktop app, choose the [Linux AppImage](docs/guide/install.md#manual-download).

**Android 6.0+ (ARM64)**: download `VPNRouter-v{version}-android-arm64.apk` from the [latest stable release](https://github.com/PavelLizunov/VPNRouter/releases/latest) and install it outside Google Play. The app offers updates itself.

ZIP, DMG, AppImage, `.deb` and `.tar.gz` downloads, requirements and checksums: [Install and download](docs/guide/install.md).

## What it does

When a subscription provides matching VLESS REALITY or gRPC over TLS routes, VPNRouter shows one server. It tests direct IPv6 through the VPN and keeps the original route, including any entry hop, as a fallback. Pinning a server still allows switching between its two routes.

- **Per-application routing.** Choose the apps that go through the proxy, or everything except them. It uses [sing-box](https://github.com/SagerNet/sing-box) TUN mode, so apps need no proxy settings.
- **Your own servers.** VLESS+Reality, or custom sing-box JSON (TUIC, Hysteria2, Shadowsocks). Subscriptions merge into one server pool. When VPNctl supplies Hysteria2 servers over HTTPS, VPNRouter checks the server’s public key on connection.
- **AWG subscriptions on desktop (v2.54.1).** If a server you chose disappears, VPNRouter asks you to choose again. It remembers your choice if that exact profile returns.
- **Server tests.** A one-click TCP+TLS probe, and deep verification (HTTP round trip and a 5 MB bandwidth test).
- **Desktop extras.** A setup and diagnostics wizard, safe rollback to a previous stable version, Russian and English interface.
- **Optional on Windows.** DPI bypass (Zapret) and a Telegram proxy.
- **Free Configs.** A tab with public VLESS endpoints run by third parties; a successful test does not make an operator trustworthy.

More: [Features](docs/guide/features.md).

## Interface tour

<p align="center">
  <img src="docs/images/tour-en.webp" width="640" alt="Short tour: connect with one button, then choose which apps use the VPN"/>
</p>
<p align="center"><sub>Windows sample renders with an animated cursor.</sub></p>
<p align="center">
  <img src="docs/images/apps-dark-en.png" width="46%" alt="VPNRouter application routing screen with the Browsers category selected"/>
</p>

## Documentation

- [Features](docs/guide/features.md)
- [Install and download](docs/guide/install.md)
- [Build from source](docs/guide/building.md)
- [Architecture and how it works](docs/guide/architecture.md)
- [Privacy, trust and code signing](docs/guide/privacy-and-trust.md)
- [Credits](docs/guide/credits.md)
- [Current build and platform state](CURRENT_STATE.md)

The guide pages are in English; Russian versions are in [docs/guide/ru](docs/guide/ru/install.md).

## Privacy and trust

**Auto** can use recent results from your network to decide which servers to check first. It still verifies connectivity on your device. Receiving hints does not require sending reports.

**Connection reports are off by default on desktop and Android.** Windows also offers optional background checks under **Help the project**. These are off by default too.

Open **Diagnostics** in the menu or **Settings → Updates → Support** on desktop to preview the data sent to ninitux.com. Each option requires separate consent and a fresh official subscription without redirects. To stop reports, select the highlighted indicator and choose **Turn off reports**. Background checks have their own **Turn off** button. [Privacy details](PRIVACY.md#optional-connection-reports).

This is a VPN client, so verify the code before trusting it. Crash reports stay on your machine and are never uploaded automatically. Settings and generated configurations contain connection credentials: do not publish them or raw logs. SHA256 files prove that a download matches its hash, not who published it. Report security problems privately: see [SECURITY.md](SECURITY.md).

## License

[GPL-3.0-or-later](LICENSE) © 2026 Pavel Lizunov. Forks that distribute binaries must publish their source under the same license.

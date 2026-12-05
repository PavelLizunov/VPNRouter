# Third-party notices

VPNRouter (GPL-3.0) builds on the third-party components below. This is a
best-effort inventory for attribution and transparency, not legal advice; each
component's authoritative license is in its own repository or package.

## Native runtime components

Invoked as separate processes or loaded as native libraries — downloaded on
demand or bundled with the installer, not statically linked into the managed code.

| Component | Used for | Source | License |
|---|---|---|---|
| sing-box | Core VPN/proxy engine (TUN, VLESS+Reality, DNS) | https://github.com/SagerNet/sing-box | GPL-3.0 |
| sing-box-vpnctl | sing-box fork bundled with desktop builds (pinned release in `build.ps1`) | https://github.com/PavelLizunov/sing-box-vpnctl | GPL-3.0 (sing-box derivative) |
| sing-trusttunnel | TrustTunnel transport linked into the sing-box-vpnctl core | https://github.com/xchacha20-poly1305/sing-trusttunnel | GPL-3.0-or-later |
| Mieru | Mieru transport linked into the sing-box-vpnctl core | https://github.com/enfein/mieru | GPL-3.0 |
| Soar | Soar DNS tunnel linked into the sing-box-vpnctl core | https://github.com/getlantern/soar/tree/v0.2.6 | Apache-2.0 |
| Mullvad win-split-tunnel driver | Windows per-app split tunneling (exclude mode) | https://github.com/mullvad/win-split-tunnel | GPL-3.0-or-later / MPL-2.0 (see `LICENSE.split-tunnel`) |
| slipstream-client | DNS-tunnel transport bundled on Windows | https://github.com/Mygod/slipstream-rust | see upstream repository |
| libbox.aar | sing-box gomobile binding (Android) | https://github.com/SagerNet/sing-box (experimental/libbox) | GPL-3.0 |
| Zapret / winws | DPI bypass (Discord / YouTube) | https://github.com/Flowseal/zapret-discord-youtube , https://github.com/bol-van/zapret | see upstream repositories |
| Telegram proxy (tg-ws-proxy) | Telegram proxy | fetched on demand from its upstream GitHub release (see `TgProxyUpdater`) | see upstream repository |
| Country flags | Simple subscription picker | https://github.com/lipis/flag-icons/tree/v7.5.0 | MIT |
| DB-IP IP to Country Lite (November 2026) | Local approximate country for literal server IP addresses | https://db-ip.com/db/download/ip-to-country-lite | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) |
| GeoIP / geosite rule-sets | RU-bypass / routing | sing-box rule-sets + MaxMind GeoLite2 | respective upstream terms (e.g. MaxMind GeoLite2 EULA) |

## .NET / NuGet libraries

Authoritative license + version are in each package and in the `.csproj` files.

| Package(s) | License |
|---|---|
| Avalonia, Avalonia.* (Desktop, Android, Themes.Fluent, Fonts.Inter, HarfBuzz, Headless) | MIT |
| SkiaSharp | MIT |
| CommunityToolkit.Mvvm | MIT |
| YamlDotNet | MIT |
| Spectre.Console, Spectre.Console.Cli | MIT |
| Serilog + sinks (Console, File, Extensions.*) | Apache-2.0 |
| xunit.v3, xunit.runner.visualstudio | Apache-2.0 / MIT |
| Microsoft.* and System.* (Extensions.Hosting, Diagnostics.Tracing.TraceEvent, Management, Win32.SystemEvents, NET.Test.Sdk, ...) | MIT |
| Xamarin.AndroidX.* | MIT / Apache-2.0 |
| zxing-android-embedded 4.3.0, ZXing core 3.5.3 (bundled Android jars in `VPNRouter.Android/Lib/`) | Apache-2.0 |

## Icons

| Component | Used for | Source | License |
|---|---|---|---|
| Lucide 1.49.0 (selected icons) | Android UI icons: path data in `VPNRouter.Core/Services/UiIcons.cs`, generated from the unchanged SVG files in `tools/icons/lucide/` | https://github.com/lucide-icons/lucide | ISC; parts derived from Feather, MIT (full text in `tools/icons/lucide/LICENSE`) |

## Notes

- VPNRouter does not modify these components; it downloads or bundles released
  artifacts and invokes them. The GPL-3.0 obligations for sing-box / libbox are
  met by linking to the upstream source above; VPNRouter's own source is in this
  repository.
- For the exact pinned native-tool versions and how to update them, see
  `tools/native-deps.md`.

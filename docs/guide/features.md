# Features

Part of the [VPNRouter README](../../README.md).

## What it does

Routes application traffic through a proxy using [sing-box](https://github.com/SagerNet/sing-box) TUN mode. In the default split/include mode, selected applications use the proxy and the remaining traffic uses the direct route, subject to configured rules. Split/exclude mode keeps selected applications direct; full-tunnel mode routes traffic through the proxy apart from configured exceptions. Applications do not need individual proxy settings.

### Cross-platform core

- **Split-tunnel routing** — choose applications from the process list and select whether to include them in the proxy route or exclude them from it.
- **VLESS+Reality + custom configs** — use the built-in VLESS setup or bring your own sing-box JSON (TUIC, Hysteria2, Shadowsocks). Per-process routing is injected either way.
- **Subscriptions** — paste one or more subscription URLs, servers auto-refresh into a unified pool. Desktop add commands accept only absolute HTTP(S) URLs for subscriptions and user-provided free-config sources; private and loopback HTTP(S) addresses remain allowed. Capability-aware providers can publish a VLESS target that must dial through a paired entry server; missing chain metadata or entry availability fails closed with no direct target fallback.
- **DNS configuration** — generated DNS routes depend on routing mode, strict-DNS settings and custom rules. The built-in direct DoH resolver and synthesized fallback use Google `8.8.8.8`; configured LAN suffixes can use the OS resolver. Custom configurations pass through DNS/routing injection and validation, so inspect the generated configuration rather than assuming all original DNS settings remain unchanged.
- **AWG profiles on desktop (v2.54.1-r4)** — two entries can share an address and port while using different keys or settings. VPNRouter keeps both. A manual choice stays with the exact profile in its subscription, even after a reorder. If it disappears or changes, choose a server again or wait for the original profile to return. Refreshing the list alone will not switch an active connection to a namesake. Auto-select can still choose another server. Older settings could lose the distinction between an omitted AWG option and an explicit false value. Refresh the subscription to read those values again. You may need to confirm the updated profile.
- **Server testing** — one-click TCP+TLS probe on any server. Deep verification (real HTTP round-trip + 5 MB bandwidth) for your own servers and subscription pools.
- **One-click connection on desktop** — with a saved subscription, press **Auto-select** on Home to find a working server and connect. The choice persists. After a disconnect, the app checks the server again. If the VPN stops carrying traffic, the app checks both available paths before trying another eligible server. Selecting a specific server pins it until you choose Auto-select again.
- **Automatic server selection** — enable **Auto-select via quick web test** in Subscriptions to compare HTTPS response times, not download speeds. Before measurements arrive, the selected server has priority if it belongs to the group. When it still answers, another server must be more than 30 ms faster to take new connections; the switch does not forcibly close existing app connections.
- **Custom JSON** — a group created by VPNRouter never races a direct route against proxies. If your selector defaults to `direct` (explicitly, or as its first entry without a `default`), its default route still bypasses the VPN. To use the VPN by default, set `default` to a proxy or an automatic group listed in the selector.
- **Setup and diagnostics wizard (desktop)** — checks configuration, TUN, DNS and reachability, can reset MTU to the safe default `1420`, preserves the chosen routing mode, and offers undo plus redacted diagnostics export. Safe Mode remains a separate temporary start.
- **Safe rollback** — the desktop app shows up to three previous stable versions only when their `.sha256` companion is available, verifies the selected archive before installing, and asks for explicit confirmation. Before a downgrade it saves a copy of `config.yaml`.
- **Status dashboard + Arctic dark theme + RU/EN UI** — live VPN / Zapret / TgProxy badges in the header, custom Avalonia theme, fully translated interface.

### Platform specifics

- **Windows** — UAC elevation; optional Windows Service for boot-time autostart that survives user logoff.
- **VPN traffic check (Windows desktop)** — If the tunnel starts but its follow-up check fails, Simple and Advanced show the time of the check. **Check again** uses the same tunnel and test destinations in the same order. **Choose another server** opens the subscription picker if an alternative is available; it does not switch servers by itself. A failed check does not prove the server is down. The tunnel stays connected, and the desktop does not take over a connection managed by the Windows service.
- **macOS** — Apple Silicon native; one-time in-app privileged-helper setup gives passwordless TUN afterwards.
- **Linux desktop** — the `.deb` grants the permissions needed to start a tunnel without a password. The app can start at login through its `.desktop` entry.
- **[Omarchy Quattro](install.md#omarchy-quattro)** — the panel starts a systemd user service on demand. With this service, restarting the shell leaves the VPN session running. Older plugins that launch Headless directly disconnect when the shell exits.

### Windows-only add-ons *(optional)*

These are thin wrappers around upstream projects — they aren't part of the core router and don't work on macOS / Linux. Skip them unless you specifically need DPI bypass or Telegram-only routing.

- **DPI bypass (Zapret)** — integrates [Flowseal/zapret-discord-youtube](https://github.com/Flowseal/zapret-discord-youtube). Downloaded on demand from the Tools tab. Useful when your ISP blocks a site by DPI and a full proxy isn't wanted.

  - **Test HTTPS connectivity** checks eight Discord and YouTube endpoints using the current connection. **Re-probe strategy** tests installed strategies against those same endpoints. Stop an existing bypass in its owning app before running the probe.
  - **Advanced → Zapret maintenance** lets you download the package again or apply an installed strategy to the Windows service named `zapret`. A new service uses automatic startup. Applying a strategy preserves an existing service's startup mode and restarts an active, enabled service owned by this edition. Manage another installation's service in its owning application.
- **Telegram proxy** — embedded MTProto proxy ([Flowseal/tg-ws-proxy](https://github.com/Flowseal/tg-ws-proxy)) for Telegram-only bypass.

### Bonus: Free Configs tab

The Free Configs tab collects public VLESS endpoints. A scheduled server-side job runs every six hours; pool size, availability and validation results vary. Public endpoints are operated by third parties: a successful connectivity test does not establish operator trust.

# Privacy, trust and code signing

Part of the [VPNRouter README](../../README.md).

## Privacy & trust

This is a VPN client — you should verify the code before trusting it.

- **[Connection reports](../../PRIVACY.md#optional-connection-reports)** are off by default. Open **Diagnostics → Connection reports** in the menu or **Settings → Updates → Support** on desktop to preview what goes to ninitux.com. To opt in, choose **Enable on this device**. To stop, select the highlighted indicator on the main screen and choose **Turn off reports**.
- **["Help the project" background probes](../../PRIVACY.md#optional-help-the-project-background-probes-windows-desktop)** are separately off by default (even when connection reports are on) and supported on Windows desktop only. Open **Help the project** from Diagnostics or Settings → Updates → Support to review traffic cost, recipient, source IP handling and the 5-field JSON example before opting in. While open on Windows, it runs bounded sequential HTTPS checks every ~15 minutes on up to 3 direct VLESS REALITY IPv4 servers from your official subscription over a verified physical route and posts to `https://ninitux.com/api/v1/vpnrouter/probes` without altering your active VPN, TUN, DNS, firewall or autostart. The direct connectivity check and upload go outside the VPN. Both www.gstatic.com and ninitux.com see your public IP. Each profile is tested against www.gstatic.com and www.cloudflare.com. Full tunnels and reconnections pause checks. Select **Turn off** on the highlighted banner in either mode to stop these checks.
- **When sharing is possible.** After each launch both options wait for a successful official subscription refresh without redirects. Redirected lists can still be used for the VPN. On Windows the app cannot use or change either choice if it runs under another account or cannot identify the signed-in user. A new opt-in cannot authorize an earlier attempt.
- **Connection results.** On desktop, a successful HTTPS check through the selected route confirms data transfer. A connection attempt ending in HTTPS timeouts can be reported as failed. A connected tunnel without proof of transfer is unverified.
- **On Android** the active indicator sits beside the connection controls in both modes. While the keyboard is open, it moves to the header next to the VPN status. Android can report only an unverified connection. It skips errors, automatic connections after subscription import and ambiguous server or IPv4/IPv6 choices.
- **[Auto selection](../../PRIVACY.md#how-auto-uses-recent-results)** can use recent results from the same network to order server checks. Hints arrive with an official subscription refresh even if you keep both reporting options off. They expire after five minutes or when the network changes. Auto still checks the route on your device.
- **Local diagnostics.** Crash reports are written to the app data directory, with best-effort redaction of recognized secret formats before writing. The crash reporter does not upload them automatically. Review any diagnostics before sharing them.
- **Network access.** Updates, subscriptions, public configuration sources and connectivity checks contact their configured services. The selected proxy server handles routed traffic; choose a provider you trust.
- **Credentials.** Settings and generated sing-box configuration contain connection credentials. Protect the app data directory and do not publish configuration files or raw logs.
- **Artifact verification.** SHA256 sidecars check that downloads match the supplied hashes; they do not independently authenticate the publisher. Building from source is supported, but byte-for-byte reproduction of release binaries is not established.
- **Open license.** GPL-3.0 — any fork that distributes a binary must also publish its source.

Found a security issue? Please report it **privately** — see [`SECURITY.md`](../../SECURITY.md). Don't open a public issue for security problems.

## Code signing

The Windows binaries of the releases are **not code-signed** (no Authenticode signature), so Windows SmartScreen or an antivirus may warn about them. Verify every download with the `.sha256` file next to it. Code signing is not planned for now (owner decision, 2026-10-01); [`docs/code-signing-signpath-runbook.md`](../../docs/code-signing-signpath-runbook.md) keeps the steps in case that changes.

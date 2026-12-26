# Privacy

VPNRouter is a VPN/proxy client. **Connection reports and "Help the project" background probes are both off by default.**
You can use the VPN without sharing them. There are no automatic crash uploads.

## Optional connection reports

Open the menu and choose **Diagnostics → Connection reports**. On desktop
you can also use **Settings → Updates → Support**. The panel shows the
current choice, recipient and a sample report. Viewing the sample sends
nothing. To opt in, choose **Enable on this device**. To stop, select the
highlighted indicator on the main screen and choose **Turn off reports**.
This works in both Simple and Advanced modes. An update or profile import
cannot turn on either reporting option.

Both options wait for a successful refresh of an official ninitux.com
subscription in the current app session. Only a list received without a
redirect qualifies. A redirected list can still be used for the VPN. The
app keeps up to 128 fingerprints of confirmed lists in memory and discards
them on exit. After a restart it waits for the next qualifying refresh.
On Windows both choices belong to the signed-in user. When running under
another account or when the app cannot confirm who owns the session, it
cannot use, change or reset these choices.

When enabled, a manual connection using a recognized official subscription
can produce one HTTPS POST to `https://ninitux.com/api/v1/vpnrouter/quality`.
The five fields are the schema version, a server code (SHA-256 of the VPN
server's public IPv4 address), protocol, route (direct, relay or IPv6), and
result (verified, failed or unverified). The code lets the operator recognize
the VPN server. No subscription URL, credential, device
or account identifier, site history, traffic content, logs or free text
is included. Third-party profiles, automatic reconnects, cancelled attempts
and ambiguous routes are skipped. The feature adds no connectivity probes.

On desktop, **verified** means an existing HTTPS check succeeded through
that VPN route. **Failed** means the connection attempt ended after confirmed
HTTPS timeouts on that route. **Unverified** means the tunnel connected
without proof of data transfer. Background traffic alone proves no outcome.

Android reports only **unverified** connections. The active indicator sits
beside the connection controls. While the keyboard is open, it moves to
the header next to the VPN status. Android skips automatic connections after a subscription import,
errors, and routes where a group or an IPv4/IPv6 pair could select a different
path. It does not run extra tests to identify the active path.

As with any HTTPS request, the recipient sees the source IP. The controller
uses it locally to estimate the country, region and network (ASN). This can
be a VPN exit. It also uses a temporary keyed hash for rate limiting.
The dashboard shows aggregate counts in memory for the current UTC day.
Restarting the controller clears them. Network details appear only for groups
of at least five reports, which may include repeats from one device.

Turning reports off cancels pending and in-flight requests. There is no
offline queue or retry. Reports already counted cannot be withdrawn individually. If saving
your choice fails, the app stops sending for the current session and shows
a warning. Retry turning it off before restarting.

## Optional "Help the project" background probes (Windows desktop)

Open **Help the project** under **Diagnostics** or **Settings → Updates → Support**
to review the explanation, recipient and expandable JSON example before deciding.
This consent is completely separate from **Connection reports** (#832): it starts
off by default even if connection reports are enabled, and updates or profile
imports cannot turn it on. It never enables OS autostart and runs only while the
desktop app is open on Windows (on macOS and Linux, enabling is unavailable).
When enabled, a highlighted indicator with a one-click **Turn off** button stays
visible in both Simple and Advanced modes.

When enabled on Windows, about once every 15 minutes the app sequentially runs
an isolated temporary HTTPS verification through up to 3 direct VLESS REALITY
IPv4 servers from your enabled official `ninitux.com` subscription. Each check
uses data for HTTPS requests to www.gstatic.com and www.cloudflare.com through
the profile. The direct connectivity check and upload go outside the VPN, so
www.gstatic.com and ninitux.com see your public IP. Third-party
profiles, manual/custom/free configs, mandatory relays, and arbitrary targets or
commands are never used. Your active VPN, TUN adapter, DNS, firewall, and saved
server choice are never changed.

The app requires one unambiguous physical IPv4 interface and a successful
direct HTTPS check at `https://www.gstatic.com/generate_204`. The control and
upload sockets are bound to that interface. Name resolution uses Windows DNS.
With a tunnel active, checks require a known split route with direct defaults
for network traffic and DNS. Checks pause for full, custom, exclusion-based
or externally managed tunnels, strict DNS, DNS lockdown, Super-strict mode,
other VPNs, Zapret and connection transitions. If the route changes or the
subscription is withdrawn, the app discards pending results. A skipped check
does not count as a failed route.

For each checked server, the app sends one direct HTTPS POST over that same
physical internet interface (without proxies, cookies, tokens, redirects, or
retries) to `https://ninitux.com/api/v1/vpnrouter/probes` with the same 5 JSON
fields: `schema` (`1`), `node` (lowercase hex SHA-256 of the server's canonical
public IPv4 UTF-8 string), `protocol` (`vless`), `route` (`direct`), and `result`
(`verified`, `failed` only after both HTTPS requests time out with healthy
pre- and post-failure control HTTPS, or `unverified` when uncertain). HTTP 204
confirms receipt. No device or user IDs, subscription URLs, keys, configs, logs,
or browsing traffic are included. The server sees the source IP only to estimate
country/network (ASN) locally and limit request rates, keeps in-memory aggregates
for the current UTC day, and shows per-network details only at 5 or more reports.

Turning **Help the project** off immediately cancels any running probe and
upload. There is no offline queue and no retry. Already counted daily aggregates
cannot be withdrawn individually.

## How Auto uses recent results

When an official ninitux.com subscription refreshes, the server may suggest
which eligible profiles to check earlier or later. This works with both
reporting options off. It adds a capability to the existing request and
requires no additional request. The response contains only server address
codes, protocols and ordering signs for eligible profiles in the subscription.
It carries no counts, provider identifiers or individual results.

The controller uses the network (ASN) it sees on the request. It ignores
unknown networks and known VPN exits. It considers direct IPv4 outcomes for
the same server and protocol in the current and three preceding 15-minute
intervals of the current UTC day. Each source separately needs at least five
decisive results across at least two intervals, with at least 80% successes
or failures. Unverified connections do not count. Conflicting signals cancel.
Several observations can come from one device.

The client uses hints for at most five minutes in memory. Changing networks
or refreshing the list invalidates them. Auto still checks connectivity on
the device. Manual choices and mandatory relay routes keep their usual rules.

## Stored locally

The optional consent markers `connection-reports.v1` and `background-probes.v1`
live separately in `%LocalAppData%\VPNRouter` for the signed-in Windows user
and the app data directory on Linux and macOS. Each new opt-in also writes
a random value in a local `.grant` file. It is never sent. This prevents a
later opt-in from authorizing a result from an earlier attempt. Older markers
remain valid until revoked. Turning an option off removes both of its files.
A full settings reset clears both choices. Android stores only the connection
report choice in a private app preference.

Under `%ProgramData%\VPNRouter\` on Windows (or the platform equivalent —
`~/.config/vpnrouter` on Linux, `~/Library/Application Support/VPNRouter` on
macOS, and the app sandbox on Android):

- `config.yaml` — your settings, including connection **credentials**
  (subscription URLs/tokens, VLESS UUIDs, Reality public keys / short IDs,
  custom-config secrets). Plaintext, on your machine.
- `config/current.json` — the generated sing-box config actually loaded.
- `logs/` — diagnostic logs (`vpnrouter*.log`, `singbox.log`, `update.log`).
  May contain server hostnames and config fragments.
- `cache/` — subscription / free-config caches and the Zapret probe cache.
- `state.json` — runtime state (PID, last status).

These files stay on your device. The requests below send the fields needed
for each feature.

## Network connections VPNRouter makes

- **Your VPN/proxy servers** — sing-box connects to the servers you configured
  (subscription, manual VLESS, or a free config you selected). This is the
  app's purpose.
- **Update check** — reads the **public** GitHub Releases API to detect a newer
  version; downloads come from GitHub release assets. No account or identifier
  is sent beyond a normal HTTPS request.
- **Subscriptions** — if you add a subscription URL, the server list is fetched
  from that URL (the provider you chose).
- **Russian traffic bypass** — when this routing option is on, VPNRouter can
  fetch SagerNet's public lists of Russian domains and IP ranges from
  `raw.githubusercontent.com` during connection setup. Android enables this
  option by default and checks for fresh lists after seven days. Super-strict
  mode skips this download. GitHub sees the request's source IP, which can
  be your public IP before the VPN connects. These requests contain no
  subscription link or browsing history.
- **DeepSeek setup assistant** — when you submit a request, VPNRouter
  authenticates to the official vpnctl endpoint with your saved subscription.
  vpnctl forwards the request text, interface language, connection state and
  identifiers for available window controls to the configured model. The
  subscription credential goes only to vpnctl. VPNRouter keeps field
  contents, screenshots, the app list and routing settings on your device.
  When you choose crash analysis, VPNRouter reads the most recent saved
  crash report and sends the model four diagnostic fields: whether the
  error was fatal, its category, the affected component and a recognized
  log signal. The crash report and log text stay on your device.
- **Free Configs** — if you use that tab, a pre-aggregated `pool.json` is
  fetched from this project's GitHub releases, and candidate servers may be
  probed (TCP/TLS) to test reachability. If `pool.json` is unavailable, the app
  fetches the public source lists directly and may send the candidate servers'
  IP addresses to `ip-api.com` (plain HTTP batch endpoint) to look up their
  countries; that service sees your IP address.
- **Zapret / Telegram proxy** — if you enable these, their binaries are
  downloaded on demand from their upstream GitHub releases.

## What VPNRouter does NOT do

- No advertising analytics or persistent user tracking.
- No automatic crash uploads.
- Your browsing and routed-app list stay local to the VPN client. The app
  list is used to generate the local sing-box config.

## Your responsibility

Credentials live in `config.yaml` in plaintext — treat that file as sensitive.
VPNRouter restricts its Windows data directory to the current user,
Administrators and SYSTEM. On Linux and macOS, the data/config directories use
owner-only permissions (`0700`) and secret-bearing generated configuration
files use owner read/write permissions (`0600`) when the filesystem supports
POSIX modes. These permissions protect against other local users; they do not
protect against malware or an administrator running as your account.

If you share logs or a diagnostics bundle for support, redact tokens / UUIDs /
keys first.

# VPNRouter.Headless

`VPNRouter.Headless` is the CLI daemon and NDJSON protocol adapter for the Omarchy Quattro shell plugin (`io.github.pavellizunov.vpnrouter`). It connects native QML widgets and services to `VPNRouter.Core` and the underlying sing-box engine without requiring Avalonia desktop dependencies.

## Development status

The Arch package is built and installed in CI; see [packaging](../packaging/arch/README.md).
Linux firewall kill-switch and DNS-lockdown capabilities remain unavailable.
On Linux with systemd-resolved, generated full-tunnel, exclude-app and strict-DNS
sessions steer the system resolver through the TUN. The Arch package grants the
active local session only DNS/domain/revert operations on `VPNRouter-TUN`, without
password prompts. This is resolver routing, not firewall DNS lockdown; custom
configs, manually named TUN links and hosts without resolved need their own DNS
integration. Failed steering is logged and does not stop the VPN.
Production uses only `/usr/lib/vpnrouter-headless/runtime/sing-box`, trusting package
root ownership, mode 0750, non-writable ancestors and effective/permitted
CAP_NET_ADMIN. It does not select a user-data binary or pin its SHA.
Snapshot includes `unavailableReason` when runtime validation fails; HealthCheck
reports the same reason. The Arch package limits runtime execution to root and wheel
before assigning capabilities. Run Headless as a non-root member of wheel.
Installation and updates use [independent system approval](../packaging/arch/README.md#first-installation-and-approval).
The Linux lock coordinates cooperating processes of the same UID, not all users.

Verification covers isolated protocol/lifecycle/storage tests and selected Core
regressions. Exact-snapshot outcomes and remaining live acceptance gaps are in
[the integration record](../plans/phase-omarchy-integration-2026-10-22.md) and
[the defect ledger](../plans/OPEN-DEFECTS.md).

The Linux session transport uses `vpnrouter-headless.service` (systemd user service)
and a private Unix socket. The service owns the session independently of the
shell. Detaching a client preserves the session and its admitted operation;
reattaching sends a fresh state event, and `snapshot` remains available during
an operation. A second controller receives `controller_busy` and is closed.
The coordinated plugin starts the unit and runs `--attach`. Without that unit
(or with a plugin-local payload), it falls back to stdio: closing or restarting
the shell then stops the active VPN. No automatic reconnect or Linux kill-switch
is provided. Connected-session and restart evidence is recorded per tested revision; see [session lifetime](../plans/omarchy-session-lifetime.md).

## Usage

```bash
# Start the independent Linux session service
systemctl --user start vpnrouter-headless.service
VPNRouter.Headless --attach

# Run over standard input and output
VPNRouter.Headless --stdio

# Run with an isolated test configuration data directory
VPNRouter.Headless --stdio --data-dir /path/to/isolated/datadir
```

### CLI Arguments

- Select exactly one mode: `--stdio`, `--service`, or `--attach`.
- `--stdio`: Runs the protocol over `stdin` and `stdout`, with EOF teardown. Do not share its data directory with a running service; use `--attach` instead. An existing service lease is checked before constructing Core, so a refused diagnostic cannot restore the active service's DNS state.
- `--service` (Linux): Owns the session at `$XDG_RUNTIME_DIR/vpnrouter-headless/control.sock` (0600 in a 0700 directory). Same-UID peers only; socket and data-directory locks reject another daemon before constructing Core or touching its DNS sentinel. A stale socket is replaced only while holding both locks.
- `--attach` (Linux): Relays standard I/O to that socket; EOF or SIGTERM detaches only this client. It cannot take `--data-dir`.
- `--data-dir <ABSOLUTE_PATH>`: Optional directory path for isolated configurations and tests. Must be an absolute path. The CLI sets Core AppPaths before creating the backend. Offline profile reads use only this directory's cache, without falling back to the process-global data tree; bundled profiles remain available. Explicit local profile sources still refer to their configured paths. This option does not isolate TUN/network resources or grant permission to connect.

## Protocol Specification (v1)

Communication uses identical newline-delimited UTF-8 JSON frames over standard I/O or the private Unix socket. Standard output is reserved strictly for protocol frames; diagnostic logs or arbitrary text are never emitted to stdout.

### Request Format

```json
{"v":1,"id":"req-1","method":"snapshot","params":{}}
```

- `v`: Protocol version. Must be integer `1`.
- `id`: Unique request identifier. Nonempty ASCII alphanumeric or hyphen characters (`[a-zA-Z0-9-]`), maximum 64 characters.
- `method`: Name of the method to execute.
- `params`: JSON object holding method arguments.

### Response Format

Success:
```json
{"v":1,"id":"req-1","result":{"state":"disconnected","revision":"r1",...}}
```

Error:
```json
{"v":1,"id":"req-1","error":{"code":"invalid_request","message":"Safe description"}}
```

### Asynchronous Events

State Event:
```json
{"v":1,"event":"state","data":{"state":"connected","revision":"r2",...}}
```

Progress Event:
```json
{"v":1,"event":"progress","data":{"id":"req-1","stage":"testing","completed":3,"total":10}}
```

### Verified subscription selection

Clients can use `servers.autoSelect` (choose only when offline) or
`servers.autoConnect` (choose and connect) with just the current `revision`.
Both use enabled, non-revoked feeds and HTTPS checks, with two probes at a
time and a 20-second search budget. Home can finish early. It tries at most
two verified rows when starting offline. A failed live proxy check stops the
new session before trying another. An existing verified route is retained
when the exact feed and row win again; `servers.autoConnect` still applies a
same-row manual-to-automatic intent change without restarting a route already
in automatic mode. A switch checks the replacement while the previous runtime
configuration is still available for rollback.

`servers.autoSelect` saves only a one-time verified manual pin.
`servers.autoConnect` persists `Automatic` intent for the exact verified
winner at start and on a running connection. The existing Core health monitor
then checks that route and verifies alternatives after a failed exit. Manual
selection or a one-time `servers.autoSelect` replaces automatic intent. Only a
replacement accepted and confirmed through the selected proxy updates the
saved row, active snapshots and session ownership; it is never saved as the
previous route. Persistence is revision-guarded and validates the enabled
feed and eligible row, so concurrent manual or unrelated edits, revocation and
reporting consent are preserved.

Use `capabilities.serverAutoSelect` and `capabilities.serverAutoConnect` to
discover support. Home requires eligible subscription rows. Both methods
reject custom and Super-strict modes. `no_verified_server` leaves the prior
choice unchanged. A single cancellation ID covers checks and startup.
After a background restart, `capabilities.disconnect` can remain true while
the owned session reports `connection_lost`. A second start is refused.
Recovery requires the current child, controller confirmation, a working
proxy and a fresh session readiness guard.

### Live connection telemetry

Snapshots and state events add nullable `telemetry`. While connected it contains
`connectedSinceUnixMs` (UTC Unix milliseconds) and nullable `downloadBytes` /
`uploadBytes`, read from the owned Linux `VPNRouter-TUN` kernel interface. Missing,
invalid or unreadable counters stay null. The timestamp belongs to RouterSession,
so UI detachment never resets it; explicit disconnect clears it. Counters are
interface totals and restart when the TUN is recreated. No bandwidth, elapsed
clock or connection state is inferred from a proxy listener.

The counters use the kernel's TUN directions: RX is traffic delivered by sing-box
to applications (download), TX is traffic sent by applications to sing-box
(upload). They include all captured host traffic, not just this panel's requests.
Generated and injected configs reject ICMP echo requests to their own virtual
TUN address prefixes, preventing gateway probes from recursively routing through
the direct outbound. DNS interception and physical LAN destinations are preserved.

## Subscription refresh failures

`subscriptions.refresh` returns `subscription_refresh_failed` for a transient fetch
failure or an ordinary empty result. The saved settings and revision stay intact.
Refresh-all also fetches a legacy single-feed configuration. A successful refresh
or a confirmed chain rejection saves its registration in the subscriptions list.
A successful refresh also removes identifiable saved copies of profiles that
disappeared from the feed and are absent from the remaining subscription caches.
When the subscription explicitly requires an unsupported proxy chain and yields no
usable servers, one revision-checked save clears every registration's cache for
that exact URL, including disabled registrations. It removes identifiable copies
and reconciles selection before returning `subscription_chain_unsupported`.
A failed batch discards earlier successful refresh candidates. The active connection
continues running. Cancellation returns `cancelled`. Error messages use fixed text.

## Offline application and server metadata

Snapshot and state events include `unavailableReasonCode` (`runtime-missing`,
`runtime-capabilities`, `runtime-untrusted`, `sandbox`, `ownership`, `other`, or
null). `unavailableReason` retains the English diagnostic text. A connected or
busy session alone does not imply an availability failure.

`apps.list` retains `include`, `exclude` and `running`, and adds `runningApps`:

```json
{"name":"firefox","displayName":"Firefox","icon":"firefox","desktopId":"firefox.desktop","hasWindow":false}
```

On Linux, discovery reads current-UID `/proc` entries, skips empty command lines,
and uses the executable symlink basename (falling back to `comm` when unreadable).
Desktop Name/Icon/Exec/StartupWMClass metadata comes from
`~/.local/share/applications` and `XDG_DATA_DIRS` (default
`/usr/local/share:/usr/share`). Hidden/NoDisplay entries suppress metadata;
user entries override system entries with the same desktop file ID. Matching
prefers a case-insensitive desktop ID, reverse-DNS ID last segment, or
StartupWMClass equal to the executable basename. Otherwise only a unique Exec
basename supplies metadata; ambiguous matches return the process name and null
icon/desktopId. Simple env prefixes are unwrapped; shell, flatpak, gtk-launch,
uwsm and omarchy-launch-* wrappers are ignored for Exec matching. Icon theme
names are returned without reading image files; icon paths are omitted. Desktop matches sort first, followed
by process-only entries. Results are deduplicated and limited to 200 entries.
The desktop index has a 30-second TTL; discovery has bounded file counts, reads
and a 150 ms work budget (best-effort under filesystem/scheduler delays).
`hasWindow` is false because window ownership is unknown. Pass each exact `name`
to `apps.set`; case and Linux executable spaces are preserved. Windows/macOS
retain their existing `running` discovery and return an empty `runningApps` list.

`servers.list.items` adds `source` (`manual` or `subscription`), `subscriptionId`
(string or null), and `removable` (boolean). Subscription entries and synthesized
legacy entries are not individually removable. `servers.remove` returns
`not_removable` for these IDs without changing settings or revision; manage the
subscription instead. Unknown IDs still return `not_found`.

`servers.test` returns `requiresTunnel: true`, `reachable: false`, and
`latencyMs: null` for a required detour or DNSTT profile without contacting any
endpoint. This result means the quick test could not measure the VPN route.
Ordinary quick-test results omit the optional field.

On first launch, `diagnostics.check` reports absent configuration/directories as
`info` with "Not configured yet: add a subscription or a server". Existing
invalid configurations and runtime/ownership failures retain their error/warning
severity. These metadata endpoints require no VPN connection or network request.

## Security and Framing Invariants

1. **Size and Depth Bounds**:
   - Input frames are bounded to 256 KiB before accumulation. Excess bytes are discarded without buffering.
   - Output frames are capped at 256 KiB.
   - Maximum JSON nesting depth is 32.
2. **Duplicate Key Detection**:
   - Duplicate keys in the root frame or nested parameters are rejected immediately.
3. **Safe Error Sanitization**:
   - Error messages are fixed, sanitized descriptions. They never echo input payloads, inner exception text, stack traces, subscription URLs, or credentials.
4. **Concurrency and Urgent Control**:
   - At most one ordinary operation may run concurrently. Additional ordinary requests receive an immediate `busy` error response.
   - `cancel`, `disconnect` and `quit` bypass the ordinary execution slot once admitted; invalid control parameters are rejected before cancellation effects. They cannot bypass blocked transport input.
   - Handler calls run on workers after synchronous slot reservation. A blocking handler does not occupy the reader, but retains its slot until it settles; this is not forced interruption of synchronous work.
   - Mutations reject cancellation observed before invoking their mutation action. Later cancellation does not interrupt synchronous persistence; a failed connected-session apply uses guarded compensation.
5. **Output Queue and Backpressure**:
   - Output queue is capped at 8 frames; asynchronous dispatch/response-waiter tasks are capped at 5.
   - State events coalesce so rapid status changes do not overflow the queue.
   - Responses drain while the transport remains usable. Temporary backpressure pauses input admission. EOF cancels pending response enqueues; keep stdin open until receiving required responses.
   - A write-plus-flush stalled for three seconds, or a broken output pipe, triggers bounded teardown. Delivery to a dead peer is not guaranteed; clients must not replay mutations automatically.
6. **Graceful Shutdown**:
   - In stdio mode, EOF on standard input, SIGINT, or SIGTERM cancels active operations and starts engine teardown. Handler disposal has a 20-second deadline, allowing the session's three-second gate wait and 15-second bounded stop to finish. Output drain runs concurrently. An unresponsive engine can outlive these deadlines.

In service mode, client EOF, broken pipes and output stalls detach the controller
without cancelling its admitted operation. `disconnect` stops the session while
keeping the service available. `quit` disconnects and terminates the service; its
last response is best-effort. Service SIGTERM cancels active work and disposes the
backend with the same bounded stop. The unit uses `KillMode=control-group` and a 45-second stop deadline so both
Headless and sing-box receive SIGTERM before final cgroup SIGKILL. It is part of
`graphical-session.target`, independent of shell process lifetime, and stops on
logout. Failed services restart with a two-second delay and a three-start/minute
limit; VPN intent is never replayed. Package upgrades quiesce active services
before file replacement and start a fresh disconnected session afterwards. At
default-data Linux startup, Headless also gives superseded stdio helpers up to
20 seconds to exit and reclaims packaged engines using the same default config
when no live owner remains. Recovery runs after the available session leases;
explicit data directories and attach clients do not run it. This is cleanup,
not automatic reconnection. See
[Arch lifecycle handling](../packaging/arch/README.md#install-and-verify).

Headless-generated Linux TUNs disable sing-box's implicit native-DNS helper. VPNRouter owns
resolver changes with noninteractive commands; a helper waiting for polkit must
not retain the TUN device across a settings restart.

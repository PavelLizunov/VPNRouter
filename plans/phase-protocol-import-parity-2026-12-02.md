# Protocol import parity and connection stability

## Scope and evidence

Compare VPNRouter at `7339b7c` with NekoBox Android `1.4.2` and Hiddify `v5.9.15`.
These are source findings, not device results. The reported four-second Telegram stalls on a VLESS/WS profile are unconfirmed; the profile, VPNRouter version and logs were not available. Do not use the user's private subscription as a fixture.

| Priority | Case | Evidence and planned behavior |
| --- | --- | --- |
| First | VLESS WebSocket Early Data | [VPNRouter's URI parser](../VPNRouter.Core/Services/VlessUriParser.cs#L46) and [transport builder](../VPNRouter.Core/Services/ConfigGenerator.OutboundBuilders.cs#L454) do not model `ed`, `eh`, or a decoded WS path ending in `?ed=...`. [NekoBox][neko] models both forms. Support with validation and parity through import, feed refresh, verification and tunnel generation; keep unrelated path queries intact. Test absent, zero, explicit header, encoded path and conflicting values. |
| First | Verifier vs live outbound | [The separate VLESS builder](../VPNRouter.Core/Services/VlessDeepVerifier.cs#L484) drops TLS ALPN and can derive a WS `Host` from TLS SNI when the live config emits only the supplied headers. It emits WS, gRPC and XHTTP, but no `httpupgrade` transport, while [the live builder](../VPNRouter.Core/Services/ConfigGenerator.OutboundBuilders.cs#L190) forwards non-TCP types. Compare the effective outbound, not just the protocol label. Share connection fields, retain intentional probe-local DNS/interface isolation, and mark unsupported variants explicitly instead of probing them as TCP. |
| First | Hysteria2 TLS certificate pin | [The URI parser](../VPNRouter.Core/Services/ServerUriParser.cs#L323) does not retain `pinSHA256`. [Upstream Hysteria][hypin] checks the leaf certificate hash even when CA verification is disabled; the audited Hiddify share-link converter also does not emit that pin. Preserve the exact semantics where supported, otherwise clearly reject. Do not reinterpret a certificate hash as a public-key hash or relax TLS. Test valid and mismatching pins, including `insecure=1` with a pin. |
| Next | Hysteria2 port ranges and obfuscation | VPNRouter currently parses a single port. [Hiddify's pinned converter][hy2] emits `ServerPorts` and treats `obfs=none` and `plain` as no obfuscation. Test explicit no-obfs aliases, supported obfs credentials, invalid modes, port ranges and runtime support. Do not replace a range with one default port or silently remove real obfuscation. |
| Inventory | Adjacent transport settings | Check gRPC `serviceName` and explicit `authority`, VLESS UDP `packet_encoding`, VMess/WS options, [TUIC normalized congestion/UDP relay keys][tuic] and [Shadowsocks separate `pluginopts`/`uot`][ss] across URI, supported structured imports and the bundled cores. VPNRouter already handles TUIC underscore keys and inline Shadowsocks `plugin` options. Add regressions and evaluate aliases, not duplicate functionality. Record unavailable fields and transports by core/platform. |

## What can be ignored

- Drop only recognized presentation-only fields from the outbound (e.g. the ordinary display name), keeping them in the UI where needed. Normalize a transport default only when an explicit value and its absence demonstrably mean the same thing for the pinned core. A display name used by selection still needs to round-trip.
- Never silently drop an unhandled field that can affect authentication, security, routing or the wire protocol. Preserve and apply it or identify the unsupported field by safe name and keep that entry out of Auto-select. Do not log values or whole links. Avoid broad rejection of every extension until provider-format fixtures establish which ones are harmless.

## Hiddify comparison

[Hiddify app v5.9.15][happ] pins core `b736fe9926bea6680b429e0900f040eed2aeee45`. [The core parser][parser] recognizes sing-box, Clash, Xray and share-link inputs via different conversion paths. Its [build replaces the module with the bundled `ray2sing`][mod], pinned to `79ec56331af15a67bfaf7de1f4ed5fc64cbb4f5e`. The [transport detail][detail] distinguishes WS, gRPC and HTTPUpgrade from TLS/REALITY; it is useful for a safe diagnostic label, not proof of connectivity. Compare the same fixture and effective transport in both clients rather than assuming equivalent behavior from their server names or adopting Hiddify's defaults wholesale.

The pinned Hiddify sing-box share-link path [handles `?ed=` inside the WS path][hws], using `Sec-WebSocket-Protocol` and retaining other query entries. Its [regression fixture][hwstest] checks that the path `/?ed=2048` becomes `/` and the limit becomes 2048. That branch does not read standalone `ed`/`eh` like NekoBox. [For HTTPUpgrade][hup] it emits a dedicated `host` field, but does not interpret `?ed=` as Early Data; keep that fixture separate and do not infer the request result from source alone. The [default sing-box branch][hdefault] emits gRPC service name but not explicit `authority`; the separate [Xray builder][xgrpc] maps both. Test each backend/format separately; do not advertise one blanket Hiddify compatibility level.

## Acceptance and rollback

1. Use synthetic URI, subscription refresh and structured fixtures; compare the transport/security fields in saved data, the probe and the actual tunnel. Check unchanged profiles and stable server selection after refresh. An unsupported test must not overwrite a previous choice.
2. On Windows and native ARM64 Android, pin one synthetic server and test one client at a time. Record stage-only outcomes: import, TLS, long-lived connection, repeated HTTPS and UDP where required. Check Telegram (or a controlled app flow) and browser traffic for at least one minute after Connect; include Wi-Fi and mobile data on a real phone. Record drop/recovery timing and whether the expected exit stayed selected, not raw logs, credentials or IPs.
3. For the reported case ask only for the app version, whether browser stalls coincide with Telegram, and whether the profile uses Early Data. No private configuration or logs. Keep a successful one-off probe distinct from stable traffic.
4. Split WS/config parity, TLS pin handling and other transport extensions into reviewable changes. Roll back by reverting the isolated change without enabling an insecure fallback. No product code, build, device test or release in this audit.

## Astra implementation slice 1: WS and probe parity

Work against the isolated `7339b7c` patch stack, without changing the media checkout or selection policy. Preserve both URI encodings and structured sing-box WS options through subscriptions, storage and the live outbound. Reject malformed or contradictory options; retain unrelated WS query bytes. Use the live VLESS connection fields in the temporary verifier while retaining its route-local DNS and interface policy. Explicit HTTPUpgrade uses its own path and host; do not enable WS Early Data for it. Other protocol fields, TLS pins, UI and device work remain separate.

Verify URI and structured-feed fixtures, persisted transport shape, and probe/live outbound parity on the authorized worker. Keep these cases runnable without a live subscription or test credentials. Rollback is to revert this slice; absent Early Data retains the previous WS default. Build, full tests, and device acceptance remain pending; no branch, PR, release, or private network activity is part of this local slice.

### Local result

- Added URI and structured-feed mappings for WS Early Data, plus regressions for encoded paths, malformed options, Clash chained imports, JSON/YAML persistence and the generated desktop and embedded probe outbounds. The native sing-box JSON bridge keeps the WS `path` literal and reads Early Data from the typed fields; the Hiddify-compatible `?ed=` path convention applies to share links, not to native JSON. Structured HTTPUpgrade remains unsupported.
- Feed refresh preserves WS variants with different path, host or Early Data options while still removing exact duplicates. Legacy rows omit the new default fields when serialized so their existing selection keys remain valid.
- Whitespace and application checks are local checks, not a build or test run. The focused test filters are `VlessUriParserTests`, `SingBoxJsonSubscriptionTests`, `ClashYamlParserTests`, `SubscriptionFetcherParserTests`, `VlessDeepVerifierTests`, `VlessDeepVerifierProtocolSupportTests`, and `DeepVerifierDnsPrivacyTests`. Run on an authorized worker before advancing to Hysteria2 pin handling, Auto-select acceptance and device traffic checks. No conclusion about the reported Telegram stalls.

## Astra implementation slice 2: Hysteria2 pin and probe parity

The bundled `v1.14.5-vpnctl.1` TLS client options expose only a public-key hash, not the leaf certificate hash used by Hysteria2 `pinSHA256`. Reject explicit pins that the subscription bridge cannot represent, even with `insecure=1`; do not rewrite a leaf hash as a public-key hash. Report only a fixed option name. When a refresh is empty because it explicitly rejected a pin, retire the cached projection rather than treating it as a transient failure: old versions may have cached the same row after dropping the pin. Ordinary network failures preserve the cache. Do not interrupt a running tunnel. Unpinned profiles retain their existing TLS policy.

Verify pin rejection for URI, structured sing-box and Clash input next to unpinned siblings. Normalize `none`/`plain` only without an obfuscation secret and reject unknown or incomplete obfuscation settings. Use the live Hysteria2 outbound in the probe, including bandwidth and obfuscation, but preserve probe-local DNS. Port hopping, runtime testing and device evidence remain separate. Rollback must not restore silent pin dropping.

## Astra xhigh review and follow-up

Astra verified that the original WS patch applied at the exact base, but kept the stage open. It found silent loss of VLESS TLS pins, TLS/REALITY variants collapsing in feed dedup, different Android DPI transformations, dropped WS headers, incorrect treatment of native literal paths, an HTTPUpgrade selection-key regression, manual duplicate handling, and valueless `ed`/`eh`.

Source follow-up rejects unrepresentable certificate and WS header options by safe field name; a full explicit rejection retires the pre-fix cached projection. It distinguishes VLESS/WS security variants in feed dedup and manual desktop import, preserves the legacy displayed HTTPUpgrade row key when the path is unchanged, and applies the same Android DPI injector to the selection probe. A DPI mode change invalidates an in-flight selection result. Regression coverage includes both feed orderings, native literal paths, cache retention on HTTP failure versus explicit rejection, Hysteria2 outbound parity, and all three DPI modes. Headers other than one representable Host are not imported by these structured bridges. No UI/device proof follows from these fixes.

Still open: independent follow-up verification, focused and full tests, exact-head builds, Hysteria2 port hopping, additional transport fields, and real egress/Telegram stability. The `spx`/`path` ambiguity on an old HTTPUpgrade URI with both options may require an explicit reselection; the legacy row-key test covers old rows whose path stays the same.

### Second Astra review: fail-closed startup

Distinguish an explicit unsupported transport/security option from an unavailable feed. Publish the authoritative feed replacement before Simple Connect chooses an exit, including when a selected chain would otherwise retain the old cache. A missing chain remains unavailable rather than silently switching. CLI and service startup must fail before any manual-list fallback if the authoritative refresh leaves no subscription exit. HTTP 503 and unparseable responses keep existing offline behavior; a valid sibling feed can still supply an exit. Background refresh must not restart an active tunnel solely on rejection. Use synthetic feeds and test the actual pre-start decision, not only the cache fetch result. No branch, release, or runtime verification is implied by this source change.

The follow-up source also saves an exact desktop row key for same-name manual WS choices, distinguishes Hysteria2 TLS, obfuscation and bandwidth settings in deduplication, rejects unresolved nested Clash WS merges, and makes Android verification evidence specific to the measured DPI mode without changing the selected row. Added regression source for authoritative and transient refresh outcomes, a mixed response, exact selection after a YAML round trip, both Hysteria2 feed orders, and nested Clash options. Exact-head builds, executed tests and independent acceptance remain pending.

### Hysteria2 port-range slice

The pinned [outbound options][hy2core] and [dialer][hy2dial] pass `server_ports` to the QUIC runtime. Import URI authority lists, structured `server_ports`, and Clash `ports`; persist validated bounded ranges and use the common live/probe outbound builder. When no scalar port is supplied, retain the first port as the base endpoint, matching the audited Hiddify converter, but keep every range in the actual dial configuration. Do not silently drop an explicit custom hop interval; reject it until interval semantics are mapped. Test plain, IPv6, single/range mixes, malformed/reversed/out-of-range values, deduplication and YAML/probe/live round trips. Real hopping validation requires the bundled core on an authorized executor.

Source outcome: the three import paths, settings field, dedup key and shared builder carry canonical `start:end` ranges; malformed input and explicit custom intervals report only a safe option label. Regression source covers IPv6, bounded ranges, JSON/Clash without a scalar port, both dedup orders, and equality of live/probe options after settings serialization. Build and QUIC behavior have not yet been exercised.

### Third Astra review: overlapping refresh and retry

Do not admit a disconnected Connect while a registered refresh owns the cache, even with nonempty cached rows. Keep Disconnect available. When an authoritative update removes the selected legacy chain without a valid successor, retain an unavailable scoped selection rather than letting the next Connect choose a direct exit. Preserve Hysteria2 pairing identity and Clash bandwidth. Test overlapping refresh and Connect, a second Connect after retirement, and the individual Hysteria2 variants. Separately gate durable revocation across a fresh CLI/Service process and no restart through the service file watcher; changing the GUI reconnect flag alone does not address either boundary.

Persist an authoritative rejection independently of `config.yaml` as a private, credential-free marker for the previous cache generation and registration URL digest. Never rewrite user settings from CLI/Service startup. A mixed authoritative response supplies its compatible rows immediately; a later offline startup must not re-admit the pre-rejection generation, but separately registered unaffected feeds remain usable. A newly fetched compatible generation supersedes the old marker. When a connected desktop refresh receives a rejection, leave the config file untouched, keep the new view in memory, and use the marker to keep any old disk snapshot from reviving. Validate with newly loaded settings on 503, explicit recovery, and a connected service-owned refresh with no settings write. Live watcher behavior remains a device gate.

Source outcome: revoked feeds carry a settings-round-trip flag that blocks the legacy manual fallback in subscription mode without deleting manually entered servers. The service watcher rejects a snapshot whose cache generation is retired. An authoritative rejection defers subsequent background refresh writes and reconnects until disconnect, while the editor can still display compatible rows. Added isolated-config and headless regression sources for refusal after reload/503, healthy neighbors, explicit replacement, repeated Connect, and successive connected refreshes. Test execution and cross-account Windows marker permissions remain unverified.

### VLESS packet encoding and gRPC

Preserve VLESS UDP semantics across share URI, typed JSON, Clash, saved settings, deduplication, and both outbound builders. Omitted and explicit `xudp` use the bundled core's same default; typed JSON empty means ordinary UDP, while a missing or blank share `packetEncoding` and Clash field use their clients' default. Keep `packetaddr` distinct. Preserve gRPC service names including on chained exits; reject an explicit authority or unmappable gRPC options instead of replacing TLS server name. Risk: accepted-but-misrouted UDP or HTTP/2 requests. Rollback excludes this scoped import patch. Cover missing/explicit defaults, ordinary UDP, aliases and conflicts in focused tests; verify the actual protocol behavior with the bundled executable in the device gates.

Source outcome: `packet_encoding` reaches the shared VLESS builder used by live and deep verification, and the effective encoding and transport now distinguish subscription rows. Added desktop YAML/Android JSON round-trip and outbound assertions, gRPC authority rejection and a chained Clash fixture. These tests were not executed. TUIC, Shadowsocks, and remaining VMess/WS cases are separate, open steps.

### TUIC and Shadowsocks probe builders

Use the live protocol builders for probe outbounds, excluding only the live DNS resolver. Keep the direct DNS route and interface binding specific to verification. First pin shared output in tests for existing congestion, UDP relay, TLS, cipher and plugin fields. Then map additional import fields or reject them explicitly in a separate patch. Rollback restores the two probe-local builders. Actual UDP relay and plugin behavior remain device gates.

Source follow-up: map separate SIP003 `pluginopts` and `uot` in share links,
the typed sing-box `udp_over_tcp` boolean/object, and the representable Clash
`obfs` and WebSocket `v2ray-plugin` options. Preserve the different version
defaults: sing-box and a share link use version 2, Clash uses version 1.
Reject conflicting URI options, unsupported versions and unrepresentable
Clash plugin options instead of falling back to plain Shadowsocks. Cover
YAML/JSON round trips, feed deduplication and probe/live JSON. Tests remain
unexecuted; other plugins and actual UDP behavior are not established.

### Fourth Astra review: process boundaries

Recheck the journal in already-open GUI sessions before probing and at start submission. Record each authoritative response when it arrives, independently of sibling downloads and cancellation. Normalize subscription mode checks. Keep service watcher deferral independent of ordinary GUI saves, restarts and cache-generation changes; verify explicit Apply, normal quit, and unattended refresh separately. Disk write errors and shared marker permissions remain explicit failure gates. The previous review confirmed the Connect/refresh interlock and retained legacy chain across retry, but not those process boundaries.

Source follow-up: the service compares a journal revision with the last one it accepted. An explicit Apply is an atomic settings write with a request bound to the current service PID and journal revision; ordinary saves carry no request. An unavailable journal keeps the revocation in the receiving process and blocks that attempt, but cannot establish cross-process durability without a writable shared store. Added unexecuted regression sources for concurrent cancellation, external revocation of an open UI, normal save vs explicit Apply, and compatible recovery. Hysteria2 import converts bit/byte units following the [Mihomo rate parser](https://github.com/MetaCubeX/mihomo/blob/0455d0d28c4526937380505153e65a843d8612e8/common/utils/mbps.go), rejects rates that cannot be represented exactly in the integer Mbps used by the bundled core, and preserves one-sided limits independently in the shared builder.

### VLESS HTTPUpgrade in structured feeds

Base: tree `44f9629698d5d96c4916157b8d34a388c4e8f7c2`. Clash VLESS
`ws-opts.v2ray-http-upgrade` selects unframed traffic after the upgrade in
the [pinned Mihomo implementation][mihomo-ws], not WebSocket frames. Map
that variant and native sing-box `transport.type=httpupgrade` to the existing
VLESS transport. Keep the Host, path and TLS name distinct. Refuse fast open,
positive early data or headers the bridge cannot represent rather than publish
a different transport. Native sing-box paths are literal. A required detour
must remain attached or be rejected; ordinary WebSocket stays supported.

Verify accepted and refused synthetic feed rows, persisted settings/JSON, and
both probe configurations against the live outbound. Out of scope: Slipstream,
changes to TLS verification policy and device deployment. Roll back by dropping
this patch. Build, focused/full tests and bundled-core/live checks remain open;
the shared Headless/Desktop manual-selection fixture is independent of this work.

Outcome: source fixtures cover both structured sources, JSON/YAML storage,
shared outbound parity, ordinary WebSocket, retained detour, unsupported
options and ambiguous transport input. They have not been run. The isolated
patch contains no Slipstream changes and adds no new transport code to the
runtime. Keep native configuration checks, device egress and the ledger open.

### VMess WebSocket Early Data

Carry Early Data from VMess share links and typed sing-box JSON through the
existing AEAD WebSocket subset, persistence, and the shared outbound builder.
The pinned Hiddify converter uses the same path query conversion for VMess and
VLESS. Preserve typed JSON paths literally without interpreting their query
as share-link options. Reject malformed, conflicting or unrepresentable WS
options without printing their values. VMess in Clash remains unsupported;
legacy non-AEAD modes, other transports and VMess UDP framing are outside this
change. Verify the synthetic import, settings round trip, deduplication and
exact probe/live WebSocket transport. Keep on-device traffic evidence separate.

[mihomo-ws]: https://github.com/MetaCubeX/mihomo/blob/0455d0d28c4526937380505153e65a843d8612e8/transport/vmess/websocket.go#L413
[neko]: https://github.com/MatsuriDayo/NekoBoxForAndroid/blob/5768494d8ae3c74a057bb6d46c0f8dc071b0d821/app/src/main/java/io/nekohasekai/sagernet/fmt/v2ray/V2RayFmt.kt#L200
[happ]: https://github.com/hiddify/hiddify-app/tree/365a2f567aa83558eae990219f3185a32842484f
[parser]: https://github.com/hiddify/hiddify-core/blob/b736fe9926bea6680b429e0900f040eed2aeee45/v2/config/parser.go#L56
[mod]: https://github.com/hiddify/hiddify-core/blob/b736fe9926bea6680b429e0900f040eed2aeee45/go.mod#L339
[detail]: https://github.com/hiddify/hiddify-core/blob/b736fe9926bea6680b429e0900f040eed2aeee45/v2/config/proxy_detail.go#L45
[hdefault]: https://github.com/hiddify/hiddify-core/blob/b736fe9926bea6680b429e0900f040eed2aeee45/v2/config/hiddify_option.go#L242
[hy2]: https://github.com/hiddify/ray2sing/blob/79ec56331af15a67bfaf7de1f4ed5fc64cbb4f5e/ray2sing/hysteria2.go#L15
[hy2core]: https://github.com/PavelLizunov/sing-box-vpnctl/blob/v1.14.5-vpnctl.1/option/hysteria2.go#L207
[hy2dial]: https://github.com/PavelLizunov/sing-box-vpnctl/blob/v1.14.5-vpnctl.1/protocol/hysteria2/outbound.go#L138
[hypin]: https://github.com/apernet/hysteria/blob/383bf22f16311e665ecead88710cefbfa8503c8f/app/cmd/client.go#L383
[hws]: https://github.com/hiddify/ray2sing/blob/79ec56331af15a67bfaf7de1f4ed5fc64cbb4f5e/ray2sing/common.go#L303
[hwstest]: https://github.com/hiddify/ray2sing/blob/79ec56331af15a67bfaf7de1f4ed5fc64cbb4f5e/ray2sing_test/vless_test.go#L30
[hup]: https://github.com/hiddify/ray2sing/blob/79ec56331af15a67bfaf7de1f4ed5fc64cbb4f5e/ray2sing/common.go#L275
[xgrpc]: https://github.com/hiddify/ray2sing/blob/79ec56331af15a67bfaf7de1f4ed5fc64cbb4f5e/ray2sing/xray_common.go#L414
[tuic]: https://github.com/hiddify/ray2sing/blob/79ec56331af15a67bfaf7de1f4ed5fc64cbb4f5e/ray2sing/tuic.go#L33
[ss]: https://github.com/hiddify/ray2sing/blob/79ec56331af15a67bfaf7de1f4ed5fc64cbb4f5e/ray2sing/shadowsocks.go#L24

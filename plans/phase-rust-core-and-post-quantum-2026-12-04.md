# Rust core and post-quantum evaluation

- Branch: dsh/deepseek-rust-20261204; base: `353a2873`.
- Risk: MEDIUM for the REALITY work, HIGH for a core swap. No product code
  changes in this record.
- Scope: the shipped REALITY defect, the post-quantum facilities we do not
  expose, ready Rust implementations, and the smallest first step worth doing.
- Rollback: none needed; this is a research record.

## Why

The owner wants the client in Rust or C for 50-100x speed and 10-20x memory,
then wants the sing-box core rewritten in Rust and all encryption moved to
post-quantum. Checking upstream sources on 2026-12-04 changed the answer: the
urgent item is a shipped wire-level defect, the post-quantum work is exposing
upstream features rather than designing them, and no core has to be written.

An independent review of the first version of this record corrected three
claims. The corrections are applied below and called out where they matter.

## Finding 1: a shipped defect, and its exact boundary

Our packaged core is `sing-box-vpnctl 1.14.2-vpnctl.2` (`build.ps1:3`). At that
tag, `common/tls/reality_client.go` removes `X25519MLKEM768` from both supported
groups and key shares. The package's own schema and the upstream 1.14.2 and
1.14.4 tags do the same.

A REALITY server built on Xray-core requires that hybrid share ahead of any plain
X25519 and otherwise treats the handshake as unauthorised, silently falling back
to the cover site; the client then reports `reality verification failed`. The
first affected published Xray tag verified is `v26.9.9`, whose REALITY dependency
is the 2026-09-08 commit `XTLS/REALITY@8cdf7bf`; the check is still present in
`v26.11.9`.

Consequence: our client cannot authenticate against REALITY nodes on that Xray
line, which is the line operators are being told to run. Three caveats:

- This was verified from source, not from a live VPNRouter connection.
- `reality verification failed` has other causes, so the error alone does not
  prove this one.
- Xray's `minClientVer` default caused an independently reported version of the
  same symptom; sing-box writes a fixed client version into the session id and a
  server that pins an explicit minimum rejects it. Both must be checked.

Upstream history, per SagerNet/sing-box#4520:

- 1.14.4 and earlier: filter present, modern Xray rejected.
- 1.14.5 onwards: filter removed, through 1.14.7.
- 1.14.5 also prompted a field report from a Russian network: the larger ML-KEM
  ClientHello was dropped through a TCP relay and the same device worked after a
  downgrade, while direct access worked. Switching the fingerprint to Firefox
  helped another reporter, and other devices on the same public IP temporarily
  lost access. The DPI mechanism and a general LAN outage are not established,
  and the reporter had not tested 1.14.6. The issue is still open.

The Russian report is directly relevant to our audience, but it is a field
report, not a mechanism. It argues for a per-outbound fallback, not for pinning
an old core.

## Finding 2: our core cannot express post-quantum, and neither can we

Upstream facilities:

- VLESS Encryption `mlkem768x25519plus` (XTLS/Xray-core#5067): hybrid ML-KEM-768
  plus X25519 with forward secrecy, set through the outbound `encryption` and
  inbound `decryption` strings.
- REALITY ML-DSA-65 verification (XTLS/Xray-core#4915): optional post-quantum
  signature check, client side `mldsa65-verify`.

Two separate gaps, and the first one invalidates the obvious fix:

1. The packaged core's own outbound schema has no such fields. At
   `v1.14.2-vpnctl.2`, `option/vless.go` defines `VLESSOutboundOptions` with no
   `encryption` member and `option/tls.go` has no ML-DSA-65 member. Pasting Xray
   JSON into a custom config cannot supply an implementation the core lacks.
2. Our `VlessServerEntry` and `VlessUriParser` do not model them either. The
   parser reads `flow`, `security`, `sni`, `fp`, `pbk`, `sid` and the transport
   parameters, and nothing else. The REALITY share-link parameter is `pqv`, and
   the Xray JSON field is `mldsa65Verify`; neither is read, so an imported profile
   loses the setting silently.

That silent loss is itself a defect and is fixable today, before any core work:
detect a `pqv` or `encryption` requirement at import and tell the user the
installed core cannot honour it, instead of discarding it. Claiming protection
the running core does not provide is worse than refusing the profile.

Neither facility upgrades every shipped protocol; they apply to VLESS and REALITY
respectively.

## Finding 3: ready Rust implementations exist

No new core has to be invented.

| Project | License | What is ready | Notes |
|---|---|---|---|
| [xray-rust](https://github.com/aimalygin/xray-rust) | MPL-2.0 (GPL-compatible) | VLESS, REALITY, Vision, XHTTP H1/H2/H3, VMess AEAD, Trojan, Shadowsocks 2022, Hysteria 2, WireGuard, TUN, routing, DNS, plus `xray-vless-encryption` | Rust client core with a C ABI and Kotlin and Swift SDKs. Same-host published figures: idle RSS 4.6 MiB against 27.4 for Xray-core and 30.8 for sing-box; REALITY throughput 22.1 against 19.1 Gbps for Xray-core, with sing-box omitted; UDP round trip 23 against 41 µs, with sing-box at 29. The project states partial behavioural parity, model-assisted security review and no independent audit. |
| [clash-rs](https://github.com/ibigbug/clash-rs) | Apache-2.0 | Clash/Mihomo-compatible Rust core: VLESS+REALITY+XHTTP, TUN, DNS, REST API, hot reload | Active upstream: 1,760 stars at review, 168 forks. Engine behind ChocLite on the App Store. Cite this repository, not `Watfaq/clash-rs`, which resolves to an eight-star fork. |
| [rustls-reality](https://github.com/undead-undead/rustls-reality) | fork of rustls | REALITY handshake inside rustls | A building block, not a client. |

## Finding 4: a core swap is not packaging-only

An earlier draft said the process boundary makes a swap a packaging and FFI
question. That is wrong. Our code depends on sing-box specifics well beyond
launching a binary:

- `ClashSingBoxApi` drives reload, selector changes, delay probes and health
  checks through sing-box's Clash-compatible API, which is not part of the VLESS
  or Xray wire protocol.
- `VlessDeepVerifier.BuildVlessOutbound` composes its own sing-box outbound JSON.
- `ConfigGenerator.OutboundBuilders` composes the outbound and TLS schema,
  including the fork-specific fields, so a replacement needs a translation layer.
- The Android build owns TUN creation and socket protection through a libbox
  callback, so the core is in-process there, not behind a process boundary.
- `MainWindowViewModel.Settings` and `AboutWindow` parse the literal
  `sing-box version` output for display.
- `UpdateChecker` replaces product binaries from application releases, so a new
  core also enters the packaging and update pipeline.

The screens are reusable, but each backend needs adapters and behavioural
verification: split tunnel, UDP, lifecycle, probes, reload, and fork-specific
features such as AmneziaWG.

## Expected payoff, stated honestly

- The published idle difference is 26.2 MiB per core process. With an
  illustrative 150 MiB of UI and other processes, total RSS would fall from about
  180.8 to 154.6 MiB, roughly 14.5%. Our actual RSS split is not measured here.
- There is no measured sing-box throughput gain in that benchmark; sing-box was
  omitted from the REALITY throughput row. On a WAN link already saturated by the
  current core the gain can be zero.
- 50-100x and 10-20x remain unsupported. Measure total RSS, CPU at equal
  throughput and end-to-end latency on the same routes before naming any target.

## Proposed sequence

Phase 0, the shipped repair, on its own:

1. Record the REALITY defect with the verified boundary (`v26.9.9` is the first
   affected published tag I could confirm; whether `v26.9.8` exists as a public
   release is unverified), the source references and the two other causes of the
   same error: `minClientVer` and unrelated authentication failures.
2. Verify a corrected handshake against a current Xray server, including one that
   pins an explicit `minClientVer`. Do not treat a green connect as proof of the
   ML-KEM path; the ClientHello key shares must be observed.
3. Only then choose the ClientHello policy. A fallback fingerprint that omits the
   hybrid share will still fail against a strict Xray server, so the fallback and
   the required-modern path are per-profile decisions, not a single default.

Phase 1, stop the silent loss, without touching the core:

4. Detect `pqv` in share links and `encryption`/`mldsa65Verify` in configs at
   import, keep the value on the entry, and tell the user the installed core
   cannot honour it. Refuse or clearly flag the profile rather than connecting
   with weaker protection than it asked for.

Phase 2, post-quantum enablement:

5. Adopt or build a core that implements VLESS Encryption and REALITY ML-DSA-65,
   and pass an end-to-end handshake plus a negative verification test.
6. Then pass the settings through the generator, with a visible state in the UI.

Phase 3, optional core change:

7. Build `xray-rust` or `clash-rs` on the Linux worker and run our scenario list
   on the same nodes and routes: connect, per-server probe, split tunnel modes,
   UDP, restart, reload. Compare total RSS, CPU at equal throughput and latency
   against the current core before any decision.

## Unknowns

- Whether the Russian relay report reflects our users' networks, and whether a
  fingerprint fallback is acceptable, needs the live test in Phase 0 step 2.
- xray-rust maturity: partial parity, no independent audit. It needs our own
  acceptance run, not its README.
- clash-rs is Clash-shaped, so adopting it changes our config generator rather
  than only the binary.

## Outcome

- Files: this record only. No product change.
- Tests: none run; no build performed.
^- Review: two independent checks, at `ae1901f1` and after the corrections. They
  confirmed the shipped defect, the clash-rs identity and the xray-rust numbers,
  and corrected the version boundary, the generator-only post-quantum claim, the
  "packaging-only swap" claim and the implied sing-box throughput gain. The
  second pass also split the shipped repair from the post-quantum feature,
  identified the `pqv` parameter name and the silent-loss path, and added the
  updater to the swap surface. All are applied above.
- Surprises: the most valuable result is not performance. The client we ship
  cannot authenticate against a current Xray REALITY server, and the
  post-quantum settings we were asked to design are already upstream but neither
  our core nor our model can express them.
- Follow-ups: Phases 1-3 depend on Phase 0 evidence; this record does not
  decide the core.
- Surprises: the most valuable result is not performance. The client we ship
  cannot authenticate against a current Xray REALITY server, and the
  post-quantum settings we were asked to design are already upstream but neither
  our core nor our model can express them.
- Follow-ups: Phases 1-3 depend on Phase 0 evidence; this record does not
  decide the core.

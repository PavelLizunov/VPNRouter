# Rust core and post-quantum evaluation

- Branch: dsh/deepseek-rust-20261204; base: `353a2873`.
- Risk: MEDIUM for Phase 0, HIGH for a core swap. No product code changes in this
  record.
- Scope: inventory of ready Rust proxy implementations, post-quantum state of the
  protocols we ship, and the smallest first step that is worth doing.
- Rollback: none needed; this is a research record.

## Why

The owner wants the client moved to Rust or C for speed and memory, then wants
the sing-box core rewritten in Rust and all encryption moved to post-quantum.
Two claims were made earlier without evidence: that this requires writing a core
from scratch, and that post-quantum needs a protocol change designed here. Both
are wrong. What follows is checked against upstream sources on 2026-12-04.

## Finding 1: an immediate, shipped defect

Our packaged core is `sing-box-vpnctl 1.14.2-vpnctl.2` (`build.ps1:3`). Upstream
sing-box at 1.14.2 and 1.14.4 strips the `X25519MLKEM768` key share from the
REALITY ClientHello (`common/tls/reality_client.go`). Since Xray-core v26.9.8
(`XTLS/REALITY@8cdf7bf`) a REALITY server requires that share before any plain
X25519 and silently falls back to the cover site otherwise, which the client
reports as `reality verification failed`.

Consequence: our client cannot connect to any REALITY node running Xray-core
v26.9.8 or newer, which is the version line server operators are being told to
run. This is independent of language and is not yet recorded anywhere in the tree.

Upstream history, per SagerNet/sing-box#4520:

- 1.14.4 and earlier: fails against Xray >= v26.9.8.
- 1.14.5 and 1.14.6: filter removed, modern Xray works again.
- 1.14.5 also regressed on some Russian networks: the larger ML-KEM ClientHello
  (about 1448 bytes, split over records) is dropped by DPI and the whole LAN
  address can be blocked. Reported by two independent users on 2026-11-28,
  mitigated by a different uTLS fingerprint. This is directly relevant to our
  audience.

So the choice is not "Rust or Go". It is which REALITY ClientHello we emit, and
that must be a per-outbound decision, not a compile-time one.

## Finding 2: our model cannot express post-quantum

Xray's post-quantum work is upstream and standardised, not something we design:

- VLESS Encryption `mlkem768x25519plus` (XTLS/Xray-core#5067, merged
  2025-08-28, usable from v25.9.5): hybrid ML-KEM-768 plus X25519 key agreement
  with forward secrecy, configured through the outbound `encryption` and inbound
  `decryption` strings, generated with `xray vlessenc`. Compatible clients already
  exist, including Hiddify and mihomo.
- REALITY ML-DSA-65 certificate verification (XTLS/Xray-core#4915, v25.7.26):
  optional post-quantum signature check, client side `mldsa65-verify`.

Our `VlessServerEntry` has no `encryption` field and no ML-DSA-65 field, and
`ServerUriParser` maps neither. They can only be used by pasting a full custom
JSON, which bypasses our generator. Adding both fields is a small, testable
change with real user-facing value, and it does not depend on any rewrite.

## Finding 3: ready Rust implementations exist

No new core has to be invented.

| Project | License | What is ready | Notes |
|---|---|---|---|
| [xray-rust](https://github.com/aimalygin/xray-rust) | MPL-2.0 (GPL-compatible) | VLESS, REALITY, Vision, XHTTP H1/H2/H3, VMess AEAD, Trojan, Shadowsocks 2022, Hysteria 2, WireGuard, TUN, routing, DNS, plus `xray-vless-encryption` for ML-KEM-768/X25519 | Rust client core with a stable C ABI and Kotlin and Swift SDKs. Published benchmarks: 4.6 MiB idle against 27.4 for Xray-core and 30.8 for sing-box; 22.1 against 19.1 Gbps through VLESS+REALITY+Vision; 23 against 41 µs UDP round trip. 61 stars, so maturity is the open question. |
| [clash-rs](https://github.com/ibigbug/clash-rs) | Apache-2.0 | Clash/Mihomo-compatible Rust core: VLESS+REALITY+XHTTP, TUN, DNS, REST API, hot reload | 1.8k stars, 168 forks, 1,297 commits. The engine behind ChocLite, an iOS app on the App Store, so it is battle-tested on mobile. Cite this repository, not the `Watfaq/clash-rs` URL: that now resolves to `Watfaq-legacy/clash-rs`, an 8-star fork of this project. |
| [rustls-reality](https://github.com/undead-undead/rustls-reality) | fork of rustls | REALITY handshake inside rustls | A building block, not a client. |

Mechanism: the GUI already talks to its core through a process boundary
(`SingBoxManager`, `ProcessOwnership`) and the Android build links `libbox.aar`.
So a Rust core can be adopted without rewriting the client: it is a packaging and
FFI question, not a UI question.

Also relevant: xray-rust and clash-rs are independent of sing-box, so adopting
one removes the GPL own-fork maintenance (`sing-box-vpnctl`) at the same time.

## What this means for the earlier numbers

- "50-100x on some parts": still not obtainable from a language change. The
  measured Rust-versus-sing-box gap on the tunnel path is about 1.15x throughput
  and roughly 6x idle memory, which is a real win but not 50x.
- "10-20x memory": the measured, published figure is 30.8 MiB to 4.6 MiB for the
  core alone, about 6.7x. The UI process is separate and dominates RSS.
- "Rewrite sing-box in Rust": unnecessary. Use an existing Rust core.
- "Move all encryption to post-quantum": already available upstream; the work on
  our side is exposing it, not designing it.

## Proposed sequence

Phase 0, do first, small and testable:

1. Record the REALITY ClientHello defect in `plans/OPEN-DEFECTS.md` (archived
   copy at `b3091884`) with severity and evidence.
2. Decide the ClientHello policy: a core version whose REALITY path emits the
   hybrid share, plus an explicit fallback fingerprint for networks where the
   large ClientHello is dropped. This needs one live test against a current Xray
   node and one on an affected Russian network.
3. Add `encryption` (VLESS Encryption) and `mldsa65-verify` (REALITY ML-DSA-65)
   to `VlessServerEntry` and `ServerUriParser`, and pass them through the
   generator. Parsing and generation tests only; no core change.

Phase 1, only after Phase 0 is verified:

4. Build `xray-rust` on the Linux worker from the published release and run our
   own scenario list against the same nodes: connect, per-server probe, split
   tunnel modes, UDP, restart. Compare CPU, RSS and throughput to the current
   core with the same config and the same node.
5. Decide on the core with those numbers, not with the language argument.

Phase 2, only if Phase 1 wins:

6. Package the chosen Rust core behind the existing process boundary on desktop
   and behind an AAR on Android; keep the C# product surface unchanged.

## Unknowns

- xray-rust maturity: 61 stars, no independent security audit, the maintainers
  state behavioural parity is partial. It needs our own acceptance run.
- clash-rs is Clash-shaped, not sing-box-shaped; moving to it changes our config
  generator rather than only the binary.
- Whether the ML-KEM ClientHello regression affects our users' networks at scale
  is unknown and is the reason Phase 0 step 2 has a fallback.

## Outcome

- Files: this record only. No product change.
- Tests: none run; no build performed.
- Review: not yet; Phase 0 steps 1-3 change products and need the usual gates.
- Surprises: the most valuable result is not performance. The client we ship
  today cannot complete a REALITY handshake with an up-to-date Xray server, and
  the post-quantum options we were asked to design already exist upstream and are
  simply not modelled in our settings.
- Follow-ups: Phase 1 numbers decide the core; this record does not.

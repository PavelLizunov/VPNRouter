# Preserve VLESS subscription parameters

- Branch: dsh/vless-subscription-parameters
- Base: 7339b7c679f3593b401633d573437378fb488d38
- Risk: medium. Subscription parsing affects connection selection on all platforms.
- Rollback: revert the implementation commit and keep the previous subscription format.

## Why

Deploying VLESS gRPC and the other tested configurations requires the client to
import and use the settings the server publishes. Existing import paths lose
several VLESS parameters and can merge profiles with different transports.

## What

Cover the eleven tested TCP, gRPC, WebSocket, HTTPUpgrade and XHTTP combinations.
Verify share URIs and native sing-box JSON through generated proxy output.
Cover supported Clash YAML fields where they map to the same semantics. Keep
the existing XHTTP capability gate, TLS verification, cached row compatibility
and fail-closed detour behavior. Preserve the selected VLESS configuration when
its subscription refresh changes the display name. Configuration work in vpnctl
is tracked in its own branch. Production deployment and client release are
outside this change.

## How

1. Compare transport and TLS parameters with the sing-box client schema.
2. Preserve host, path, service name, XHTTP mode, TLS trust, ALPN, and explicit
   VLESS flow and packet encoding through import, storage and outbound rendering.
3. Verify the regular and single-profile probe paths, including multiple variants
   from an identical endpoint.
4. Preserve behavior for existing rows without the added settings. On refresh,
   look for the exact selection or a unique equivalent outbound in its own feed.

## Verification

1. GitHub Actions passed at brief commit `2c80c6c5`. The Release and Android
   builds and applicable hosted tests remain pending for the implementation commit.
2. The new matrix covers eleven transport and TLS combinations through VLESS
   links, native sing-box JSON and Clash YAML. It checks normal and deep
   verification outbounds, deduplication, TLS options, and cached rows after
   reload. Refresh regressions cover renames and ambiguous successor rows.
3. The runtime test uses `sing-box check` on both generated configs when the
   pinned executable is supplied via `VPNCTL_TEST_CORE` or
   `VPNROUTER_TEST_VERIFIER_RUNTIME`. This checks config acceptance.
4. The independent import audit is complete. Implementation diff review and
   hosted verification remain pending. The new tests have yet to run.

## Outcome

The implementation is prepared in the worktree for [PR #768](https://github.com/PavelLizunov/VPNRouter/pull/768).
Import preserves the supported VLESS transport, TLS and packet settings.
Distinct profiles at one endpoint remain available for selection. A feed
refresh can update a renamed selection when it finds a unique equivalent row.
The ledger remains open until verification at the implementation commit.

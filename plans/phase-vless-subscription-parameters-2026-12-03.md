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
5. Check unsupported active native TLS options and unrepresentable headers
   before importing a row. Report selection mismatch separately from an empty feed.

## Verification

1. All nine GitHub checks passed on `223c3383`, including Release tests and
   Android compilation. The test report recorded 26 passing tests across the
   VLESS matrix and refresh regressions. Hosted verification of the review
   follow-up remains pending.
2. The new matrix covers eleven transport and TLS combinations through VLESS
   links, native sing-box JSON and Clash YAML. It checks normal and deep
   verification outbounds, deduplication, TLS options, and cached rows after
   reload. Refresh regressions cover renames and ambiguous successor rows.
3. The runtime test uses `sing-box check` on both generated configs when the
   pinned executable is supplied via `VPNCTL_TEST_CORE` or
   `VPNROUTER_TEST_VERIFIER_RUNTIME`. This checks config acceptance.
4. Independent review reproduced by source inspection the legacy detour refresh
   and Android cache mismatch paths. Their follow-up tests and the new import
   rejection cases passed the hosted test job at `39e217d6`, including 16 matrix
   and 21 refresh tests. A second review found remaining coverage around
   credential rotation on detoured routes and import compatibility.

## Outcome

The implementation is prepared in the worktree for [PR #768](https://github.com/PavelLizunov/VPNRouter/pull/768).
Import preserves the supported VLESS transport, TLS and packet settings.
Distinct profiles at one endpoint remain available for selection. A feed
refresh can update a renamed selection when it finds a unique equivalent row.
Refresh compares effective VLESS settings for both detour legs. Android mirrors
only committed cache updates and says when it kept an earlier selection. Both
detour legs may rotate UUIDs if the same feed supplies one match with the same
labels and effective settings. Unsupported active options are rejected, while
supported scalar headers and inactive defaults remain accepted. The ledger
remains open through verification of the latest review follow-up.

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
its subscription refresh changes the display name. Advertise
`callsign-refresh-v1` for app-config and stock subscriptions over HTTP and HTTPS
so the controller can retain the old labels for older clients. Configuration work
in vpnctl is tracked in its own branch. Production deployment and client release are
outside this change.

Keep the selected route on a label-only refresh for direct launchable rows,
including AWG and VMess, and retain the active row within a category preference.
Only a unique equivalent route from the same registration can replace that
selection. Keep the category preference and its fallback when a server is removed.
Review follow-up covers distinct routes sharing an endpoint and same-label VMess
and AWG credential rotation within one registration.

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
5. Existing capability tests pin the app-config header and cover HTTPS and HTTP
   stock feeds, including the existing HTTPS requirements for optional transports.
   The updated header assertions await hosted verification.
6. Check direct AWG and VMess renames, duplicates in the same or a different
   feed, and a non-first active row under a category preference. Review
   regressions also exercise category fallback with a shared endpoint and
   same-label rotation for VMess UUIDs and AWG client keys, including pinned rows.
   Verify the desktop, headless and Android refresh paths through hosted checks.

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

The rename capability is in the shared subscription request headers. Refresh
matches label-only changes for direct AWG, VMess and other usable subscription
rows by route within the same feed. Category refresh retains the exact active
row on a proven rename and falls back within the category when the selected
route is removed, including when another route uses the same endpoint. A unique
VMess or AWG credential rotation preserves the selected label and route options.
AWG rotation retains peer identity. The follow-up tests and builds await hosted
verification.

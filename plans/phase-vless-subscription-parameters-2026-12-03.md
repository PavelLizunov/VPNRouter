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
and fail-closed detour behavior. Configuration work in vpnctl is tracked in its
own branch. Production deployment and client release are outside this change.

## How

1. Compare transport and TLS parameters with the sing-box client schema.
2. Preserve host, path, service name, XHTTP mode, TLS trust, ALPN, and explicit
   VLESS flow and packet encoding through import, storage and outbound rendering.
3. Verify the regular and single-profile probe paths, including multiple variants
   from an identical endpoint.
4. Preserve behavior for existing rows without the added settings.

## Verification

1. Build: pending exact-head GitHub Actions Release build.
2. Tests: pending URI, native JSON, YAML, outbound and subscription regressions
   plus the applicable CI suite.
3. Docs: this brief and defect ledger record the source findings and outcome.
4. Review: independent read-only import audit completed. Diff review pending.
5. UI: no UI changes or candidate shipment.
6. Characterization: no mechanical split. Existing parser and detour tests apply.

## Outcome

Implementation and exact-head verification pending.

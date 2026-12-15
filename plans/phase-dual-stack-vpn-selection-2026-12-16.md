# Dual-stack subscription routes

- Branch `dsh/dual-stack-vpn-selection`, base `06de8103750f407079060eb198f5fbdeff1382a6`.
- High risk. Selection affects generated tunnels and recovery across desktop, headless and Android.
- Rollback by reverting the implementation. Retain original subscription rows and stable selection identities.

## Why

A feed may publish two ways to reach one exit. Show one choice and prefer its working direct IPv6 route. Retain the original route on networks without usable IPv6, including its exact entry hop.

## What and how

1. Trace SubscriptionFetcher, SingBoxJsonSubscription, SubscriptionEntry and selection consumers. Match adjacent VLESS REALITY or direct gRPC TLS rows (both URI and JSON labels) within one feed only. Check the name marker, address families and protocol fields. Reject ambiguous metadata. Preserve unrelated rows, opaque references, old pins and standalone profiles.
2. Follow VlessServersResolver through ConfigGenerator and the platform runtimes. Check actual HTTPS transfer through each candidate. Bound fallback latency, avoid route churn and keep DNS and traffic inside existing VPN policy. Preserve entry roles and fail closed for broken chains.
3. Check cold start, loss, network change, refresh, cancellation, pinned and automatic selection. Only use another exit under the existing permission. Determine which runtime facilities are available on each platform before choosing the mechanism.
4. Use synthetic inputs. No vpnctl or server changes, merge, release, deployment or live credentials.

## Verification

1. Build - pending Release solution and applicable Android APK on authorized infrastructure.
2. Tests - pending parser, identity, generated routing, recovery, negative cases and full suite.
3. Docs - updated both guides, Core map and outcome.
4. Review - independent review blocked by single-agent instruction. Perform separate correctness, lifetime, privacy and coverage passes.
5. UI - check logical row count and selection on applicable surfaces, headless tests for UI changes. No post-ship scenario.
6. Characterization - no mechanical split planned. Verify existing consumers and single-route output.

## Outcome

Implemented feed-local matching, stable pins and hop binding. Each paired exit keeps the original VPN as its initial route. A selector can switch to direct IPv6 only on successful HTTPS through the VPN. Desktop supervises the active selection through the local Clash API. Android uses the private libbox group stream. No system proxy health check is accepted as evidence for a pair. Both paths failing preserves a manual pin. An automatic selection can still use existing failover.

Self-review caught stale network decisions, recovery on a dead original and refresh across address changes. See the ledger and regression cases. Added URI, JSON, selection, isolation, firewall, controller, pinned runtime schema and Android policy checks. Source diff checked locally. PowerShell unavailable on the control plane. Plan checks passed on a8e62b8. Implementation builds and test results will be recorded against the branch head in PR #820. No live provider, deployment, release or post-ship check.

Worker preflight: Darwin arm64 10 CPUs, load 1.29/1.27/1.24, 65907 free and 349171 inactive 16 KiB pages, swap used 1123.56 MiB, 90 GiB disk free, no competing builds observed. Missing .NET SDK, so use GitHub CI.

## Windows launch fixture correction

At 4aff64c0 eight of nine checks succeeded, including Android compile, macOS, headless and Linux Release (5781 passed, 119 skipped in the main run). Windows reported four failures in TunAdapterPnpSettleGateTests. Repair the shared reflection call to pass a null path plan for its single-route fixture. Keep all assertions for adapter readiness and launch ordering. Recheck the Windows job and branch checks.

Verified the four parameters against the current implementation and checked all reflection references. Only the common test helper needed updating. Windows rerun pending.

## Local VLESS transport verification

All nine checks passed on 50a33e4a, including 6053 passed and 52 skipped on Windows. The existing pair tests separately exercise the selector policy and validate generated config. Add a pinned-runtime loopback test in the existing verification fixture. Exercise real controller selection, HTTPS through IPv6 and fallback through a two-hop IPv4 route after losing the IPv6 destination. Keep the controller, VLESS listeners and test destinations local. Use temporary identities and test-only trust. Confirm the proxy itself carries requests on each selected route. Run in the existing Linux CI job.

Added the loopback fixture using the existing pinned child harness. The test rewrites only the probe destination to a local HTTPS origin, reads the selected outbound from the real controller and checks an independent parent request on each path. After both origins stop the original route must remain selected. Local diff check passed. Branch CI pending.

At 25b2d18c the real controller retained the original selector during the first probe. Inspecting experimental/clashapi/proxies.go and common/urltest/urltest.go in the pinned runtime shows that the delay handler creates a new background context. Its TLS client falls back to system roots. Use a temporary Linux SSL_CERT_FILE for this child only. Keep TLS verification active and surface any origin handshake failure before checking the selected tag.

Applied the child-only trust override and private file cleanup. Diff check passed. Await CI for the transport result.

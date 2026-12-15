# Dual-stack subscription routes

- Branch `dsh/dual-stack-vpn-selection`, base `06de8103750f407079060eb198f5fbdeff1382a6`.
- High risk. Selection affects generated tunnels and recovery across desktop, headless and Android.
- Rollback by reverting the implementation. Retain original subscription rows and stable selection identities.

## Why

A feed may publish two ways to reach one exit. Show one choice and prefer its working direct IPv6 route. Retain the original route on networks without usable IPv6, including its exact entry hop.

## What and how

1. Trace SubscriptionFetcher, SingBoxJsonSubscription, SubscriptionEntry and selection consumers. Match adjacent VLESS REALITY rows within one feed only. Check the name marker, address families and protocol fields. Reject ambiguous metadata. Preserve unrelated rows, opaque references, old pins and standalone profiles.
2. Follow VlessServersResolver through ConfigGenerator and the platform runtimes. Check actual HTTPS transfer through each candidate. Bound fallback latency, avoid route churn and keep DNS and traffic inside existing VPN policy. Preserve entry roles and fail closed for broken chains.
3. Check cold start, loss, network change, refresh, cancellation, pinned and automatic selection. Only use another exit under the existing permission. Determine which runtime facilities are available on each platform before choosing the mechanism.
4. Use synthetic inputs. No vpnctl or server changes, merge, release, deployment or live credentials.

## Verification

1. Build - pending Release solution and applicable Android APK on authorized infrastructure.
2. Tests - pending parser, identity, generated routing, recovery, negative cases and full suite.
3. Docs - pending behavior notes and outcome.
4. Review - independent review blocked by single-agent instruction. Perform separate correctness, lifetime, privacy and coverage passes.
5. UI - check logical row count and selection on applicable surfaces, headless tests for UI changes. No post-ship scenario.
6. Characterization - no mechanical split planned. Verify existing consumers and single-route output.

## Outcome

Planning only. Base checks passed. PowerShell unavailable on the control plane, use exact-head PR checks.

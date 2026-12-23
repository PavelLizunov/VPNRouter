# Hysteria2 in VPNRouter subscriptions

Branch `dsh/hy2-pin-20261223` starts at `774847024a055d0d3796a9fb102f70d654e97a8d`.

## Why and scope

Users with valid Hysteria2 grants currently see no such rows in app-config. Support
the VPNctl capability `hy2-spki-v1` on HTTPS and the URI option `spkiSHA256`
with exactly 64 hex digits. It identifies the public key, distinct from the
certificate digest used by the unsupported `pinSHA256` option.

## How and risk

Carry the pin through SubscriptionFetcher, ServerUriParser, the persisted entry
and ConfigGenerator into sing-box. Preserve the forwarded port and obfuscation.
Reject bad pins and insecure combinations. Unpinned third-party profiles keep
their existing behavior. No release, automatic server changes or UI work.
High risk if an import or refresh drops a pin. Roll back by disabling emission in
VPNctl first and reverting the client change. Verify the released core separately.

## Verification and outcome

1. Build BLOCKED pending Release CI.
2. Tests BLOCKED pending URI, persistence, outbound and subscription regressions.
3. Docs BLOCKED pending the implementation outcome.
4. Review BLOCKED pending independent correctness, tests and security review.
5. UI N/A for a shared parser change without release or UI edits.
6. Characterization N/A for a behavior change. Check the cross-project fixture.

Brief recorded before changes. Runtime behavior and macOS runner capacity remain unverified.

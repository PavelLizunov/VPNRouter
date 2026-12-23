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
VPNctl first, refreshing the cache and then reverting the client change. Verify the released core separately.

## Verification and outcome

The original brief passed all seven checks on `e71fafa`. The client now
requests verified Hysteria2 rows from [VPNctl #448](https://github.com/PavelLizunov/vpnctl/pull/448).
The digest is part of the stored row and deduplication key. It is absent from
older rows. Both the verifier and live configuration use the same TLS builder.

1. Build pending Release CI on the implementation commit.
2. Tests pending CI for HTTPS negotiation, the shared VPNctl fixture, settings
   persistence, invalid options and loopback transfer with the packaged core.
3. Docs updated in both READMEs and the defect ledger.
4. Independent source reviews covered correctness, TLS and tests. The manual
   selection follows a unique pinned successor in the same registration.
   Cleartext responses produce one warning without endpoint data. Pinned
   automatic groups exclude unpinned fallbacks. The last filter was checked
   manually and has a regression test. A separate focused review exceeded
   the provider input limit.
5. UI N/A for a shared parser change without release or UI edits.
6. Characterization N/A for a behavior change.

In an isolated guest the 1.14.10-vpnctl.2 core from the Arch package for
`7af91301` transferred a loopback HTTP response over Hysteria2 with Salamander,
refused a one-bit key mismatch and succeeded after restoring the digest.
This separate core test did not use an installed app or a live subscription.

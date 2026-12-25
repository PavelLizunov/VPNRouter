# Provider-aware Auto selection

- Branch `dsh/auto-provider-hints-20261226` from `ceff59e5a174a84d869d8b62aacaff7ee507186d`.
- Owner request, Standard client. No changes to Business, Mobile topology, server credentials or the stable channel.
- Risk is high because the order of Auto connectivity checks can change. Remove the response header or revert the client change to restore the old order.

## Why

A server may be healthy at the controller yet unreachable on a particular provider. Start with candidates that have recent evidence on that network while keeping verification on the device decisive.

## What and how

1. Support an optional bounded hint in an existing official HTTPS subscription response. Match the final origin and exact current feed, address, protocol and route. Do not send an extra request, store samples on disk or modify user consent.
2. Give Auto a stable ordering of eligible candidates in the desktop and Android selection paths. Keep the full candidate set, existing local verification, exclusions, intent, cached verification, mandatory hops, manual selections and leak protection. Never infer connectivity from other devices.
3. Ignore invalid, absent, expired or wrong-network evidence. Invalidate after network or subscription changes. Keep the original fallback with an older controller. All clients benefit without enabling either optional reporter.
4. Use synthetic subscriptions and independent review to check actual selection and the negative cases. Document the privacy and selection contract. Release only the authorized 2.54.0-r4 candidate after verification.

## Verification

1. Build pending. Release solution and Android workflow on the exact revision.
2. Tests pending. Targeted selection, stale input, fallback, cancellation, manual pin and privacy regressions, then full platform suites.
3. Updated the two privacy explanations and both user guides. The stable channel stays unchanged.
4. Independent review checked transport, lifetime, selection and fallback. Findings and disposition are recorded in the defect ledger.
5. UI and runtime pending. No new control planned. Check the published candidate on WINBRAT, verify both connect cycles and clean exit.
6. The subscription format, stored row identities and the two opt-ins are unchanged. No mechanical split.

## Outcome

The client uses the official subscription response to order eligible checks on desktop and Android. The backend change is in vpnctl #469 on top of #439. Both features work independently. Without the optional header, the client uses its prior order. No report is sent by receiving a hint.

The current client only accepts evidence on an observed direct IPv4 request. It ignores an ambiguous uplink, redirect, VPN or proxy source, paired exit, required hop, revoked cache, invalid payload or previous network. An accepted hint lasts at most five minutes in memory. A refresh retires the previous generation even when the server does not reply. A detached response becomes eligible only after its subscription cache passes the publication checks.

Synthetic cases cover successful and failed favored candidates, consent-independent receipt, stale and malformed data, local exclusions, failover and manual pins. Recheck actual device connectivity in the candidate. No claim of better latency or representative user data is made. The workstation runs source checks only. PR checks, hosted builds, deployment and candidate verification are recorded separately on their exact revisions.

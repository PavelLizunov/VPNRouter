# Desktop Simple Mode cancellation and Auto-select

- Base: `a0d1d70257f4b6b9ad9d60833aa17928042a840e`
- Branch: `dsh/fix-p2-desktop-simple-autoselect-20261210`
- Risk: Medium. Connection readiness, subscription publication, and retry reuse share the desktop connection flow.
- Rollback: Revert this change to restore the previous desktop connection flow.

## Why

Cancel must prevent an in-flight refresh from publishing and a ready attempt from committing Connected. Auto-select must use the current connection intent and retain probe verdicts through VPNRouter's own TUN changes.

## What and how

- Pass the Connect click token through both refresh paths and check it at publication and connection commit. Confirm the owned tunnel stops when Cancel wins after readiness.
- Tag Auto-select results with the normalized intent and use the intent scorer in the picker and Connect. Preserve the existing General picker and retry behavior.
- Compare non-owned interface addresses, link state, and gateways before invalidating probe reuse. Use the TUN name written to generated config.
- Limit changes to desktop connection and selection code, supporting helpers, and deterministic tests. Leave the defect ledger and other clients out of scope.

## Verification

1. Release build through PR CI.
2. Linux and Windows test suites through PR CI. Add regressions for late readiness, cancellation during both refreshes, intent reranking, and TUN versus uplink changes.
3. Record results in this brief.
4. Review lifecycle, cancellation, network state, and regression coverage in the diff. The assignment excludes subagents.
5. Cover desktop state changes in headless ViewModel tests. Live WINBRAT testing requires a shipped candidate.
6. Keep existing public binding contracts. No mechanical split.

## Outcome

- The Connect click token covers generated-DNSTT refresh, required and best-effort subscription refresh, and preflight probes. A late result cannot publish a refreshed cache or record a rejection after cancellation.
- Typed readiness reaches Connected only after the UI closes the Cancel path. A winning Cancel retires the engine session and returns to Not connected after confirmed teardown.
- Auto-select measurements carry the normalized intent. The picker and Connect use the same scorer. Retry probes survive owned TUN changes and expire after an observed change in uplink address, link state, or gateway.
- Deterministic regressions cover canceled and late HTTP responses, rejection journaling, both winners of the Cancel/readiness race, intent changes, and TUN versus uplink changes during retries.
- `git diff --check` and source review completed. Release build and Linux/Windows tests run in PR CI. Independent review and live WINBRAT verification remain outside this implementation assignment.

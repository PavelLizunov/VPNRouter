# Verified server selection row

## Why and scope

The owner chose mockup 3. Use one Auto-select row above the subscription
servers on Android and desktop, not a checkbox or a category action. Show the
verified server and measured application-proxy latency in that row. Base:
`7339b7c679f3593b401633d573437378fb488d38` (includes PR #767).

## Behavior and risk

- Explicit, bounded verification using existing platform HTTPS verifiers. Only
  a positive result can select a server. Preserve the original choice if there
  is no verified result, the picker closes, or the source/connection changes.
- Persist the concrete server through the existing selection path. Show the
  automatic result within the current app session; a manual choice replaces it.
  Do not persist measurements, enable a continuous selector, or change legacy
  settings until the user makes a new selection.
- Keep manual, unsupported and chained server handling unchanged. A latency
  measurement is evidence at check time, not a claim of permanent availability.
- Android verification uses its transient libbox verifier only while the VPN
  is off. Do not disconnect an active VPN just to perform the check.

## Gates

Release build and focused/full tests require authorized worker or exact-SHA
CI. Check explicit successful/failed/canceled selection with test seams, then
capture the narrow Android picker and desktop headless UI in both themes. Record
independent static review and distinguish it from runtime verification. No
mechanical characterization is expected; existing UI tests must reflect the
intentional category click change. Roll back by reverting this patch; no new
persisted format is introduced.

## Outcome

- Home and Subscribe share the Auto-select row per platform. Category headers
  only disclose lists; the Android checkbox is removed. The legacy stored mode
  is retained until an explicit choice. A successful Android pin clears the old
  flag in the same preferences commit.
- Desktop selects the lowest measured latency among successful checks in its
  existing bounded probe. Android takes the first successful candidate within
  its shared budget; the native verification slot processes one at a time.
  Android checks VPN state before starting and accepting a result and cancels
  on app VPN preparation. No device evidence yet covers concurrent native
  start/close or a VPN transport appearing during a probe.
- The selection verifier shares one verdict across platforms: a valid
  HTTPS trace and a distinct strict HTTPS 204 must both pass through the
  candidate, plus a matching STUN response for Games/Voice. Other Free Configs
  checks retain their existing policy. The displayed time is the trace RTT
  plus request processing as observed by the client, not ICMP latency or a
  speed measurement. Cancellation wins over completed responses.
- Added tests for the desktop picker, success, no verified result, cancellation,
  stale input, save failure, and for Android rejecting a disabled, replaced or
  removed candidate. Desktop keeps the picker open after success and persists
  the concrete choice before any normal reconnect or service Apply.
- Independent read-only review covered the verifier seams at the base SHA,
  not compilation or runtime behavior of this patch. Static checks: diff
  whitespace, XAML XML parsing, named control/event wiring and clean patch
  applicability to the base. No worker build, test suite, APK, release or device
  screenshots were produced. These are pending and must not be inferred from
  the static checks.

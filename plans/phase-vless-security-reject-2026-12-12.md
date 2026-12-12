# Phase - Reject unsupported VLESS security options

- Owner: VPNRouter maintainers
- Branch: `dsh/vless-security-reject-20261212`
- Base: `a0d1d70257f4b6b9ad9d60833aa17928042a840e`
- Roadmap: N/A
- Risk: HIGH. Discarded security settings can change the outbound security mode. Overbroad validation can reject valid feeds.
- Blast radius: VLESS direct import and subscription candidates used by desktop, Android and headless consumers.
- Rollback: Revert the isolated implementation before delivery if the change fails acceptance. Keep the P1 open and preserve cache rejection state. A follow-up fix must retain rejection of confirmed unsupported settings.

## Why

`VlessUriParser.Parse` ignores `pqv` and non-`none` `encryption`. An unknown or
duplicated `security` can leave TLS settings unset. `BuildTlsConfig` then uses a
default `VlessTlsConfig` with `Enabled` false, and the outbound omits TLS. The
standalone sing-box JSON and Clash YAML converters can discard security fields
before the URI parser sees them. [URI parser](../VPNRouter.Core/Services/VlessUriParser.cs#L32)
[Outbound builder](../VPNRouter.Core/Services/ConfigGenerator.OutboundBuilders.cs#L498)
[JSON conversion](../VPNRouter.Core/Services/SingBoxJsonSubscription.cs#L312)
[YAML conversion](../VPNRouter.Core/Services/ClashYamlParser.cs#L238)

The shipped sing-box fork `v1.14.7-vpnctl.1` at `12e8aa8e` lacks support for
these encryption and post-quantum verification options in `option/vless.go`
and `option/tls.go`, per the pinned-core audit. [Bundled core](../docs/guide/architecture.md#L35)

## What

Reject unsupported or ambiguous security settings in `VlessUriParser.Parse`,
`SingBoxJsonSubscription.MapVless` and `ClashYamlParser.MapVless` while the
original fields are still available. Preserve explicit `security=none`, ordinary
`encryption=none`, format-specific absent/default security, supported TLS and
Reality settings, and other protocols. Scope is import validation, cache
handling and tests. Cryptography and release work are out of scope.

## How

1. Validate presence, type and cardinality before defaults or URI projection. Cover known spellings and aliases, including case variants, conflicting aliases, duplicate keys and valueless flags. Reject explicit unsupported settings and malformed security values, including wrong JSON/YAML scalar and container types. Check nested TLS and Reality fields and any shared structured path that can reach the VLESS row.
2. Use `UnsupportedServerOptionException` and its shared localized message with a fixed option label. Keep raw values out of diagnostics and fixtures synthetic.
3. Follow `SubscriptionFetcher.RefreshEntryWithRejectionAsync` through its consumers. Keep supported siblings in mixed feeds. Treat explicit rejection as authoritative for every removed candidate, including all-rejected feeds, so a stale projection or same-name pin cannot restore a rejected route. Preserve existing cache behavior for transient failures. Check legacy projections, which may lack the discarded fields, through an authoritative refresh.
4. Add parser and fetcher regressions for the three input formats, including supported defaults and modes, malformed and duplicate fields, aliases, mixed feeds and all-rejected refreshes. Exercise the desktop `SimpleConnectStatusTests` path through pre-start admission and `AndroidSubscriptionRefreshTests` through persisted refresh and Connect selection. Assert rejected cached rows cannot reach launch and supported siblings remain usable. Check headless fallback with the existing subscription refresh fixtures.

## Clash TLS review follow-up

The review of index tree `2e6bc38e16dcc028b1dc69d64b57f712d1b64456` found that
`MapVless` began projecting `skip-cert-verify: true` to `allowInsecure=1`. The
same projection discards certificate fingerprint and name verification. A feed
refresh can replace a previously verified outbound with one that skips certificate
verification. At `MetaCubeX/mihomo@0455d0d28c4526937380505153e65a843d8612e8`,
`adapter/outbound/vless.go:84-90,309-321` treats these settings separately.

Validate each Clash VLESS source map before projection. Reject enabled or
malformed `skip-cert-verify`, explicit certificate, name or pin requirements, and
ECH, Shadow TLS, Restls and JLS options. Use the fixed `VLESS TLS options` label.
Preserve ordinary TLS, explicit boolean false, `client-fingerprint` and supported
Reality. Keep other protocols and the URI and JSON paths compatible.

Cover mixed feeds, a skip flag combined with a pin, and preservation of
`client-fingerprint` and the existing sing-box JSON insecure behavior. This
follow-up is limited to the Clash parser, its security fixtures, this plan and
the defect ledger. Verification is static with the original index and HEAD
preserved. If acceptance fails, keep the P1 open and retain the original refresh
and rejection safeguards in any revision of the fix.

## Independent review findings

Static review of PR #810 used index tree `2e6bc38e16dcc028b1dc69d64b57f712d1b64456` at HEAD `b7675fed5a2ce2fedbf8c817f52ae05092612ade`. All eight findings have source fixes and regression cases. Hosted verification is pending. [Defect ledger](OPEN-DEFECTS.md#open)

- Refresh two Headless registrations of one URL with a mixed response. Verify a single fetch and a usable pin on the first ID. [ApplyRejectedSubscription](../VPNRouter.Headless/Features/SubscriptionFeature.cs#L320)
- Refresh one of two Desktop registrations sharing a URL with distinct cache timestamps. Verify a later 503 cannot recover rejected rows from either prior generation. [Rejection journal](../VPNRouter.Core/Services/SubscriptionRejectionJournal.cs#L88)
- Before running Desktop generated Connect, replace a cache with its old row copied into the Servers editor and `Vless.Servers`. Verify Connect excludes that copy and still admits an independent manual row. [Desktop Connect](../VPNRouter.App/ViewModels/MainWindowViewModel.Connection.cs#L823)
- On Android, retain the selected route and revoke a sibling after `PreparePool` finishes. Verify the stale pool cannot reach tunnel admission. [Save and prepared pool](../VPNRouter.Android/AndroidSubscriptionRefresh.cs#L196)
- Persist an Android last-good config containing a later-revoked row, then exercise Quick Settings and system restore. Verify neither launches that copy. [Restore path](../VPNRouter.Android/VpnRouterService.java#L532)
- Put `pqv` in the first of two Clash `<<` merges and verify rejection while supported sibling proxies remain usable. Verify that Clash rejects nonempty Reality ALPN before URI conversion. [Merge handling](../VPNRouter.Core/Services/ClashYamlParser.cs#L135) [Reality URI parser](../VPNRouter.Core/Services/VlessUriParser.cs#L94)
- In the Desktop fixture, record start entry before `Generate` so a thrown exception cannot satisfy the zero-call assertion. Exercise Android's production cold-connect preparation and verify refresh and persistence precede selection, pool construction and dispatch. [Desktop fixture](../VPNRouter.Tests/SimpleConnectStatusTests.cs#L512) [Android fixture](../VPNRouter.Tests/AndroidSubscriptionRefreshTests.cs#L270)

The review traced source and fixture control flow. Compilation, parser behavior with the pinned dependency, and Desktop and Android runtime ordering still require execution on the reviewed revision.

## Verification

1. **Build - BLOCKED (static handoff).** The Release solution build and Android compile/APK checks remain pending.
2. **Tests - BLOCKED (static handoff).** Execution of the VLESS parser and fetcher regressions, subscription journal, desktop Connect, Android refresh and headless checks remains pending, along with the full applicable suites. [Android source link](../VPNRouter.Tests/VPNRouter.Tests.csproj#L88)
3. **Documentation - PASS (static).** The Outcome and P1 ledger record the worker implementation, verification limits and remaining gates.
4. **Independent review - PARTIAL.** Two reviews traced the cache and regression paths. The additional parser review ended before runtime validation of YamlDotNet.
5. **UI and remote - N/A.** Verification targets import and admission with synthetic inputs. There is no UI change or candidate ship in scope.
6. **Characterization and integration - BLOCKED (static handoff).** Fixtures cover supported modes, removal of rejected cached routes and Connect admission on desktop, Android and headless. Their execution remains pending.

## Outcome

- [Linux CI on e02b6e2d](https://github.com/PavelLizunov/VPNRouter/actions/runs/48967094379/job/150609251208) had six failures. Keep the legacy row identity when removing a stale Android display name, start the supported restore fixture with a fresh command, and verify generated TLS and Reality settings. The fixes cover both refresh orders and all four supported URI cases. An added all-rejected legacy case requires an absent display name and a retained row identity. Hosted rerun pending.

- Headless fetches a shared URL once per refresh. Desktop captures the pre-request cache generations and removes stale editor copies while retaining independent routes.
- Android checks the source routes of the generated pool at dispatch. An authoritative rejection invalidates affected saved JSON, and service admission checks the restore revision. Cold Connect awaits persistence before resolving the selection. [JVM regression cases](../VPNRouter.Tests/Android/AndroidTunnelLifecycleTest.java)

- **Clash TLS review follow-up implemented.** The parser drops the rejected row with only the `VLESS TLS options` label. The refresh fixture replaces a legacy TLS row with its supported neighbor and checks all-rejected and transient responses. The compatibility fixtures check Clash TLS and Reality fingerprints and the existing sing-box JSON insecure behavior.
- Follow-up source inspection and `git diff --check` passed. Static fixture inspection parsed 40 YAML theory inputs, 3 focused YAML inputs and the JSON insecure fixture. HEAD and the original index tree were preserved. Compilation and test execution remain pending.
- **Implemented in the worktree.** PR #810 tracks this branch. The worker confirmed `dsh/vless-security-reject-20261212` at `b7675fed5a2ce2fedbf8c817f52ae05092612ade` before edits.
- URI, sing-box JSON and Clash YAML validate security declarations before normalization and use fixed rejection labels. The YAML reader retains scalar types and duplicate-key evidence for VLESS validation. The Clash VLESS validator accepts boolean false for `skip-cert-verify` and rejects true, malformed flags and unsupported explicit TLS requirements before projection. The fixtures cover supported encryption defaults, TLS, Reality and sibling protocols.
- The existing cache generation journal carries authoritative rejection into launch admission. Refresh keeps supported siblings and preserves unavailable legacy and exact pins. Android persists the partial rejection before service selection. Desktop automatic selection can use the refreshed siblings. Headless removes flattened copies and preserves authoritative results when a later feed in the refresh batch fails.
- Static source review, parsing of 21 JSON and 24 YAML fixture fragments, escaped URI key inspection, and `git diff --check` passed. Build and runtime tests remain pending for the implementation revision. Regression fixtures cover the following paths.
  - [Parser and fetcher fixtures](../VPNRouter.Tests/VlessSecurityOptionsTests.cs)
  - [Journal admission](../VPNRouter.Tests/SubscriptionRejectionJournalTests.cs)
  - [Desktop Connect](../VPNRouter.Tests/SimpleConnectStatusTests.cs)
  - [Android persisted selection](../VPNRouter.Tests/AndroidSubscriptionRefreshTests.cs)
  - [Headless refresh and Connect](../VPNRouter.Headless.Tests/SubscriptionRefreshChecks.cs)
- Verify the YamlDotNet adapter with its pinned dependency, run the focused and full test suites, and confirm the reviewed fixes before closing the original import and cache P1. [Defect ledger](OPEN-DEFECTS.md#open)

## Integration with audited main

Combine #810 with 23cb669c. Preserve subscription rejection checks, the
restore-source digest and first-TUN network verification. Check both sides
of the JVM ordering fixtures, then verify the integrated head in hosted CI.

Eight hosted checks passed on the pre-integration revision `9e0a03cb`,
including [Windows tests](https://github.com/PavelLizunov/VPNRouter/actions/runs/48967900122/job/150611789000).
Android now captures the restore digest and the emitted routes from the
same resolved pool. First-TUN verification and desktop cancellation survive
the merge. Static inspection matched all 100 JVM ordering assertions against
their source files. Hosted compilation and tests on the new merge are pending.

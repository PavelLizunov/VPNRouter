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

## Verification

1. **Build - BLOCKED (implementation pending).** Run the Release solution build on a preflighted worker or exact-SHA CI. Run Android compile/APK checks as applicable to the final diff.
2. **Tests - BLOCKED (implementation pending).** Run focused parser, fetcher and consumer regressions, including CI tests that source-link `AndroidSubscriptionRefresh.cs`, then the full applicable suites. [Android source link](../VPNRouter.Tests/VPNRouter.Tests.csproj#L88)
3. **Documentation - PASS (initial brief).** Record the source finding, scope and provisional outcome in the plan and ledger. Update the Outcome with implementation evidence at handoff.
4. **Independent review - BLOCKED (implementation pending).** Review validation order, compatibility and refresh/admission at the exact revision. Verify each finding against source.
5. **UI and remote - N/A.** Verification targets import and admission with synthetic inputs. There is no UI change or candidate ship in scope.
6. **Characterization and integration - BLOCKED (implementation pending).** Compare supported modes, defaults and sibling routes before and after the change. Confirm rejected rows stay out of the generated outbound through the real Connect path.

## Outcome

- Status: PARTIAL. Initial brief and one open P1 recorded. Implementation and runtime verification are pending.
- Checks: Worktree branch and base confirmed. Scoped `git diff --check` passed. No builds or tests ran.
- Review and Git: Independent implementation review, implementation revision, PR and CI evidence are pending.
- Follow-up: Close the [P1 ledger entry](OPEN-DEFECTS.md#open) after verified remediation.

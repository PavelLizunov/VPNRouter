# Android flat server picker

- Branch: `dsh/android-flat-server-picker-20261208`
- Base: `f66fac21343605baae1f955b13e6f5382ba057cf`
- Risk: medium. Large subscription lists need bounded UI realization.
- Rollback: revert the picker change. Saved settings need no migration.

## Why

Android exposes use-case groups such as Games/voice in both server pickers.
Keep Auto-pick as the default action and make manual selection a flat list.

## Scope and implementation

- Flatten the Home picker and the aggregated list in Subscribe. Preserve
  existing search, the selected row, server/source identity and row actions.
- Bound each list viewport and realize rows on demand. Keep the Auto-pick
  button accessible independently of scrolling in its server list.
- Preserve existing exact-row storage, application routing choices and
  protocol-dependent HTTPS and UDP verification through the candidate.
- The Desktop pickers, per-app routing categories and published builds are
  outside this Android picker change.

## Verification

1. Build: hosted Release build and Android Release APK on the exact head.
2. Tests: full hosted suites plus flat ordering, duplicate names, search,
   large lists, and the existing verified Auto-pick and exact-pin coverage.
3. Docs: record checked behavior and limitations in this outcome.
4. Review: independently check large-list realization, row selection,
   cached settings and cancellation.
5. Android UI: exercise Home, search, Subscribe and Auto-pick on an
   available permitted Android device. Record ABI and APK provenance.
6. Characterization: compare the enabled-feed exits and selection paths
   before and after flattening. Storage keys and verifier contract stay intact.

## Outcome

Brief recorded. Implementation and verification are pending.

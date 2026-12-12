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

The Home and Subscribe pickers use a bounded virtualized list. Exact selected
rows stay first, and the manual highlight follows the saved selection mode.
Home search, subscription row actions, and Auto-pick use their existing paths.
Regression fixtures cover exact selection among duplicate names and scrolling
through a 250-row list to invoke the last server.

The initial brief passed all seven hosted checks on `c1efe332`. The staged
implementation passed `git diff --check`, test project XML parsing, and
source checks for removal of category grouping and preservation of the
Auto-pick, verifier, storage and connection paths. All eight hosted checks
passed on `8121ecec`, including the ARM64 APK build and regression suite.
[PR checks](https://github.com/PavelLizunov/VPNRouter/pull/791/checks).

The independent baseline review confirmed that shared protocol groups also
encode Desktop preferences and Android datagram checks. The patch keeps
those consumers, preserves each row's feed and exact identity, and bounds
both list viewports. It uses the original search matcher and explicit row
buttons. The final delegated review ended with a provider EOF after an
extended run. The repeated review was stopped after more than an hour
without a verdict. There is no independent verdict on the final diff.

The lead found that Home's outer touch handler could capture gestures from
the newly nested list. Pointer presses inside the picker now go to its
scroll viewer, and the outer handler moves or releases only its tracked
pointer. Reviewed against the pinned Avalonia 12.0.3 gesture routing.
On a clean Android 16 x86_64 emulator, both flat lists scrolled under touch
with a 41-row subscription. Home search selected row 40. Subscribe selected
row 11, which remained pinned after relaunch. Connect and the standalone
Auto-pick button each verified the first candidate. The relay observed both
HTTPS checks and UDP STUN. The VPN connected and stopped.

The clean lab APK was built from `8121ecec` and signed with a disposable
QA key after the prior lab key was unavailable on WINBRAT. The public
release signer and Android upgrade path were outside this clean-install test.
The existing r5 Lab app was preserved. WINBRAT returned to stopped with its
lease released, and the disposable emulator and fixture were removed.
[Exact x86_64 build](https://github.com/PavelLizunov/VPNRouter/actions/runs/48095238928)
and [QA signature](https://github.com/PavelLizunov/VPNRouter/actions/runs/48099274643).

After integration with main at `23cb669c`, both screens still use the flat
picker. No references to the old group rebuild remain. Hosted checks will
cover the combined sources. The device evidence above predates integration.

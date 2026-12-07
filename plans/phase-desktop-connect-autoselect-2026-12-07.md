# Desktop Home Connect uses the verified Auto-select path

- Owner: Desktop Home Connect task (T3 thread for `dsh/desktop-connect-autoselect-20261207`)
- Branch: `dsh/desktop-connect-autoselect-20261207`
- Base: `3b2938e7c7ec7d75930b24ba443f7af58f4909af`
- Roadmap: N/A
- Risk: MEDIUM. The Simple Home Connect path owns candidate eligibility, probe
  outcome admission, saved selection, revocation checks and tunnel start. A wrong
  admission can save a rejected or stale row or start a tunnel the user did not
  choose.
- Blast radius: `VPNRouter.App/ViewModels/MainWindowViewModel.SimpleMode.cs`,
  `VPNRouter.App/ViewModels/SimpleConnectPolicy.cs`, the Simple Home picker view
  (`VPNRouter.App/Views/Pages/SimplePage.axaml`,
  `VPNRouter.App/Views/Pages/SubscriptionServerPicker.axaml{,.cs}`) and their
  focused fixtures in `VPNRouter.Tests/SimpleConnect*.cs`. No network engine,
  installer, Windows tooling, Android, Headless, CLI or Service change.
- Rollback: Revert this task branch. Saved settings keys
  (`App.SubscriptionPreference`, `App.ActiveSubscription*`) keep their current
  shape, so a reverted build reads existing profiles unchanged.

## Why

Owner report on Windows `v2.51.4-r5`: the first press of Home Connect produces an
error, and connecting then needs an additional Auto-select press. The released
r5 tree moved verified Auto-select into a separate call to action (`#783`), while
the actual Home Connect action still resolves its outbound through the older
liveness/registered-server chooser: `PickSimpleServerAsync` over enabled-feed
servers, filtered only by the DNSTT and TURN-hop rules, with no `CanAutoSelect`
eligibility and no probe-time cache-generation or revocation admission. The two
paths therefore disagree about which row Home Connect may use, and the Auto
action is not part of Connect at all.

The separately recorded r5 WINBRAT evidence is a distinct observation: the first
attempt reached a Phase B warm-up timeout and did not connect, while the Auto
action had already saved an eligible row and UI Automation highlighted a manual
row without committing it. This brief does not assert the precise cause of that
timeout, does not treat the timeout as the reported first-click error, and does
not guess the exact user-facing error text. The defect recorded here is the
split between the Home Connect chooser and verified Auto-select, which is visible
in source and in the r5 evidence that Auto and Connect are independent.

Live owner-VM reproduction on exact r5 (`3b2938e7`): one Connect after stopping
the existing tunnel reached Connected in 4.3 seconds. The separate Auto-select
action then attempted to apply a different server. The apply was rejected after
stopping the previous tunnel, and Connect on the newly saved row timed out in
Phase B. Restoring the original server brought Connected back in 4.6 seconds.
The VM remained connected and the temporary automation tasks and files were
removed. This is separate from the WINBRAT timeout.

Expected result: one Home Connect press uses the existing verified Auto-select
admission when the user has expressed no explicit choice, and starts the tunnel
on that same press. Users who pin a server, choose a category, or depend on a
required detour keep the current manual behaviour.

## What

In scope:

1. `MainWindowViewModel.SimpleMode.PrepareSubscriptionConnectionAsync` /
   `PickSimpleServerAsync`: when no explicit pin and no category preference
   apply (`SubscriptionServerPreference.For(submitted.App) == null` and no exact
   manual pin from Advanced), Home Connect attempts eligible verified candidates
   first, using the same eligibility (`SubscriptionServerPreference.CanAutoSelect`),
   cache-generation and revocation admission that
   `ConfirmVerifiedServerAsync` already uses, and starts the tunnel from that
   winner inside the same click. The probe does not retarget a user who edited
   the input, changed routing, connected or disconnected meanwhile.
2. Explicit pins, category preferences, ambiguous same-name manual rows, DNSTT
   and required-detour chains keep their current resolution and their current
   "cannot judge an exit through its required hop" behaviour. Category
   preferences keep `PickCategoryServerAsync`.
3. Keep an existing compatible startup fallback: when the verified probe is
   inconclusive (no eligible candidate, unjudgeable protocol, probe failure), the
   existing `PickSimpleServerAsync` path stays reachable with its current
   `preferred`-then-scored ordering, so a first click still yields a start rather
   than an error. Stale and revoked cache state keeps its current authority: an
   evicted or rejected cache must not be revived by the Auto path, and
   `SmpSelectionUnavailable` / "all servers unreachable" reporting is unchanged.
4. Picker surface: omit the standalone Auto-select button on Simple Home.
   Explicit server and category choices remain available in its manual picker.
5. Focused fixtures in `VPNRouter.Tests/SimpleConnect*`: collapsed Home Connect
   with no pin reaches and saves the verified eligible winner and starts once;
   an ineligible-only feed falls back as before; an explicit pin, a category and
   a required detour are untouched; a revoked/rejected cache is never saved by
   the Auto path; the manual/expanded behaviour and keyboard paths stay intact.

Out of scope: shared Advanced picker behaviour beyond keeping it unchanged,
Android, Headless, CLI, the network engine, the Phase B warm-up coordinator,
release/tag work, and any change to the timeout observed on WINBRAT.

Material unknowns to resolve from source before editing:

- Which of the two "no explicit choice" states Home Connect sees on a fresh
  profile, that is, whether `App.SubscriptionPreference` is null while
  `ActiveSubscription*` still points at an Auto-saved row.
- Whether the existing manual pin carried from Advanced is distinguishable from
  an Auto-saved row without adding a new settings key. Prefer deriving it from
  existing fields; adding a persisted flag is a compatibility decision that needs
  the smallest reversible shape.
- Whether the current `bestEffortRefresh` order already guarantees the cache
  generation used by the probe matches the saved one.

## How

1. Record this brief, then read the zone owners
   (`VPNRouter.App/AGENTS.md`, `VPNRouter.App/ViewModels/AGENTS.md`,
   `VPNRouter.Tests/AGENTS.md`) and confirm the current symbols at this base.
2. Reuse the verified candidate probe and the existing eligibility, network
   generation, and cache journal checks. Home verifies the submitted snapshot
   after refresh. Advanced verifies the current picker rows. Keep the public
   ViewModel surface unchanged.
3. Route Home Connect through the shared verified attempt when no explicit
   choice applies, then start the tunnel from that admitted winner. Preserve the
   current fallback ordering for inconclusive probes and the current error
   strings for genuinely unavailable pools.
4. Move or remove the collapsed-Home Auto action and update its status handling
   so the manual path still shows its own state.
5. Add or update the focused fixtures, then run the gates below on an authorized
   preflighted worker. No build, package or test run on this workstation or
   `harness-test`.

## Verification

Record PASS, FAIL, BLOCKED or N/A with evidence and reasons. Do not pre-fill
passes. Heavy work runs only on a trusted worker alias or in GitHub CI at an
exact SHA, after the read-only load preflight in `docs/test-workers.md`.

1. Build: pending exact-head GitHub CI. Required:
   `dotnet build VPNRouter.sln -c Release`, zero errors.
2. Tests: pending exact-head GitHub CI. Focused
   `FullyQualifiedName~SimpleConnectStatusTests`,
   `FullyQualifiedName~SimpleConnectPolicyTests`,
   `FullyQualifiedName~SimpleConnectSubmissionTests`, plus the Desktop ViewModel
   slice (`MainWindowViewModelCharacterizationTests`,
   `MainWindowViewModelAppsModeTests`, `MainWindowViewModelTests`), then the full
   discovered suite before handoff. Behaviour change requires a regression that
   fails without the fix.
3. Docs: This brief and its Outcome, plus the ledger entry in
   `plans/OPEN-DEFECTS.md`. Zone documents change only if a rule changes.
4. Review: `bug-hunt` with correctness, test and security lenses is required for
   this probe/start path because it decides which saved row may start a tunnel.
   It needs a permitted model route; an unavailable route is BLOCKED, not a
   self-review pass.
5. UI: Headless Windows Simple Home fixtures for the collapsed and expanded
   states. Live WINBRAT verification of the exact user scenario
   (single Home Connect press, then the manual pin and category paths) follows the
   authorized `tools/brat-verify.ps1` procedure after an authorized candidate
   ship. No release authorization is claimed by this brief, so the WINBRAT gate
   stays BLOCKED until such a ship is requested. Developer-machine screenshots or
   local installs are not a substitute.
6. Characterization: Preserve the existing public ViewModel surface and the
   existing saved settings contract; compare the picker AutomationProperties,
   command names and key paths before and after the UI change.

Explicitly not authorized here: release, tag, merge, deployment or stable-cut
authority. Green gates would not grant them.

## Outcome

- Status: Implemented in source. Hosted validation is pending.
- Changed files and delta: Home Connect verifies eligible subscription exits
  before starting the tunnel. General intent checks the current exit first for
  up to three seconds. The other candidates get a six-second budget and use
  the existing intent ranking. An inconclusive check falls back to the existing
  connection policy. The verified exit applies to this connection, and the saved
  preference and runtime auto-select setting retain their meanings. Home shows
  verification progress at the top and keeps server selection in its manual
  list. Advanced keeps its separate verification action.
- Checks: The brief head `32b1b25f` passed seven hosted checks. Diff whitespace
  check passed for the implementation. The new UI-driven fixture covers an
  admitted alternative, an inconclusive probe, a network generation change,
  cache revocation, and an explicit row. Windows testing and visual output are
  pending on the implementation head.
- Review: Source reviewed for lifecycle and saved selection. The owner asked to
  proceed without the independent worker after two provider 503 failures.
- Git: [PR #787](https://github.com/PavelLizunov/VPNRouter/pull/787) to `main`.
- Follow-ups: the r5 WINBRAT Phase B warm-up timeout happened on its selected
  row. The owner VM also timed out on Connect after Auto-select changed its row.
  The observations do not identify the underlying TUN warm-up failure.
- Cleanup: none.

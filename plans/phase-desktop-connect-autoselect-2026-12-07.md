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

1. Build: PASS. GitHub CI built `VPNRouter.sln` in Release for the PR.
2. Tests: PASS. The configured Linux suite passed 5,330 tests. The Windows
   characterization suite passed 5,585 tests. The Linux TRX confirms all five
   new one-click cases, the four narrow-picker cases, both interrupted Advanced
   scans, submission revocation, and the required-detour fixture.
3. Docs: PASS. The brief and the linked entry in `plans/OPEN-DEFECTS.md` record
   the Windows reproduction and evidence.
4. Review: The lead reviewed selection, cancellation, persisted settings and
   revocation in source. The owner directed work to continue after the independent
   provider failed twice with HTTP 503.
5. UI: Headless Windows PASS. Reviewed Home at 360 px before Connect and during
   server verification, plus Advanced at 360 px with a verified result. The
   Home CTA, server disclosure and bottom settings fit the viewport. Live WINBRAT
   verification of the changed binary follows an authorized candidate release.
6. Characterization: PASS. CI retained the existing public ViewModel surface.
   The regression checks explicit preference and saved runtime auto-select state.

Explicitly not authorized here: release, tag, merge, deployment or stable-cut
authority. Green gates would not grant them.

## Outcome

- Status: Implemented. All seven PR checks passed on the implementation head.
- Changed files and delta: Home Connect verifies eligible subscription exits
  before starting the tunnel. General intent checks the current exit first for
  up to three seconds. The other candidates get a six-second budget and use
  the existing intent ranking. An inconclusive check falls back to the existing
  connection policy. The verified exit applies to this connection, and the saved
  preference and runtime auto-select setting retain their meanings. Home shows
  verification progress at the top and keeps server selection in its manual
  list. Advanced keeps its separate verification action.
- Checks: [Implementation workflow](https://github.com/PavelLizunov/VPNRouter/actions/runs/47850548709)
  ran against GitHub merge commit `4cd05460ff6292374c8eed96666e0e11545b1e39`
  with implementation parent `1743597b5e61b8ae6e51ccfcbc39fcf6f71b9df2`
  and base parent `c4a5bf6ac67221a26604058a42cdb7f7f4a26392`.
  `git diff --check` passed. The Windows screenshots came from the
  `simple-desktop-windows` artifact for this run.
- Review: Source reviewed for lifecycle and saved selection. The owner asked to
  proceed without the independent worker after two provider 503 failures.
- Git: [PR #787](https://github.com/PavelLizunov/VPNRouter/pull/787) to `main`.
- Follow-ups: the r5 WINBRAT Phase B warm-up timeout happened on its selected
  row. The owner VM also timed out on Connect after Auto-select changed its row.
  The observations do not identify the underlying TUN warm-up failure.
- Cleanup: none.

## Desktop Auto-select mode follow-up

The owner compared Windows `2.51.4-r6` with Android. The Windows one-off
check selected a server, the Auto-select indicator cleared on Connect,
and Windows displayed the 20-second TUN timeout. Android retained its
Auto-select state. The screenshot and source confirm the mode mismatch.
The evidence does not attribute the TUN timeout to a particular component.

For Desktop, keep the Auto-select row accessible and persist the automatic
choice separately from a manual pin. A verified result can be reused while
its source and network evidence is current. If its evidence is stale, the
same Connect click checks eligible subscription candidates and starts the
verified winner. In automatic mode a failure leaves the mode selected and
invalidates the failed attempt's measurement for the next Connect.
Existing manual selections retain their exact identity and former
user profiles without automatic intent retain their manual choice.

This follow-up replaces the earlier plan to omit the Home Auto-select row.
Reuse the existing verified Connect path, receipt and cache ownership
checks. Keep category and unsupported chain compatibility handling scoped
to their existing paths. Roll back by reverting the Desktop follow-up.

Verify persisted automatic selection through restart and network changes,
manual override, mode rendering while connecting and after a failed start,
and a successful verified Connect with a current or refreshed result.
Use the full hosted checks on the exact head. Live Windows verification
belongs to WINBRAT when authorized as part of an installed candidate.

### Follow-up outcome

- Home exposes Auto-select with the manual list closed. The selected indicator
  follows the saved mode through Connect, failure and relaunch. The result
  badge uses a five-minute monotonic lifetime and checks the current network
  and subscription cache generation.
- Connect in explicit automatic mode reuses current verification or verifies a
  candidate in the same click. A failed start clears the measurement. If no
  candidate passes verification, Connect displays the Auto-select error and
  leaves the tunnel stopped. A successful retry saves the new exact row.
- The optional `automatic` setting defaults to false for old profiles.
  Choosing a manual row replaces the automatic preference. Reverting the
  follow-up restores the previous selection behavior.
- Static diff checks and lead review covered exact selection, cache revocation,
  cancellation and failed-start recovery. The owner directed work to proceed
  after the independent provider failed twice. Hosted Release build, regression
  tests and Windows headless screenshots await the implementation push. The
  observed live TUN warm-up timeout still requires runtime verification.

### Windows preview retry

The owner ran `eaf69e65` on their Windows VM. Auto-select remained selected.
The Russian status line clipped. At 10:45 VM time, sing-box started, the TUN
received traffic, and the same VLESS endpoint seen in r6 timed out. The TUN
warm-up could not complete its DNS and HTTPS check. The pre-connect verifier
can pass before the live tunnel fails, so a successful pre-check must allow
recovery in the same Connect action.

After a verified automatic outbound fails Phase B and its tunnel is confirmed
stopped, check and try one different verified outbound. Preserve the submitted
selection and routing guards, respect manual and category choices, and bound
the retry to one alternative. Let the Home status text size to its font and
available width. The tests must prove reuse of a valid pre-check, exclusion of
the failed outbound, connection to an alternative, and the no-alternative
path. Review Russian and English text bounds with the server list closed.
Rollback is a revert of this follow-up.

The Linux regression for `04c95da5` completed its second start, then applied
the first attempt's queued Stopped notification after the replacement reached
Connected. Ignore a Stopped notification when a newer Desktop start has
begun. The existing regression checks that Connected survives the dispatcher
drain and that the replacement is persisted. Recheck on the updated head.

### Review remediation

Independent review of `8f63f435` found five defects to resolve on PR #787 before merge:

1. **Core automatic preference pool contract (`SubscriptionServerPreference`,
   `AutoFailoverEngine`, `VlessServersResolver`, `SubscriptionChainSelection`)**:
   `Automatic = true` with `CategoryName = null` must behave as an enabled-feed
   auto-selectable pool (preferring the saved `(FeedId, RowKey)` or active row when
   present, otherwise falling back to the first `CanAutoSelect` candidate), never
   as an immutable single-row manual pin. Keep persisted YAML shape unchanged and
   avoid adding computed properties to the YAML-serialized record.
   - `AutoFailoverEngine`: permit failover when `IsAutomatic()`, update
     `SubscriptionPreference` alongside `ActiveSubscription*` in `Selection.Apply`,
     compare on-disk preference against the pre-failover preference in
     `PersistSelection`, and report `FailoverNoOtherInSubscription` instead of
     `SmpNoOtherInCategory` when an automatic pool is exhausted.
   - `SubscriptionChainSelection`: exempt `IsAutomatic()` from native-transport
     pin capture and rebind so feed refresh is not blocked when an auto-picked
     native transport is removed.
   - `VlessServersResolver.FindRetiredSubscriptionSelection`: treat only manual
     pins (`IsManualPin()`) as pinned retired selections.
   - Desktop Connect reuse guard: confirm the cached `AutoPickResult` row still
     matches `(FeedId, RowKey)` before treating `Preferred()` as a verified cache hit.
2. **Candidate verification timeout budget (`MainWindowViewModel.SimpleMode.cs`)**:
   bound each candidate probe (`perCandidateLimit`, 5s for Home Connect and 6s for
   explicit Auto-select) below the batch deadline (20s), raise the single-preferred
   pre-check budget from 3s to 5s, and stop early on the first verified candidate
   for `General` intent so unreachable leading servers cannot starve remaining
   candidates and a working server connects without waiting out the full deadline.
3. **Stale `OnEngineStatus` callbacks (`MainWindowViewModel.Connection.cs`)**:
   check `startSequence != Interlocked.Read(ref _connectionStartSequence)` at the
   top of the UI-thread callback so queued `"Stopping..."` or other status strings
   from an aborted attempt cannot overwrite `StatusText` after a replacement starts.
4. **Advanced/Home status and measurement preservation**:
   - Update both `SmpErrorText` and `StatusText` on `PrepareSubscriptionConnectionAsync`
     failures so Advanced mode does not stick on "Finding a working server...".
   - Clear sticky `_autoPickFailed` in `SubscriptionServerPicker.RefreshAutoPicker`
     when connection state changes, Connect starts, or a verified result arrives,
     without clearing an immediate failure produced while already connected.
   - Return the verified measurement `(Server, LatencyMs, Network, Cache)` from
     `PickVerifiedHomeServerAsync` and populate `_autoPickResult` in automatic mode
     so successful verified Connects show the winner/latency badge and can reuse the
     measurement within 5 minutes (while failed starts still clear it).
   - Defer `SmpErrorText` and rollback-failure recording during `AbortStartAsync`
     on the first Phase B timeout when a same-click alternate retry is eligible,
     flushing them if teardown is unconfirmed, the retry cannot run, or the retry
     fails before starting.
5. **Regression coverage**:
   - `SubscriptionServerPreferenceTests`: verify automatic preference survives
     Service resolution, rotates cleanly when its saved row disappears, fails over
     to another eligible server and persists the new row in `AutoFailoverEngine`,
     and does not block subscription refresh when an auto-picked native transport
     is removed.
   - `SimpleConnectStatusTests`: verify `StatusText` survives stale `"Stopping..."`
     after Phase B retry, verified retry populates and reuses `_autoPickResult`,
     two dead/slow leading candidates do not prevent probing server #3, Advanced
     Connect failure updates `StatusText`, Home `_autoPickFailed` clears after
     Connect, Home `AutoPickServer` click/collapse interruption works, and Home does
     not show Selection unavailable when an auto-picked row rotates out.

Rollback: revert the remediation commit on `dsh/desktop-connect-autoselect-20261207`.
Verification: PASS on exact head `174ab1ac313e1e147ae6ffe765022fa4c21336d5`. All 8
hosted GitHub CI checks passed ([Verification run](https://github.com/PavelLizunov/VPNRouter/actions/runs/48150762761)):
- Linux `test`: 5,387 passed, 0 failed (109 Windows-only skipped), including the
  two new `SubscriptionServerPreferenceTests` and three new `SimpleConnectStatusTests`.
- Windows `characterization-windows`: 5,640 passed, 0 failed (51 skipped), with
  50 headless Windows screenshots uploaded.
- `compile`, `grep`, `headless-publish`, `headless-contract`, `packaging-arch`,
  and `go-test-windows`: all passed.
- Local workstation builds/tests: not run (prohibited by `docs/agent-contract.md`).
- Live WINBRAT installed verification of the updated head remains separate until
  an authorized candidate release.

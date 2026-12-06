# Follow-up fixes from the Windows Zapret audit

- Scope: the confirmed Windows Zapret findings linked from the defect ledger.
- Baseline: `c40993c8ca46781b69ab668fcd15d1e0fa9f8e81` with all eight checks green.
- Delivery: scoped increments in PR #777, with checks on each increment.
- Rollback: revert the affected increment. Keep saved user and SCM state compatible.

## Why

The Flowseal pin restores package selection. The wider audit found separate
faults in hosts-file editing, process ownership, driver migration, SCM restart,
strategy scores, cancellation, and package-setting presentation.

## Implementation order

1. Preserve hosts data. Remove or reconcile only complete managed blocks.
   Reject ambiguous or unfinished blocks without writing the file or flushing
   DNS. Cover both managed block types, nested markers, reconciliation during
   startup, and the intact unrelated suffix.
2. Correct shutdown and SCM ownership. Stop or retain the exact owned helper
   through installer shutdown. Keep competing installation and service processes
   intact. Retain migration state until the protected driver exists. Serialize
   owner checks with helper creation, and persist a failed requested SCM restart
   with enough identity to distinguish it from an intentionally stopped service.
3. Separate process state, measured successes and failed attempts. A manual
   start alone must neither verify a strategy nor erase existing measurements.
   Reflect failed sweeps and late owned exits. A canceled sweep with unconfirmed
   helper exit remains pending until exit is confirmed. Validate that the running
   summary describes the results that the probe actually establishes.
4. Make update controls accurately describe and control update behavior. Return
   a typed error for malformed metadata and retain the installed package. Keep
   pinned ZIP, digest, path validation, and existing atomic publication guards.
   OneTap honors the update checkbox for a usable older package. First install
   and repair still acquire the pinned package when needed.

## Verification

1. Build: Windows Release solution build on a preflighted worker or hosted CI.
2. Tests: focused regression evidence for each item, plus full hosted suites.
3. Evidence: ledger dispositions, exact revisions and observed outcomes below.
4. Review: independent Astra review of the changes before release.
5. Runtime: fixed WINBRAT start, stop, repair and settings-retention scenarios.
6. Characterization: no mechanical extraction. Compare preserved lifecycle,
   filesystem, and settings behavior through their normal entry points.

## Outcome

Audit and source confirmation are recorded in the defect ledger. Implementation
starts from the verified compatibility increment. Hosted Ubuntu CI on that
increment reported 5,281 passes and 108 skips, including 223 Zapret passes.
Windows reported 5,524 passes and 47 skips, including all 297 Zapret tests
and the migrated `TcpOnly` setting. The live WINBRAT session is independent.

### Live compatibility result

WINBRAT built and deployed exact `afd9bd99`, whose product code matches
`c40993c8`. The official `1.10.4` download and native extraction passed.
An update after relaunch retained Loaded IPSet and the synthetic user list
byte-for-byte. The Download label did not switch to Update until relaunch.

OneTap reused the installed package without a remote version lookup. It
started two winws processes, scored one trial at 0/8, and ended with
`helper_active`. The running state did not appear. No owned process remained
at the end, so the explicit Stop and fresh-probe control were unverified.
The original app, runtime, profile, and hosts checksum were restored. The
worker was clean, the lease was released, and VM 100 was stopped.

### Audit implementation and release gates

- Hosts removal preserves unrelated lines, including trailing whitespace.
  Package upgrades retain the active IPSet byte-for-byte, including when the
  incoming archive also ships a populated active list.
- SCM Apply saves restart intent against the verified image and startup mode.
  An explicit retry can restore a failed start after revalidating ownership.
  Manager launches and SCM restoration check for competing helpers under the
  installation lock. The SCM paths retain the intent until the service reaches
  Running. Windows setup paths abort before replacing files if the Desktop
  still owns Zapret or SCM cannot confirm the main service stopped.
- OneTap validates the existing package before choosing to reuse it, including
  repair at version 1.10.4 when a required runtime file is missing. Tests cover
  the installer order, service stop pending and the accepted-then-failed start.
- Source checks and exact-head CI for this increment are separate from the
  earlier compatibility results. Repeat the native start and Stop scenario on
  WINBRAT and record the resulting process counts and sanitized state.
- Four jobs on `6d6ab3aa` stopped before tests with compiler error CS0136.
  The driver and service startup-mode locals in `Migrate` shared the name
  `start`. The follow-up uses `driverStart` for the driver registration.
- Astra's follow-up found two remaining regressions. A service already in
  `StopPending` can be restarted by the publisher after it finishes
  stopping. A previously published package without `winws.exe` can
  regain the stock update flag during repair. The publisher only requests a
  restart when it initiated the stop. Repair uses the published version marker
  to recognize the prior package and preserve settings without its executable.
- The Linux test artifact for `a40cc0a8` reported 5,329 passed, 108 skipped and
  one failed. The failing assertion still expected the stock IPSet list to
  replace a protected custom active list. The follow-up asserts that the
  protected list is retained in each of the four setup and upgrade cases.
- On `f28cf969`, Linux reported 5,330 passed and 108 skipped. All four
  protected IPSet cases passed. Windows Update passed, while characterization
  reported 5,582 passed, 47 skipped and three failed installer fixtures.
  The test-only follow-up narrows the repair fixture's lock slice, supplies
  the installer log stub, and selects the SCM shutdown AST by its body.
  All three fixtures and the publisher fixture passed under PowerShell 7.5.4
  on Linux. The exact-head hosted Windows result is pending.
- The owner authorized merging PR #777 after green CI and successful live
  Windows start and Stop. Publication of `v2.51.4-r3` also requires an in-place
  update from `v2.51.3` on native Android ARM64 with settings retained. The
  existing T3 x86_64 lab does not provide that result.

### Final Zapret audit evidence

[Windows characterization at `57d6cd36`](https://github.com/PavelLizunov/VPNRouter/actions/runs/47635812693/job/146038601840)
exercised the merged PR #777 fixes.

| Finding | Evidence |
| --- | --- |
| Concurrent helper starts and lost SCM restart intent | `ConcurrentManagersCheckOwnershipBeforeLaunchingAnotherHelper` exercises the shared launch gate. `ServiceMenu_RetriesFailedStartForNewOrPreviouslyRunningService` covers synchronous rejection and failure after SCM accepts Start. `AcceptedStartThatDoesNotReachRunningRetainsTheMigrationChoice` covers the migration path. |
| Stale running UI, unmeasured manual starts, stale scores, and early autostart exit | `RuntimeSync_ClearsOnlyAConfirmedOwnedExitAndKeepsTheServiceRuntimeRunning` covers the running UI. `ManualStart_SavesTheSelectionWithoutChangingProbeEvidence` covers the manual start. `RecordWarmCheck_PreservesSweepEvidenceAndFailedCheckDoesNotRefreshScore` and `CompletedSweepWithoutWinner_ReplacesTheVerifiedBadgeWithTheLatestResults` cover failed checks. `Autostart_RetriesImmediateExitWithoutRecordingSuccess` covers SCM autostart. |
| Cancellation while a trial helper remains owned | `CancelCommand_WithUnconfirmedTrialExit_KeepsStopPendingUntilExitIsConfirmed` checks the UI. `CanceledWithUnconfirmedTrialStop_RetainsOwnedChild` covers both a live exit query and an unavailable exit query. |
| Damaged package and unsuccessful SCM start | `OneClickRepairsDamagedCurrentPackageWithAutomaticUpdatesOff` covers a missing DLL and a missing executable. The SCM fixtures above keep restart intent until Running is confirmed. |
| Automatic update description and malformed metadata | The tooltip describes OneTap's upgrade of an older usable package. `OneClickProbesInstalledPackageAndOnlyUpdatesOlderVersionsWhenEnabled` verifies the setting. Seven malformed-metadata cases reject the response before downloading or replacing the installed package. |

The WINBRAT run at `f28cf969` cold-installed official Flowseal `1.10.4`.
The Download control changed to Update in the same session. A subsequent
update preserved the Loaded IPSet, synthetic user list and disabled update
flag. OneTap reused the installation, reached HTTPS 8/8 and displayed
the running control. Explicit Stop removed the owned helper. The Zapret
implementation used by these scenarios is identical at `57d6cd36`.
`OneClickFirstInstallHonorsGameFilterChoiceAndRefreshesPackageSettings`
also checks the Download-to-Update notification in the Windows suite.

The live run covered cold install, update retention, OneTap and Stop.
The Re-probe and Clear Cache controls were unavailable to UI Automation in
that session. The hosted fixtures establish the cancellation, cache and SCM
failure decisions. The later [WINBRAT P1 record](phase-r3-windows-zapret-p1-verification-2026-12-06.md)
establishes the live updater shutdown and driver registration results.

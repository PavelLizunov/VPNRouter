# AWG profile import and manual selection

- Branch: dsh/awg-profile-fidelity-20261229
- Base: 4f0c919d8b3fa78acbd8851a4072e14d009c674a (origin/main)
- Risk: medium. A copied name can select a different peer on refresh. Changing serialized defaults can invalidate existing selections.
- Scope: VPNRouter.Core subscription import, settings, endpoint generation, desktop selection and focused regression tests. Local branch only. No publication, VPN, live feed or changes to vpnctl or sing-box.
- Rollback: revert the ledger follow-up first, then the implementation commit. Old clients cannot reproduce explicit false from their previous lossy storage.

## Why

The offline 2.54.0 / 2.54.1-r3 comparison found that two distinct AWG entries on one socket became one, explicit false became an omitted option and an unpinned selection could switch to a same-name peer after deletion.

## What and how

1. Preserve endpoint identity during subscription deduplication. Collapse exact repeats. Retain different keys and AWG parameters without exposing secrets.
2. Carry optional booleans from supported import forms through settings and endpoint JSON. Keep old unset/true identities and default behavior. Historical false and missing were indistinguishable.
3. Keep a manually chosen AWG peer across reorder and save/load. Refuse ambiguous substitutes if it disappears. Keep other entries accessible for a new selection. Reuse the existing missing-selection UX. Preserve automatic, category and non-AWG behavior.
4. Add behavioral tests including the old YAML path and cross-protocol names. Reuse the archived synthetic corpus outside the repository for a before/after run through the bundled decoder.

## Verification

1. **Build.** The Release solution built at the base and at the isolated test snapshot `7311d60b` with SDK 10.0.404. Both had 377 warnings and zero errors. Warning messages and source files matched.
2. **Tests.** All 274 targeted tests passed. Of 31 new cases, 23 failed against the base with tests only and eight protected existing behavior. All 31 passed with the fix. The full Linux xUnit run passed 6,143 and skipped 158 of 6,301. On macOS 6,116 passed, 173 skipped and 12 failed. All 6,270 pre-existing outcomes matched the base, including failure messages and locations. See MAC-HEADLESS-FULL-GATE, MAC-LOCK-FULL-GATE and MAC-ENGINE-FULL-GATE in the [defect ledger](OPEN-DEFECTS.md). Linux used the Release test assemblies with the bundled .NET 10.0.16 runtime and a private loopback for test doubles.
3. **Documentation.** Updated desktop behavior in both READMEs and feature guides. Recorded all three local resolutions in the ledger.
4. **Independent review.** Selection, storage and coverage reviews identified accidental pinning of suggestions, an interrupted first start, stale errors, missing names, dropped aliases, shared health verdicts and weak assertions. The fixes have regression coverage, including a released YAML key, disk serialization, actual selection commands and a choice made during refresh. A follow-up reproduced a stale message after a language switch. The error now follows the language and clears on recovery in both tested paths.
5. **UI.** Two offscreen checks passed. Compared four narrow 529 x 800 renders of a missing row in both languages, selection after reopening and recovery. No shipped build, live tunnel or WINBRAT session.
6. **Integration.** The same 47 synthetic vpnctl responses and derivatives passed through each client, with 76 save/reopen steps per version. Used VPNRouter 2.54.0, the task base and the isolated branch snapshot. The Linux release sing-box 1.14.10-vpnctl.2 with AWG support read the unedited generated JSON via format and check. On the branch, 61 passed both, one deliberately inverted H1 range failed both and 14 had no eligible selection. Also checked 16 stable files, 16 selection transitions and 14 updates from stable. No mechanical split.

## Outcome

Across 17 code and test files (+571/-19), the change covers the subscription models, parser, deduplication, resolver, settings, endpoint generation, health cache, desktop selection and [AWG](../VPNRouter.Tests/AwgSubscriptionTests.cs) and [health](../VPNRouter.Tests/ServerHealthStoreTests.cs) tests. Exact repeats collapse. Distinct rows, including different labels, survive. Removing a manual choice leaves the new list available for reselection and never starts a substitute. Returning the same row restores it unless the user has chosen another. Automatic choices can still change.

The YAML source generator also included internal computed options. Both now stay out of storage. The serializer retains the historical bool fields and writes presence markers only for explicit negative values. A pre-upgrade file cannot distinguish missing from false or an old default highlight from a user-confirmed manual selection. Keep the original row key on load. A refreshed explicit false, renamed row or changed key can require a new choice. A legacy name shared by multiple rows also requires reselection.

Implementation commit `ceae0bc5` is local. A later change on main at `08a24565` inserted unrelated records at the same location in the ledger. Moving the three closed AWG entries to Resolved keeps both sets of records intact in an isolated merge check. The task still starts at `4f0c919d`. Old clients do not preserve new presence markers when rewriting settings. No remote CI, publication, deployment or connectivity claim.

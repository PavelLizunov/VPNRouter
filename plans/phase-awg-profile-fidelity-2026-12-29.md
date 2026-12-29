# AWG profile import and manual selection

- Branch: dsh/awg-profile-fidelity-20261229
- Base: 4f0c919d8b3fa78acbd8851a4072e14d009c674a (origin/main)
- Risk: medium. A copied name can select a different peer on refresh. Changing serialized defaults can invalidate existing selections.
- Scope: VPNRouter.Core subscription import, settings, endpoint generation, desktop selection and focused regression tests. The initial local-only scope was extended to merge these changes through PR #890. No application release, VPN, live feed or changes to vpnctl or sing-box.
- Rollback: revert the merged PR or undo the branch commits in reverse order. Old clients cannot reproduce explicit false from their previous lossy storage.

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

The initial change across 17 code and test files (+571/-19) covers the subscription models, parser, deduplication, resolver, settings, endpoint generation, health cache, desktop selection and [AWG](../VPNRouter.Tests/AwgSubscriptionTests.cs) and [health](../VPNRouter.Tests/ServerHealthStoreTests.cs) tests. Exact repeats collapse. Distinct rows, including different labels, survive. Removing a manual choice leaves the new list available for reselection and never starts a substitute. Returning the same row restores it unless the user has chosen another. Automatic choices can still change.

The YAML source generator also included internal computed options. Both now stay out of storage. The serializer retains the historical bool fields and writes presence markers only for explicit negative values. A pre-upgrade file cannot distinguish missing from false or an old default highlight from a user-confirmed manual selection. Keep the original row key on load. A refreshed explicit false, renamed row or changed key can require a new choice. A legacy name shared by multiple rows also requires reselection.

The initial implementation is `ceae0bc5`. A later change on main at `08a24565` inserted unrelated records at the same location in the ledger. Moving the three closed AWG entries to Resolved keeps both sets of records intact in an isolated merge check. The task still starts at `4f0c919d`. Old clients do not preserve new presence markers when rewriting settings. The original offline results predate the Windows follow-up. No deployment or connectivity claim.

## Windows compatibility

In PR #890, Windows job 162496699809 failed the released AWG2 settings test on `acfcc86b`. The summary job repeated that failure. The stored row identifier covers indented JSON, whose default line ending differs between Windows and Unix. The released Linux fixture and the same fields with CRLF have different identifiers.

Preserve the existing native identifier and accept the other line ending only when a complete AWG row in the intended subscription matches. Cover both stored forms with independent fixed identifiers. Verify legacy selection, explicit manual pins, disappearance, recovery and rejection of an altered row. Keep automatic selection and other protocols unchanged. Check the same PR on Windows and Linux before merging.

Review found a second lookup before migration. A retired dns-tunnel namesake must still block an ambiguous or retired selection, while the exact saved AWG entry in that subscription remains usable. Exercise both outcomes and leave standalone manual configurations untouched.

## Verification of the follow-up

On an isolated ARM Mac, Release builds with .NET 10.0.404 succeeded for control `449ec51e` and corrected snapshot `f976b111`. The only code difference between these snapshots is the lookup before migration. The control failed to restore the imported AWG row beside a retired namesake. The retired selection stayed blocked. The corrected snapshot passed 284 targeted cases, including both fixed identifiers, an altered peer setting, a different subscription, a restart and return of the original row. The full change now covers 18 code and test files.

The first attempt stopped at the worker's busy check. On the next attempt VSTest could not contact its local test host under network isolation and ran zero cases. The verified results came from the embedded xUnit runner on the same built assemblies, with outbound connections denied. The PR checks on Windows and Linux are separate gates for the final commit.

Second review identified a missing-source case. If the saved subscription no longer exists, an exact AWG copy in another subscription must never authorize a switch. Test with both line endings, with and without a retired namesake. Keep a missing manual choice unavailable and restore it only under the saved subscription ID.

Also check a partially retained cache. The saved source may still contain an unrelated row or a different protocol under the same name. Only the original feed and exact saved AWG row may restore the selection.

All four missing-feed cases failed on control `6372a0aa` and passed on `fd172d55`. With the source still present but the saved peer gone, four more cases failed on `dc29dc96`. The final isolated Release snapshot `4953525d` passed 292 targeted tests with outbound IP connections denied. This includes the eight cases with a second subscription, both saved identifier formats and restoration from the correct source. The integrated Windows and Linux results are tracked on PR #890.

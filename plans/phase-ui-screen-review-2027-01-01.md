# Screen review and interaction fixes - 2027-01-01

## Resume here - paused on 1 January 2027

This is a handoff. No merge or new release was requested for this pass.
Stable 2.54.2 predates these changes. The two open pull requests use
`dsh/ui-screen-review-20270101` in **separate repositories**.

| Repository | Pull request | Last product revision tested | Hosted checks at that revision |
| --- | --- | --- | --- |
| VPNRouter | [904](https://github.com/PavelLizunov/VPNRouter/pull/904) | `af82a4dec631a9519b0d6ace197257fec3c23617` | 19 passed |
| omarchy-vpnrouter | [17](https://github.com/PavelLizunov/omarchy-vpnrouter/pull/17) | `4a67abdcd84c0c956a9143cf6a8aba8c429ca15b` | 1 passed |

Use the current pull request heads. This handoff only changes documentation.
Check for subsequent work, review comments and CI before editing. Follow
each repository's instructions and use its own plan. No chat history,
local credentials, previous working copy or emulator state is required.

### Agreed behavior already implemented

- Desktop 006 uses two separate unframed rows. Diagnostics and Troubleshooting
  each open a list with Back. Do not combine them or restore inline panels.
- Wizard 038 and 040 show all three modes. Resetting MTU is a separate,
  optional action. Preserve the existing lists, profile and MTU by default.
- Desktop 018, 021, 030, 053, 057, 062 and 063 clarify priority, DNS, search
  failures, hosts state and Telegram actions without changing settings.
- Android 087, 093-094, 097, 103-105 and 107 clarify permission refusal,
  deletion, discard and when saved settings take effect. See limits below.
- Omarchy 067, 071, 072 and 077 explain service loss, rule and link errors,
  DNS settings and keep the last setting clear of the footer. No restart.
- Shared forms address hint and selection contrast, vertical alignment of
  single-line fields and buttons, and disclosure arrows. The measurements
  below describe samples, not every combination of platform and font.

### Evidence and next steps

The Linux non-render run at the app revision above reported 6,474 passed
and 135 not executed. Artifact checks covered 345 Linux and five Windows
frames. The Android emulator used the verified debug-signed test APK from
[run 53137072604](https://github.com/PavelLizunov/VPNRouter/actions/runs/53137072604).
Independent review is still unverified.

On an isolated Android 16 emulator with large text, refusing the system VPN
request left the reason visible after 34 seconds and in Advanced. Retrying
requested permission again. Refusing again and dismissing the notice worked.
Cancelling both server removal and reset preserved the selected test server.
System Back asked about the edited subscription. Keep editing retained the
draft and Discard kept the original subscription. No VPN permission was
granted. Manual update check returned up to date. The 088 offer was tested
only in an isolated layout. A real offer on Android remains unverified.

1. Start with ANDROID-083-MENU below and in the [ledger](OPEN-DEFECTS.md).
   No implementation of that follow-up is included. Check the reset divider
   in AndroidApp.KebabMenu.cs and AndroidApp.axaml.cs with empty and populated
   profiles. Compare both routes into Advanced, return to Home, and check
   accessible names, server list and report example arrows at large text.
2. Recheck 107 with selection only, saved JSON, standalone entries and a
   legacy subscription. The dialog currently describes all possible removals.
   Never count the retained Manual list as removed. Check 103-105 persistence
   on the current APK and 088 on an available offer without installing it.
3. Keep the remaining review items for discussion. The separate private
   report contains 223 findings on 115 images of 113 states. Those are not
   223 verified defects. The original 124-state inventory, historical fixes
   and this later report have different counts. Keep raw images and the
   report private. Do not upload them to the public repositories.

## Why

The owner asked for a screen-by-screen review and concrete fixes to hierarchy,
alignment, sizing, redundant controls and reachability after 2.54.2. The previous
Windows 11 measurement found a newly opened subscription form below the fold
even at 520 by 713. A count of possible flaws is a hypothesis, not a target.

## What

- Start from main 4b289efe. Cover the desktop and Android surfaces. Track the
  separately versioned Omarchy panel in its own repository.
- Keep annotated captures and device-specific evidence private. Distinguish
  observed defects, repeated manifestations, proposed improvements, historical
  fixes, OS-owned surfaces and states without screenshots.
- Change presentation and user interactions only. Keep routes, credentials,
  data formats, VPN semantics, permissions, consent defaults and release assets
  intact. No publication or installation on a personal profile.

## How

Review the 124-state inventory, including full-size and constrained layouts.
Cross-check the source and newer evidence before changing a control. Record
findings by cause in the ledger. Prefer existing bindings, localized labels,
semantic brushes and bounded scroll regions. Exercise empty, populated, busy,
error and recovery states, both languages, keyboard paths and large type.

## Risks and rollback

- Collapsing a secondary action can hide the only recovery path. Keep a direct
  way back, cancel and retry, and do not clear a draft on refresh or resize.
- Focus or scrolling after an async update can take over the wrong page. Scope
  movement to the user's action and confirm that the view is still attached.
- A simpler status can mask a pending or failed connection. Keep the existing
  state model and its safety checks. Do not equate missing data with success.
- Revert the affected view, its bindings, resources and tests together if an
  interaction regresses. No migration or configuration rollback is required.

## Tests and six gates

1. Hosted Release builds at the exact revision, including Android APK.
2. Run focused interaction tests and the discovered suite in hosted CI. Compare
   representative screenshots and action bounds at default and small sizes.
3. Check localization, ledger, methodology, diff and outcome against the scope.
4. Review correctness, negative paths, privacy and test gaps separately. Record
   the limits of self-review and any findings from automated reviews.
5. Check UI interactions on isolated fixtures. Do not capture a live desktop
   profile. No candidate requested, so the post-ship run is out of scope.
6. No mechanical split is planned. Preserve navigation, nonvisual commands
   and existing persistence behavior through behavioral tests.

## Follow-up - desktop feedback and action labels (seven screens)

The owner approved all seven proposals after inspecting the original
frames. In 018 and 021 show the selected priority and DNS choices without
claiming a verified live policy. In 030 distinguish known search outcomes,
offer a retry at the result and retain all user criteria. In 053 and 057
describe the last observed hosts state and the pending action consistently
in both tools. In 062 and 063 explain when Telegram can reopen and reuse
the existing command from Help while the proxy is on.

Do not change any network policy, search parameters, persistence, system
write, consent or launch behavior. Keep the existing safety gates. Never
infer a failed network or a missing entry from an unreadable source.
Check both languages, command availability, stale data and busy states,
empty results, active and stopped proxy, and narrow and ordinary windows.
Use synthetic inputs and detached views. Revert presentation, bindings
and their tests together if necessary. The six gates above apply.

The per-source loader collapses a rejected response into an empty list.
Pass the load outcome up to the desktop message without changing public
return values, network calls, cache or logging. Check a successful empty
reply, all sources unavailable, mixed results and failure after success.
Synchronize the running indicator and footer in synthetic proxy captures.

## Follow-up - desktop overflow navigation (screen 006)

The approved design keeps Diagnostics and Troubleshooting as separate rows
without frames. On the existing #904 branch replace the inline expansion in
MainWindow with a single active menu page. Give each list a localized Back
action, preserve its commands, return focus and reset the page on dismissal.
Keep the system theme discoverable and reserve scrollbar space. Do not change
connection, startup, reset, consent or diagnostic export policies.

Risks include focus loss, an armed reset surviving a page change, inaccessible
actions on a small display and stale bindings after a language change. Test
both entry points and return paths, dismissal, reopening and both consent
windows. Compare headless captures at 380 and 520 in both languages. Revert
the view, localized labels and associated navigation tests together if needed.
The six gates above apply. Keep the remaining review findings separate from
this menu decision. No release or merge is requested by this follow-up.

## Follow-up - independent wizard choices (screens 038 and 040)

The owner also selected explicit include, exclude and full-tunnel choices
with an independent, opt-in MTU reset. The wizard currently represents two
choices and resets a non-default MTU when applying a mode. Update the wizard
view, choice model and conditional save. Preserve existing app selections,
profile and list direction when no change is requested. Show what will be
saved, then verify the actual accepted state. Undo must restore all values.
Stale state, rejection and failed writes must not start a partial change.
Exercise the three modes and both MTU paths, undo and stale drafts under the
same six gates. Revert the wizard view and save boundary together if needed.

## Follow-up - Android feedback and destructive actions

The owner selected precise deletion, discard and saved-setting messages and a
visible reason after a declined connection (087, 093-094, 097, 103-105, 107).
On d1eda732, a cancelled OS permission dialog uses a transient toast even
when no session remains. Keep its explanation near the connection action
until dismissed, a superseding request or a retry. Preserve a surviving
tunnel, distinguish cancellation from failure, reject stale events and
never retry automatically. Check both Home and the advanced view.

Name the selected row action, differentiate keeping the draft from losing
only the edit, and separate the entries removed by a reset from those kept.
Keep existing selection checks, modal guards and persistence behavior.
Cover layout changes at enlarged text and with no selected row. Check both
languages and distinguish saving now from applying on the next connection.
Exercise cancellation and safe dismissal with synthetic data on API 36.
The 088 update overlap was captured on 2.54.1-r3. Test the current layout
with a visible offer before considering changes to it. Do not fetch an
installer or change release channels. Apply the same six gates and revert
the notice and corresponding UI bindings as a unit if they regress.

## Outcome

Baseline: 124 states across 35 routes, with archived captures for 113 states.
Verified the archive digest and compared the 46 desktop PNGs from hosted run
53057099931 with the older material. The private review keeps 250 callouts on
the originals. They include 19 observed discrepancies, 154 usability concerns,
50 hypotheses, 19 historical cases and 8 OS-owned areas. Multiple callouts can
describe one cause. Eleven states had no original image. Do not infer either
the defect count or the number fixed from the image count.

The ledger links 110 source findings (13 P1, 55 P2, 42 P3) to the changes
below. Resolution records the implemented behavior in this change. It does
not imply distribution, live system verification or closure of every visual
hypothesis. The panel has a separate change and test record in its own repo.

### First use and source selection

The home form has one draft and separate save and connect actions. Quick add
preserves the manual list, entry hops and selected identity. The subscription
editor scrolls into view when opened. Source changes are staged on a copy
before publication. Failed writes retain input and cannot start a fetch.
Checked duplicate names, reordered results under the pointer, link masking,
empty subscriptions, stale selection and navigation at 520 and 380 units.

### Editing and removal

Editing uses a separate draft. Partial imports report counts and the first
bad line in the original list. A successful import clears sensitive input.
Remove and replace actions name the target and recheck it at confirmation.
Checked refusal, cancellation, duplicate lines, chains, changed rows, JSON
validation and recovery after a failed save. Selecting a row alone cannot
start the next connection.

### Routing and preferences

Show what happens to both groups of apps, count actual selections and offer
search before adding a running process. Settings reflect the accepted value
after a write failure. Login registration is checked separately. Invalid MTU
input stays editable. Rule drafts survive navigation and conflicting changes
require an explicit choice. Tested label clicks, OS registration refusal via a
fake, IPv6 limits, Esc, group selection, empty groups and 34-line scrolling.

### Public servers and checks

Show the limits the search actually uses (1-50 results, 50-2000 ms), keep
stop available and distinguish no measurements from no matches. Do not infer
why an upstream result set is empty. Explain trust and persistence before
selection. Tested both limits, rejection, cancellation, stale results and
returning to search. A TCP check is not a tunnel verification.

### Status and recovery

Unverified exit status stays visible in the header, home, footer and tray.
The user can stop or retry. Conflict actions show their scope and revalidate
process identity. A Linux interface-only conflict can be checked again.
Unknown download sizes and late progress no longer imply a completed update.
The wizard reads the actual routing direction and stages one conditional save.
Checked stale wizard inputs, failed writes, localized alerts, a replacement
process, retained fake tunnels and re-verification. No live process was killed.

### Information and consent

Separate support, reports and background checks, preserve individual consents
and keep withdrawal reachable. Show examples and explain unavailable states.
The archive result distinguishes write and folder errors. Existing exports
survive name collisions. Exercised keyboard dismissal, missing storage, long
versions and paths, same-time exports and retry without exporting again.

### Windows tool panels

Respect available height before showing decoration, expose package and service
states separately, and identify the affected service or proxy before removal
or replacement. Checked short and normal layouts, contrast, masked entry,
cancellation and stale replacement in real Avalonia controls with synthetic
Windows visibility. Service control, tray integration and OS dialogs require
separate Windows runtime verification. No live desktop captures were taken.

### Android editors and routing

QR callbacks now fill the requesting editor only. The footer cannot submit
an unrelated hidden draft. Keep JSON and category drafts across navigation,
validate against their starting revision and separate category membership
from VPN selection. A scroll starting on a settings row cannot toggle it on
press. Hide unavailable modes and keep targets reachable with larger text.
Checked selection, stale input, subscription duplicates, dependent links,
Unicode error positions, categories, touch handling and the empty profile.

### Android status and system handoffs

Show consent and archive contents before sharing. Separate writing a report
from opening the chooser. Explain optional system prompts after a confirmed
connection. Startup notification text no longer claims a working tunnel.
Use explicit update steps, reread install permission and validate the package
after returning. Public selection requires confirmation. Failed persistence
leaves results in search. Covered denied and cancelled paths, late probe
results, update transitions, unsupported transport and both Java lifecycle
harnesses. Native handoffs and rendered APK behavior require device checks.

### Verification

Tested source snapshot `757d337013bb4f95335f881ab10eb586b6595cd1`,
tree `d51708d8fd77d33d42f30dc70d81f688703aa505`. Only this outcome and
ledger disposition follow that snapshot. The PR records the pushed commit
and hosted results. All Mac runs used a fresh isolated workspace and checked
the revision on entry and exit. On mac-worker, 10 CPUs, macOS SDK 26.5,
.NET SDK 10.0.404, Temurin 17.0.15 for Java. Each admitted run found no
competing builds. Preflight readings for the final three runs follow.

| Work | Load 1/5/15 | Free memory | Used swap MiB | Free disk MiB |
| --- | --- | --- | --- | --- |
| Release test slice | 2.50/2.23/2.34 | 57% | 1132/2048 | 22896 |
| Android reference builds | 2.37/2.30/2.34 | 58% | 1132/2048 | 22875 |
| Java harnesses | 2.04/2.16/2.27 | 57% | 1132/2048 | 22818 |

Across admitted iterations, 1/5/15 minute loads ranged from 1.15-4.91,
1.56-3.63 and 1.60-3.25. Memory was 55-60% free, used swap 1132-1141 MiB
of 2048, build volume free space 22039-214499 MiB. Busy probes did not
start a build. On 3dba1b9ddc two persistence tests correctly refused exFAT
temporary files without owner-only permissions. Moving temporary files to
APFS yielded 308/308 on 9d00846e8e. Later work ran entirely on APFS.
Intermediate builds caught missing resources, a malformed literal and a
missing reference. Iterations also exposed focus, restored-checkbox, consent,
layout and status regressions. The final focused set passed on 854bbd4a67,
bbaf7faaa9 and the snapshot above apart from one declared platform skip.

1. **Build - BLOCKED pending hosted checks.** Release test dependencies
   built on Mac. Both GitHub and Play source sets compiled against
   Microsoft.Android.Ref.36 36.1.135 and Avalonia 12.2.2. The temporary
   net10.0 reference project emits AndroidX constraint and platform warnings.
   The only changed-line warning category was CA1416. The actual APK and
   full solution build are hosted gates.
2. **Tests - PASS for the targeted suite.** 2196 passed, zero failed, one
   explicit macOS skip in SharedConfigSelectionTests for a symlink ancestor
   of temporary storage. AndroidTunnelCloseTest and AndroidTunnelLifecycleTest
   both passed. The full discovered suite runs in hosted CI.
3. **Documentation - PASS.** This plan and the ledger record scope, evidence,
   limitations and rollback. No release facts, install commands, public
   protocol, supported platforms or compatibility requirements changed.
4. **Independent review - BLOCKED.** No separate reviewer was available
   under the selected model constraints.
   Self-review covered the 13 P1 cases, failure paths, stale inputs, privacy,
   ownership and localization. No independent sign-off is claimed.
5. **UI - PASS for fixtures.** 306 deterministic desktop frames with
   interactive checks, including normal, short, Russian and English cases.
   Native Android and Windows OS surfaces are outside these fixtures.
   No post-ship step applies to this implementation PR.
6. **Characterization - N/A for mechanical splitting.** The intended changes
   are behavioral. Tests cover new state transitions and their existing
   consumers. No schema migration or change to VPN routing policy.

If a regression is specific to a platform, revert that interaction with its
associated state and tests. Preserve the user's saved data, do not roll back
the installed version and do not change ownership or consent to recover.

### Hosted follow-up

The first hosted run on e79a5d43 exposed an Android implicit-namespace
collision and a Windows-only assertion about the selected app group. Recheck
both source sets with the SDK-style imports and the actual hosted APK build.
Keep the existing Windows assertion. Test additions from a built-in selection,
including repeat additions, through both the page and the direct command.

The Windows rest shard recorded one failure. Its aggregate check failed on
the same result. The command now preserves selection. The page uses the
returned destination for its own navigation and has coverage for a new
process, an existing entry and a repeat of the new entry. The Windows test
remains unchanged.

With the implicit Android widget namespace, the reference harness reproduced
the hosted errors. The affected code now selects the Avalonia controls,
orientation and application explicitly. During harness calibration, adding
Android.OS and Android.Views also caused unrelated collisions in unmodified
code. These extra imports were removed from the temporary harness only.
Both reference configurations completed on 7ca1dd5a2e. No project imports
or build checks were disabled.

Mac preflights used the same worker, SDK versions and swap as above. The
three reference runs had loads 2.40/2.05/2.09, 2.08/2.07/2.09 and
2.82/2.43/2.23, with 57/59/59 percent free memory and 22645, 22640 and
22638 MiB free disk respectively. No competing jobs were admitted. A busy
probe deferred the next test run until the previous process exited.

The admitted Release test run on `7ca1dd5a2eeb259fce646175b39ecc9899b3bf7c`
had load 3.58/2.77/2.38, 59 percent free memory, 22616 MiB free disk and
no competing jobs. All 2196 runnable focused cases passed again, with the
same one macOS skip and 306 frames. The page interaction now checks new and
repeat additions from the preset at both sizes, including English at the small
size. Only this evidence and the ledger were changed after that snapshot.

## Device and hosted layout follow-up

The 19 hosted checks for 4ac92f7e passed. The Linux desktop pages and an
API 36 lab install of the x86_64 test APK exposed further interaction and
layout defects. The Android worker used a 1080 x 2400 display at 2.625
density, an English system and both app languages. Its camera is simulated.
Use synthetic profiles, a reserved invalid host and the Android cancellation
path. No live tunnel, diagnostics recipient, data sharing or external offer.

- Keep the working tunnel action and expose a retry when a switch fails.
  Correct the fixture independently. Verify both engine outcomes and avoid
  copying exception messages to the status bar, including on an initial
  start when stopping the owned tunnel has not been confirmed.
- Exercise empty, duplicate, reserved, localized and valid category input.
  Inspect Linux and macOS at both sizes. Preserve details and error recovery.
  Reject the profile delimiter. Exercise a refused save and a late replacement
  of the name before publication. Keep the lists and pending edits unchanged.
- Put the scanner prompt above the navigation area. Check cancel after
  denial, one-time permission, manual input and a saved draft. Keep separate
  names for discarding provider edits and returning to the editor. Distinguish
  a manual deletion from a refreshable server and a rejected VPN permission
  from a retained session.
- Inspect menu and DNS target sizes, routing choices, independent category
  membership, similar server names, the action area, public stepper controls,
  large text and persistent tab access. Recheck the focused test set, Android
  reference flavors, Java contracts, CI and a follow-up lab APK. Keep images
  private. Restore font size and avoid changing published artifacts.

### Results before the next hosted run

The previous hosted head 4ac92f7e passed 19/19 checks with no unresolved
threads. Its isolated Linux and Windows captures were checked at original
dimensions. The debug APK from its merge tree was verified separately and
installed only on the dedicated emulator. This is not a release signature
or an installation on a personal device. A denied camera request, a subsequent
one-time grant and a cancelled scan left the old error behind. The prompt
itself was at y=2349..2400 underneath gesture navigation. Both decisions in
the discard dialog read Cancel. Both were exercised with a synthetic
subscription. The first lost the edit, the second retained it. The saved
subscription survived. Large text hid a destination. DNS items measured about
29 dp. Also exercised provider failure, empty search, multi-row manual
import, JSON draft recovery, category membership, device settings, cancelled
VPN permission, and safe dismissal of removal, reports and export. Returned
the system font to its original setting.

The changes keep errors next to the input, reserve separate space for
general feedback, clarify discard and restore semantics, and use the Android
insets around the library prompt. Active routing stays visible when saved
settings differ. A missing app selection has one next step. Long names keep
both ends. The footer now reflects whether an owned tunnel remains after
failure. The contradictory green dot and idle message in the hosted settings
fixture was an independent test setup issue. Tests now also exercise an
engine failure with and without a running process. Desktop group creation
persists one isolated change or leaves the editor and both lists intact.

All admitted Mac runs below used 10 logical CPUs, macOS SDK 26.5, .NET
10.0.404, 1132.06 MiB swap used and 915.94 MiB free, with no competing job.
Two further probes found an active dotnet process and did not run work.

| Check and snapshot | Load 1/5/15 | Free memory | Free disk MiB |
| --- | --- | --- | --- |
| Reference d2138905a5 | 1.81/1.91/1.95 | 61% | 21640 |
| Android tests dc6f6fbce7 | 2.24/2.10/2.02 | 61% | 21655 |
| Release tests e9d086fdb6 | 1.29/1.79/1.94 | 60% | 21646 |
| Reference e9d086fdb6 | 1.23/1.72/1.89 | 59% | 21650 |
| Java e9d086fdb6 | 1.50/1.75/1.88 | 59% | 21649 |
| Java 149fd9871a | 1.33/1.66/1.84 | 59% | 21647 |
| Release tests 149fd9871a | 1.28/1.64/1.83 | 58% | 21647 |
| Reference 149fd9871a | 1.87/1.71/1.83 | 59% | 21644 |

The first Android set passed 249 cases. The wider set passed 2203 with
one platform skip. Java caught an old assertion that a saved split rule
must never be shown while disconnected. Kept the active policy requirement,
updated the wiring assertion and added six behavioral cases covering
changes to the next connection, with and without an active policy.

On snapshot `149fd9871af95ffb60be6be0c0b2cbe44c8d2698`, tree
`10978ce8173ade6f0c20e39920bef29c61c57d16`, the Release run passed
2209 cases, failed none and produced 309 desktop frames. The same macOS
temporary-path condition skipped one case. Both JDK 17.0.15 harnesses
passed. Both Android source flavors passed the reference build with the
SDK-style implicit imports. The reference build still has the platform
metadata limitation described above. Only this record and the ledger
differ from the snapshot. Repeat CI, hosted frame inspection and the
Android emulator test against the pushed revision. The PR records those
results. No independent review, merge, distribution or release is implied.

## Follow-up from the second emulator pass

On 2c6fb1ad all 19 hosted checks passed. The Linux non-render run recorded
6460 passes, 135 not executed and no failures. Inspected 306 Linux and five
Windows fixture images by digest and dimensions, then checked category,
footer and pending settings interactions. Both Linux sizes now preserve the
built-in names and the create action. On Android 16 the QR prompt moved to
y=2095..2253, the old camera denial cleared on cancel and invalid text was
retained on return from scanning. All three DNS rows and the four menu
options measured 126 px (48 dp). Checked the saved DNS choice on return
and restored it. All five destinations fit at the largest font. The selected
manual row kept its distinguishing suffix, Cancel returned to the invalid
draft and Discard removed just the edit. The cancelled VPN permission
showed the full retry prompt. Restored system text size.

The second pass exposed the remaining counter, picker, disclosure, action
visibility, saved-state and notice issues in the ledger. Test the selection
and submission guards before a new device pass. Exercise keyboard and
scrolling boundaries, one versus multiple targets and failure recovery.
Never enable report sharing or grant VPN consent as part of this test.

### Source verification

The updated Android UI labels category membership, keeps distinguishing
server suffixes, omits redundant batch operations and preserves in-flight
cancellation. At rest the settings page has no success badge. A reconnect
message requires successful completion for the same command and a new
session. Home allocates a separate row for its result. An explicit disclosure
or failed submission reveals the sample or error and its following action
after measurement. This does not move keyboard focus or change consent.

Snapshot `9a41267c59e946033e75a3f33abec8e4e276e79b`, tree
`602879b16ad8fff942ece7a916f3825dd00f043b`, ran on mac-worker with 10
logical CPUs, no competing jobs, swap 1132.06/915.94 MiB used/free, macOS
SDK 26.5 and .NET 10.0.404. Preflight load, free memory and free disk:

- Release tests 1.56/1.59/1.68, 54 percent, 20930 MiB.
- Java harnesses 2.47/2.06/1.85, 55 percent, 20866 MiB.
- Android reference builds 2.35/2.04/1.85, 54 percent, 20865 MiB.

2213 targeted cases passed with the same single macOS skip and 309 desktop
frames. The new cases check short viewports, an already dismissed expansion,
and the exact set of refreshable sources. Both lifecycle harnesses passed
with JDK 17.0.15. Both reference flavors compiled with the limitations
above. Only the ledger and this record follow the tested tree. Repeat the
hosted gates and check the new Android package on the same isolated
emulator. Keep results and limitations in the PR. No change to release
files, installation policy or production data.

## Reviewed workflows - outcome

Base d1eda732 passed all 19 hosted checks. The external report has 223
items across 115 images of 113 states. Several refer to the same control,
archived behavior, preferences or hypotheses. Their count is not a count
of confirmed or resolved defects. The work below follows the owner-selected
groups. The Omarchy panel is verified separately in omarchy-vpnrouter #17.

- 006. Replaced both expanders with independent pages. Checked return by
  button and keyboard, dismissal and reopening, restored focus, disarmed
  reset and reachable consent dialogs. The compact system choice retains
  its full accessible name.
- 038 and 040. Verified all three choices, an unchanged custom MTU, MTU
  alone, combined change, undo, failed write and stale selection. Both
  routing lists survive. Updated the APP interaction contract.
- 018 and 021. Tested the priority switch and the explanation on label
  click, accepted and refused DNS changes, and unchanged persisted values
  after refusal. The summary describes preferences only.
- 030. Kept the shared fetch API and totals. Distinguish rejected requests,
  partial loads, successful empty replies, excluded regions, unreachable
  entries, no matches and cancellation. The retry keeps the original
  criteria. Previous rows remain clearly identified after a failed load.
  Checked both hit targets before and after the footer changes the available
  scroll area. Updated the FC interaction contract.
- 053 and 057. Confirmed present, absent and unknown states with synthetic
  data. An invalid marker pair or unreadable file cannot enable either
  button in the panel. File read tests check no write and retain the legacy
  flags. No live hosts edits, service control or Windows launch was tested.
- 062 and 063. Checked stopped, running, unavailable link and missing client
  warning states in both languages. Help no longer sends the reader to a
  hidden action. The existing OS handoff was not invoked.
- Android 087, 093-094, 097, 103-105, 107 and 114. Separate a declined
  permission from a tunnel failure. Keep the reason until dismissal, retry
  or a superseding state. Label the removed item, what survives a reset,
  the two ways out of an edit, and when saved settings take effect.
- 088. The reported capture came from 2.54.1-r3. Commit 75d2d4ba moved
  the offer into the scroller below the header before 2.54.2. The current
  emulator reported no available update. An isolated layout probe using
  the current banner, offer painting and safe area code with synthetic
  neighbors on 880e8fc40f passed 6 cases and produced 24 frames at widths
  320, 412 and 760, including enlarged type, scrolling and a failed download.
  This is not a native positive offer. No installer was fetched or channel
  changed. No product change was made specifically for the old overlap.

### Verification for the reviewed workflows

Tested snapshot `f884e839783d341d077efd906d9f8475a45e743b`, tree
`d177b44aae66c6049789c209856f2412bd20f1e5`. Only the interaction
contracts, ledger and outcome follow that snapshot. All admitted runs
used isolated source and checked the SHA. The Mac had 10 logical CPUs,
macOS SDK 26.5, .NET 10.0.404, Temurin 17.0.15, 1132.06 MiB swap used
and 915.94 MiB free, no competing build. Private build scratch used the
external volume. Temporary files requiring owner-only permissions used
APFS with at least 15974 MiB free during final validation.

| Snapshot and work | Load 1/5/15 | Free memory | Build volume free MiB |
| --- | --- | --- | --- |
| 11f80de837 Java | 1.58/1.46/1.47 | 59% | 214356 |
| 11f80de837 reference builds | 1.74/1.50/1.48 | 59% | 214356 |
| 11f80de837 tests | 3.13/2.27/1.80 | 59% | 214354 |
| 021ea235de desktop | 1.44/1.44/1.65 | 60% | 214353 |
| 880e8fc40f layout probe | 2.50/2.10/1.89 | 58% | 214351 |
| 8f54d13bd7 capture checks | 1.31/1.74/1.79 | 59% | 214349 |
| c367b9fccb tests | 2.36/2.24/1.99 | 59% | 214348 |
| f884e83978 Release tests | 1.75/2.50/2.21 | 59% | 214347 |
| f884e83978 Java | 3.77/3.17/2.53 | 57% | 214345 |
| f884e83978 reference builds | 3.59/3.15/2.53 | 59% | 214345 |

The previous sample sets passed 763 and 116 cases respectively. A
synthetic running proxy initially displayed a stopped footer. Its corrected
fixture and the settled frames passed 8 cases. A retained-results test at
c367b9fccb tried to click the old scroll position after a resize. Repeated
the original hit checks, then scrolled to the end of the new viewport and
checked both targets again. The final set includes these cases.

1. Build. Both Android source configurations compiled with reference
   assemblies. The temporary project has platform metadata and package
   compatibility warnings. Verify actual APK and solution in hosted CI.
2. Tests. Release slice passed 1382 of 1382 with no skips. Both Android
   Java lifecycle harnesses passed. Use hosted CI for the full suite.
3. Documentation. Updated the ledger and interaction contracts. No
   release assets, schema or supported platforms changed.
4. Review. Self-review covered stale actions, fallback state, privacy,
   keyboard paths and cancellation. No separate review under the selected
   model constraints. Independent review remains unverified.
5. UI. 339 desktop frames with synthetic inputs. Inspected ordinary and
   narrow views. The final PR records hosted checks and the Android device
   pass. No post-ship step applies to this implementation change.
6. Characterization. No mechanical split. Existing policy and public
   source loader contracts remain covered. Revert each interaction with
   its view, localized messages, state and tests if it regresses. Preserve
   user data, profiles and consent. No installation on a personal device.

## Shared form controls

The workflow revision 4fff8d476e1368d2590f892091f45892644a6bc5 passed
all 19 hosted checks. Address the four agreed cross-screen items in
the desktop and Android themes. Keep the two separate menu pages from
006 and the existing explicit content alignment of custom controls.

- Use the real Fluent placeholder foreground without a second opacity
  reduction. Check light and dark input, focus, selection, and the
  assistant's own foreground. Aim for at least 4.5:1 on enabled fields.
- Center ordinary actions, toggles, single-line and numeric values.
  Keep multiline text, explicit alignment and accessible hit areas intact.
- Compare immediate and settled disclosure frames, including repeat
  toggles. Down means collapsed, up means expanded and right opens a
  separate page. Preserve focus and the header's checked binding.
- Keep enabled check and option indicators distinguishable from the
  surrounding surface and their marks at rest, on hover and on press.
  Aim for at least 3:1. Preserve disabled and custom segment semantics.

Recheck existing desktop interactions, both languages, narrow and default
widths, rendered control states in both themes and Android on an isolated
emulator. Use the existing synthetic samples. No live VPN, real links or
service operations. Revert the shared theme changes as one unit if controls
clip, lose input, or misrepresent state. Keep the workflow fixes separate.

### Shared form controls - outcome

The desktop and Android applications now include one form stylesheet.
Fluent 12.2.2 uses a placeholder opacity resource, so a selector for the
old watermark never took effect. Preserve the assistant's stronger local
brush. Use the same input opacity across applications. Center one-line
controls only. Keep the Fluent checked binding and remove the initial
rotation from downward expanders and the application disclosure icons.
The selected and partially selected indicators use the theme's active
mark and fill. No changes to data, commands, consent or connectivity.

Preflight on mac-worker used 10 logical CPUs, macOS SDK 26.5, .NET
10.0.404, no competing jobs and swap 1132.06/915.94 MiB used/free.
The jobs ran on private external storage.

| Snapshot and work | Load averages | Free memory | Free MiB |
| --- | --- | ---: | ---: |
| 81e7ea1712 baseline control samples | 1.29/1.52/1.91 | 59% | 214344 |
| 45b3423d49 control samples and pages | 1.78/1.89/2.01 | 59% | 214343 |
| dec4e1e185 Release tests | 1.73/1.97/2.02 | 59% | 214341 |
| dec4e1e185 Java | 2.13/2.12/2.08 | 59% | 214340 |
| dec4e1e185 Android references | 2.27/2.15/2.09 | 59% | 214340 |

1. Build. Both Android reference builds succeeded with the same temporary
   project warnings. The actual APK and solution are hosted checks.
2. Tests. Release slice on dec4e1e18546ec0f85291c9c03e6463ad0eb6c84
   passed 1989 of 1989. Both Java harnesses passed with JDK 17.0.15.
   The final product and test files match the tested snapshot.
3. Documentation. Updated the plan and defect ledger. Hosted results and
   the isolated Android recheck belong in the PR.
4. Review. Self-review found that hovering over the 053 removal action
   lowered text contrast to 3.41:1. The stronger foreground now measures
   5.28:1 on that background. Reviewed keyboard use, template ownership,
   fallback behavior and private data handling. No separate reviewer
   under the selected model constraints. Independent review is unverified.
5. UI. Before and after isolated probes passed 6 and 26 cases respectively.
   Compared light and dark states at 100%, 125% and 150% view scaling.
   The initial closed arrow previously pointed up. First and settled
   directions now match through five open and close cycles. Explicit
   multiline and disabled samples were unchanged. In the 018 light field
   text contrast went from 2.07:1 to 5.51:1, and the dark sample measured
   5.01:1. The 021 checked fill against white went from 2.77:1 to 4.94:1.
   Sampled check, mixed and radio marks remained above 3:1 at rest, on
   hover and during press. The 030 retry label moved from about five
   pixels above center to within one pixel. These are sample measurements.
   All 339 earlier desktop captures retained their dimensions in the
   348-frame final run. The separate Linux menu check on 4fff8d47 showed
   both destinations and complete theme labels at both widths.
6. Characterization. No mechanical split or change to a public contract.
   No candidate shipped. Live post-ship verification does not apply.

## Pending follow-up - Android overflow and disclosure states

On af82a4de the isolated API 36 menu has two adjacent rules when reset is
unavailable. The mode switch reads out a triangle and has a different name
from the destination on Home. Match the destination and its accessible name
in both directions. Keep a single divider between visible groups. Align the
server list and the example report with the shared disclosure convention.
Preserve the Android menu structure, consent, data, and all action handlers.

Check empty and populated profiles, Home and Advanced, language changes,
large type, scroll access to the last row and both directions of disclosure.
Use synthetic data and refuse the system prompt. Check that the reason
survives a delay, a page switch and a retry until explicitly dismissed.
Check cancellation in the editors and the reset dialog. Run the Android
test slice, both Java harnesses, reference builds and hosted checks. Record
the exact device build in the PR. Revert the presentation changes as a unit
if any destination is lost or a hidden action consumes space. The same six
gates and distribution boundary apply.

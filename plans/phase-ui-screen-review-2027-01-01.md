# Screen review and interaction fixes - 2027-01-01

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

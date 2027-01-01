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

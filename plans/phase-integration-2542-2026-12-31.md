# VPNRouter 2.54.2 integration and release

- Branch: dsh/integrate-2542-20261231
- Accepted base: afa00ba8b44858eb8a34ed634face8250e3d0c50
- Risk: desktop interaction, Windows resource lifetime and release distribution.
- Recovery: revert the affected change through a checked PR before tagging.
  Keep 2.54.1 and immutable tags, settings and profiles for recovery. If a
  published package needs correction, use a new version.

## Why

Reconcile the remaining work from multiple sessions with the last Standard
release. Preserve newer behavior and finish the reported desktop UI work.

## What

Review the open changes against current main, including Devin's desktop
PR #899 and the incomplete Windows fix in #894. Preserve the supported
platforms, actual connection state, manual choices, pending changes, access
to every menu action and the existing 18-file Standard release contract.
Do not mix the separate business client or its feeds into Standard. Check
superseded drafts by behavior before deciding their disposition. Keep all
other local working copies and their uncommitted changes intact.

Port the still-relevant Android popup and switch labels from #715, installer
service status checks from #729, and Linux package paths from #714 only
where current ownership, permissions and update behavior can be preserved.
Keep the current Avalonia, the shared Play restrictions, both Zapret
implementations, the package-manager update boundary and the current TLS
validation. Check the CI proposals against today's workflows. Do not ship
an external preview engine, change the provider protocol or downgrade
testing dependencies to force a stale branch through.

## How

Resolve changes against the accepted tree. Exercise narrow and short windows,
both languages, populated lists and collapsed and expanded controls with
isolated settings. Check the Windows resource fix against the baseline for
correctness, allocations and dispatch time. Require exact revision CI and a
clean accepted main before preparing the next tag. Publish the verified
candidate first. Stable requires the requested channel and live update.

Check Android menu labels in both languages and both modes, touch routing,
reopening, rotation and the package build. Exercise the successful, pending,
foreign and failed service cases without touching a real service in unit
tests. For Linux keep custom and portable installs separate from a managed
package. Fail closed on unsafe ownership, links and capability errors.

## Verification

1. Build - Release solution on WINBRAT and Android packages in CI passed
   on the reviewed heads below. Repeat the full gate on accepted main.
2. Tests - focused and full results below. Recheck the final UI changes.
3. Documentation - record the new Android and Linux flows and release evidence.
4. Review - independent findings on the first integration were addressed.
   The lead owns the subsequent UI review. No independent sign-off is
   claimed for the final revision.
5. UI - isolated desktop captures and a dedicated Android emulator are
   covered below. Check the published Windows build on WINBRAT.
6. Characterization - no mechanical split. Rule enumeration was measured
   against the accepted baseline and resource cleanup checked.

## Outcome

Base CI passed all 15 checks. PR #900 merged after 19 green checks.
PR #901 covers the remaining desktop and Android flows. The last public
stable before this work was v2.54.1. Publication evidence follows verification.

## Integration review

- #899 keeps its history. Review found that the original short-window grid
  could hide the lower panel. It also hid an unknown active tunnel mode and
  the initial entry field. Keep the two regions scrollable, preserve the
  running-state caption when relevant and defer flyout dismissal until the
  command runs. Use an isolated synthetic feed, never a live desktop image.
- #894's first assistant fix is in #895. Its initial COM cleanup was too
  expensive. Use the revised typed enumeration, serialize cleanup and measure
  the result against the accepted baseline without revealing rule names.
- #714 keeps the dpkg and verified capability gates. Passive path lookups
  remain available for recovery. Check permissions before executing the
  packaged core. Verify a staged system update before stopping an owned
  process and roll back failed publication. A manually installed protected
  archive includes the compatible helper. Older root installations without a
  trusted helper need a manual refresh. User-owned archives stay independent.
- #715 keeps the current Android framework, screen insets and distribution
  restrictions. Expose the overlay once, label switches and dismiss on rotation.
- #729 contributes service startup checks. The installer helper digests match
  normalized script bytes. Inno Setup 6.5.4 processes ordinary Run entries
  before ssPostInstall. The staging switch also guards the optional security
  task. The external NINA preview still needs its separate package and server.
- Keep the TLS checks, dual-stack identity and newer selection semantics
  from #810, #820 and #890 instead of merging the incompatible #768 snapshot.
  #778 was replaced by #819. #870 and #874 were replaced by #880-882. Closed
  those three superseded requests without deleting their branches.
- #808 requires a test framework incompatible with the current Avalonia test
  host. #816 targets business and #817 expects a different release inventory.
  Neither corporate delivery nor changes to the corporate feed are part of
  this Standard release.
- Apply the targeted #872 and #877 CI changes while retaining separate
  distribution outputs and all existing checks. Hosted CI is the first
  build worker while the shared Windows worker is queued. Before submission,
  the diff, changed AXAML, workflow YAML, shell, Python and PowerShell syntax
  and all four installer helper digests passed static checks.

### PR #900, first build and regression findings

The first pushed revision was 8c24a9152865efe5ecdf5ebe975d4f009747ce9f.
Hosted CI passed 16 checks. The Linux job passed its main test phase and
six of eight captures. Both empty-page cases showed a four-pixel URL input
overflow in a 520 px high shell. Keep the viewport assertions. Remove the
blank picker and reduce empty-card spacing. An isolated Windows capture
also showed the last status chip under Home. Make the chips wrap and check
their bounds. No user data or screenshots are stored in the repository.

WINBRAT had 8 logical processors, SDK 10.0.404, no other builds and an
interactive desktop. The initial Release build started at 1 percent CPU,
8,571 MiB free RAM, zero swap used and 23.9 GiB free disk. It completed
with 509 warnings and no errors. The focused run began at 0 percent CPU,
8,644 MiB free RAM, 156 MiB swap used and 22.5 GiB free disk. It passed
168 tests, skipped three Linux-only cases and reproduced only the same
two empty-page failures. Populated 380x520 and 520x820 layouts, hover on
a selected synthetic server, menu navigation in both languages, installer
and firewall checks passed. The original reported hover target is unknown.

The baseline and comparison tool built at 1 percent CPU, 8,838 MiB free,
314 MiB swap used and 22.5 GiB free. A read-only comparison started at
0 percent CPU, 8,844 MiB free, 314 MiB swap used and 22.5 GiB free. Each
pair used two isolated processes, six warm-up scans and 50 measured scans
of the same 460 rules. Sorted names matched inside the VM for every pair.

| Source | Time for 50 scans (ms) | Allocated bytes on scanning thread | Peak private memory growth (bytes) |
| --- | --- | --- | --- |
| afa00ba8 | 961, 977, 970 | 8,766,072 each | 96,006,144 / 97,382,400 / 95,813,632 |
| 8c24a915 | 529, 525, 521 | 3,244,800 each | 7,733,248 / 7,467,008 / 7,884,800 |

This measures enumeration on this worker, not total connection time.
The two checkouts, fixture and comparison files were removed. The worker
was released. Independent Linux re-review identified archive ownership,
shared process attribution and the disconnected guard. Preserve the exact
user config and PID checks, normalize archive ownership and allow lockdown
without a runnable binary.

On 735918c8 the Linux host passed 6,337 general and six isolated tests,
with one failure in the existing protocol list fixture. Rows without a
registered feed still need to materialize. Hide the picker only if both
lists are empty and retain the original protocol and viewport assertions.
The packaged process signal helper checks the invoking user's private
directory even when the administrator also has a current configuration.

### Second review and additional UI reports

All 19 checks passed on 7ea5f507. Hosted Linux ran 6,338 general tests,
six isolated tests and eight screenshot scenarios successfully. The synthetic
images confirm a visible first link and Add button and a reachable bottom.
Keep the explicit launch PID for the protected Linux child. Do not authorize
an orphan or a signal by shared image name or command line alone. Test the
real packaged child in a disposable hosted runner with no network inbounds
and only its own temporary config. Keep direct stop by process handle.

Recheck the additional December 29 desktop and Android lab reports for
2.54.1 against current source. Scope is the Standard applications. The
separately distributed Omarchy plugin and unrelated test utilities stay
untouched. Keep active connections, manual profiles, consent, keyboard
navigation, accessibility and existing Play distribution restrictions.
Use synthetic profiles and headless desktop windows. Exercise a reordered
server list, short work areas, public filters, first-run setup, localized
selection and refresh after a failed subscription load. Check Android
large text, keyboard, Back, invalid JSON, camera denial and save-only Add.
Keep the existing connection flow on an explicit Connect action.

Before the first Android lab run the controller had 32 CPUs, load 3.09,
47,738 MiB available RAM, zero swap used, 318 GiB free disk and no dotnet
jobs. The dedicated API 36 x86_64 virtual device used the CI build from
run 52972391735. Its archive digest and merge tree matched 735918c8.
The older lab-only build used another test key and was removed before
installing the fixture. The new menu exposes one copy of each action.
In both languages Back from Reports left the app. A rejected camera
request dismissed a typed draft. The ring retained its English name after
the language change. No VPN permissions or reporting consent were granted.

The new hosted package smoke test at da68a68c failed its initial runtime
trust assertion. Report each directory's numeric metadata, establish the
normal root-owned /opt permissions for the duration of hosted test steps,
and restore the previous metadata on exit. Keep the product checks intact.

Run 52975471736 confirmed that the hosted /opt started at 0777. The
controlled child now passes the trust and ownership checks. A stale
request and a non-private configuration were both rejected, but an
exact elevated stop returned zero without stopping the child. In .NET
10 Process.Linux and SystemNative_GetBootTimeTicks cache a per-process
wall-clock estimate. Use kernel boot and start fields for Linux identities
across the CLI, desktop, helper and reclaimer. Compare exact identities
and re-run the isolated child scenario, including the one-tick negative.

The second WINBRAT session used commit 40330005 on eight CPUs with
SDK 10.0.404, no concurrent build or test jobs and an interactive desktop.
Build, focus and full run preflights respectively showed 1/0/1 percent
load, 8,770/8,922/8,941 MiB free RAM, 0/143/143 MiB swap used, and
13.4/12.1/12.1 GiB disk free. Release built with no errors. Focused
tests passed 170, skipped four. Full tests passed 6,529, skipped 55.
The isolated 380-pixel English and Russian images show the complete
subscription controls and header. Temporary files were removed and
the worker was released.

All 19 checks passed on c130f2d5. Run 52976722639 completed the
installed child fixture, 6,340 general tests, six isolated tests and
eight screenshot cases. Another review found that the real Unix
apphost lookup removes part of the name. Exercise the executable,
record monitor and user-owned path with the same hosted fixture. Avoid
keeping an obsolete boot time across clock changes, classify a confirmed
exit before reading a reused PID, and keep an unreadable live orphan
out of the free state. Closed the incompatible dependency update #808
after confirming the Avalonia 12.2.2 host's upper version bound.

### Accepted integration and next UI checks

PR #900 merged into main at 7b2b9a99a2ba5f2bb160bd3ee7008c919b614088.
The full head 5ade660b passed all 19 checks. Run 52978547497 passed
6,346 general, six isolated and eight screenshot cases and the real
apphost signal fixture. The accepted history includes #899. The API 36
lab also reproduced a saved malformed custom configuration and a missing
Applications list with 320 dp width and double-size text.

Continue on dsh/ui-2542-20261231 from that accepted commit. Use the same
why, scope, verification and recovery requirements above. Resolve the
December 29 reports with synthetic interaction tests, real Android input
on the isolated emulator, and an exact revision Windows build and suite.
Protect a stationary pointer when results change, retain a keyboard path,
support the available work area, and preserve selection and refresh state
across language changes. Require explicit public proxy consent even if
the window is unavailable. Keep Android Back local to an open sheet, keep
the draft on cancellation, distinguish saving from connecting and reject
invalid replacement profiles. Verify cold font cache handling in a Linux
package job. Review the follow-up locally without additional delegation.
Treat untested hardware, spoken feedback and real screen changes separately
from verified code and lab behavior. Append actual results before release.

### Desktop implementation

Accepted main passed all 14 checks. Added a press/release guard on the
persistent subscription control. Both the grouped and filtered lists need
a real click after a swap, with and without subsequent mouse movement.
The choice list keeps item identity across localization, and a successful
nonempty refresh retires only the specific empty-feed error. The public
proxy dialog now refuses a missing owner, dismissal and Escape. Added
work area constraints with negative coordinates, frame size and scale,
a short-window fallback and checks for accessible scroll regions.

The December report showed mixed system and bundled HarfBuzz calls.
The bundled library has a dynamically resolved shape plan call. On Linux
x64, bind its own symbols locally first. Simulate a preloaded system copy
and a private cold font cache, verify the specific runtime binding and
require a visible X11 window. Repeat on the installed Debian package.
Changed AXAML, workflow YAML, shell syntax and whitespace checks passed.

At 3adddd2a the new consent test attempted to dispose an ILogger
interface. Linux and Windows reported CS1674 in the same fixture.
Use a concrete logger and repeat both builds before further changes.

At d512921a Linux passed the cold font and system binding check, the
general suite and 15 of 17 desktop interactions. The two public page
fixtures expected results from an empty list. Exercise both the empty
state and a synthetic result under an isolated data root. At 380 by
520 the region switch was visible but the empty hint was clipped.

WINBRAT used eight CPUs, SDK 10.0.404, no concurrent jobs and an
interactive session. Build, combined focus and isolated picker checks
respectively used 4/1/0 percent CPU, 8,699/8,768/9,067 MiB free RAM,
0/0/239 MiB swap used and 13.4/12.1/12.1 GiB free disk. Release built
without errors. Of 174 focused cases 171 passed. Besides the two empty
fixtures, the grouped stationary press selected a replacement once.
All four picker cases passed alone. Use physical pixels and retain hover
through temporary visual removal, then repeat combined scenarios.

WINBRAT checked out 4cd26489. Its Release log confirmed zero errors
after a transport interruption. Two consecutive runs passed all 174
focused tests, including the combined picker and consent cases. Preflight
for the build and repeats on eight CPUs, SDK 10.0.404, no concurrent
jobs: load 2/0/0 percent, available RAM 9,252/9,233/9,235 MiB, swap used
427 MiB, disk 12.0/10.7/10.7 GiB. Inspected both public states, warning
actions, Reports, Home and the last wizard step. The worker was cleaned
and released. Linux 52983891365 failed the new hard-coded font height
for both languages. Compare actual glyph layout to available bounds, as
in the existing Simple tests, and retain isolated captures on failure.

At 2b9dda13 all 16 checks passed. Run 52984760723 reported 6,350
general and six isolated passes, 135 unexecuted tests and all 17
desktop captures. Inspected both Russian public layouts, the short
warning and Reports. The X11 launch with a cold font cache and a
preloaded distribution HarfBuzz resolved the shaping symbol from the
shipped implementation. This models the Arch report on Ubuntu. A
physical display handoff and a native Arch session remain untested.

The integration preserved #899 through #900. Accepted portions of
#714, #715, #872, #877 and #894 are on main. Closed superseded #768,
#778, #870 and #874, and the incompatible xUnit 4 proposal #808.
Keep #816 and #817 together on the separate Business track. #729
still needs its external runtime, routing and reconciliation with
the current Zapret implementation. Retain the compatible installer
work in Standard.

## Android interaction follow-up

Reproduced Back leaving Reports in both languages on the API 36
x86_64 lab using 735918c8. Denying the camera lost the Quick Add
draft. Invalid JSON could replace a saved configuration. At 320 dp
and 200 percent system text both routing choices truncated, the
application picker lost its list and the Add action clipped. The
status action retained English after a Russian switch.

Exercise save-only registration and selection, validation before
writing, language, large text, narrow portrait, landscape, camera
denial and one-layer Back. Preserve existing explicit Connect and
direct QR actions. On failure retain the editable input and previous
selection. Use only disposable data on the lab and restore the
display settings afterwards. Recheck the application menu from #900.

Quick Add validates links and relay pairs, then edits registrations
under the existing preference lock. It never requests VPN consent or
replaces an active choice. An initial manual exit stays pinned and
skips provider refresh. Disabled and duplicate sources are unchanged.
The camera now fills the editor only on a valid result. Dismissing a
camera request leaves the editor open. Invalid custom JSON fails before
profile persistence, including malformed entries and duplicate tags.

The Applications list and options have separate scroll ranges. Paired
actions reflow when their measured labels no longer fit. The update
offer is inside Home content and the activity handles Android Back.
Reapply local type sizes in place to keep typed input across live changes.
Added linked registration and layout tests, relay coverage, and JSON
shape fixtures. Local checks covered the diff, XML, scripts and installer
digests. The APK, on-device scenarios and remote suites are pending.

Run 52987330667 on 75d2d4ba stopped before compilation. Its existing
assistant lifecycle assertion still required logical Escape, which on
Android also means system Back. Keep the existing activity assertion
and require physical Escape for a keyboard dismissal. Check Reports,
Quick Add and the assistant through the device where available.

WINBRAT used eight CPUs, SDK 10.0.404 and no concurrent jobs at
75d2d4ba. For the Release build and the combined UI, Android storage,
layout, custom config and relay tests the load was 1/1 percent, free
RAM 8,771/8,735 MiB, swap used zero and disk 13.4/12.1 GiB. The build
finished with 512 warnings and no errors. All 516 focused cases passed.

For the full Windows run at 75d2d4ba load was 1 percent, RAM 8,841 MiB
free, swap 54 MiB used, disk 12.1 GiB free, no other jobs and the same
SDK. SSH terminated with 143. The worker's completed test log recorded a
successful run of 6,634 cases, 6,576 passed, 58 skipped and zero failed.
No test process remained. Removed this checkout and released lease 534.
All 18 checks passed on b9c43fb1 after a GitHub-hosted macos-15 queue
timeout in run 52988119634 and a successful repeat of that job.

### API 36 lab, initial result and remaining fixes

The controller had 32 CPUs, load 8.77, free RAM 36,807 MiB, swap 157 MiB
used, disk 316 GiB free and no dotnet process. Verified the CI archive
from 52987330700 and matched the merge tree at 61640237 with 75d2d4ba.
The x86_64 APK SHA-256 was
058c80b0df2916b88d88345ef57aea40231d07d3af652b7623bbaad204f0eac4.
Used a dedicated emulator with synthetic data. Changing CI debug keys
required replacing the lab app. No user device was updated.

Back closed just the current Reports sheet in English and Russian. Quick
Add retained text after camera denial, live text size changes and rotation.
The landscape sheet scrolled to its buttons. Both routing labels fit at
large size and returned to a single row at normal size. The application
list changed from 9 to 251 rows and back. Done retained the test selection
across a tab switch. The menu scrolled independently and exposed switch
labels in both languages. These checks used an attached hardware keyboard,
without a physical camera, speech reader or production software keyboard.

A malformed profile was rejected. An invalid outbound could not replace
a saved SOCKS profile. Restored portrait, 420 dpi and the default text
size. Two manual links survived restart. A duplicate was rejected and a
failed subscription request left a saved row and an explicit retry message.
After an explicit selection the chosen manual server survived these edits.
No VPN consent was requested by Add.

After clearing a sole custom profile the first added server was stored but
Home still offered an empty profile. Cover both link types, retain a saved
custom profile and never silently activate an old alternative on Clear.
Check the normal-size screen again. Cover smaller sizes with layout tests.
Allow the JSON actions to wrap, keep validation in view, constrain the
footer status and disable the background during Quick Add. Show manual
list counts without provider metadata. Manual update checks from Advanced
must indicate where to find the offer without dismissing any open work.

### Follow-up tests at 6f70a30c

The Linux test archive in run 52991949585 matched its CI digest and
the accepted changes under test (merge tree 1e6e5724). It recorded
6,383 general and six isolated passes, 135 not executed and zero failures.
All 17 desktop screenshot cases passed. Reviewed the empty and populated
subscription layouts, public results, warning and Simple screen. All four
first-link combinations, the existing route case and the three-width
action layout passed.

On WINBRAT lease 535 the eight CPUs had 5 percent load, free RAM 7,755
MiB, no swap in use, no active jobs and 13.5 GiB free disk. The Release
solution build used SDK 10.0.404 with 24 percent load, 8,691 MiB free
RAM, 13.4 GiB free disk and no swap or other jobs. It passed with 512
warnings and zero errors. Deferred the test at 100 percent CPU after
the build. The new preflight reported 0 percent, free RAM 8,873 MiB,
54 MiB swap used, 12.1 GiB free disk and no active jobs. All 721 focused
tests passed. The checkout and test output were removed and the worker
released.

Rechecked the API 36 lab at 420 dpi, default font size and portrait.
The controller had 32 CPUs, load 1.71, 41,161 MiB available RAM, 157 MiB
swap used, 316 GiB free disk and no dotnet process. Verified the CI archive
from 52991949653 at 1e6e5724 against the 6f70a30c tree. The x86_64 APK
SHA-256 was 6be81c1245ff2791c9b41e99274d4ee24d8c494262f389afcfeff1f4373d4671.

Invalid Save showed a localized error. Saving and then clearing the only
custom profile disabled Connect. The first server added through Quick Add
appeared immediately and survived relaunch. A new valid custom profile
stayed selected while adding a second server. Clear then required an
explicit choice among the saved routes. The second choice persisted through
a restart, duplicate rejection and failed subscription refresh. The retry
message was explicit. Home was disabled behind the sheet and focus returned
to Add. The manual list showed the correct singular and plural counts in
Russian. Manual update check from Advanced reported the current version.
No fatal signal, unhandled exception, ANR or Back handling error was found.

Follow up on the enabled accessibility ring when Connect is disabled,
the duplicated name of an unnamed custom profile and the empty editor's
long placeholder. Recheck the ring on a clean profile and after selecting
a server. Preserve disconnect, access to the editor and QR input.

The normal-size accessibility audit found a second enabled Home menu and
Connect actions behind Advanced. Keep the active page independent from
the hidden one and explicitly restore Home on Back or rebuild failure.
The overview also identified a 26 dp connection button, 26 to 31 dp
JSON controls, 40 to 44 dp Quick Add controls and two indistinguishable
Delete actions. Increase the touch area for these actions. Use semantic
buttons for named subscriptions and keep the labels available to assistive
tools. Verify narrow layout separately from normal-size device input.

With the real Gboard IME selected on the lab, typed a test draft on the
on-screen keyboard. Both actions were visible above the keyboard. The
first Back dismissed the keyboard and kept the sheet and text. Granted
one-time virtual camera access, opened the scanner and cancelled. It
returned to the draft with the same text. Invalid Add showed a localized
message and allowed editing. No QR payload was captured.

The macOS 15 hosted job for 6f70a30c expired twice without a runner.
GitHub reported capacity constraints on both attempts. Retried only the
unassigned job. All 18 checks passed without skips or tolerance on the
third attempt. Use the same coverage for the final accessibility changes.

## Android accessibility verification

All 18 checks passed for 84557ee9. The emulator and Linux artifacts were
bound to the same tree (merge ec108d5d). The Linux test records contain
6,384 general and six isolated passes, 135 not executed. The 17 screenshot
tests were separate. All 28 captures were available. Of those, 23 matched
the prior captures byte for byte. Reviewed all five changed images in
English and Russian, including the bottom of the public controls and the
menu. No displaced controls were found.

The Release x86_64 APK ran on the dedicated API 36 emulator at its original
display and text size. On a clean profile both connection actions were
disabled. Home disappeared from the accessible tree on Advanced. Switching
English to Russian and switching to the dark theme kept the editor open.
Back returned to Home. The JSON editor, Quick Add and the populated
subscription page had zero reported accessibility issues in the tool,
down from 17, four and 28 respectively. The audit estimates accessibility
from the Android view tree. It does not exercise a live screen reader.

The unnamed custom profile retained its selection after two manual saves
and a failed feed refresh. Clearing it disabled both actions until an
explicit selection. The two subscriptions had distinct actions. Cancelling
an inline edit, opening the manual list and choosing the second server
worked. The selection and both enabled connection actions survived restart.
No tunnel was started on the emulator.

One related empty-field problem remains on the ordinary Home screen.
The protocol list produces a horizontal bar before the user types.
Shorten the examples on Android while keeping every parser and the
desktop labels intact. Also keep private subscription addresses out of
the summary. Use the host and server count. Preserve the actual address
in the editor and storage. Repeat the normal-size checks after the fix.

## Accepted interface changes

PR #901 passed all 18 checks on c187ae75 after two macOS 15 queue
timeouts. The final attempt ran on a hosted Mac. Both the test merge
a8d44ac5 and accepted main dc15d3b0 have the same tree as that head.
The Android x86_64 APK from run 52999742553, artifact 18344896234, had
SHA-256 16158bab1199090e6e842ee5f96ecd75865ab4ff8c552cb637b8a29e2ea260f6.
The archive matched the published CI digest.

At 420 dpi in portrait with the default font scale on the API 36 lab,
the empty link hint fit the field. Home in Russian and English, JSON,
Quick Add, Servers and Subscriptions had no reported accessibility issues.
The collapsed subscription exposed the host and count. Only Edit showed
the full synthetic address. Cancel hid it, and removing the subscription
kept the explicitly selected manual server. Invalid input showed the
error from the status action. No VPN was started by adding a server.
The lab exercised the Android view tree, not TalkBack, a real QR code
or an ARM64 device.

### Main verification

All 13 checks passed on the accepted commit
`dc15d3b0a3b3902180ddb6a90101d733e24018c3`. Run 53014497393 used the
allowed SDK patch 10.0.405. The Release solution built on a four-CPU
Linux worker with load 1.36, 14 GiB available RAM, no swap use or other
builds and 87,852 MiB free disk. Test records contained 6,385 general
and six isolated passes with 135 cases not executed. Three packaged
child checks and 17 screenshot cases passed separately. All 28 images
were present. Of these, 23 matched the reviewed PR captures exactly.
The other five showed small differences in shades or chevron positions
without displaced controls.

The four hosted Windows workers each had four CPUs, 1 to 4 percent
load, at least 13,923,372 KiB free RAM, no pagefile use and at least
150,465 MiB free disk. They passed 141 report, 210 archive, 51 reload
and 6,165 other cases with 58 skips. These counts exclude the separate
desktop screenshot suite.

## Follow-up on the screen inventory

- Branch: dsh/atlas-2542-20261231
- Base: dc15d3b0a3b3902180ddb6a90101d733e24018c3
- Goal: keep the topmost interaction reversible and the current choice
  understandable at the normal and enlarged system text sizes.
- Preserve the selected DNS strategy, saved credentials, manual servers,
  subscriptions and app choices on Back, Cancel, rotation or stale actions.
  Keep the platform's system text size and physical Escape behavior.
- Check the Release Android package and the dedicated API 36 emulator,
  narrow desktop interaction in both languages, and the accepted revision
  on CI. Verify release files and update boundaries before promotion.
- Recovery: revert the affected change through a PR. Leave the first tag,
  previous stable and user data intact. Use a new candidate for fixes.

The private inventory covers 124 UI states, not 124 live product screens.
It distinguishes 76 live states, 35 component or test cases, two archival
cases, six code-only paths and five hidden sections. Of the 113 illustrated
cases, 28 fit, 50 require scrolling, 12 lose information in at least one
variant and 23 need a targeted check. This is an expert review, not an
error rate. Source images and private deployment addresses stay local.
Do not apply observations from the separate Omarchy panel to the client.
Two high-impact panel observations concern ambiguous status on service
loss and indistinguishable filenames near delete actions. The service was
simulated and no actual loss of connectivity or data was established.

The 2.54.1 Linux capture of the narrow public filter predates #901.
The current headless image has a clear checkbox. Check both the square
and its label with an empty list and with a result. The old update banner
capture does not establish a current overlap. Reproduce the actual offer.
The unlocated tooltip is still unconfirmed. Avoid changing routing,
consent decisions or the external service based on the review.

### Proposed changes and verification targets

Keep the native cancellation area independent of the scrolling title,
consequences and final removal button. Reuse the visible subscription row
label. Keep the existing identity, revision and tap checks. Let system Back
dismiss the DNS popup on dispatch and physical Escape dismiss on key-down.
At larger text sizes let the tab bar scroll and bring the active tab into
view. Hide empty column headers and irrelevant selection guidance. Do not
change which public results qualify for use. In the desktop app wrap the
update action and rule guidance, size the server form to its labels and
describe rule order as implemented by ApplyCustomRules.

Checked XML parsing, source references and whitespace before submission.
Behavioral acceptance requires exact-head CI and device checks. No new
release tag is authorized by this record alone.

### Review of PR #902 at 004e90b6

All 17 checks passed with no tolerances or pending jobs. The test merge
1293ce30 had the same tree. Verified both artifact digests. The desktop
archive from run 53029785910 held 28 images. The five differences from
the first candidate concerned the populated public results, the English
and Russian menu, and a populated subscription. The filter square and
label both toggled the setting with zero and one result in each language.
A partly visible row above the filter is the top edge of its own scroller.

The x86_64 Release APK from 53029785945 had SHA-256
de1b6503ce6e567e83c31d09bece4243dfb7ba7f1320f8debf0ead5b59550c80.
On the API 36 lab, system Back dismissed only the open DNS list, kept
the selected strategy and returned Home on the next press. Repeated twice.
Cancel kept a synthetic server across restart. At font scale 3.2, Cancel
was visible both before and after scrolling to the destructive action.
The font scale was restored. With normal text all five navigation labels
fit. With enlarged text the labels can be reached by scrolling.

The enlarged heading repeated the warning and split a word. Shorten it
without shrinking text. Keep the menu explicit, name what is removed
and what stays, and make the result equally clear. Cover the empty rule
reader, public key field, manual update action and update notice with
isolated English and Russian interactions. Use the usual 520 by 820
window as well as a constrained 380 by 520 window. Do not fetch a real
update or install it in a UI test. Check the message, consequence and
action after the update offer changes the available height.

### Follow-up on the removal boundary and compact navigation

At 51e13772 all 17 checks passed. Verified 42 desktop captures in
artifact 18356909718 from 53033228989 against the CI digest and merge
tree 3a20dd00. The key field and its label fit at 520 by 820. At both
sizes the reader, manual update button, keyboard-triggered update offer
and install action were readable in both languages. The offer was a test
fixture. The 380 by 520 transition from a scrolled reader to Updates
started partway through Updates and hid the channel controls. Return
to the top on a section change, but leave in-section scrolling intact.

At 004e90b6 the native confirmation on a manual list claimed that a
provider could restore its contents. Cancel kept the synthetic row.
Separately, the menu reset preserved the same row after relaunch. The
standalone store and the Manual list are different. Describe both
operations without changing storage. Cover keeping both lists and
removing only the requested one. Keep the existing stale-edit checks.
The API 36 lab controller had 32 CPUs, load 6.21, 42,615 MiB available
RAM, 3,257 MiB swap used, 298 GiB free disk and no competing build.

A 520 px tall shell cannot fit all six editor fields below the original
minimum list height plus fixed controls. Exercise opening, scrolling,
keyboard focus, closing and resizing with isolated data. On short
displays give the editor the space normally shared with the list and
keep the close button in view. Leave the normal combined view intact.

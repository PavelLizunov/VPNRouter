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
   covered below. Verify published Windows builds on the selected guest.
6. Characterization - no mechanical split. Rule enumeration was measured
   against the accepted baseline and resource cleanup checked.

## Outcome

Base CI passed all 15 checks. PR #900 merged after 19 green checks.
PRs #901 and #902 merged after the interface and Android checks below.
The previous public stable was v2.54.1. See the [release results](#release-results).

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

### Accepted follow-up and release checks

PR #902 merged as bab96bfe. The accepted commit and the tested merge
d8630527 share the tree of 72c1ad68. All 17 head and 13 main checks
passed. The lead reviewed the final interface changes without a separate
independent review.

Run 53034852257, artifact 18359585150, supplied the x86_64 APK with
SHA-256 b95b79103732f9cd396386f4311e04e4b4424269a4cc15643839752004397186.
CI signs these lab APKs with ephemeral test certificates. The isolated
API 36 lab was reset between incompatible builds. The host had 32 CPUs,
load 3.00, 43,605 MiB available RAM, 3,251 MiB swap used, 298 GiB free
disk, platform tools 37.0.3 and no competing build.

Back preserved the DNS strategy, then returned Home. At the normal font
size the manual and subscription prompts named the correct rows. Cancel
preserved the manual server across relaunch at font scales 1 and 3.2.
The title fit without broken words. Confirming reset kept both lists
after restart. Deleting the first manual row left only the subscription.
After adding a manual server again, deleting the subscription kept that
server after restart. A failed subscription stayed available to retry.
The lab remained disconnected and the final font scale was 1.0.
These were emulator and accessibility-tree checks. Physical TalkBack and
an ARM64 installation are separate scenarios.

Run 53036779432 used SDK 10.0.405, allowed by global.json. Linux had
four CPUs, load 0.06, 14 GiB available RAM, no swap use or other build
and 87,558 MiB free disk. The Release build passed along with 6,388
general and six isolated tests. There were 135 skips, three separate
packaged-process tests and 23 passing desktop capture tests. Compared
with PR artifact 18359570097, 35 of 46 captures matched byte for byte.
The other 11 pairs differed in shading or the rotation of a chevron.
No text or control moved. Four hosted Windows workers built the Release configuration
and passed 141 report, 210 archive, 51 reload and 6,168 other cases with
58 skips. They had four CPUs, load 1 to 4 percent, at least 13,966,516
KiB free RAM, 225,073 MiB free disk and zero pagefile usage.

Published packages were tested in the Windows 11 guest selected for
this release. The earlier WINBRAT checks above cover development builds.
The release checks below identify the actual test platforms.

The private inventory was checked against the original list of routes.
It retains 124 states and 35 sequences across the desktop app, the separate
Omarchy panel and Android. Of those, 113 have at least one frame. Six
system or external states have only code-level evidence and five entries
are hidden. The 1,361 distinct images decode. The report has 1,440 frame
references. Ten states were rechecked with 35 images including a separate
subscription prompt and the reset dialog in both orientations. The source
set mixes builds and simulated providers.
Network checks ran separately. The public report omits images, test-only
identifiers and private URLs.

For the r2 build the Mac mini had 10 CPUs, load 1.09, 63 percent
free memory, 1,140 MiB swap used, 6,450 MiB free on the build volume,
.NET 10.0.404, macOS SDK 26.5 and no competing build jobs.

On the Android 16 test emulator, rotation to 2400 x 1080 kept the
reset warning and both actions visible at font scale 1.0. At 3.2 the
title, first line and Cancel were visible. Scrolling exposed Delete
while Cancel stayed in place. Cancelling preserved the synthetic server
in both runs and after relaunch. Font scale 1.0 and 1080 x 2400 portrait
were verified after this check. No traffic was routed on the emulator.

## Final release handoff

Branch dsh/release-2542-handoff-20270101 updates the source version
after the stable checks. Both r2 and stable use the unchanged tree at
`bab96bfe8a7c74d94ff986efe9dcb1418f205d7b`. Official packages stamp the
tag. The separate Arch build uses the source default, which RouterBackend.cs
reports. Match the default to the exact stable stamp and verify the
follow-up in CI. Update the release summary, README links, installation
notes and build examples. Revert this follow-up through a checked PR
if needed. Leave the published tags and the separate Omarchy channel
untouched.

The release checklist also found the existing ANDROID-TEST-CATEGORIES
issue in 21 of 25 Android test files at bab96bfe. Add only the class
category to the affected tests. The three Avalonia interaction fixtures
use UI. The other 18 use Unit for host-side logic with isolated inputs.
Keep test cases, assertions, the CI selection rules and the methodology
checker intact. Compare each file with the base after removing its new
attribute. Recheck all 25 categories and the full methodology report,
then confirm test discovery and results on the PR. This metadata can be
reverted without affecting installed packages or the published release.

The handoff matched the release stamp byte for byte. All 25 Android
classes have one category each, 22 Unit and three UI. Removing only each
new attribute recovered the base files byte for byte. The test selector
uses fully qualified names. The unmodified methodology check dropped
from 21 failures to zero. Its two warnings concern the age of the Android
methodology document. The defect check found no open P0 or P1 entries.
The PR records the CI result for the follow-up revision separately.

The private report links each of the ten rechecked entries back to its
original review and vice versa. A 17-page supplement includes 35 distinct
images and a separate assessment against the five criteria for each
rechecked screen. The eight-page Windows supplement compares seven
screens in r2 and stable. All 1,368 entries in the offline archive matched
their source files. Layout checks covered the main report at six widths
from 320 to 1,440 CSS pixels, the first supplement at seven widths from
320 to 1,330 and the Windows measurements at six widths from 320 to 1,330
with the details open and closed.

## Release results

- [v2.54.2-r1](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.54.2-r1) at `dc15d3b0a3b3902180ddb6a90101d733e24018c3`, release 505697166, published 2026-12-31T18:47:46Z.
- [v2.54.2-r2](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.54.2-r2) at `bab96bfe8a7c74d94ff986efe9dcb1418f205d7b`, release 505831398, published 2026-12-31T22:38:04Z.
- [v2.54.2](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.54.2) at `bab96bfe8a7c74d94ff986efe9dcb1418f205d7b`, release 505911950, published 2026-12-31T23:17:39Z.

| Check | r1 | r2 | 2.54.2 |
| --- | --- | --- | --- |
| Linux | [53015699600](https://github.com/PavelLizunov/VPNRouter/actions/runs/53015699600) | [53037578339](https://github.com/PavelLizunov/VPNRouter/actions/runs/53037578339) | [53051700047](https://github.com/PavelLizunov/VPNRouter/actions/runs/53051700047) |
| macOS packages | [53016206819](https://github.com/PavelLizunov/VPNRouter/actions/runs/53016206819) | [53038007591](https://github.com/PavelLizunov/VPNRouter/actions/runs/53038007591) | [53051695631](https://github.com/PavelLizunov/VPNRouter/actions/runs/53051695631) |
| Android | [53015707237](https://github.com/PavelLizunov/VPNRouter/actions/runs/53015707237) | [53037584110](https://github.com/PavelLizunov/VPNRouter/actions/runs/53037584110) | [53051703772](https://github.com/PavelLizunov/VPNRouter/actions/runs/53051703772) |
| Android integration | [53015718677](https://github.com/PavelLizunov/VPNRouter/actions/runs/53015718677) | [53037594531](https://github.com/PavelLizunov/VPNRouter/actions/runs/53037594531) | [53051710557](https://github.com/PavelLizunov/VPNRouter/actions/runs/53051710557) |
| Windows packages and update | [53015725309](https://github.com/PavelLizunov/VPNRouter/actions/runs/53015725309) | [53037600158](https://github.com/PavelLizunov/VPNRouter/actions/runs/53037600158) | [53051713927](https://github.com/PavelLizunov/VPNRouter/actions/runs/53051713927) |
| Regression suite | [53015712225](https://github.com/PavelLizunov/VPNRouter/actions/runs/53015712225) | [53037589324](https://github.com/PavelLizunov/VPNRouter/actions/runs/53037589324) | [53051706933](https://github.com/PavelLizunov/VPNRouter/actions/runs/53051706933) |
| Draft integrity | [53019524039](https://github.com/PavelLizunov/VPNRouter/actions/runs/53019524039) | [53039557711](https://github.com/PavelLizunov/VPNRouter/actions/runs/53039557711) | [53054016132](https://github.com/PavelLizunov/VPNRouter/actions/runs/53054016132) |
| Published integrity | [53019805034](https://github.com/PavelLizunov/VPNRouter/actions/runs/53019805034) | [53049697675](https://github.com/PavelLizunov/VPNRouter/actions/runs/53049697675) | [53054282057](https://github.com/PavelLizunov/VPNRouter/actions/runs/53054282057) |
| Pages and APT | [53019804899](https://github.com/PavelLizunov/VPNRouter/actions/runs/53019804899) | [53049697633](https://github.com/PavelLizunov/VPNRouter/actions/runs/53049697633) | [53054282091](https://github.com/PavelLizunov/VPNRouter/actions/runs/53054282091) |
| Strict checks before / after | 15 / 17 | 15 / 17 | 15 / 17 |

All 18 published files for each tag matched the draft and the nine
downloaded packages matched their SHA-256 files. Both Windows ZIPs
contained the True Split bundle and its verified driver manifest.
The Android application ID and production signing certificate matched
the expected values.
The signed manifest version codes increased from 205400199 in 2.54.1
through 205400201 and 205400202 to 205400299. A physical ARM64 upgrade
remains untested.

| Windows 11 on Omarchy | Deployed cycles | Update path | Updated cycles | Classified entries per pair | Final bounded log entries |
| --- | --- | --- | --- | --- | --- |
| v2.54.2-r1 | 2 | v2.54.1 to v2.54.2-r1 | 2 | 130 / 137 | 271 |
| v2.54.2-r2 | 2 | v2.54.1 to v2.54.2-r2 | 2 | 129 / 139 | 544 |
| v2.54.2 | 2 | v2.54.2-r2 to v2.54.2 | 2 | 129 / 139 | 817 |

Each real update finished the helper, relaunched the requested version
and consumed the receipt. All 12 cold cycles passed. Probes confirmed
HTTPS and UDP at 20, 64, 512, 1200 and 1392 bytes through the tunnel.
The cycle logs contained no lifecycle errors, unknown errors or fatal entries.
The two-hour log windows can overlap and must not be added together.
Cleanup removed the baseline downloads and left no active core or tunnel.

The two signed APT indexes and Android landing pages selected 2.54.1
during preview and 2.54.2 after the stable release. Homebrew notification
[53054282083](https://github.com/PavelLizunov/VPNRouter/actions/runs/53054282083) triggered [tap run 53054296341](https://github.com/PavelLizunov/homebrew-vpnrouter/actions/runs/53054296341).
The cask version and DMG digest matched. Windows and Linux packages
are unsigned. The macOS app has no Developer ID signature or notarization.
Keep the previous stable and copies of settings, profiles and subscriptions
for recovery. The separate Omarchy release channel was not changed.

### Release test environment

For each tag the temporary verifier checked the guest identity, console
and source revision before deployment or UI interaction. It checked
the Mac screenshot test result for the same tag and commit, compared
the public release inventory with the downloaded files and ran the
Windows lifecycle checks. The guest had eight logical CPUs and ran PowerShell 5.1 and
Git 2.56.1, with no build workloads. These runs used the owner-selected
Windows 11 guest on Omarchy. The repository verifier still targets WINBRAT.

| Tag | Guest CPU load | Free memory | Pagefile used | Free disk | Mac captures and tests |
| --- | --- | --- | --- | --- | --- |
| v2.54.2-r1 | 12% | 12958 MiB | 0 MiB | 10.88 GiB | 28 images, 17 tests |
| v2.54.2-r2 | 2% | 12889 MiB | 0 MiB | 9.99 GiB | 46 images, 23 tests |
| v2.54.2 | 2% | 12817 MiB | 0 MiB | 8.55 GiB | 46 images, 23 tests |

Guest figures are the highest CPU and pagefile use and lowest free RAM
and disk across preflight readings. The separate visual checks ran
on the ten-core ARM Mac with SDK 10.0.404, macOS SDK 26.5 and no other
build jobs. The two later capture runs used private storage on the
external SSD. The stable macOS packages came from the hosted build.

- v2.54.2-r1 had load 1.32, 63% free memory, 1140 MiB swap used and 6435 MiB free on the test volume.
- v2.54.2-r2 had load 1.14, 62% free memory, 1140 MiB swap used and 214502 MiB free on the test volume.
- v2.54.2 had load 1.35, 61% free memory, 1140 MiB swap used and 214501 MiB free on the test volume.

On a 1280 by 800 display, the app opened at 520 by 713. In r2 and
stable, the populated subscription form needed a scroll after expansion.
The URL field and Add button moved from y=714 to y=632 relative to the
window. The filter changed twice and returned to its original state.
The update check showed the installed version. History opened and
closed. Home returned to Connect. The report window and first wizard
step opened from the menu. The close controls fit their own windows.
Windows UI Automation reported the positions of selected controls. The
test invoked the controls without capturing the live desktop, sending
reports or changing provider data. Pointer input and screen-reader
output remain untested on this guest.

The guest was powered off after testing. All eight storage files,
including the disk and UEFI variables, matched the pre-boot copy by
SHA-256 after restoration. The temporary copies were removed.

### Stable package checks

The stable test counts matched main with SDK 10.0.405.
Linux passed 6,388 general and six isolated tests, three packaged-process
checks and 23 capture tests. There were 135 skips. The four Windows jobs
passed 6,570 tests with 58 skips. The Windows update job verified file
replacement and the install receipt. The Linux job launched all three
desktop packages on Ubuntu 22.04. Both APT sites served the same
70,398,930-byte Debian package as the GitHub release. The largest glibc
symbol requirement observed across 18 files in the tarball was 2.27.

The hosted Mac build passed the privileged helper checks. The Apple
Silicon archive targets macOS 12. The executable minimum versions were
checked separately from the launch target. Android 6 passed the launch
check and Android 9 and 14 passed the split-tunnel leak tests in CI.
The downloaded ARM64 APK verified with v1, v2 and v3 signatures and
the pinned production certificate. Its frame bridge has 16 KiB segment
alignment. The interaction checks above used a separate Android 16
x86_64 emulator with a test certificate.

On the Mac, 35 of the 46 stable test images were byte-identical to r2.
The other 11 pairs differed in the shading of the controls or the angle
of a disclosure arrow. All text and control positions stayed in place.
These are images of isolated source fixtures. The version displayed in
the installed application was checked separately on Windows 11.

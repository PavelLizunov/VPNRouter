# Desktop performance, second cycle

- Owner: VPNRouter desktop performance
- Branch: dsh/perf-desktop-cycle-2
- Baseline: 4f0c919d8b3fa78acbd8851a4072e14d009c674a, merged PR #886
- Roadmap: measured improvements to launch, storage and CPU
- Risk: medium to high. The country lookup is also compiled into Android.
- Rollback: revert this change with its resource pair and reader together.
  Preserve old user files, installation backups and settings.

## Why

The first cycle improved idle polling but saved less than one percent of the
installed files. Measure the next bottlenecks against the merged first cycle,
with a separate accounting for installed bytes, data and working memory.

## What

Inspect desktop initialization in Program, App, MainWindow and its view model.
Examine BundledServerIpCountry, the two bundled DB-IP tables, their generator,
FreeConfigsPage, its cache and resources. Optimize only confirmed costs.
Keep all ranges, unknown gaps, explicit country precedence, manual selection,
offline lookup, existing cache compatibility, rollback and startup ownership
checks. Preserve the user's routing policy, including while recovering an
incomplete app list. No changes to consent, telemetry, OS settings,
system compression, release channel or the signed runtime.

The subscription refresh also scans the entire list for each Naive row.
Check the display flags against the existing unprobed resolver with duplicate
names, explicit groups, single outbounds, repair pins and changed lists. Keep
actual outbound selection and live probe fallback intact.

Profile the Windows startup sequence with an isolated stopwatch build. Overlap
the cleanup checks only with independent shell and toolkit initialization.
Join before the application takes ownership, loads its view model, connects,
signals readiness or exits. Check the early failure path and preserve the
existing ordering and reservation inside cleanup.

Exercise missing and empty desktop process lists, manual removals and bypass
edits before catalog recovery. Verify completed and cancelled search results
survive reopening a previously created saved list. Keep the pool separate
from explicit deletions. Record any findings in the ledger before edits.

Time a 50-result search with 1000 existing rows. Count display rebuilds when
the saved list is hidden, revealed mid-search and already visible. Check that
the first reveal, cancellation and completion have the right contents. Keep
legacy recovery, deletion during a recheck and write-failure feedback intact.

Compare the Windows read-only Zapret UI initialization paths. Scope snapshots
to one load. Do not change the installer, execution checks, user selections,
network activity or package directory permissions. Profile the final build
again after the paired trial if the Windows path changes.

Prototype lazy construction of the advanced navigation area. Account for the
first transition into advanced mode as well as the initial window. Exercise
initial subscription selection, tab changes, compact mode, localization,
re-entry, data context changes and inactive page release. Discard the trial
if it does not justify the cost.

Check the cost of constructing the optional assistant panel for an ineligible
profile and of making it available later. Do not change eligibility, state,
prompts, disclosures, cancellation, undo or network requests.

Interrupt a search before the first verified reply and remove a row during
an individual recheck. Simulate a failed deletion write in both cases.
Check that the warning remains if the failure persists and that a retry
can save the current list if the path becomes writable again.
Deliver a delayed batch progress callback after cancellation. It must not
overwrite the final result, a write warning or the next search.

Independently check two further cases found in review. When a catalog
is damaged, add a VPN app before the remaining profiles can be read.
Keep the old active routes and the new choice across saving and recovery.
When one server is under verification, delete another and interrupt the
check. Preserve the earlier verdict on disk across cancellation, shutdown
and delayed writes. Check single and bulk verification and completed
results. Repeat the affected comparisons on the corrected code.
In particular, retain a saved custom category that is checked but absent
from the legacy active profile. An unrelated save must not introduce a new
route. An explicit selection in that category must not activate its siblings.

Check both the simple connection and the full to split mode switch during
deferred migration. Preserve a legacy group outside the simple defaults
through submission, saving and catalog repair. Close the app between two
bulk checks. A completed rejection must survive reopening and block apply,
while an interrupted server keeps its last completed verdict.

Compare new build warnings with the base and verify the extra guardrails
with one fault at a time. Exercise repeated simulated searches, replacement
of existing rows, cancellation and reopening. Sample managed memory after
collection and check that old display objects and cache temporaries do not
accumulate. Keep this separate from a live VPN soak test.

After the matched Windows measurements, try two independent connections
on the corrected build with the existing test profile. Use the fixed
verifier for the button, tunnel state, HTTPS, UDP, hold and disconnect
checks. Verify cleaned state and restore the original r3 files. Keep
traffic out of the launch samples. Do not change credentials, profile,
reporting or probe consent. Retain only sanitized counts and timing.

The short Windows samples gave mixed CPU results. After tunnel cleanup
and restoration, repeat the comparison in reverse order B/A/A/B with
three consecutive 32 second idle observations per launch. Use the same
two packages, worker and Opened milestone. Keep the two series separate
because they straddle the live connection check. Restore r3 again.

Check live updates with the actual search and saved lists bound to
the page. Select an existing saved server while a search is running.
Verify which row is selected at each update, after finishing and after
a tab switch. Do not connect to any server in this test. Time both
insertion and replacement with the view attached, separately from the
view model measurements.

The first attached trial showed both a lost selection and excessive
layout work. Compare a full rebuild, incremental changes in sorted order
and keeping positions stable during the scan. Include final sorting and
the final layout in the timing. Use the same search rows with a real
bound page. Verify final order, counts, selection, apply, replacement,
deletion and interruption. Keep routing and probing unchanged.

Compare the bound page directly to the merged first cycle as a separate
paired trial. Replace only the network phase with the same simulated
replies in both versions. Include each version's actual completion and
cache I/O. Compare the display and saved files after a batch, and sample
the cost of synchronous memory reclamation in an isolated experiment.
If skipping the cleanup retains too much memory, compare a single
compacting collection with the original two. Check repeated searches,
weak references, the attached list and the on-disk contents before
choosing. Keep graphics cache cleanup and the tray policy independent.

Check the source of the Windows disconnect guard independently of routing
list migration. Give one profile a blocking requirement and another a
process outside the simple defaults. Damage a third group. Compare the
submitted and saved sets during a simple start and a full to split change.
Check the merged profile and scanned process names with both a migrated
list and an older one. Retain the first-use default for a missing profile.

Exercise a prior exclusion of the same application, then add it back
manually while the catalog is incomplete. Check the route and the names
after filtering for disconnect protection on start and mode change.
Preserve unrelated exclusions, bypass choices and original casing.
Exercise the reverse operation and reloading the repaired catalog.

With two selected applications and a damaged sibling profile, add one
selected process to bypass, then delete the row or its custom category.
Repeat with the editor reloaded between operations. The include choice
must remain visible and effective, the removed bypass must disappear,
and repair must restore the original catalog without changing the route.
Check a deliberate removal from the VPN list separately.

Repeat the undo from the opposite editor after a restart. Confirm the
same behavior for an existing bypass when a different bypass group is
damaged. Remove the last shared custom application and check that no
hidden rule survives. Keep valid built-in rows available independently
of migration readiness. Keep unreadable profile choices recoverable,
including edits to custom additions and inactive groups.

With no completed migration, add a bypass category and remove it from
either editor, with and without a restart. Separate existing VPN decisions
from new bypass-only names. Check that deleting a new VPN category also
removes its last process after reloading. On first use, compare the selected
processes in an incomplete catalog with the profiles submitted at connect
and on a switch back to split mode. Check repair after each sequence.

Check the reverse sequence as well. Choose just one row in an inactive
category, restart and delete the category. A scanner copy must not
become an independent choice. Compare with a separately added app of
the same name. An unchecked bypass-only entry must stay out of an
enabled category's VPN scan. Use the normal settings writer and reader.

Measure eager versus deferred icon geometry parsing before changing
startup further. Use a single private executable with a runtime switch.
Check the entire first frame and the later cost of demanding every shape.
Retain the simpler code if this only shifts a small cost to first use.

## How

1. Compare storage layouts on an authorized worker using the existing tables.
   Check both address families independently and preserve the attribution.
2. Profile startup and recurring work using controlled synthetic fixtures.
   Use real Windows launches on the fixed worker when available. Separate
   measurement instrumentation from the uninstrumented A/B builds.
3. Exercise narrow layouts and unknown country codes. Verify all boundary
   changes and compare old and new persisted data behavior.
4. Review the exact change independently and record differences from baseline.

## Verification

1. Build - Release solution on the ARM Mac and matched Windows x64
   App, CLI, Core and Service packages on WINBRAT. No changes to the
   runtime or signing. Android Release compilation belongs to PR CI.
2. Tests - 984 passed and 13 skipped in the targeted set. Compare the
   complete run with an independent build of the exact base below.
3. Docs - checked the generator format, attribution, defect entries and
   scope of the product diff. The earlier Mac suite issues remain open.
4. Review - independent reviews of the country tables, cache, profile
   recovery, startup ordering, Zapret and saved rows informed the failure
   cases below. The final patch review is tracked separately.
5. UI - isolated renders, navigation, language changes, command bindings,
   assistant eligibility and first open. Matched real Windows launches.
6. Integration - compare offline results, cache compatibility, package size
   and CPU. PR checks are separate from these pre-push measurements.

## Outcome

PR #886 merged after 16 passing checks. Its reviewed fcf16baa and merge
4f0c919d have the same tree. All 13 checks on the merge passed. Use this
merge as the baseline, including the first round of idle improvements.
The Windows benchmark and tunnel build was 5a96a7a03e41914f34e1404d8dfa1bbb5fdebedb.
The test snapshot 6609c0b9a378a554a49a931b3c3f230cd896beaf only adjusts
the Windows process suffix expectation and records. The follow-up
aff34adc44ef67f87ee3925030e9612c8bb8d54a also reconciles old profile
exclusions during manual edits with an unavailable catalog. Snapshot
3b0bf0a55ba2f56599f12f8102b7da73d78d0d82 keeps explicitly saved routes
visible when a user removes a temporary bypass. The later snapshot
258c7bd83d51a7ae0d2198651909a7021eea36b6 preserves valid groups and
handles partial edits during recovery. The product and tests in
74b8296cceda086a5c23caa0015874e799bcdf3e also keep the ownership of
custom entries across restarts. The product and test snapshot
12dace37be17847a7290b0a4e2e27998106992be covers damaged catalogs,
different profile sources and an unavailable scanner. The product
and test snapshot 6dcd8268b134682a2e2c084ee7b57a72ed649215 also covers
individual selections, shared names, excluded patterns and static scans.
The product and test snapshot
cfa5d4ad409d14b545d881f373eeacea034f0e5c retains protection during
bypass and keeps custom entries in groups with no valid built-in rows.
The product and test snapshot
8c54c3e4408e53eea6dfe077155b5461ef28593a filters exact bypass names
after discovery, including repeated scans and scanner failure.
The product and test snapshot
2e11603a48b5841f0b29e1bdee66634378d8eaee retains selected discovery rules
in bypass mode and protects matches from unrelated prior exclusions.
The product and test snapshot
9130df39edcc37f09c86addc7b5cf61409a9dbf7 retains the profile and manual names
for applications that start after connecting in bypass mode.
Snapshot bfbf1f923fb633fe4f59bf59ef2be8afbe77c526 also restores the guard
for individually selected apps in ordinary full mode. Product and test
snapshot b1bcb3103720e33f0fb1473106cb979e1303c71c covers checked manual
apps outside the catalog when the last named group is cleared.
Snapshot 4b03f8d3ab51744ebb991e8bc0f75f9fd2896f74 retains an existing
group's preferred disconnect policy. Snapshot
bed45f05cc9cf16f99fa59d951f5969e25c22aca includes merged PR #887
(08a245657cd9c6564475451a48a88923cf51bf3c). The six files from #887
only change test preparation tools, their ignore rules and records.
All 12 checks on its merge passed. The measurement baseline remains #886.
Snapshot eaa0b7cff11b478ac9d59441f3cbd8382ccadf91 has the same product
with an isolated test startup fix and updated records.
Snapshot de873e7a656030dc3af3b9ec0b0b9b557fec20b6 retains the preferred
source's guard for checked standalone apps without restoring groups.
The Windows measurements below
predate these recovery fixes. They are separate from builds with timing
instrumentation or fault injection.

### Windows desktop comparison

Compare 4f0c919d (A) and 5a96a7a0 (B) on WINBRAT. Both use the same
self-contained win-x64 Release publish. Check out the exact revision, build
the App, CLI and Service projects and replace the same seven binaries in
two private copies of the verified v2.54.1-r3 ZIP. Check product versions,
binary hashes, 292 archive entries and the resulting ZIP digest.

Use the fixed verifier with one existing profile, no tunnel and no OS cache
flush. Run A/B/B/A/A/B/B/A, then restore r3 and exclude the restore. Time
from process creation to the success record in Opened after window sizing.
This excludes the launcher and first input. Measure desktop process CPU
separately over the first eight seconds and from 15 to 47 seconds.

| Metric | 4f0c919d | 5a96a7a0 |
| --- | ---: | ---: |
| Median launch, ms | 3040.655 | 2847.110 |
| Median CPU at 8 s, ms | 4718.750 | 4804.688 |
| Total idle CPU in four 32 s windows, ms | 343.750 | 484.375 |
| Median private bytes at 47 s | 99657728 | 99491840 |
| Installed app directory, logical bytes | 181315371 | 176293163 |
| Lab ZIP, bytes | 76547243 | 72591974 |

In time order within each group, the four samples were as follows.

| Metric | A | B |
| --- | --- | --- |
| Launch, ms | 3047.89, 3033.42, 3070.34, 3018.49 | 2857.55, 2836.67, 3108.98, 2833.77 |
| Startup CPU, ms | 4828.12, 4515.62, 4750, 4687.5 | 4750, 4843.75, 5953.12, 4765.62 |
| Startup CPU endpoint, ms | 8021.61, 8008.61, 8006.31, 8007.21 | 8006.25, 8018.5, 8000.8, 8006.66 |
| Idle CPU, ticks | 7, 8, 4, 3 | 6, 6, 11, 8 |

One tick is 15.625 ms. These small idle totals cannot characterize a busy
tunnel or a long session. The lab ZIP is for matched comparisons only.
The verifier confirmed the original seven files, one idle r3 window, no
core and no TUN after restoration. Removed only the private test files.

The full r3 reference archive was checked against the recorded SHA-256.
Its 290 app files total 182024491 bytes. The 283 unchanged app files in
both lab packages account for 166998827 bytes, including 52039168 for
sing-box.exe and 63021992 for files beginning with System. The remaining
seven files are the App, CLI and Service executables and their managed
assemblies, plus Core. The cost of the runtime and the VPN engine therefore
dominates the installed size. The new tables and the removed flag font
reduce the cost inside the app assembly. No runtime libraries were stripped.

### What changed in Windows

The median launch fell by 194 ms (6.4%). Three B launches beat every A
launch. Keep the slower third B launch in the comparison. The app directory
shrank by 5022208 bytes (2.8%) and the lab ZIP by 3955269 bytes (5.2%).
Neither startup nor total application size improved by a factor of two.

The median startup CPU increased by 86 ms (1.8%). Private memory was
165888 bytes lower (0.17%). Both ranges overlap. The idle CPU total
increased by nine ticks or 141 ms, about 0.11% of one core over 128 s.
A preliminary comparison on 8a94f1cf measured 3064 vs 2838 ms to launch,
but 117 ms less startup CPU. An earlier build 24e5eb74 used 3.4% more
startup CPU than its paired control. Keep the trials separate.

### Two Windows tunnel cycles

Between the two series, use the fixed verifier on 5a96a7a0. Verify the
deployed binary's full revision as well as the short trial label.
Both button-driven connections passed, including HTTPS via the tunnel
and UDP at 20, 64, 512, 1200 and 1392 bytes. Both remained connected at
the end of the 30 s hold, then disconnected cleanly. The two cycles took
181 s in total. The lifecycle and log checks reported no classified errors.
Restore r3 before the second comparison.

| State | Combined working set, MiB | Handles | Threads |
| --- | ---: | ---: | ---: |
| Initially idle | 183.3 | 772 | 41 |
| Connected, first | 281.6 | 1464 | 69 |
| After first hold | 265.6 | 1448 | 60 |
| After first disconnect | 221.0 | 1015 | 42 |
| Connected, second | 280.4 | 1538 | 75 |
| After second hold | 271.8 | 1498 | 63 |
| After second disconnect | 215.5 | 1039 | 42 |
| Final idle check | 202.6 | 1047 | 42 |

There was one GUI process throughout and one core only while connected.
Handles and working set ended above the starting values. Two connections
cannot establish a leak or bound long-term growth. A longer repetition
would be needed to distinguish one-time initialization from accumulation.

### Second Windows CPU comparison

Keep the same packages. Reverse the order to B/A/A/B after the tunnel
trial and take three consecutive 32 s intervals starting at 15 s. Each
launch contributes 96 s of idle time. Exclude the final r3 restoration.

| Build | Launch, ms | CPU at 8 s, ms | Endpoint, ms | Idle ticks by interval | Private bytes at 111 s |
| --- | ---: | ---: | ---: | --- | ---: |
| B | 2949.07 | 5062.5 | 8016.81 | 5, 4, 4 | 99741696 |
| A | 3067.93 | 4890.625 | 8009.82 | 1, 5, 2 | 101040128 |
| A | 3048.39 | 4671.875 | 8003.85 | 6, 6, 7 | 100429824 |
| B | 2869.71 | 4750 | 8010.36 | 8, 4, 9 | 100081664 |

Median launch fell from 3058.16 to 2909.39 ms (4.9%). Median CPU at 8 s
increased from 4781.25 to 4906.25 ms (2.6%). Idle CPU increased from
421.875 to 531.250 ms over 192 s, a difference of seven ticks or 0.057%
of one core. Median private memory fell from 100734976 to 99911680 bytes.
The two reviewed-build comparisons both found a modest wall-clock gain
and higher measured process CPU. The observed idle difference is small
in absolute terms. Do not claim a general CPU saving or a steady-state
rate from these samples. The fixed verifier confirmed the original seven
r3 hashes, idle state and clean shutdown of the VPN core. Removed the
private test checkout and released the worker.

### Offline country data and cache

Use the bundled November 2026 DB-IP Lite data. No network resolver was
introduced. Convert the original two tables into sorted start transitions
and reconstruct each old interval. The IPv4 input had 362984 intervals and
IPv6 had 369794. The generated resources contain 362997 and 369797 transitions
including gap markers. The gzip sizes total 864183 bytes, down from 4428378.
The decompressed table payloads total 7893052 bytes, down from 16202836. The
extra bundled flag font cost 1474284 bytes. The two desktop cells now use
the existing ISO images and retain the text code and accessible description.

The isolated C# check matched all 1828576 boundary and mapped-address
lookups against the original tables.
The Python generator recreated both byte streams from the original data in
4.623 s with 30851072 bytes peak RSS on the Mac. The reader and its input
files ship together on Android and desktop. Keep both resources and the
reader from the same revision on rollback.

### Subscription display

Compare the unprobed display flag against the original resolver across 243
synthetic pools. Cover explicit groups, single-outbound restrictions, missing
and ambiguous matches, fallback by name, changed rows and duplicates. Keep
route construction, active probing and endpoint selection on the old path.
The two isolated runs used ef8ff839 and 049bb595. Each passed 19 checks with
one platform skip. Rows below measure a flag refresh on 1000 entries.

| Input | Baseline ms | New ms | Baseline allocated bytes | New allocated bytes |
| --- | ---: | ---: | ---: | ---: |
| 1000 VLESS | 0.0229 | 0.0067 | 16112 | 72 |
| 500 Naive and 500 Hy2, by group | 1.4099 | 0.0887 | 232112 | 47072 |
| 500 Naive and 500 Hy2, by name | 26.4128 | 0.3487 | 113923232 | 346992 |

### Saved servers

Measure the desktop handling of 50 preverified results with 1000 existing
rows. Each sample includes the final cache writes and cleanup. Exclude
network, initial loading and warm-up. Use five measured iterations per mode
on 51c96795 and f206f07c, without attaching the page. Require the count to advance immediately and
require every visible list and the file on disk to have the expected rows.

| Saved tab | Rebuilds before / after | Median ms | Median process CPU ms | Allocated bytes |
| --- | ---: | ---: | ---: | ---: |
| Hidden for the search | 50 / 1 | 11.961 / 5.178 | 12.054 / 5.301 | 4571888 / 549616 |
| Opened halfway through | 50 / 2 | 12.083 / 5.257 | 12.201 / 5.378 | 4574360 / 651720 |
| Visible throughout | 50 / 1 | 12.228 / 5.229 | 12.350 / 5.171 | 4576824 / 571896 |

The saved list remains authoritative even if explicitly empty. A missing or
quarantined file can migrate the legacy pool. A sharing failure leaves
loading pending and reports a retry. Failed writes retain a dirty snapshot
and show a warning. Remove and clear update the saved set immediately.
Late results cannot restore the deleted item during that search. A verified
batch flushes once on completion, cancellation, failure or disposal.

Seven independent faults in an isolated copy each failed the intended
test. They disabled sharing-error handling, post-quarantine migration,
suppression of a removed row, the normal flush, the disposal flush, the
failure flush or protection of an empty list. With no fault the five cases
passed. An additional isolated recheck fixture substituted a yielded
successful reply for real network access. All seven cases passed including
individual deletion, denied writes with retry, disposal and normal saves
for single and bulk rechecks.

### Bound lists and the server that will be applied

With the actual page attached on a3093529, a search response cleared the
visible selection. The command referred to a hidden row at completion.
The regression test on a19dbce3 passed a fake apply callback and received
the faster hidden result instead of the chosen saved entry. Later attempts
in the first exploratory fixture stopped at an assertion inside the
search callback. Discard those timings. Check the recorded selections
and assert outside the callback in the follow-up trials.

Keep the search and saved selections separate. Bind each list only to
its own item. Apply the active tab's current object, including any newer
measurements on the selected row. Clear an absent selection after a
removal. The first fix (730b12fe) preserved the choice on every arrival,
but inserting rows in sorted order still invalidated most visible cells.
Update ping and status in place during the scan and append new entries.
Sort by freshness and latency when revealing the list or finishing the
scan, including cancellation and failure. This keeps other rows in place
under the pointer during live updates.

Compare the same bound Avalonia page with 1000 initial rows at 520 by
720 on the Mac. Use a fresh process and the same fixture per build. After
one warm-up, alternate three insert and three replacement batches with
30 verified replies each. Drain UI work and update layout every time.
Include the final sort, cache writes, cleanup and last layout. Exclude
network, tab setup and final capture. Times are process CPU or elapsed
milliseconds. Allocation is cumulative across the process, not retained
memory. These are separate trials within the second cycle.

| Fixture | Median elapsed ms | Median CPU ms | Median allocated B | Selected row held |
| --- | ---: | ---: | ---: | ---: |
| 2f1b9956, full refresh | 524.93 | 759.94 | 300458292 | 0/180 |
| 1e84bf65, stable positions | 92.71 | 106.10 | 12091096 | 180/180 |
| f206f07c, final list update | 99.26 | 112.65 | 12094568 | 180/180 |

No server was contacted. The changed test checks the actual callback
argument, returning to search and deleting the selected row. Page trials
check both list controls and their backing selections. Seven further
cases on f206f07c covered success, cancellation, failure, reveal, deletion,
clearing and leaving the tab. Each checked a refreshed selection or its
removal and the resulting order on disk and screen, including stale rows
and ties. The only product difference between 1e84bf65 and the last
list trial is the removal of the unused per-item sort getter. Use one time
sample for the final sort.

### Bound page compared directly with the merged first cycle

Attach both lists and select the saved entry row4 before each
batch. Use the same dimensions, initial set of 1000 and mix of insertions
and replacements as above. Exclude network by injecting verified results.
Start the clock before the first of 30 replies. Stop after the last UI
update, including cache writes, collection and layout. The later check
of the rendered page and the file is outside the measurement. Ignore the
first trial (87f94d11 and 671f6821) because the baseline search list was
not reset. Require an empty search list and an active saved selection
at the start of every batch on both versions.

Run A/B/B/A/A/B/B/A on the ARM Mac. Each letter starts a fresh process
with one warm-up and six measured batches. Take the median within each
process, then the median of those four values per version. A is the base
with the fixture (31069c26). B is the new code with the fixture and
one compacting collection (fca41003). Do not combine these numbers with
the earlier trials within the second cycle.

| Metric | First cycle | Second cycle |
| --- | ---: | ---: |
| Elapsed per batch, ms | 424.79 | 93.56 |
| Process CPU per batch, ms | 660.10 | 105.86 |
| Bytes allocated per batch | 225776030 | 12175072 |
| Selection kept on arrival | 0/720 | 720/720 |
| Saved IDs and latencies match display after sorting | 0/24 | 24/24 |

The original saved file stayed behind the on-screen list. Its absence
from the write path made the old completion do less work. The new path
includes the saved file in the measured interval. These times describe
local processing of ready replies, not the duration of a network scan.

### Post-search memory

First compare the original two collections with skipping all post-search
reclamation in the new code (5ee1e4f2). Use four processes per policy.
Skipping saved about 10 ms but left 36.76 MB of managed memory immediately
after completion, up from 27.18 MB. Keep graphics cache cleanup and try
one compacting pass without the synchronous finalizer wait.

In fca41003 alternate the original and single-pass policies in
D/B/B/D/D/B/B/D order with the same bound fixture. Median cleanup
fell from 12.60 to 8.00 ms. Total elapsed fell from 99.36 to 95.53 ms
and process CPU from 114.30 to 106.25 ms. Immediate managed memory was
27176234 versus 27200058 bytes, resident memory 189247488 versus
189235200 bytes. Both policies kept the visible choice and disk contents
in all batches. Keep one pass. No changes to tray cleanup.

Repeat the separate unbound workload below twice per policy in D/B/B/D
order. Across 4000 measured searches with 1000 interruptions, every
reopened list retained the 1000 expected IDs. No sampled retired row,
list or temporary file remained at any block check. Managed memory after
test collection ranged from 3634008 to 3638136 bytes with two passes and
3634728 to 3642656 with one. In each process also allocate and touch a
temporary 16 MiB array before each of 30 further searches. All 120 weak
references to those arrays were dead at completion, without a test
collection. These are bounded synthetic checks, not a long-running soak.

### Startup and UI trials

The following intervals from the instrumented Windows baseline explain
where startup time went. These cover selected steps only. They include
initial compilation and can overlap work on other threads.

| Step | First launch, ms | Second launch, ms |
| --- | ---: | ---: |
| Orphan cleanup and firewall | 221 | 216 |
| Avalonia startup to framework callback | 632 | 633 |
| Desktop view model constructor | 504 | 488 |
| Main window creation and binding | 943 | 959 |
| Show to window sizing complete | 392 | 384 |

Inside the view model constructor on 55320b1e, the settings phases for
Zapret and related tools took 119 and 118 ms. Run cleanup concurrently
only with independent shell and framework startup. An isolated executable
using the actual startup sequence and fake operations passed on ordinary
return, early return and exception. Removing the framework join, failure
join or return join failed the matching scenario. No startup timing hooks
ship.

Group the read-only strategy and settings queries within each validated
package operation. Preserve the launch checks and the ability to select a
game filter before installation. Both editions passed isolated tests with
missing binaries, previous-directory recovery, locked version and IP list
files, changed state and distinct selections. No settings file changed on
read. The Mac fixture uses a test root and does not model Windows ACLs.

An isolated trial deferred advanced navigation until first use. The first
prototype could not resolve the template's names. The corrected prototype
passed both directions, compact mode, English and Russian, selection,
rebinding and inactive page release in ten fresh processes. Median time
to a rendered frame with 5 / 500 servers changed from 516.04 / 546.61 ms
to 513.06 / 548.01 ms. First entry into advanced mode took 114.58 / 110.85
ms instead of 104.11 / 104.80 ms. The small allocation benefit did not
justify the extra delay and complexity. Keep the existing navigation.

On f15880c8 test a single executable with eager and deferred icon geometry
in A/B/B/A order three times for each of 5 and 500 servers. Each of the
24 processes rendered a frame. The PNG digest matched across both modes
for each list size. Preparing only visible paths reduced parsing from
62 to 12 paths and saved 1.25 to 1.38 ms at the median. Access to all 65
parts took 0.54 ms instead of 0.11 ms afterwards. Median first-frame CPU
changed from 539 to 536 ms with 5 servers and 670 to 675 ms with 500.
Ranges overlapped in both cases. Keep eager icons. The trial switch,
test inputs and instrumentation are outside the product.

### Recovery and first use

Read a single validated default catalog for migration and editing. A
missing or incomplete catalog leaves migration pending. An unrelated save
preserves the legacy profile, exclusions and custom groups. Honor an
existing include list and an intentional last deletion. Keep bypass-only
additions out of the legacy include source. Four cases failed on the
earlier snapshot with missing or empty process arrays or edits during
recovery. They passed after the fix. Three isolated faults caused the
expected failures on invalid profiles, a null cache row and removal of
an owned temporary file after a failed replacement.

A normal cache read parses UTF-8 once and retains the versioned recovery
path for invalid or older input. Valid rows survive null entries. Use the
existing schema, an exclusive new temporary file and a rename on success.
On failure the old destination is left in place. A later save or disposal
can retry pending changes. Closing with a persistent write failure cannot
make those changes durable.

For an ineligible profile, defer construction of assistant controls until
an eligible source or an undo action exists. Keep observing subscription
changes. Compare fcdb5b8d and 1f24df25, five fresh headless processes per
size. Check eligibility, first availability, removal, re-entry, notice text
and reuse with synthetic data. No assistant request or report was sent.

| Servers | Frame ms, before / after | Process CPU ms | Allocated bytes | First eligibility ms |
| --- | ---: | ---: | ---: | ---: |
| 5 | 512.38 / 506.87 | 543.91 / 538.04 | 15634512 / 14694504 | 0.67 / 12.51 |
| 500 | 563.90 / 551.54 | 688.52 / 675.60 | 58304152 / 57388704 | 0.63 / 8.33 |

The roughly 0.9 MB allocation reduction moves a small one-time cost to
adding the first eligible subscription. Already eligible profiles pay this
cost during initial binding. The availability rules, consent, diagnostics,
undo and request cancellation remain the same.

Checked the search and saved lists in isolated captures at widths 380,
460 and 700 px. Both narrow layouts now give the endpoint the available
space and keep the country and latency columns separate. Flag visibility
uses the existing image source. Unknown values do not require a network
request.

### Interrupted write and late progress

Simulate an unwritable path by moving a known file aside and placing a
directory at its destination. At 886e9982 all four isolated combinations
of early search cancellation or a recheck finishing after a deletion,
with writes still blocked or newly available, failed. The cancellation
message hid the failure or the original file retained the deleted server.
Retry the dirty list independently of updating the pool. Keep the warning
if the retry fails. With the retry disabled the new regression test alone
failed, finding the removed row alongside the expected one.

At f3871489 a deferred TCP progress callback still overwrote that warning.
Use the current operation token at dispatch time for progress only. The
actual verified results continue to flush on cancellation. Hold a real
progress callback in an isolated synchronization context and deliver it
while live, after normal completion, after cancellation and during the
next search. Use a locally rejected test entry to avoid network access.
The isolated trial e2d03b7a passed 23 checks. It also exercised
single and bulk rechecks using yielded replies, early write recovery,
six saved-list regressions and two application list recovery cases with
the game import path exposed in the fixture. None of the extra fixture
hooks or the fault switches are in the application.

### Recovery after review

Reproduce both independent review findings in 57d08932. Only the tests
and the injectable network call differ from the reviewed product. All five
cases failed as intended. A new manual selection displaced both prior
routes. Concurrently deleting a different server persisted an unknown
verdict during both types of check. Closing during a retry lost the checked
server. Cancelling after the destination became writable left the deleted
row on disk.

Use the legacy custom applications and exclusions until the full catalog
can seed the explicit list. Preserve case, explicit empty lists and the
independent bypass mode. Rebind a reloaded category by name. Perform both
types of server check on a copy and transfer the completed measurements
to the shared row before publishing a verdict. A failed check still
prevents applying that server. An interrupted check keeps the previously
completed result. Retry pending deletions on interruption.

The five tests passed on 44a8394f. The isolated b2ef04fc run passed 49
cases but two extra cases on 06979b48 found a category whose enabled
flag disagreed with the active profile. An unrelated save could add a
sibling to the legacy scanner. Record only explicit additions during
recovery. The combined fixture 5a02adaf passed all 51 cases including
both inactive category cases. It also covered manual deletion, toggles,
mode switches, duplicate names, failed and successful verdicts, shared
row identity, late completion after cancellation or disposal, and
reopening the persisted list. Use synthetic endpoints and no live probe.

On 05c1eaf0, introduce one fault at a time in a private copy. Treating
the partial list as final lost the earlier app. Mutating the original
server left an unknown status or lost a row in all four interruption
cases. Disabling the retry left the removed server on disk. All five
checks passed with the fault switches off.

### Split connections and bulk exit

On 0686bbc8 all three new cases failed on the product from afbbdd3a.
A damaged sibling profile left the catalog unavailable. A mode change
overwrote the legacy Virtualization profile and a simulated home start
submitted the defaults. After a bulk check rejected one server and was
interrupted on the next, the saved rejection disappeared on reopening.

On 636fad2b keep a nonempty profile through migration. A first connection
with no profile still needs the default when no explicit list exists.
Mark completed results for the existing save on disposal, without writing
for every reply. All three cases passed. Only the original application
returned after repair. The rejected server could not be applied after
reopening. The interrupted one retained its original verification time.

The extended fixture on f9b6efb3 passed 69 checks, including the three
above. It exercised connection and mode changes with no previous
profile, multiple active profiles, an explicit list and bypass mode.
Its explicit list case incorrectly expected replacement of the profile.
See the follow-up check below.
It also interleaved successful, failed, waiting and queued checks on
eight servers. Closing, cancelling, clearing, deleting a rejected,
pending or unrelated row, and retrying an earlier failed save all
preserved the expected set and verdicts. The fixture substituted
synthetic probe results and exposed private methods only in its copy.

### Windows split protection after migration

The explicit app list controls routing, but Windows also uses processes
from the active profile to prepare blocking rules on disconnect. The
previous deferred migration check did not cover this second use. In
00c905f2 the new cases failed for both a home start and a full to split
change with an initialized list. With one unrelated empty group, the
submitted or saved profile still required blocking but lost VirtualBox.
Both legacy cases and the interrupted recheck control passed.

Only supply the simple default when no profile is set. A working editor
still saves its actual selection. When the catalog is unavailable, keep
the selected groups for the process scanner even with an explicit list.
On 5a96a7a0 both failures and all three controls passed. Check the
submitted and saved names, the blocking flag and process rules, and the
list after repairing the catalog. For legacy lists the Windows editor
keeps the executable suffix and the Mac and Linux editors omit it.

On the ARM Mac, the updated isolated fixture 229003c7 passed 87 cases.
This includes 16 checks using a private copy of the bundled Windows
catalog and the normal profile merger, exclusions, scanner and route
resolver. Run both actions with an empty or missing AI_Tools process
list, a missing editor catalog and a healthy control. Cover legacy,
populated, initialized, intentionally empty and bypass lists. Confirm
that Discord_Privacy and Virtualization remain selected, blocking stays
enabled, VirtualBox.exe is scanned and VBoxClient.exe is excluded. On
repair the explicit and empty routing lists remain authoritative.
The simulation checks the inputs to Windows blocking. It does not create
firewall rules or induce a real outage.

### Re-adding an excluded process

At b959216f an already migrated list could still contain a conflict between
an explicit route and an older profile exclusion. Re-add VirtualBox.exe
after another group becomes unreadable, with VBoxClient.exe also excluded.
On 1dab3aa5 both connection and mode-switch cases failed after applying
the real exclusion filter. Five controls passed. On aff34adc all seven
passed. Compare names as the engine does, ignoring case and an optional
executable suffix for the exclusion only. Keep the submitted route spelling.

The private Mac run f9605480 passed 123 cases. In addition to the earlier
catalog and recheck cases, 34 scenarios exercised the scanner and route
resolver with the bundled Windows catalog. These covered re-adding,
duplicate and mixed-case exclusions, removing a row or category,
unchecking, bypass edits, a second load and catalog repair. These checks
exercise the profile and scanner inputs without creating firewall rules.

### Removing a temporary bypass

On d0225a56 all four new tests lost the saved Discord route and kept
only Telegram. Seven controls passed. On 3b0bf0a5 all eleven passed.
At this stage, the editor showed unlisted saved VPN choices when
the built-in catalog was unavailable. They remained selectable and
were not written to the custom app list. Removing a mirrored bypass
row or category restored these choices before checking for surviving
routes. Removing a category cleared references to both detached copies.
The review below identified where the restoration was too broad.

Private Mac snapshot 61e6ff14 passed 127 supplementary checks and 16
cases in each of three separate test processes. Carry settings between
processes with the normal YAML writer and reader. Use a private copy
of the Windows catalog in the isolated Mac test output. Add a bypass,
undo it after restart, then restart again with a healthy catalog.
Exercise manual entries, categories, bulk removal, case differences,
a simulated game import, a malformed file, repeated additions and a
healthy control. Compare switching the active mode with editing only the
other list. Check the original two routes, exclusion filter, blocking
requirement, visible selections, deliberate unchecking and rechecking.
This covers the data and editor paths. Windows-specific UI automation and
a real disconnect were outside this fixture.

### Keeping valid groups during recovery

On c79434c1 four new regressions failed and eleven controls passed.
Deleting a mirrored category from the VPN editor after a reload lost
Discord. Both the fresh and reloaded bypass cases lost mstsc. Removing
the last shared custom application left a hidden rule.

On 1e5e9cd7 all fifteen passed. Read each catalog once. Keep the usable
groups and process rows on both sides. Suppress automatic migration
and replacement of the full profile while the catalog is incomplete.
Retain the custom additions of groups the editor cannot see. Offer
unlisted explicit choices at load time. When a copy is removed, only
surviving rows can retain a checked route. This supersedes recreating
the row during removal in 3b0bf0a5.

Selecting an inactive group or just one of its processes also needs to
reach the disconnect guard. On 7a07eccb the editor showed the selection
without a corresponding input to the scanner. All four new tests failed
on legacy and initialized settings, and fifteen controls passed. On
258c7bd8 all nineteen passed. Edit only the affected profile name for
a group change. Supply individual additions to the scanner without
activating unchecked siblings. Keep the hidden group and its additions
across repair.

The private Mac snapshot 426203ba passed 157 checks. Its 18 additional
editor scenarios use the bundled Windows catalogs, the normal profile
merger, custom app inclusion, exclusion filter, process scanner and
route resolver. Check a single selection, a full group, clearing,
reloading and removing the last custom row from either editor. With a
damaged bypass group, compare preserving an independent Remote_LAN
entry with deliberately unchecking it. Exercise both group orders in
the small regression tests and the bundled catalog.

All 22 cases also passed in each of three separate test processes
using YAML files for the handoff. The six added cases cover removal
from the VPN editor after a restart and a malformed row next to a
valid one in the same group. The latter checks exercise editor recovery
and use the intact catalog as a reference for the scanner. No changes
to firewall rules, user settings or the shipped catalogs were needed.

### Category ownership and first use

The pending list and the initialized list followed different paths.
Before the fixes, on 25e7d8aa, six of 27 cases failed. Three left a
direct route after deleting a temporary category, one retained a synthetic
standalone entry, and two submitted a default profile that omitted a
visible VirtualBox selection. The other 21 passed.

On 040bf62c all 27 passed. Keep the members of named categories in both
editors before migration and remove the union of their names. Only
enable a new VPN category in the active profile when the user creates
it for VPN. Keep first-use choices from the available groups when the
simple preset would cover fewer apps. An empty or unreadable catalog
still uses the existing first-use fallback.

The expanded Mac fixture c6d9583a passed 165 checks, then stopped at
the first of three restart stages. In both cases for adding an app only
to bypass in an active category with an initialized list, the scanner
contained the new name. The explicit VPN route was off. On 57e58975 the
new scanner check and a separate test for deleting an inactive category
after selecting one of its members failed. The other 29 passed.

On 74b8296c all 31 cases passed. A new bypass-only row in an enabled
category must not join its scan if absent from the VPN selection.
For a member of an inactive category the scanner can still need a copy
in CustomApps. Record only those generated names in the optional local
category_scanner_copies field. Never treat a marker alone as a route.
On reload, require the category member and the matching CustomApps entry.
An independently added row keeps its own identity. Once no copies remain
the editor clears the field. The reader accepts settings without it.
The older YAML reader ignores unrecognized properties. No change to
the core scanner, routing resolver or remote service is required.

The private Mac snapshot ac57219d passed 169 supplementary checks and
54 cases at each of three separate test process launches. The latter
include the previous 22 cases and 32 more with the Windows catalog
and a real YAML save between launches. Cross both list formats with
removal from either editor. Exercise an app added in either mode, one
selected individually on the other side, an inactive category with an
unchecked sibling, a genuine standalone duplicate, a bypass-only app
added to a VPN category and a checked built-in app. Compare the scanner,
the effective routes and the visible selections before removal, after
restarting and removing the category, and again with the catalog repaired.
The normal profile merge, scanner and route lookup run in the test host.
This does not simulate a Windows firewall failure.

### Catalog sources at connection

The review of 21e73f0a identified three gaps. Check an invalid process
in the same file used by the editor and scanner, a higher priority
source without a selected group, and clearing the last active group
before migration. Verify both the runtime process list for disconnect
protection and the actual application routes. Save, reopen and repair
the catalog. Preserve unseen active groups and unrelated choices.

On 5461a095 the damaged file, competing source and injected scanner
error all removed a selected app. Clearing the last group selected
Telegram on reload with or without a separate custom app. The other
31 cases passed. All 36 passed on 967b2a62. Private fixture 97b4c9c2
passed 174 additional checks and all 69 scenarios on the first two
launches. Six failures on the third launch showed that the preferred
source can still be incomplete after the packaged catalog is repaired.
Check the names and block intent after repairing only one source.

Vary only the spelling of a process in the preferred file. Verify
that a case-insensitive duplicate cannot change the case-sensitive
route chosen in the editor. Check both scanner inputs and proxy rules.

The editor and profile loader now discard invalid rules without
discarding usable siblings. Empty named groups remain available to the
engine for additions and Android packages. While the desktop catalog
is incomplete, the optional local catalog_fallback field carries its
available built-in names and block intent across a settings copy or
service submission. It does not activate a group or contain server
addresses. Apply the normal customizations and exclusions after filling
gaps. Preserve unknown active groups during recovery. Clearing the last
active group commits the remaining individual choices, even if empty.
If scanning fails, use the configured names after exclusions. This
cannot infer children or dynamic wildcard matches.

After repair the editor clears that field. If another source supplies
the runtime profiles, the engine can fill gaps from the packaged
catalog for active groups and the explicit selection. Keep the primary
source's other rules. Skip the second read when it is the same file.
Safe mode bypasses the user merge. The normal cold-start cleanup for
unknown names outside recovery is unchanged.

On b074431e the additional checks and all three launches passed.
On c4653034 all 36 focused cases passed again. A new control
on 1b8bf150 changed only the spelling in the preferred source.
It reproduced a missing case-sensitive VirtualBox match after the
previous 69 cases passed at each of three stages. Keep the editor
spelling while preserving the original scan patterns and child policy.

On 12dace37 the preferred source test covers both a missing group
and the spelling of Telegram. Private fixture bfa91311 passed 174
checks and 70 cases in each of three distinct processes with real
YAML saves. For both an invalid process and a missing name the scanner
now reads the damaged file.
Only the unreadable document control uses a separate healthy source.

Sixteen cases add startup pipeline checks to the catalog exercises. Inject a null rule, name, group, pattern or pattern array.
Prefer a second file missing a group, a rule, a protected group, all
selected groups or an unreadable active group. Vary name casing.
Clear choices, switch modes and try a separate app or a bypass entry. Stop cold startup at
the scanner after profile resolution, before any tunnel launch. Check
the saved profile and the profile submitted to the scanner. On hot
apply, compare actual generated route rules and guard inputs with the
Windows-style and Mac scanners. Restore the test file after each
case. These checks run in isolated processes. They do not start
a live Windows service or force a firewall outage.

### Selection at the scanner boundary

The review of 3159632d found three further cases. Compare the process
list used by the guard and the generated proxy rules with the editor
after a single selection in a cleared group, a preferred source using
a bare name and an exclusion also found through another rule's pattern.
Cover reload, mode changes, explicit empty lists and repeat scans.

On c2a76f73 all four new checks failed on the previous product. Two
lost the block flag, with and without a second group. The others
lost the exact spelling or reintroduced an excluded process. The
other 36 passed. All 40 passed on a5f02247. In the extended fixture
f8228b5d, 178 checks passed. Three more cases failed in the first
restart stage when an earlier rule had the same name as a different
group, a manually entered app or a custom addition to a group.
Compare the final merged names, including the original capitalization.

Both desktop scanners in 4f0c919d enumerate processes even with no patterns
and no child rules. Measure the static case separately on the ARM Mac.
Verify that dynamic profiles still discover processes and that explicitly
excluded matches stay excluded on subsequent scans.

On the corrected snapshot 6dcd8268, both scanners seed exact names
before examining patterns. Compare names with case-insensitive keys
without the optional executable suffix. Preserve the editor spelling
when active groups, custom entries and the preferred source overlap.
Keep selected rules' patterns and child policy. Apply runtime exclusions
again after matching patterns and descendants. The set belongs to this
session and is never part of a saved profile.

In split include mode the explicit list also controls which declared
rules the guard sees. For an individually selected member, read its
group's disconnect policy without activating siblings or rewriting the
saved groups. The independent bypass list and full tunnel do not use
this include policy. Protection continues to depend on whether Windows
can resolve the executable and install the rule.

On 39824a72 all 178 fixture checks and the three restart phases
passed. Each phase ran in a separate process with the same 89 scenarios
and persisted settings. In addition to the earlier 70 cases, try an isolated selection
with an unrelated group, an old exclusion, a disabled group with
several members, the last group cleared, an unavailable preferred
group, a different spelling, repeated scans, mode changes and an
exclusion shared with a pattern. Compare the editor, saved settings,
the profile received by the scanner at cold startup, both scanner
implementations and the generated rules on hot apply. The cold startup
stops at the scanner before opening a tunnel. The tests inspect
protection inputs and do not install Windows firewall rules.

### Static process lists

The initial comparison dc805cd6 failed to discover a known test process
in the base Unix scanner. On 3dda6f08 the process was alive, the pattern
matched, and the base scanner caught a Win32Exception. The worker's
sandbox denies /bin/ps with "Operation not permitted". No sandbox or
worker policy was changed. Discard both timings.

Compare the scanner classes from 4f0c919d with 6dcd8268 in a single
isolated Release test host on the ARM Mac, snapshot 7f85016b. Both
Unix implementations read the same synthetic 640-process tree via
/bin/cat in place of /bin/ps. Both .NET implementations use their
ordinary process enumeration on macOS. Neither is a Windows timing.
Use empty, one-name and 64-name lists with no patterns or child rules.
Warm both implementations first. Repeat A/B/B/A four times for each
combination. Report medians of eight batches per implementation,
eight scans per batch, divided by eight. CPU is test host time.
Allocated bytes are for the calling thread only.

| Scanner | Names | Base ms | New ms | Base CPU ms | New CPU ms | Base B | New B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Unix replay | 0 | 12.13563 | 0.00069 | 11.35637 | 0.00094 | 272152 | 184 |
| Unix replay | 1 | 12.23271 | 0.00074 | 11.67438 | 0.00144 | 272336 | 368 |
| Unix replay | 64 | 12.11923 | 0.00394 | 11.52962 | 0.00419 | 278568 | 6600 |
| .NET | 0 | 1.96767 | 0.00055 | 1.96775 | 0.00069 | 1124712 | 184 |
| .NET | 1 | 1.88983 | 0.00033 | 1.89012 | 0.00044 | 1125224 | 328 |
| .NET | 64 | 1.87754 | 0.00515 | 1.87825 | 0.00513 | 1128224 | 4040 |

Only the static case skips enumeration. Verify exact result lists,
duplicate names, casing and filtering. Verify live wildcard discovery
via .NET against a child process on stdin. Check wildcard and child
discovery in the fixed Unix tree. In both paths exclusions also hold
on rescan. Do not extrapolate these short timings to application launch,
actual Mac process listing latency, or the cost of a VPN session.

### Bypass and empty groups

The review of 8eaf03d5 confirmed the earlier scanner fixes. Check
two remaining cases. Connect while still in bypass mode after individually
selecting a protected app. Compare the direct list with the guard input
both for an unrelated bypass and when the protected app itself is direct.
Keep an active group's custom entries when the packaged group has no
built-in processes and the preferred source omits the group entirely.
Check an explicit removal, restart and repair. Keep the two routing
lists independent and never store a custom entry as a built-in rule.

On f59bb657 three controls exposed both regressions in the previous
product. With and without an unrelated active group, a Steam bypass
lost the disconnect policy for an individually selected Discord.
With the preferred source missing the group, the custom entry also
disappeared from the scan. The remaining 41 controls passed, including
an explicit Discord bypass. All 44 passed on cfa5d4ad.

For split mode use the routing list normalizer for the names submitted
to the disconnect guard. An individual selection can contribute a
protected name even when an unrelated app bypasses the VPN. The bypass
list alone still selects the direct routes. Remove these direct names
from the guard, including any subsequent discovery by another rule.
Never rewrite either stored list during resolution.

Keep a named group available in the include editor when it has saved
custom entries but no usable built-in processes. Do not initialize the
explicit routing list from this partial source. Retain the group name
and disconnect policy in the recovery data. Read its added processes
only from the normal group settings so removal takes effect immediately.

On 5b8dda84 all 182 supplementary checks passed. Each of the three
independent test processes passed all 115 scenarios. The new 26 cover
connecting while bypass stays selected, enabling and undoing the direct
exception, unrelated groups, an empty selection and a preferred source
without the group. Exercise empty and invalid groups, enabled and
disabled groups, protected additions, exclusions, deleting a custom
row, initialized and pending lists, and repair. Inspect generated direct
or proxy routes and compare the two scanners at startup and on rescan.
The Unix scanner cannot access the live process table in this sandbox.
The separate replay above covers its dynamic matches. No live firewall
outage was induced.

### Exact bypass names and related processes

The review of 8dce8680 confirmed the individual selection and empty
group repairs. Reproduce the two remaining guard regressions using an
active protected group with exact and wildcard patterns. Compare the
generated direct route, initial scan, rescan and the known names used
after a failed scan. Bypassing the main executable must not drop its
other VPN processes. A differently cased route must not remove a name
still using the tunnel. Keep legacy exclusions and saved settings intact.
Check both individual and group choices through restart and undo.
An exact bypass can coincide with a second spelling found by a
pattern. Retain the other spelling if it still needs protection.
If both remain, return the configured one once, as required by the
process name contract.

The new controls at 975d8597 reproduced four missing guard entries.
Both the ordinary scanner and its failure fallback lost VPN peers or
the protected program with a different spelling. Directly bypassing
only DiscordPTB passed. The other 44 controls passed. On dcbdd2ec
all 51 passed, including individual selections with a bare process
name, a Windows executable name and a different case. The latter
cases use the native scanner and compare the actual platform suffix.

Resolve the list sent to direct routing with the same spelling and
helper expansion as the active config generator. Custom JSON does not
perform the generated Mac helper expansion. Keep a session-only set
of exact direct names separate from legacy profile exclusions. Retain
active bypass rules, their casing, patterns and descendant discovery.
Filter matches at the end of each scan. On failure retain configured
names and exact pattern entries in bypass mode. An unavailable process
list cannot supply unknown wildcard matches or descendants.

On af4b7f3a 189 checks and all 123 scenarios in each of three test
processes passed. An extra variant in a4f9f8f9 yielded two matches
for Discord when only DiscordPTB was bypassed. The other 50 controls
passed. Keep the configured spelling first and deduplicate only after
the exact matches are removed. A second spelling can survive if the
first goes direct. The fallback uses the same filter. All 51 controls
passed on 8c54c3e4.

On d10f693a all 189 checks passed, as did 123 scenarios per process
through add, undo and repair. Eight more restart scenarios use the
bundled Discord rules. Check the original and a partial catalog,
a direct parent or peer, a spelling change, another group, an
initialized list, mode changes and undo. Use native names for Unix
and a private copy with executable suffixes for the Windows-style
scanner on the ARM Mac. Compare actual routes with the first scan
and rescan. Also pass synthetic case variants, helper names and a
child through the final guard filter. This does not exercise a live
Windows firewall or determine the response to a real outage.

### Bypass after an individual choice or a prior exclusion

The review of df2348a1 confirmed the exact bypass and duplicate fixes.
Test a single app from a disabled group with its original patterns
and descendants. Keep the rest of the group inactive. Check the
disconnect guard when the app, its peer or an unrelated program goes
direct. Repeat with a previously unchecked app discovered by another
active rule. A choice in the include list must not remove a protected
match from the default VPN route in bypass mode. Preserve the behavior
when returning to include mode. Confirm both scanners, initial and
repeated scans, recovery on failure and saved lists after restart.

The first extended trial 1e30c765 passed the initial 132 scenarios.
On the next launch, four individual selections lost discovery when an
unrelated group was damaged and the preferred source lacked the
selected group. Verify the exact matching packaged rule with and
without another active group and with the chosen parent going direct.
Keep a names-only fallback if the matching local rule is unavailable.

Six of seven new cases failed on 294e4956. Four lost the selected
Discord discovery rule or its guard. Two lost the Firefox match from
Tor. Explicitly bypassing Firefox passed. All 58 controls passed on
1c97e01b. Keep the legacy exclusion for the initial rule. In bypass
mode, only exact direct names remove rediscovered matches. For a single
choice, bring back the matching discovery rule from a disabled group.
Keep all unrelated group entries out of the scan. Separate a static
individual choice from a parent with peers or children. In the latter
case the policy can still be needed even when the parent goes direct.

On 2e11603a, if the packaged editor catalog is incomplete and the
preferred source omits a rule, look up the same group and exact name
in the packaged data for bypass discovery. Read only on a missing
entry, at most once per load. Keep the names-only fallback on a miss.
Do not persist patterns or change the user's group selection.

On 77ffece5, 196 checks and all 132 scenarios in each of three test
processes passed. The nine additional restart cases exercise the
packaged Discord and Tor rules, another active group, a parent or
peer going direct, a case variant, the previous Firefox exclusion
and restoring include mode. Recheck both scanners and the generated
routes. The Mac sandbox restrictions on live Unix discovery and
the Windows test limits described above still apply.

### Programs started after connecting

The review of 67f99f01 confirmed individual discovery and the Tor
case. Check a manual name that differs from its profile only by case.
An app starting after connection cannot depend on the initial live
process list. Keep the profile spelling and the user's spelling until
the exact direct route is known. Compare bypassing either one, with
and without the manual row duplicated in the scanner, an active or
inactive group, and a dynamic or static rule. Check the known names
after a failed scan and the input to late firewall resolution.

On b8b024f1, four of six new cases failed and the other 60 focused
checks passed. The failures included an active group with an exact
profile bypass and an inactive group with the manual spelling bypassed.
On 9130df39 the bypass scanner retains both spellings when necessary.
Policy membership still ignores case. Remove only the precise direct
route names before combining duplicates. All 64 focused cases passed,
including fallback after a failed scan.

On f944c334, 202 checks and all 138 scenarios in each of three test
processes passed. Six added scenarios use the shipped Discord profile,
clear its group and add a name manually. Restart with the saved YAML,
mark either spelling for bypass and restart again. Compare the selected
name, direct routes, initial guard inputs and both scanners on repeat.
Include a mixed-case name and a second active group. The Mac fixture
uses native process names and separately supplies the Windows suffix
for the .NET scanner.

On 4d33322f before this fix and 4c78a79e afterwards, all 96 dynamic
discovery cases passed on each run. Include a parent, a grandchild,
a helper and an unrelated process, a directly routed name and a case
variant. Exercise both group and individual selection, generated and
custom configurations and a second scan. The .NET scanner used a live
test process. The Unix scanner read the 640-entry fixture plus three
test rows. This checks inputs to protection. No live firewall outage
was induced.

### Full tunnel after a manual selection

Review of 9f1cd58d confirmed the late-launch fix in bypass mode.
Check a related case in ordinary full mode. Clear the last protected
group, enter Discord manually, restart and connect in full mode.
Preserve disconnect protection without restoring the disabled group.
Compare the pre-change behavior, the startup profile, the process names
passed to the firewall and both generated and imported configurations.
Verify an unprotected selection, a cleared selection and a saved bypass.
Keep full routing and DNS independent of both per-app lists. Do not
expand a single entry to the other members of a disabled group.

The base trial 1ac61fcd used the shipped Windows profiles on the
Mac, isolated settings and two real test-host restarts. With the last
group off, reopening treated this as first use and restored nine
groups, even for an empty list. With a single unprotected group still
active it kept that named policy and left the guard off. Check both
cases. A manually entered Discord reached the fake firewall on both
restarts. A checked built-in Discord without a manual copy enabled
the policy with no names. The per-process Windows guard needs the
name as well. Linux and macOS use the policy for the whole tunnel.

The uncorrected code failed two cases on eccdf38b and three on
587f1d3b after including the built-in row. Each expected the guard
on and found it off. Preserve the selected names and existing manual
child discovery for the firewall only. Never add a process route to
a full-tunnel configuration. The focused tests passed 70/70 on bfbf1f92
and the solution build completed with 377 warnings and no errors.
The targeted run passed 970 with 13 skipped. The controller stopped
before the complete suite returned. Confirmed the job had ended on
both hosts. That run is excluded from the full comparison below.

In isolated trial 91d717f9, 208 checks passed and 150 cases passed
in each of three fresh test processes. Twelve full-mode cases covered
two restarts with both scanners. All 48 combinations checked generated
and injected configurations, full routing and DNS, without process
routes. The fake firewall received the expected app in all 32
protected runs. The independent manual control below then exposed
an additional case outside the built-in list.

### Standalone guard

Compare the same manual entry outside every group in the baseline
and the corrected client. On 1ac61fcd the accidental return of all
nine Windows groups also supplied disconnect protection for that
entry. On 91d717f9 the name reached both scanners but the guard was
off. Verify the previous policy separately from profile membership.
Keep an explicit nonblocking profile in charge. A catalog with no
protection, an unchecked row or an empty list must not introduce a
new guard. Check the effective rules and the actual firewall input
with synthetic data. Do not enable any group or change routes.

Trial b2caf51b repeated the comparison on the base in full and split
mode with 20 cases in each of three processes. The base restored nine
groups even for unchecked rows. An explicit nonblocking profile or
a catalog without a guard left it off. The new 26-case trial on
0605fabc failed 12 checks on the first restart, including both modes
and a mixed list. On 611ceea5 the permanent tests also failed in
exactly the two expected cases, with 73 passes.

Retain the policy for checked manual rows when a group from the desktop
catalog is protected in the original source. Capture that fact
before recovering absent groups or supplementing their rules. Category
rows copied for discovery have a single owner. Do not infer a policy
from an unrelated protected source, a missing group introduced by
recovery or a direct-only choice. Direct routes still filter scan
results by exact name. No runtime marker is saved for this policy.

In 9a470f5c, 26 cases passed in each of three fresh test processes.
Both scanners read the saved selection after two restarts. Checked 104
combinations against both generated and injected configurations. The
52 protected cases all supplied the expected name at the firewall
boundary. A direct exception in split mode received no such name.
The test replaces only the private test output catalog with the shipped
Windows profile data on the Mac. It stops before starting a tunnel and
does not simulate a real firewall or a network outage.

In 8439f99d the wider recovery and saved-server checks passed 213/213.
All 150 scenarios passed in each of three isolated processes. The 48
full-mode combinations included 36 protected submissions to the test
firewall with the standalone policy restored. The nonblocking controls
remained off.

On b1bcb310 the Release build completed with 377 warnings and no
errors. The focused set passed 75/75, including both negative controls
from 611ceea5 with the fix now present.

### Preferred source policy

Review of 671d59ef found that filling a missing rule could overwrite
the disconnect setting of an existing group. Keep Discord_Privacy
active across restart with a separate manual application. Compare
a preferred copy of the Windows catalog with its guard off, the
inverse policy, a missing rule and a missing group. Exercise full
and split routing, including a saved bypass. Confirm the policy and
process names independently of route generation. Preserve the primary
source's settings while filling gaps in discovery.

On 05951ab7, the baseline with a test fixture, 20 cases passed at
creation and after each of two restarts. Both scanners respected the
preferred source when its policy was off or absent. An enabled policy
also survived a disabled fallback. On a4ef617d the same implementation
as 671d59ef failed two of the six new permanent cases and 14 cases at the
first restart. The fallback had turned blocking on, including when
only an individual rule was missing. The two variants with identical
fixtures differ by just the assignment of the policy at group creation.
An existing group now keeps the policy from its original source.

On 1095ce92 the wider checks passed 219/219. All 206 scenarios passed
in each of three fresh processes, including 30 preferred-source cases,
26 standalone cases and 150 earlier ones. For the preferred source the
two scanners and two restarts covered 120 combinations. Checked generated
and injected configurations and 56 protected submissions to the test
firewall. The standalone and full-mode controls still supplied the
expected names in 52 and 36 protected runs respectively. These checks
use the shipped Windows data in a private Mac test output directory.
They do not exercise a live outage.

The Release build of bed45f05 completed with 377 warnings and no errors.
All 81 focused checks passed, including all six permanent policy cases.

### UI startup in a fresh test process

On bed45f05 the 981 targeted passes included the protocol icons. In
the full suite the first reported failure was a type initialization
exception in Pictogram, followed by many other UI failures. The initial
failure excerpt was capped at 70 lines and has no final suite count.
Run just the icon check in two fresh processes on unmodified main
(08a24565). Compare the exception and inspect the test environment.
Keep every assertion. Repeat the isolated and full runs on the verified
snapshot to distinguish an order dependency from product changes.

Both isolated runs on 08a24565 failed in Geometry.Parse. The first
access to Pictogram builds the shapes and needs IPlatformRenderInterface.
The plain test could run before any other test initialized the renderer.
Use the same headless Avalonia setup as the adjacent color checks. Only
the existing test attribute changes. No icon, startup code or assertion
changes for this fix.

Both isolated runs on eaa0b7cf passed. The solution built with 377
warnings, no errors and all 81 focused checks passing. The targeted
suite again passed 981 with 13 skips. No icon or related UI failure
remained in the full run.

### Manual choice with a preferred source

Review of cadc76d4 flagged a case where only the preferred file enables
disconnect protection for a group present in both catalogs. In the
Windows data choose Browsers, clear it, add a checked standalone entry
and restart. Verify protection after switching to full and after
returning to split. Compare with 4f0c919d, including an unrelated
protected group, an explicitly disabled source, partial data, changed
case, a second named group and a direct route. Check the actual names
submitted to a test firewall, the saved selection and both generated
and injected routing rules. Repeat a missing group in the recovered
catalog. An entry created during recovery cannot prove a policy was
present in the preferred file.

The baseline fixture dea4b8ba passed 20 cases in each of three
processes. Without another named selection it restored all nine groups.
Both scanners supplied the standalone name with the preferred policy
enabled. It stayed off with a disabled source, an unrelated group or
a separate nonblocking selection. There were 56 protected submissions
to the test firewall across both restarts.

On 052fd408 the three new permanent cases failed. The checked manual
entry lost its protection in both modes when only the preferred file
enabled it. Repeating a protected fallback group absent from the source
incorrectly enabled the guard. All 34 scenarios completed setup and 19
failed at the first restart. The paired fixture aca6c7f2 differs only
in the profile source logic and the task records.

Look up the preferred group before filtering the fallback. Only a group
present in the original source can supply policy to a standalone name.
Remember the original group count so a duplicate cannot mistake a newly
appended group for an original one. Do not copy the source policy to
disk, restore unrelated selections or override a named profile.

On b35e88e9 the wider checks passed 222/222. All 240 scenarios passed
in each of three fresh processes. The 34 new scenarios exercised both
scanners across two restarts, covering 136 combinations. Compared the
generated and injected configurations. The test firewall received the
expected name 68 times in the new cases and again in 56 preferred-source,
52 standalone and 36 full-mode controls. A direct route in split mode
received no block for that app. In the original Browsers case the manual
app kept its guard with zero active groups. Repeated recovery, a disabled
source and an unrelated protected group did not activate the guard.

On de873e7a the Release solution built with 377 warnings and no
errors. Both isolated icon runs passed again. All 84 focused checks
passed, including the three that failed in 052fd408. In the targeted
set 984 passed and 13 were skipped.

### Repeated list updates

In the earlier isolated fixture (f206f07c), warm up
with 100 searches. Run ten more blocks of 100 with a saved list of 1000
servers. Alternate hidden, open and mid-search reveals. Cancel every
fourth search after twelve results. Replace existing rows with the same
IDs. Check counts after each search, the file after every block and
reopen the view model at the end. All 1000 IDs survived.

After each block, drain UI work and force collection. All 200 weak
references per block to replaced lists and their first rows were dead.
No cache temporaries remained. Managed memory after collection was
3607224 bytes after the first measured block and 3603224 after each
of the last five. This test used synthetic replies without a network
or an attached view. It does not measure the live VPN or native memory.

### Interleaved desktop measurements

Run both Release builds in one isolated ARM Mac job. Use one copy of
the same test fixture and the same two synthetic input files. Compare
their hashes before and after. Order A/B/B/A/A/B/B/A/A/B/B/A, where A is
4f0c919d and B is 636fad2b. Subsequent product changes affect collection
after a search, profile selection on connection and recovery of missing
app groups. The component measurements exclude these paths. The healthy
frame does not exercise recovery. Each pass runs the
component test in a fresh process and opens one fresh process per server
list size. Report
medians across six passes per build. For the component test each pass
takes the median of seven iterations after discarding one warm-up.

| Operation | Base ms | New ms | Base CPU ms | New CPU ms | Base allocated B | New allocated B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Load both country tables | 17.79 | 5.31 | 17.95 | 5.31 | 16206192 | 7896376 |
| 10000 mixed IP lookups | 2.89 | 2.17 | 2.90 | 2.17 | 920000 | 920000 |
| Save 10000 entries | 14.98 | 10.74 | 15.16 | 10.65 | 1016 | 1016 |
| Read 10000 entries | 40.95 | 23.32 | 40.91 | 24.44 | 20983832 | 5302984 |
| Headless frame, 5 servers | 531.62 | 514.27 | 561.95 | 546.38 | 15913160 | 14707272 |
| Headless frame, 500 servers | 555.34 | 546.02 | 693.93 | 680.46 | 58596828 | 57376840 |

The cache file changed from 3906760 to 2606744 bytes. The schema is unchanged.
Each table load releases both cached tables first. CPU is process time.
Allocations are measured on the current thread for components and across
the process for the frame. The frame includes toolkit setup, view model,
window, binding and rendering. It excludes OS launch and Windows-only work.
An earlier separate series was more sensitive to machine load. Use the
interleaved run for comparison.

The first five-server frame in each group was slower (806 and 803 ms).
Both are included. Both list sizes had overlapping ranges. The small
median changes do not establish faster startup on every Mac.

In a separate trial on 66876dac, all ten launches deferred the menu to first
open and reused the same controls on reopening. Median opening times were
75.77 and 23.48 ms. Checked scrolling to the bottom, both consent command
bindings and the rollback label in both languages. Switching to Russian
with the menu open left the old English label on the baseline. The new
build updated the label in place.

### Full regression comparison and limits

The Release solution compiled on all listed snapshots. The complete test
command returned nonzero on each. Compare the failing test names and
their reported assertions after normalizing temporary root names.

| ARM Mac | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: |
| 4f0c919d | 6085 | 12 | 173 |
| 636fad2b | 6107 | 12 | 173 |
| 030ff9dd | 6107 | 12 | 173 |
| 5a96a7a0 | 6109 | 12 | 173 |
| 6609c0b9 | 6109 | 12 | 173 |
| aff34adc | 6111 | 12 | 173 |
| 3b0bf0a5 | 6115 | 12 | 173 |
| 1e5e9cd7 | 6119 | 12 | 173 |
| 258c7bd8 | 6123 | 12 | 173 |
| 040bf62c | 6131 | 12 | 173 |
| 74b8296c | 6135 | 12 | 173 |
| c4653034 | 6140 | 12 | 173 |
| 12dace37 | 6140 | 12 | 173 |
| 6dcd8268 | 6144 | 12 | 173 |
| cfa5d4ad | 6148 | 12 | 173 |
| 8c54c3e4 | 6155 | 12 | 173 |
| 2e11603a | 6162 | 12 | 173 |
| 9130df39 | 6168 | 12 | 173 |
| b1bcb310 | 6179 | 12 | 173 |
| eaa0b7cf | 6185 | 12 | 173 |
| de873e7a | 6188 | 12 | 173 |

The same twelve cases failed. Seven concern headless runtime trust, three
backup locking, one restart following a failed write and one structural
update with a damaged built-in configuration. See MAC-HEADLESS-FULL-GATE,
MAC-LOCK-FULL-GATE and MAC-ENGINE-FULL-GATE in the ledger. No trust or
locking check was relaxed. All 103 added cases passed. The
984 targeted passes include simple submissions and overlap the full suite.
All full builds in this table reported 377 warnings. The extra xUnit1051 warning in the earlier comparison
disappeared after the new cache test passed its cancellation token.

The optional methodology check reports 16 Android test files without
category markers. All 20 Android test files are byte-identical to the
base. See ANDROID-TEST-CATEGORIES in the ledger.

These measurements are specific to the machines, profiles and sample
sizes above. No prolonged traffic load, intentional outage, installer
rollback or physical mobile device run was part of this round. The live
VPN checks cover the benchmark build only. No tag, release, deployment
or change to the stable channel.

### Windows worker time

Include queueing and graceful shutdown in elapsed worker time. Other
checks ran independently while waiting. These times are unrelated to the
application launch measurements.

| Session | Queue to ready | Ready to released | Total |
| --- | ---: | ---: | ---: |
| Instrumentation and first comparison | 58 min 38 s | 23 min 33 s | 1 h 22 min 11 s |
| Second comparison | 1 h 17 min 6 s | 14 min 38 s | 1 h 31 min 44 s |
| After review and two connections | 1 h 44 min 59 s | 28 min 25 s | 2 h 13 min 24 s |

### Worker preflights

The ARM Mac had 10 CPUs, macOS SDK 26.5 and .NET 10.0.404. The first
column names the local trial. Each row shows the load at 1, 5 and 15 minutes,
memory reported free, swap used and disk free before each admitted job.
Each admitted run reported no competing jobs. Busy preflights started
no build. The data5 fixture had a missing helper, corrected in the next
comparison. The first paired trial stopped before its second build because
the sandbox denied the process listing. The next trial used the existing
worker preflight outside the build sandbox, preserving the restrictions.
The menu, catalog and first advanced trials exposed the failures described
above. Fault injections intentionally fail.
The full-guard-tests controller exited with status 143 before reporting
a build result. The failed run had no remaining controller, worker job or
checkout. Use full-guard-tests2 on the same snapshot for its results.
The first direct-negative controller also exited with status 143
before reporting a build result. Confirmed no controller or active Mac
build remained before using direct-negative-verified on the same tree.

| Trial | Snapshot | Load | RAM free % | Swap MiB | Disk MiB |
| --- | --- | --- | ---: | ---: | ---: |
| layouts | 4f0c919d | 1.68, 2.00, 2.63 | 65 | 2106 | 35402 |
| cycle-base | 4f0c919d | 7.02, 4.02, 3.28 | 58 | 2042 | 31001 |
| pack | 59a0d8d7 | 3.74, 3.98, 3.42 | 58 | 2026 | 30308 |
| cycle-flags3 | 407e6c54 | 2.45, 2.82, 3.09 | 58 | 1922 | 28067 |
| data5 | 1c2acdc5 | 3.54, 3.40, 3.26 | 63 | 1906 | 28496 |
| dual1 | 042eb2d2 | 3.83, 3.56, 3.34 | 62 | 1906 | 28470 |
| retained1 | 47494ae3 | 6.27, 4.41, 3.71 | 64 | 1898 | 26852 |
| mutation | f7fedb35 | 4.10, 4.25, 3.83 | 63 | 1890 | 25764 |
| data-safe1 | 86fdc7b3 | 2.43, 3.51, 3.59 | 59 | 1882 | 25912 |
| data-repair1 | 8d5fa7cf | 3.65, 3.60, 3.60 | 62 | 1882 | 25766 |
| rescan1 | 8d0b8f99 | 2.50, 3.65, 3.68 | 64 | 1882 | 25567 |
| mutators1 | 3b492630 | 1.58, 1.81, 2.64 | 64 | 1874 | 25253 |
| full-narrow | 1034b053 | 2.98, 2.27, 2.69 | 64 | 1874 | 25254 |
| pairs-before | ef8ff839 | 2.55, 2.69, 2.78 | 62 | 1874 | 25248 |
| menu-before | 4f0c919d | 2.95, 2.86, 2.83 | 62 | 1874 | 25251 |
| pairs-after | 049bb595 | 3.50, 3.10, 2.93 | 55 | 1874 | 25395 |
| expanded-join | 24e5eb74 | 2.19, 2.86, 2.88 | 61 | 1874 | 25051 |
| lifetime-join | 8aad5669 | 3.61, 3.23, 3.02 | 61 | 1874 | 24788 |
| reprocat | 014b29dd | 2.07, 2.68, 2.83 | 61 | 1874 | 24791 |
| menu-catfix | cba04cce | 4.54, 3.36, 3.07 | 60 | 1874 | 24605 |
| badsave1 | 3fa1793a | 1.90, 2.61, 2.84 | 62 | 1874 | 24305 |
| expanded-saved | 3f5933b2 | 1.93, 2.46, 2.75 | 63 | 1874 | 24295 |
| expanded-protect | 18e443a4 | 1.53, 1.97, 2.46 | 62 | 1866 | 24269 |
| rows0 | 51c96795 | 2.02, 2.18, 2.35 | 66 | 1866 | 24311 |
| rows1 | b3d6181f | 2.11, 2.27, 2.36 | 66 | 1866 | 24318 |
| defects2-run | 291818f1 | 1.74, 2.08, 2.27 | 66 | 1866 | 24315 |
| adv0 | c559a309 | 2.37, 2.51, 2.42 | 66 | 1866 | 24331 |
| adv1 | 9ed39137 | 3.13, 2.67, 2.48 | 66 | 1866 | 33536 |
| adv2 | 1e4bc95b | 1.91, 2.32, 2.36 | 67 | 1866 | 33642 |
| recheck-one | 7fcea84a | 2.71, 2.50, 2.42 | 65 | 1866 | 33649 |
| panel0 | fcdb5b8d | 2.54, 2.83, 2.59 | 67 | 1858 | 33617 |
| panel1 | 1f24df25 | 2.29, 2.61, 2.53 | 67 | 1858 | 33619 |
| expanded-finalprod | 886e9982 | 4.35, 3.33, 2.82 | 65 | 1858 | 33616 |
| full-finalprod | 886e9982 | 1.52, 2.40, 2.52 | 67 | 1858 | 33621 |
| menu-finalprod | 886e9982 | 1.69, 2.05, 2.34 | 67 | 1858 | 33624 |
| denied-before | 5e76b41d | 3.69, 2.81, 2.59 | 67 | 1858 | 33625 |
| full-cycle2-base | 4f0c919d | 2.00, 2.43, 2.47 | 67 | 1858 | 33622 |
| late-before | 0edb04db | 1.41, 2.09, 2.32 | 67 | 1858 | 33657 |
| late-extended | e2d03b7a | 2.72, 2.42, 2.42 | 67 | 1858 | 33653 |
| full-accept | 8a94f1cf | 2.04, 2.32, 2.38 | 67 | 1858 | 33650 |
| menu-accept | 8a94f1cf | 1.25, 1.68, 2.04 | 67 | 1858 | 33652 |
| cross-base | 4f0c919d | 3.17, 2.66, 2.37 | 67 | 1858 | 33523 |
| cross2-base | 4f0c919d | 1.79, 2.27, 2.25 | 67 | 1858 | 33531 |
| cross2-head | 8a94f1cf | 1.86, 2.13, 2.19 | 67 | 1858 | 31336 |
| flight-broken | 57d08932 | 1.20, 1.24, 1.40 | 67 | 1858 | 35856 |
| flight-repair | 44a8394f | 1.45, 1.40, 1.43 | 66 | 1842 | 35861 |
| flight-ext | b2ef04fc | 1.87, 1.65, 1.52 | 67 | 1842 | 35859 |
| flight-preexisting | 06979b48 | 1.62, 1.72, 1.58 | 67 | 1842 | 35854 |
| flight-check | 5a02adaf | 2.02, 1.86, 1.65 | 67 | 1842 | 35852 |
| full-checked | efffd54f | 1.65, 1.82, 1.66 | 67 | 1842 | 35851 |
| cross3-base | 4f0c919d | 1.72, 1.92, 1.75 | 66 | 1842 | 35854 |
| cross3-head | efffd54f | 4.42, 2.64, 2.04 | 67 | 1842 | 33660 |
| full-guarded | a8675fe2 | 3.25, 2.78, 2.17 | 67 | 1834 | 35853 |
| flight-guarded | 05c1eaf0 | 1.35, 2.37, 2.18 | 67 | 1834 | 35861 |
| repeat-checked | b8a774ee | 1.77, 2.37, 2.23 | 67 | 1834 | 35858 |
| menu-guarded | a8675fe2 | 3.74, 2.90, 2.45 | 67 | 1834 | 35862 |
| attached-before | a3093529 | 1.58, 2.70, 2.52 | 67 | 1834 | 35872 |
| attached-original | a19dbce3 | 1.52, 2.24, 2.37 | 67 | 1834 | 35876 |
| attached-after | 730b12fe | 1.62, 2.12, 2.29 | 67 | 1834 | 35856 |
| held-page | 1e84bf65 | 1.58, 1.97, 2.20 | 67 | 1834 | 35850 |
| old-page | 2f1b9956 | 3.12, 2.37, 2.31 | 66 | 1834 | 35849 |
| full-bound | 66876dac | 1.82, 2.10, 2.21 | 67 | 1834 | 35846 |
| bound-rows | f206f07c | 1.44, 1.84, 2.07 | 67 | 1826 | 35852 |
| cross4-base | 4f0c919d | 2.41, 2.11, 2.14 | 67 | 1826 | 35848 |
| cross4-head | 66876dac | 2.06, 2.05, 2.11 | 66 | 1826 | 33654 |
| menu-bound | 66876dac | 3.23, 2.64, 2.35 | 67 | 1826 | 35846 |
| follow-broken | 0686bbc8 | 1.09, 1.28, 1.64 | 67 | 1826 | 35850 |
| full-fixed | 636fad2b | 1.53, 1.41, 1.64 | 67 | 1826 | 35848 |
| supplement2 | f9b6efb3 | 2.07, 2.39, 2.07 | 67 | 1826 | 35827 |
| cross5-base | 4f0c919d | 3.59, 2.90, 2.31 | 65 | 1826 | 35803 |
| cross5-head | 636fad2b | 4.77, 3.35, 2.54 | 67 | 1826 | 33607 |
| pages-comparison-base | 87f94d11 | 1.71, 2.41, 2.32 | 67 | 1826 | 35798 |
| pages-comparison-head | 671f6821 | 2.59, 2.50, 2.36 | 67 | 1826 | 33603 |
| pages-comparison2-base | 31069c26 | 2.84, 2.69, 2.45 | 67 | 1826 | 35802 |
| pages-comparison2-head | 5ee1e4f2 | 5.78, 3.63, 2.83 | 67 | 1826 | 33622 |
| one-comparison-base | 31069c26 | 1.97, 3.23, 2.85 | 67 | 1826 | 35810 |
| one-comparison-head | fca41003 | 1.78, 2.72, 2.69 | 67 | 1826 | 33599 |
| full-one | 030ff9dd | 2.29, 2.85, 2.77 | 67 | 1826 | 35787 |
| guard3-negative | 00c905f2 | 1.10, 1.31, 1.82 | 67 | 1818 | 35790 |
| full-guard3 | 5a96a7a0 | 2.02, 1.70, 1.90 | 67 | 1818 | 35794 |
| supplement3guard | 229003c7 | 1.32, 1.66, 1.84 | 67 | 1818 | 35785 |
| full-guard-tests | 6609c0b9 | 2.76, 1.98, 1.93 | 65 | 1818 | 35775 |
| full-guard-tests2 | 6609c0b9 | 2.51, 2.22, 2.03 | 66 | 1818 | 35782 |
| readd-negative | 1dab3aa5 | 1.09, 1.57, 1.84 | 66 | 1810 | 35773 |
| full-readd | aff34adc | 1.58, 1.53, 1.77 | 66 | 1810 | 35783 |
| supplement-readd | f9605480 | 1.85, 1.79, 1.83 | 66 | 1810 | 35778 |
| shapes | f15880c8 | 1.74, 1.79, 1.82 | 66 | 1810 | 35773 |
| undo-negative | d0225a56 | 1.21, 1.46, 1.68 | 66 | 1810 | 35771 |
| full-undo | 3b0bf0a5 | 1.27, 1.45, 1.64 | 66 | 1810 | 35779 |
| supplement-undo | 61e6ff14 | 1.36, 1.60, 1.66 | 66 | 1810 | 35774 |
| sibling-negative | c79434c1 | 1.15, 1.34, 1.54 | 66 | 1810 | 35769 |
| full-validgroups | 1e5e9cd7 | 2.08, 2.10, 1.84 | 66 | 1810 | 35766 |
| selection-negative | 7a07eccb | 1.67, 2.11, 1.94 | 66 | 1810 | 35772 |
| full-selguard | 258c7bd8 | 1.30, 2.06, 2.01 | 67 | 1810 | 35765 |
| supplement-selguard | 426203ba | 2.96, 2.45, 2.19 | 67 | 1810 | 34949 |
| category-negative | 25e7d8aa | 1.34, 1.85, 2.13 | 65 | 1810 | 31195 |
| full-category | 040bf62c | 1.64, 1.93, 2.12 | 65 | 1810 | 31201 |
| supplement-category | c6d9583a | 1.46, 1.70, 1.95 | 65 | 1810 | 31212 |
| ownership-negative | 57e58975 | 1.62, 1.67, 1.88 | 65 | 1810 | 31219 |
| supplement-ownership | ac57219d | 1.64, 1.88, 1.95 | 66 | 1810 | 31208 |
| full-ownership | 74b8296c | 2.92, 2.47, 2.18 | 66 | 1810 | 31205 |
| source-negative | 5461a095 | 1.19, 1.51, 1.73 | 66 | 1810 | 31198 |
| source-preview | 967b2a62 | 1.31, 1.48, 1.66 | 66 | 1810 | 31203 |
| supplement-source-preview | 97b4c9c2 | 2.15, 1.67, 1.70 | 66 | 1810 | 31070 |
| supplement-runtime | b074431e | 2.13, 2.58, 2.17 | 65 | 1802 | 27483 |
| full-source | c4653034 | 2.36, 2.77, 2.34 | 65 | 1802 | 26640 |
| supplement-case-negative | 1b8bf150 | 1.93, 2.43, 2.32 | 65 | 1802 | 26632 |
| supplement-lettercase | bfa91311 | 1.84, 2.20, 2.23 | 65 | 1802 | 26631 |
| full-lettercase | 12dace37 | 2.48, 2.25, 2.24 | 65 | 1802 | 26640 |
| boundary-negative | c2a76f73 | 1.72, 2.04, 2.11 | 65 | 1802 | 22032 |
| boundary-preview | a5f02247 | 1.96, 1.86, 2.00 | 65 | 1802 | 22026 |
| supplement-boundary-preview | f8228b5d | 2.26, 2.10, 2.08 | 65 | 1802 | 22034 |
| supplement-boundary | 39824a72 | 1.54, 2.26, 2.20 | 65 | 1802 | 22030 |
| scanbench | dc805cd6 | 2.14, 2.24, 2.19 | 65 | 1802 | 22026 |
| scanprobe | 3dda6f08 | 2.11, 2.26, 2.20 | 65 | 1802 | 22025 |
| scanreplay | 7f85016b | 3.12, 2.54, 2.31 | 65 | 1802 | 22023 |
| full-boundary | 6dcd8268 | 2.41, 2.45, 2.30 | 64 | 1802 | 22031 |
| bypass-negative | f59bb657 | 1.47, 1.49, 1.80 | 65 | 1802 | 22033 |
| bypass | cfa5d4ad | 3.16, 2.11, 1.99 | 65 | 1802 | 22030 |
| supplement-bypass | 5b8dda84 | 1.75, 1.90, 1.92 | 65 | 1802 | 22028 |
| full-bypass | cfa5d4ad | 2.62, 2.28, 2.07 | 65 | 1802 | 22025 |
| direct-negative | 975d8597 | 1.35, 1.52, 1.78 | 65 | 1802 | 22053 |
| direct-negative-verified | 975d8597 | 1.62, 1.58, 1.77 | 65 | 1802 | 22050 |
| direct | dcbdd2ec | 2.06, 1.83, 1.84 | 65 | 1802 | 22027 |
| supplement-direct | af4b7f3a | 2.36, 1.98, 1.89 | 65 | 1802 | 22025 |
| dedup-negative | a4f9f8f9 | 2.21, 2.11, 1.96 | 65 | 1802 | 22023 |
| supplement-dedup | d10f693a | 1.71, 1.93, 1.90 | 65 | 1802 | 22039 |
| full-dedup | 8c54c3e4 | 2.43, 2.07, 1.95 | 65 | 1802 | 22035 |
| peers-negative | 294e4956 | 1.19, 1.49, 1.77 | 65 | 1802 | 22029 |
| peers | 1c97e01b | 1.25, 1.41, 1.69 | 66 | 1802 | 22026 |
| supplement-peers | 1e30c765 | 2.41, 1.72, 1.77 | 65 | 1802 | 22023 |
| supplement-peers2 | 77ffece5 | 2.04, 2.08, 1.92 | 64 | 1802 | 22029 |
| full-peers2 | 2e11603a | 5.57, 3.41, 2.46 | 65 | 1802 | 22026 |
| verify-peers | 4d33322f | 1.56, 2.49, 2.36 | 66 | 1802 | 22017 |
| late-negative | b8b024f1 | 1.29, 1.60, 1.96 | 66 | 1802 | 22017 |
| late | 9130df39 | 3.59, 2.27, 2.17 | 65 | 1802 | 22014 |
| full-late | 9130df39 | 2.01, 2.21, 2.16 | 65 | 1802 | 22020 |
| supplement-late | f944c334 | 2.78, 2.68, 2.41 | 65 | 1802 | 20246 |
| verify-late | 4c78a79e | 3.74, 3.08, 2.60 | 61 | 1802 | 18291 |
| fullmode-negative | eccdf38b | 1.39, 1.56, 1.99 | 63 | 1802 | 17456 |
| fullmode-base | 1ac61fcd | 1.92, 1.88, 2.07 | 63 | 1802 | 17453 |
| fullmode-controls | 587f1d3b | 1.60, 2.02, 2.11 | 63 | 1802 | 17459 |
| fullmode | bfbf1f92 | 1.84, 2.00, 2.08 | 63 | 1802 | 17456 |
| supplement-fullmode | 91d717f9 | 3.42, 2.41, 2.22 | 63 | 1794 | 17455 |
| full-fullmode | bfbf1f92 | 4.29, 3.08, 2.51 | 63 | 1794 | 17453 |
| manual-base | b2caf51b | 2.04, 2.34, 2.35 | 64 | 1794 | 17449 |
| manual-negative | 0605fabc | 1.62, 2.33, 2.38 | 64 | 1794 | 17444 |
| manual-tests-negative | 611ceea5 | 3.15, 2.67, 2.50 | 64 | 1786 | 17443 |
| manual-new | 9a470f5c | 4.56, 3.31, 2.76 | 64 | 1786 | 16632 |
| supplement-standalone | 8439f99d | 3.61, 3.37, 2.87 | 64 | 1786 | 14913 |
| full-standalone | b1bcb310 | 4.09, 3.76, 3.11 | 62 | 1778 | 13412 |
| sourcepolicy-control | 05951ab7 | 1.48, 1.71, 2.23 | 62 | 1778 | 9590 |
| sourcepolicy-before | a4ef617d | 3.13, 2.24, 2.37 | 63 | 1778 | 9586 |
| supplement-sourcepolicy | 1095ce92 | 1.27, 1.44, 1.74 | 64 | 1770 | 9562 |
| full-sourcepolicy | bed45f05 | 2.80, 2.14, 1.97 | 64 | 1770 | 9349 |
| pictogram-control | 08a24565 | 3.16, 2.65, 2.29 | 64 | 1228 | 10991 |
| full-pictogram | eaa0b7cf | 3.47, 3.03, 2.49 | 63 | 1228 | 10994 |
| preferred-manual-base | dea4b8ba | 2.62, 3.08, 2.80 | 61 | 1228 | 10455 |
| preferred-manual-before | 052fd408 | 5.72, 3.64, 3.03 | 60 | 1228 | 10997 |
| supplement-preferred-manual | b35e88e9 | 2.58, 3.10, 2.92 | 62 | 1228 | 10775 |
| full-preferred-manual | de873e7a | 1.84, 2.54, 2.72 | 62 | 1228 | 11744 |

All three Windows sessions used 8 CPUs, .NET SDK 10.0.404 and the fixed worker
in its interactive session. All checks below found no competing jobs or
deployment lock. The worker lease covers only the active session.

| Session | Operation | UTC | CPU % | Free MB | Swap MB | Free GB on disk |
| --- | --- | --- | ---: | ---: | ---: | ---: |
| Profile | prepare | 00:24:34 | 6 | 8772 | 0 | 46 |
| Profile | build-55320b1e0f | 00:26:11 | 1 | 8859 | 0 | 46 |
| Profile | launch-trace | 00:27:44 | 2 | 8967 | 166 | 45 |
| Profile | build-4f0c919d8b | 00:29:17 | 2 | 8997 | 363 | 45 |
| Profile | build-51af656cf2 | 00:32:37 | 3 | 9163 | 504 | 45 |
| Profile | build-24e5eb7498 | 00:34:25 | 0 | 9082 | 504 | 44 |
| Profile | paired-ab | 00:35:49 | 1 | 9019 | 504 | 43 |
| Second | prepare | 02:07:33 | 6 | 7469 | 0 | 46 |
| Second | build-4f0c919d8b | 02:08:20 | 0 | 8609 | 0 | 46 |
| Second | build-8a94f1cf4d | 02:09:31 | 2 | 8544 | 0 | 45 |
| Second | warm-final | 02:10:50 | 2 | 8650 | 77 | 45 |
| Second | final-ab | 02:11:36 | 0 | 8691 | 208 | 45 |
| After review | prepare | 04:32:50 | 1 | 8683 | 0 | 42 |
| After review | build-4f0c919d8b | 04:33:37 | 1 | 8750 | 0 | 42 |
| After review | build-5a96a7a03e | 04:34:57 | 1 | 8701 | 0 | 41 |
| After review | warm-checked | 04:36:36 | 0 | 8868 | 115 | 40 |
| After review | checked-ab | 04:37:36 | 19 | 8877 | 294 | 40 |
| After review | cycles-5a96a7a03e | 04:46:42 | 0 | 8980 | 423 | 40 |
| After review | idle-baab | 04:50:42 | 1 | 8947 | 423 | 40 |

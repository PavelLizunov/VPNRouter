# Desktop startup, disk use and CPU time

- Owner: VPNRouter desktop performance cycle
- Branch: dsh/perf-desktop-cycle
- Base: 8a903209641d76515de95cdf7f3b81ac0bbe3a39 (v2.54.1-r3)
- Roadmap: owner request for measurable startup, disk and CPU improvements
- Risk: high - status adoption and the Windows update handoff must stay correct.
- Blast radius: desktop startup, runtime polling, embedded resources, Windows update staging and publication.
- Rollback: revert the task commit. Keep the existing install snapshot and failure recovery paths. Older builds can sweep stale staging attempts.

## Why

The desktop checks for a tunnel child and parses settings even if the ownership
lock is free. Windows stages a full preview and extracts the verified archive
again for publication. Measure what the user actually waits for and distinguish
installed bytes from transient copies and whole-app cost from component costs.

## What

Inspect Program.Main, App.OnFrameworkInitializationCompleted, MainWindowViewModel
startup and runtime status, RuntimeStatusDetector, the desktop resources and
UpdateChecker staging and Windows helper. Preserve settings, status accuracy,
startup recovery, consent, manual selection, coexisting helpers, signed rollback,
archive checks and the installation lock. Never reuse a mutable preview to
install an update. Do not remove runtime dependencies, change VPN protocols,
publish another version or alter the user's main branch in this task.

## How

1. Establish a baseline on the released commit. Separate process start to the
   window open event, process CPU over a fixed interval, installed files and
   per-attempt update files. Use the same environment and input for each pair.
2. Remove measured redundant work. Do not move mandatory validation past an
   operation that needs it. Keep uncertain ownership conservative. Limit
   cleanup to known files in the current, verified attempt.
3. Use synthetic settings and isolated update fixtures for repeatable tests.
   Exercise stale status, failed or parallel updates, rollback and normal
   launch. Record observable limits, including unavailable hardware.
4. Review the result independently. Attach exact revision checks to the PR.

## Outcome

Both revisions use the same Windows x64 self-contained Release publish procedure.
The comparison uses baseline 8a903209 and product snapshot 40724cd8. Only
test cancellation tokens and documentation changed in a0f1395f. The release
itself was not modified. Wall time and CPU time have different units of work.
A severalfold improvement applies to specific repeated operations and temporary
storage. The whole launch and installed size improved less.

### Windows desktop

Replace the seven App, CLI, Core and Service binaries in separate copies of
the same verified r3 package. Check all seven file hashes and product versions,
the 292-entry layout and the package digest. Use the fixed worker and verifier
with the same existing profile. Run A/B, restore r3, then B/A/A/B/B/A and
restore r3 again. Exclude both restores. These are four launches per revision,
with no OS cache flush. Time starts at the desktop process creation and ends
at the launch counter success in the window Opened handler, after sizing.
This excludes the launcher and does not measure the first user input.

| Metric | 8a903209 | 40724cd8 |
| --- | ---: | ---: |
| Launch, median ms | 3470.02 | 3055.49 |
| Launch range, ms | 3397.21 to 3529.55 | 3048.23 to 3113.36 |
| Desktop CPU, median over first 8 s, ms | 4937.50 | 4570.31 |
| Desktop idle CPU, sum of four 32 s windows, ms | 812.50 | 140.625 |
| Median private bytes at 47 s | 103172096 | 97251328 |
| Installed app directory, logical bytes | 182024491 | 181315371 |
| Matched lab ZIP, bytes | 77238864 | 76547263 |

Idle samples start 15 s after launch, with one open desktop and no tunnel.
Each process CPU counter advances in 15.625 ms ticks. The four idle samples
were 9, 13, 13, 17 ticks and 1, 6, 1, 1 ticks. Compare the totals, not a
ratio of single ticks. The absolute change is small and says nothing about
throughput or CPU under active VPN traffic. Both copies use the same runtime
and core. Installer-only resources and a duplicate bitmap cost 709120 bytes.

### Windows update staging

Exercise both published r3 packages on the isolated Mac using their verified
SHA-256 values, legacy extraction, preview and separate full publication
extraction. Compare launcher bytes and confirm the app and launcher exist in
the final tree. Counts exclude directories. Byte sums exclude the active
installation, rollback backup, filesystem allocation and helper metadata.

| Package | ZIP bytes | Previous preview | New preview | Full publisher tree |
| --- | ---: | ---: | ---: | ---: |
| Full | 77341721 | 292 files, 182025554 B | 1 file, 2649600 B | 182025554 B |
| Update | 77223688 | 289 files, 181753698 B | 2 files, 3185152 B | 184403298 B |

With the full ZIP included, preparation uses 79991321 instead of 259367275
bytes. Adding the publisher tree gives a calculated staging peak of 262016875
instead of 441392829 bytes. Every compressed entry is read before restart.
The initial space check cannot reserve space against unrelated writers.
Publication verifies the hashed stream again. On handoff the desktop releases
its own attempt. On success the helper removes only its private release tree.
A cleanup failure leaves the existing stale sweep available.

### Isolated Mac mini benchmarks

On each revision seed the same synthetic subscription and launch five new
test processes per size. Start just before Avalonia setup and the optional
read-ahead. Stop after showing the main window, draining the dispatcher and
capturing a rendered frame. Disable background services in the fixture.
Medians below measure a headless render, not native macOS application launch.

| Metric | 8a903209 | 40724cd8 |
| --- | ---: | ---: |
| Frame with 5 servers, ms | 562.18 | 514.77 |
| Frame with 500 servers, ms | 734.26 | 550.62 |
| Model ready with 500 servers, ms from start | 400.57 | 218.36 |
| Process CPU to 500-server frame, ms | 727.25 | 688.34 |
| Managed bytes allocated to 500-server frame | 71221432 | 58590544 |

Benchmark the same settings with 5, 100 and 500 rows after one warm-up round.
Take medians over seven batches using the same fixture with tiered compilation
disabled only for the warm component test. Time three settings loads, one
bound list rebuild, one manual open and ten idle checks per batch, dividing
each time by the operation count. Verify the row count and manual group list.
The warm fixture uses an in-memory store for the model. Component times cannot
be summed to predict the window time.

| Median per operation in ms | 5 rows, A / B | 100 rows, A / B | 500 rows, A / B |
| --- | ---: | ---: | ---: |
| Rebuild subscription rows | 0.881 / 0.315 | 9.702 / 0.566 | 49.167 / 1.562 |
| Idle runtime check | 4.028 / 3.260 | 9.158 / 3.768 | 33.293 / 3.522 |
| Settings load | 0.872 / 1.215 | 11.504 / 9.709 | 61.913 / 57.916 |
| First manual open | 6.000 / 9.121 | 12.634 / 12.851 | 11.731 / 12.555 |

A is the baseline rerun closest to B in time and machine load. The earlier
baseline at lower load measured 47.715 ms per 500-row rebuild and 28.252 ms
per idle check. Both show large reductions. For 500 rows, the new code used
1.563 vs 49.077 ms of process CPU per rebuild and 3.522 vs 33.793 ms per idle
check. Allocations on the calling thread fell from 24.16 to 0.50 MB per idle
check and 54.01 to 39.45 MB per settings load. Building manual groups on
demand moves a small cost to first open. The 5-row settings load is also
slightly slower. Neither microbenchmark represents network latency.

## Verification

1. Build - Release solution on the ARM Mac and matched Windows publishes
   completed. The final focused solution build at a0f1395f had zero errors
   and 377 warnings, the same warning count as the baseline.
2. Tests - 375 passed, four platform skips and zero failures in the focused
   run. Full Mac suite at 8a903209 had 6066 passed, 173 skipped and 19 failed.
   At 40724cd8 it had 6085 passed, 173 skipped and 12 failed. All 12 also
   failed on the baseline. Seven rollback tests now use the same emulated
   Windows x64 context at both gates. Production uses the real host.
3. Docs - see the DESKTOP entries and three deferred MAC entries in
   [the defect ledger](OPEN-DEFECTS.md). Scope checked with git diff --check.
4. Review - independent passes on startup and publication at 5461e7a5 led to
   the free space check, atomic file sharing, the checksum test correction,
   abandoned stage cleanup on channel change and deduplication of the default
   process lookup. Final review and hosted checks are attached to delivery.
5. UI - isolated headless render, page smoke tests, manual group population
   and the Windows launch measurements above. No live user screenshots.
6. Integration - ZIP measurements above. Hosted Windows publisher, full CI
   and exact head checks are required on the PR. No release in this cycle.

In an isolated copy, five deliberate defects produced six expected failures
(stale text, stale environment expansion, excess extraction for both layouts,
insufficient space and incorrect cleanup). Restored source was clean.
A separate YAML equivalence check compared the baseline and new parser for
aliases, unknown fields, invalid roots, duplicate keys, a 70000-item input
and a one-shot read. An initial fixture incorrectly expected an alias to an
ignored field to resolve. Both implementations rejected it and accepted an
alias to a retained field. Hidden status animation produced no observed ticks,
so no animation changes were made.

The previous r3 publication had 18 files and 17 strict post-publication checks.
Its deferred Windows verification completed on 2026-12-28 from 22:13:59 to
22:18:45 UTC. Both cold cycles passed HTTPS and UDP checks through the tunnel
at five payload sizes with no classified errors. Cleanup passed. After the
performance trials the original seven installed files matched r3, the client
was idle and the private checkout and two test packages were removed.
The worker was released. These connectivity results apply to r3 only.

## Worker preflight

Both workers used .NET 10.0.404. The Windows VM had eight logical CPUs, an
interactive shell and no competing jobs or verifier lock. Before the release
check and matched publish and launch runs, CPU was 1 to 42 percent, RAM free
8689 to 9397 MiB, page file used 0 to 663 MiB and disk free 50 to 53 GiB.
The two measurement preflights were 15 and 5 percent CPU, 9397 and 9310 MiB
free RAM, 663 and 648 MiB page file and 50 GiB disk free.

The ARM Mac had 10 CPUs, SDK 26.5, 3072 MiB swap and no competing build jobs
at accepted preflights. Declined busy attempts ran no tests. Each row reports
load averages over 1, 5 and 15 minutes, free memory percentage, used swap MiB
and free disk MiB.

| Run | Snapshot | Load | Free % | Swap used | Disk free |
| --- | --- | --- | ---: | ---: | ---: |
| Earlier warm baseline | 8a903209 | 1.86, 1.82, 1.68 | 67 | 1774 | 40877 |
| Full baseline | 8a903209 | 3.66, 3.28, 2.38 | 67 | 1774 | 40423 |
| Focused before review | 5461e7a5 | 1.90, 2.73, 2.52 | 67 | 1774 | 40872 |
| Full product | 40724cd8 | 1.40, 2.07, 2.29 | 68 | 1766 | 40874 |
| First frame baseline | 8a903209 | 1.88, 2.06, 2.22 | 67 | 1766 | 40865 |
| First frame product | 40724cd8 | 1.92, 1.94, 2.12 | 67 | 1766 | 40851 |
| ZIPs | 40724cd8 | 1.89, 2.10, 2.18 | 67 | 1766 | 40596 |
| Faults | 40724cd8 | 5.18, 3.20, 2.61 | 61 | 1766 | 38385 |
| YAML comparison | 40724cd8 | 2.61, 2.94, 2.61 | 61 | 1766 | 38075 |
| Warm product | 40724cd8 | 3.80, 5.02, 4.07 | 63 | 1766 | 26548 |
| Final focused | a0f1395f | 4.29, 4.43, 3.97 | 64 | 1766 | 24237 |
| Warm baseline repeat | 8a903209 | 4.79, 4.11, 3.88 | 63 | 1766 | 32632 |

Earlier exploratory preflights had 1-minute load 1.32 to 4.12, free memory
67 to 69 percent, swap used 1766 to 1782 MiB and 40825 to 40881 MiB free disk.

# Balance the Windows test suite across four runners

Branch `dsh/ci-windows-balanced` starts at
`5b069b570a13ac943397466ae329dde0b53b1e41`. This is a follow-up to
[#870](https://github.com/PavelLizunov/VPNRouter/pull/870) after #871.

## Why

The unchanged test tree at `14adcdd9` took 752 seconds in
[52007508771](https://github.com/PavelLizunov/VPNRouter/actions/runs/52007508771).
Windows took 749 seconds and Linux 234. Four diagnostic exports account
for about 182 seconds on Windows. Hot reload accounts for another 119.
The earlier ten-group experiment finished in 611 seconds, including a
305-second wait for the slowest Windows worker. Its separate shutdown
group now has little work after #871. Measure elapsed time including the
queue and total worker time as separate metrics.

## What

Limit changes to the Windows portion of the .NET workflow, its filter
planner and tests, two rollback fixtures and this record. Use the grouping
and fixture isolation ideas from #870 on the current main test tree. Keep
Linux intact. Preserve Go, the CLI and installer, production code, test
discovery, screenshot producers, hang detection, release job names and
checks for protected settings. Do not change any published tag.

Risk is medium. An omitted test or a failed group masked by a green
summary could allow a bad release. More runners can also increase the
queue. Revert this change independently if coverage, timing or reliability
regresses.

## How

1. Record the unsplit control on this branch. Check how long the queue,
   preparation and test steps take. Keep the test results for comparison.
2. Balance three Windows groups by the observed costs. Route every other
   case to a fourth group by default. Keep tests serial inside each process.
   Run the CLI and installer checks once and preserve the four Windows
   and three Linux screenshots.
3. Require all four results before the existing Windows check can pass.
   Reject inconsistent groups, failed commands, missing results and empty
   or skipped-only runs. Use separate data directories for the affected
   rollback tests, even when they run alongside unrelated tests.

## Verification

1. Build - hosted Release build on the precise PR revision.
2. Tests - partition and failure checks, all applicable Windows and Linux
   tests, the executable installer checks and the existing release contracts.
3. Documentation - record the control and measured result, including queue
   and total worker time, with limitations and a rollback path.
4. Review - independent inspection of the earlier experiment identified
   fixture isolation, mandatory job names and screenshot ownership as
   constraints. Recheck the implemented workflow and its failure paths.
5. UI - preserve the isolated screenshot checks. No app UI change or
   deployment is planned.
6. Characterization - compare case names, counts, outcomes, duplicate cases,
   the screenshot set and the Linux HTTPS check on the same test tree.

## Outcome

The unsplit [control](https://github.com/PavelLizunov/VPNRouter/actions/runs/52017784592)
at `799571c7` passed all seven checks on the first attempt. The .NET
workflow took 720 s from creation to completion and used 1,106 worker
seconds. Windows waited 2 s, ran for 718 s and recorded 6,302 passes
and 54 skips. The CLI and installer used 35 s together. Linux waited
9 s, ran for 215 s and recorded 6,126 passes and 131 skips, plus the
separate routing screenshot test. The HTTPS interruption check passed.

The Windows matrix runs the CLI and installer once with the two report
exports. A second group covers the other two archive exports and startup.
A third covers hot reload, the post-ship verifier and rollback relaunch.
All remaining cases, including new fixtures and the four required desktop
screenshots, stay together. The combined Windows job retains its release
check name and requires success from the whole matrix. Both rollback
fixtures restore the previous data path after testing. Checks for pinned
configurations are unchanged.

The Windows log from `14adcdd9` has the same test tree as the control.
Applying the initial prefixes to 6,356 recorded cases assigns 12, 71, 108 and
6,111 passes respectively, with no overlap. All 54 skips land in the
last group. Reported durations sum to about 126, 152, 146 and 156 s per
group before setup and rounding. These are estimates.

To check coverage across runs, compare each group's SHA-256 of sorted
UTF-8 lines joined by LF without a trailing LF. Each line contains
`Passed` or `NotExecuted`, a space and the fully qualified method name
before the first opening parenthesis. Duplicate rows count. Arguments
are omitted, so this checks outcomes and multiplicity by method only.
Use the actual TRX result rows for skips. The SDK reported zero in the
skip counter even with 131 skipped Linux cases. A report must account
for every row and at least one pass. The job deletes stale results first.

Independent inspection of the workflow and both rollback fixtures found
no blocking change to the release job name, failure propagation, installer,
screenshots or pin checks. The workflow and Python sources parsed cleanly.
No local builds or project test runs were performed. No product UI change,
live Windows installation or release is involved.

### First split and adjustment

All 11 checks passed at `e94ead90` on the first attempt. The [first
split](https://github.com/PavelLizunov/VPNRouter/actions/runs/52021119105)
took 347 s including queue, down 373 s from the control. The sum of
worker durations rose from 1,106 to 1,618 s. These figures describe the
.NET workflow and exclude the independent fingerprint check. All four
Windows jobs waited 2 s. In matrix order they took 265, 283, 307 and 335 s.
The combined Windows check finished 9 s after the last group.

All four method and outcome digests matched the reference. Windows kept
6,302 passes and 54 skips. Linux kept 6,126 passes and 131 skips plus
the separate routing screenshot test. The installer, HTTPS interruption
and all seven screenshots passed. Independent review of the planner and
its negative cases found no blocker. If a future SDK changes the result
format, check the logged version and counts before changing validation.

The default group finished 70 s after the first one. Move the release
tooling, safety and defect-gate fixtures to the installer group and the
updater download fixtures to the archive group. Their previous Windows
durations add up to about 27 and 8 s respectively. This changes only
placement. The same four machines, checks and default group remain.
Compare the adjusted run and the control in
[#880](https://github.com/PavelLizunov/VPNRouter/pull/880). Hosted
capacity and build times can vary across runs.

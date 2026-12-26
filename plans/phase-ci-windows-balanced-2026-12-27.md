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

The baseline commit changes only documentation. Record the implementation
and measurements separately from estimates. A target of five to six
minutes includes queue time and depends on hosted capacity.

# Windows development builds during edits

- Branch `build/during-edits-20261229`, initially at `8a903209`.
  The implementation moved by fast-forward to `4f0c919d` before verification.
- Medium risk. A cached assembly from a different checkout can hide a regression.
- Scope limited to developer tooling and evidence. Keep workflows, application
  behaviour, release gates, update payloads and external publication unchanged.
- Roll back by omitting the opt-in preparation step. Keep the ordinary build
  and every verification step on the exact final checkout.

## Why

The four Windows jobs each restore and build the Release tests. Measure the
last finishing group, including setup, report-only packaging, queue and transfer.
Compare work per machine as well as time to the final result.

## What and how

Replay `67f623cf -> 9ea807e7 -> 4fec4117` (tree of `a1034c8a`).
Keep the publisher fixes ending at `22cf2fdd` for a separate comparison.
Use a dedicated worker and the existing .NET SDK, MSBuild, NuGet and test
runner. Count embedded and linked sources outside the owning project, generated
files, environment, SDK, OS and version metadata. Try a single build and four
consumers before deciding whether any transfer is worth keeping. A preparation
failure, interrupted run, changed input or different checkout must never approve
a candidate. The normal final build and tests remain authoritative.

## Verification

1. Build. Measure the Release project and solution on the worker.
2. Tests. Compare clean and prepared output and run applicable contracts.
3. Docs. Record commands, costs, evidence and limits here.
4. Review. Check independent findings against source and measurements.
5. UI. N/A, no user interface or shipped build change.
6. Characterization. Replay the same commits and compare full group outcomes.

## Outcome

Use the optional preparation when a dependency cache is cold. Keep the normal
final build. Hosted jobs and release authorization are unchanged.

## Developer workflow

On a reserved worker after its ordinary capacity check, use one saved
checkpoint while the last edits are in progress. Run this in the same
OS account and NuGet environment as the eventual build.

```powershell
$point = git rev-parse HEAD
python tools/prepare-tests/prepare.py --sha $point
```

Wait for the command to finish before replacing the checkpoint in the
worker checkout. Each invocation has a per-checkout lock, a private
temporary MSBuild output path and a 15 minute deadline for the restore.
At that point cancellation starts. Cleanup waits for the helper
to exit and can take longer if the operating system suspends it.
It has no remote trigger. Skip it on a busy worker or for warm packages.
If interrupted or unsuccessful, the normal implicit restore is sufficient.

On the clean **final** commit run the existing Release build including restore.
Always regenerate sources, resources and revision stamps under the actual SDK,
platform, RID, configuration, package sources and environment. Leave all final
tests, installer checks, verification and release requirements in place.
Never transfer a development build directory or a test receipt to another
revision. Reset a doubtful intermediate directory by using a fresh task
checkout.

## Measurements during development

The DNS chain ended at the tree of `a1034c8a`. On the ARM Mac worker with
SDK 10.0.404 and empty private NuGet caches, the final wait for a Release
test build and 94 DNS-related checks fell from 138.84 s to 16.60 s. Package
preparation ran for 127.14 s during a recorded 388 s editing interval.
This is one observation per variant. It measures the test project, separate
from Windows verification. With packages already present, the clean build
wait was 16.16 s, versus 15.86 s with early compilation and a second build.
Both invocations of the compiler visited all five projects including the
then-present UiProbe. The assembly version includes the Git commit. On the
unrelated publisher chain ending at the tree of `acc80841`, early compilation
increased the final wait from 16.29 s to 18.59 s, with 88 matching tests.
The extra compilation is omitted.

A second empty-cache pair using the final pipe controller took 98.35 s
and 101.05 s from the first replayed edit. Corresponding waits from the
last edit were 98.30 s and 14.98 s. The preparation cost 85.96 s.
Final restore, compilation and test execution were 83.92 / 11.66 / 2.53 s
and 0.68 / 11.56 / 2.55 s. Both caches contained 63 archives totalling
499,837,459 bytes. Queue and transport to command startup took 0.78 and
26.83 s respectively. Timings omit human pauses. They assume the checkpoint
finishes before the final commit. Keep any overrun on the critical path.

Other held-out inputs with existing packages showed no reliable reason
to prepare. Each pair ran the same set on the same final checkout.

| Final edit | Ordinary wait, s | With restore, s | Matching tests |
| --- | ---: | ---: | ---: |
| FreeConfigs screen, `cf77b24b` | 16.11 | 15.33 | 93 |
| Dependency change, `7fe456a8` | 18.10 | 16.47 | 88 |
| Packaging, `b4a3a348` to `8a903209` | 18.66 | 18.99 | 110 |

The last pair also ran the macOS packaging helper and Python tests. Those
checks took 3.07 and 3.34 s. No disk image was released.

Even two clean builds of the same commit produced different assemblies.
Project asset files matched. Of 351 generated C# files, 350 were identical.
The only difference was in YamlDotNetAutoGraph.g.cs. Replacing its 36 generated
GUID suffixes consistently in first-use order made those texts identical.
This comparison is diagnostic only. The tool reuses packages and never
accepts generated source or assemblies based on a normalized hash.

To isolate an embedded input, fix `SourceRevisionId` to `8a903209` (full
ID) for this experiment only. Build, repeat, append a marker comment only
to `packaging/windows/installer/repair-environment.ps1` in a disposable
commit and return to the original revision. On macOS the four builds took
11.22, 0.78, 11.03 and 11.33 seconds, with 4, 0, 4 and 4 compiler calls.
Only the third Core assembly contained the marker. App embeds that script
only on Windows. After restoration the ordinary 93 contract checks passed.
Never pin this property in a real build.

## Repository history and timing boundaries

The 50 first-parent changes through `8a903209` touched Tests 34 times,
Core 26 times, App 19 times and Android 15 times. Counts overlap. Repeating the count
at `4f0c919d` gives 34, 27, 20 and 14. The
independent DNS checkpoints span 567 s by Git commit time. Their final
tree is the tree on main in run 50730666707. The interval to workflow
creation was 21,048 s. The workflow then took another 835 s. For the three
publisher checkpoints the respective times were 185, 1,026 and 794 s
(run 50812814734). The middle interval includes integration delays.
It cannot be attributed to a runner or recovered by a faster build.

The five recent successful main runs of `test.yml` used four independent
Windows jobs. GitHub step times are in whole seconds, relative to creation.
The final status waits for the last job, including post-steps. Sum counts
worker occupation, including overlapping work.

| Run | Last group | Last finish, s | Final status, s | Sum of Windows runner seconds |
| --- | --- | ---: | ---: | ---: |
| 52183699235 | rest | 296 | 303 | 963 |
| 52179644733 | rest | 317 | 334 | 1048 |
| 52161653962 | reload | 296 | 306 | 1040 |
| 52153115052 | reports | 276 | 284 | 1000 |
| 52139357223 | reload | 312 | 333 | 1060 |

The CLI and installer precede compilation in reports. On these jobs the
test project build lasted 48–133 s, including implicit restore.
A shared build would add a producer, packing, upload, four downloads,
validation and extraction. Retain both the normal build commands and
the complete matrix while evaluating that trade.

## Interruption and recovery

Initial review of snapshot `55fc712d` found two issues in checkout handling
and cancellation. Use explicit untracked-file reporting, ignore only the
tool's Python cache, and compare this worktree's HEAD history before and
after restoring. On the Mac the updated helper left no project assets in
the normal tree, and all 94 test outcomes still matched.

During an SDK failure test on 2026-12-29 at 00:13:16 UTC, an unguarded
group signal used a mock process identifier convertible to 1. The controller
user manager was killed at that timestamp. Other applications and unsaved
work may have been lost. The owner was notified. Do not run the old fixture.
The controller now passes a pipe, never a process identifier. Its only
action on cancellation is to close that pipe and wait. A separate helper
starts the SDK after creating a fresh POSIX session or joining a Windows
Job with a non-inheritable kill-on-close handle. On EOF only the POSIX
helper can signal its own newly created group. It checks the live process,
group and session identifiers for equality, exact integer type and a
value above one. SDK errors propagate as failures. Temporary output is
removed before reporting success. Reject redirected Git metadata and
check both the actual repository root and the current checkout history.

Fourteen tests passed in a private Linux PID namespace with a Python audit
hook blocking real signals. One Windows-specific test was skipped there.
A separate disposable process test in another private namespace preserved
exit codes 0 and 29 and removed a descendant ignoring TERM on pipe closure.
Review found that a child could also survive normal SDK exit. Reproduced
with both codes. The launcher now checks its group on exit. A leftover
child or an unverifiable group fails preparation and triggers cleanup.
Both reproductions stopped the private descendant in 0.16 s. The Mac
sandbox blocks `ps`, so the helper uses libproc to inspect its own group.
After this change the DNS preparation with cached packages took 1.00 s,
left the regular project asset directories empty, and the 94 checks
matched the clean run. The wait after the last edit was 15.03 s.
No history of preparation can authorize a build or a release.

## Measured Windows groups

A reserved eight-core Windows worker ran the original commands on
`8a903209` with SDK 10.0.404. The VM reservation waited 4,046.8 s and
startup took 5.1 s. The isolated SDK transfer was 303,618,098 bytes in
3.75 s, 15.37 s with installation in task storage. The private Git pack
was 26,138,981 bytes in 3.85 s. None of these one-time costs are charged
four times. NuGet packages were available to every trial. Each group
started with empty project outputs. Reports still built the Windows CLI,
compiled both installers with the available Inno compiler and parsed the
PowerShell scripts. The four trials were sequential on one machine.

| Group | Independent build, s | Independent tests, s | Local job, s | Receive, s | Extract and verify, s | Shared tests, s | Passed / skipped |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| reports | 35.88 | 102.38 | 161.38 | 3.11 | 7.17 | 101.23 | 141 / 0 |
| archives | 42.75 | 102.52 | 148.66 | 3.19 | 13.03 | 101.97 | 159 / 0 |
| reload | 43.27 | 137.63 | 184.09 | 3.12 | 7.16 | 137.47 | 51 / 0 |
| rest | 43.03 | 158.91 | 205.17 | 3.01 | 7.14 | 157.95 | 5951 / 54 |

Timing runs from worker script entry to exit of the shard command. The
independent jobs totalled 699.30 worker seconds (716.40 s including SSH
and post-run measurement). In comparison the producer and four consumers
took 631.44 worker seconds, plus 15.71 s spent transferring files.
The producer took 66.41 s, including a 43.53 s build and 20.03 s to hash
and pack. The 237,010,568 byte archive went once to a nearby Linux
controller in 3.29 s and from there four times to clean output directories,
a total of 1,185,052,840 bytes. Extra control and validation steps bring
the transfer time to 26.86 s. The independent rest job used 1.34 GB
of bin and obj. Its consumer used 0.64 GB plus the archive during extraction.

An earlier test-only archive failed the real rollback and relaunch test
in archives. It needs a matching App output tree as well. See
`VPNRouter.Tests/WindowsRollbackRelaunchTests.cs`. The complete package
stores 286 distinct payloads for 284 test files and 105 App files. It checks
the Git commit and tree, OS, SDK, file lengths and SHA256 digests. Only
archives needed both output trees. The first test-only archive was also
expensive over the distant controller. One incoming copy took 91.89 s,
and two outgoing copies took 24.01 and 23.97 s. No four-way result was
inferred from that failed attempt.

The successful set matched on all 6,356 names and outcomes including skips.
The reload controller disconnected during tests. The worker recorded exit
zero, and comparison of its TRX, named outcomes and all 284 files with
the expected inputs succeeded before switching to rest. The worker exit
time is available, the controller finish time is missing. Both rest jobs
created all four required screenshots. Their raw PNG hashes differed.
A separate capture control used just one executable without rebuilding
and checked all 284 file hashes before and after each invocation. Both
runs passed all nine targeted tests. Decoding the PNGs showed differences
at 14,240 pixels in the connection state and 13,995 in automatic selection.
The two assistant images were identical in this control. The original
assistant image difference remains unexplained. Keep screenshot checks
and retention on the actual final revision.

**Model, not a parallel run.** With four such workers available together,
the independent wait is the maximum of the four jobs, 205.17 s. For a
single build add producer and upload, then the maximum of consumer
queue, setup, download, extraction, tests and post-steps. With no local
queue this gives 240.59 s or 237.80 s if setup overlaps production. Even
zero transfer time gives 231.50 s with this packing and validation.
Using each historical run's median setup and build from non-reports jobs,
its actual start and test times and the measured fast transfers gives
329, 314, 310, 287 and 322 s with overlap in table order. Four of five
estimates are slower. Waiting for setup after production loses in all five.
This assumes full network speed for simultaneous consumers. Keep the
four independent jobs. There is no new artifact cache in CI.

On Windows the fixed revision experiment compiled four projects in
46.09 s. The unchanged repeat took 3.50 s with no compilation. The
PowerShell-only marker caused four compilations in 41.38 s. It was in
both Core and App. All 17 rollback and relaunch checks passed in 24.41 s.

## Windows publisher holdout

Replay `6893c0da`, `982f67c1`, `22cf2fdd` from `6dd66bb5`. Each run used an
empty NuGet and HTTP cache. The 99 s interval after the second edit was
longer than both preparations. The final revision ran the real CLI publish
to a temporary folder, five local publisher cases, a Release restore and
build and 88 named contract checks. All three matched on test names and
outcomes. No public upload took place.

| Task | Preparation, s | From first edit, s | Final wait, s | Final restore, s | Final build, s | Checks including publisher, s |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Ordinary | 0 | 141.58 | 141.36 | 35.38 | 38.19 | 44.58 |
| Prepare test packages | 32.31 | 138.50 | 104.73 | 2.50 | 36.84 | 44.50 |
| Also prepare CLI packages | 45.03 | 149.58 | 102.97 | 2.52 | 37.67 | 44.14 |

The final CLI publish itself took 22.23 / 19.91 / 17.64 s. All variants
finished with 149 NuGet archives (570,274,057 bytes), about 2.21 GB of
expanded packages including those archives, 572 MB in HTTP cache and
1.39 GB of bin and obj. Adapter counters cover the whole VM, with about
2.78 / 2.76 / 2.86 GB received across the respective runs. They do not
measure NuGet traffic in isolation. Observations are single runs. The
extra CLI preparation saved only 1.77 s in the last wait and took 12.72 s
more up front. The tool keeps the test package restore only.

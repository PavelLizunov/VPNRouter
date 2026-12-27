# Shorten the path to a verified pull request

- Branch: dsh/ci-merge-latency
- Base: db90d0410efb83792861d33575520a2acaefd3f6
- Owner: VPNRouter CI maintainers
- Risk: medium. Test isolation and evidence for the exact revision must survive.
- Rollback: revert the scheduling and fixture changes together. The brief
  submission rule can be reverted separately. No deployment is involved.

## Why

The task launcher currently waits for a full run on a written plan before
any implementation. In #880 the [brief run](https://github.com/PavelLizunov/VPNRouter/actions/runs/52017784592)
took 720 seconds, followed by two full runs on code. The [last PR run](https://github.com/PavelLizunov/VPNRouter/actions/runs/52022120041)
after splitting Windows took 308 seconds and the [main run](https://github.com/PavelLizunov/VPNRouter/actions/runs/52023153366)
took 324. Measure today's control rather than projecting the old 720 seconds.
Four Windows archive tests spent about 182 seconds in total in
[52007508771](https://github.com/PavelLizunov/VPNRouter/actions/runs/52007508771).
They repeat system inventory while verifying different archive properties.

## What

Keep the written plan before editing. For ordinary tasks include it in
the first verified change instead of making an extra push. Preserve a
separate baseline when needed. Align the execution methodology and task
launcher. Do not exempt files from CI or change the after-push gate.

Investigate a single real, isolated diagnostics export for compatible
assertions in DiagnosticsExporterTests. Keep distinct inputs where a
scenario depends on them. Rebalance run_test_shard.py and its tests using
measured case times. Keep the four hosted Windows runners, full Linux
suite, real installer checks, screenshots and result validation. No
product changes, branch settings, cancellation policy or release changes.
Android and other platform gates keep their existing triggers.

## How

1. Use the brief-only PR revision as the control under today's rules.
   Record creation to completion, required checks, queue, worker time
   and the result set. Separate task planning from time spent waiting
   for CI. No credit for developer time or waiting for approval.
2. Remove redundant setup without losing secret redaction, archive
   contents, update-state, crash or memory assertions. Check failures,
   temporary files, cross-test state, individual runs and new fixtures.
3. Check the exact implementation revision in GitHub. Compare it with
   the control including all applicable jobs. Keep only a measured
   improvement or explain what was rolled back.

## Verification

1. Build: hosted Release build on each revision. Record the final SHA and
   results in [#881](https://github.com/PavelLizunov/VPNRouter/pull/881).
2. Tests: compare Windows and Linux outcomes, planner failure cases,
   all four diagnostic exports, installer and HTTPS checks on GitHub.
3. Documentation: aligned the method, task launcher and brief template.
4. Review: checked isolation, privacy, release coverage and failure
   reporting independently. Findings and changes appear below.
5. UI: no UI change or installation. Preserve existing screenshot gates.
6. Characterization: compare method names, outcomes and repetitions,
   screenshot set and job results. Include queues in elapsed time.

## Outcome

The [control](https://github.com/PavelLizunov/VPNRouter/actions/runs/52108442718)
at `31319abd` passed 11 checks on the first attempt. The two required jobs
finished in 248 s. All checks took 328 s, including 58 s in the queue
for the last Windows group. The .NET workflow used 1,574 worker seconds,
plus 6 s for the fingerprint check. The four Windows exports took 45, 45,
46 and 46 seconds. The Windows reference matched 6,302 passes and 54 skips
by method and outcome. Linux recorded 6,126 passes and 131 skips, plus
the separate screenshot case. All seven screenshot files were uploaded.

The required Linux test step took 148 s. A second host running real
startup probes could take a port between its selection and the launch of
the verification child. Keep those tests and the HTTPS fixture on the
main host. Overlap only six calls using fake HTTP responses or simulated
failover probes. They accounted for 22 s in run 52007508771.

Review of the initial archive-sharing approach found two counterexamples:
a nested summary could pass a check for a root file and the subscription
sample could hide a regression in the generated-mode report. Keep the
four original Windows exports and assertions unchanged. Instead overlap
the two pairs of inventory checks with other tests on their respective
workers, using isolated test processes. Build once per job. Preserve the
existing job names, release gates, hang checks and screenshot filters.

Check the exit code and a fresh, complete report from each host. A
consistent report could still omit one of the selected cases, so also
require the exact methods, pass status and invocation counts in the
isolated host. Reject overlapping methods. The reference inventory
places 180, 159, 51 and 5,966 Windows cases in the four groups once
each. Static checks verified both scripts parse, the workflow matrix
matches the planner, and all isolated cases exist in the reference runs.
Compare the resulting digests and timing after the push. Record the
final evidence in the PR without triggering another run for that text.

The failed scheduled pool run
[52063811679](https://github.com/PavelLizunov/VPNRouter/actions/runs/52063811679)
was a separate event on the main SHA, over six hours after the push.
It read a 470-byte invalid database and stopped before publication.
The main push checks completed successfully. No release or scheduled
publisher is being run as part of this PR.

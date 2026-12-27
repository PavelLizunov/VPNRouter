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

1. Build: pending hosted Release build on the PR revision.
2. Tests: pending complete Windows and Linux runs, shard planner negative
   cases, diagnostic export assertions, installer and HTTPS checks.
3. Documentation: pending matching task rules, reference checks and outcome.
4. Review: pending independent correctness, privacy and coverage review.
5. UI: no UI change or installation. Preserve existing screenshot gates.
6. Characterization: compare method names, outcomes and repetitions,
   screenshot set and job results. Include queues in elapsed time.

## Outcome

Pending control and implementation. The failed scheduled pool run
[52063811679](https://github.com/PavelLizunov/VPNRouter/actions/runs/52063811679)
was a separate event on the main SHA, over six hours after the push.
It read a 470-byte invalid database and stopped before publication.
The main push checks completed successfully. No release or scheduled
publisher is being run as part of this PR.

# Build the Android APK and Play bundle in parallel

- Branch: dsh/ci-android-distributions
- Base: a7316a96b0fc90284ea7259736f2ff6cfecb50da
- Risk: medium. The verifier needs outputs from both builds and must reject missing, stale or mismatched packages.
- Rollback: revert this PR independently to restore the previous scheduling and checks.

## Why

The Android compile workflow took a median 357 seconds over the last 25 successful first attempts. APK and Play build / verification steps each take over two minutes and run one after the other. See run 51979817402.

## What

Split the independent Release arm64 builds in android-compile.yml. Keep the default restore checksum check around the Play build, original Java and version gates, attested core, ABI and tag checks, bundletool hash, manifest and split validation, exact head checkout and restricted device artifact. No production signing, releases, secrets or third-party runners.

## How

Run both builds on the same PR revision. Bind the verification job to successful builds and their run-scoped packages. Check the missing package and mismatched digest paths, APK/AAB isolation, the Android verifier tests, workflow syntax, exact output path and artifact visibility. Measure the final job including transfer costs.

## Verification

1. Build - pending hosted Release checks at the PR revision.
2. Tests - pending targeted checks and the existing hosted suites.
3. Documentation - brief and CI-ANDROID-DISTRIBUTIONS recorded. Update the outcome with observed evidence.
4. Review - check correctness, failure paths, concurrency and coverage before handoff.
5. UI - N/A. No user interface change or release. Preserve existing screenshot gates.
6. Characterization - compare the original checks, artifacts and measured timings with the new run.

## Outcome

Baseline only. No implementation in this commit. The PR will distinguish measured elapsed
time from a 30-day projection and disclose any outstanding checks.

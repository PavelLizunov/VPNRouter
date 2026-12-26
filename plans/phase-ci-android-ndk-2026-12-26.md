# Reuse the Android compiler already available for leak probes

- Branch: dsh/ci-android-ndk
- Base: a7316a96b0fc90284ea7259736f2ff6cfecb50da
- Risk: low. A runner image may lack the compiler. Keep installation as a fallback and fail on a missing executable.
- Rollback: revert this PR independently to restore the previous scheduling and checks.

## Why

The Android leak workflow looks only six levels below the SDK. The side-by-side compiler is eight levels deep. Its platform and NDK step took a median 64.5 seconds in 30 successes versus 3 seconds for the same platform without an NDK install. See run 51979817389.

## What

Align the NDK check in android-leak-test.yml with the probe builder. Keep Android platform 36, build tools, the pinned NDK fallback, both probe APKs, production x64 build, pinned core and both emulator checks. No app, signing, policy or permission changes.

## How

Exercise the locator with installed, incomplete and absent NDK paths. Check workflow syntax. Verify the compiler used by the build, the install step duration and both API 28 and API 34 results in CI.

## Verification

1. Build - pending hosted Release checks at the PR revision.
2. Tests - pending targeted checks and the existing hosted suites.
3. Documentation - brief and CI-ANDROID-NDK recorded. Update the outcome with observed evidence.
4. Review - check correctness, failure paths, concurrency and coverage before handoff.
5. UI - N/A. No user interface change or release. Preserve existing screenshot gates.
6. Characterization - compare the original checks, artifacts and measured timings with the new run.

## Outcome

Baseline only. No implementation in this commit. The PR will distinguish measured elapsed
time from a 30-day projection and disclose any outstanding checks.

# Reuse the Android compiler already available for leak probes

- Branch: dsh/ci-android-ndk
- Base: a7316a96b0fc90284ea7259736f2ff6cfecb50da
- Risk: low. A runner image may lack the compiler. Keep installation as a fallback and fail on a missing executable.
- Rollback: revert this PR independently to restore the previous scheduling and checks.

## Why

The Android leak workflow looks only six levels below the SDK. The side-by-side compiler is eight levels deep. Its platform and NDK step took a median 64.5 seconds in 30 successes versus 3 seconds for the same platform without an NDK install. See run 51979817389.

## What

Align the NDK check in android-leak-test.yml with the probe builder. Keep Android platform 36, build tools, the pinned NDK fallback, both probe APKs, production x64 build, pinned core and both emulator checks. When retrying an emulator alone, reuse the successful build attempt from the same workflow run. No app, signing, policy or permission changes.

## How

Exercise the locator with installed, incomplete and absent NDK paths. Check workflow syntax. Verify the compiler used by the build, the install step duration and both API 28 and API 34 results in CI.

## Verification

1. Build - hosted Release check on the head of #873.
2. Tests - targeted checks below and hosted suites on #873.
3. Documentation - brief and CI-ANDROID-NDK recorded.
4. Review - check correctness, failure paths, concurrency and coverage before handoff.
5. UI - N/A. No user interface change or release. Preserve existing screenshot gates.
6. Characterization - compare the original checks, artifacts and measured timings with the new run.

## Outcome

Use the probe builder's NDK lookup before installing the pinned fallback.
Both paths now require an executable wrapper that can report its version.
Two reviewers identified a broken executable wrapper. A fixture reproduced
the incorrect selection before the change. The lookup now skips failed,
missing and timed-out executables. It retries after a fallback installation.
The emulator download uses the successful build's attempt in this workflow
run so a retry can reuse the original APK set during its retention period.

The compiler fixture covered absent, non-executable, invalid, broken-link,
override and working side-by-side installations. It and the targeted emulator
contract test passed. Both workflow syntax and the scoped diff check passed.
The baseline had a median 64.5 s SDK step across 30 runs. Verify the actual
compiler, both Android API levels and the full job duration on this PR.

See [PR #873](https://github.com/PavelLizunov/VPNRouter/pull/873) for the
hosted checks, final revision, timings and 30-day projection. No production
deployment or release is part of this comparison.

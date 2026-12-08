# Android private UDP verification for issue #689

- Branch: `dsh/android-689-private-udp-verify-20261207`
- Base: `3b2938e7c7ec7d75930b24ba443f7af58f4909af`
- Risk: medium. The change touches Android candidate admission and the shared verification transport.
- Rollback: revert the task commit. Existing profile data and package selections have no schema change.

## Why

Android's established split tunnel uses a private command socket and validates package-scoped listener policy. The Android Games/Voice pre-connect verifier still uses an unprotected local UDP inbound. The verifier must prove candidate UDP carriage without exposing a separate local IP listener.

## Scope

Use the existing authenticated TLS verification proxy for Android UDP checks. The pinned core supports UDP over a CONNECT stream and sends the resulting packets through the configured candidate. Preserve positive UDP proof, response validation, cancellation, the two HTTPS checks, candidate selection policy and desktop verifier behavior. Keep the established Android tunnel policy, core pin, profiles and package settings intact.

## Verification

1. Build the exact revision in CI and produce an Android APK for acceptance.
2. Run regression tests for protected transport, candidate UDP proof, invalid response, cancellation and the embedded listener boundary. Run the affected suites and full CI.
3. Record source and observed acceptance evidence here and reconcile the defect ledger.
4. Review Android and Core integration independently, including the pinned core's transport behavior.
5. On an authorized Android test target, collect app-owned socket counts during a Games/Voice probe, during Include and Exclude, and after Stop. Validate the successful route using an isolated test candidate.
6. Verify existing desktop and non-Games Android callers retain their behavior.

## Outcome

Android Games/Voice selection now carries the UDP check through the existing
authenticated CONNECT proxy with a pinned TLS certificate. The pinned core
emits the datagram through the candidate. Selection still requires both
HTTPS checks and a matching UDP response. The embedded config rejects a
separate UDP inbound. Desktop keeps its existing datagram path.

The loopback fixtures exercise the real pinned core with a task-owned UDP
destination. They cover a successful retry, a mismatched response, a silent
destination and cancellation. The config and framing tests cover the embedded
listener boundary and bounded reads.

All eight CI checks passed on `4f195563`. Linux executed four pinned-core
loopback cases and 18 focused cases. Windows passed 5,614 tests with 51 skipped.
[Linux CI](https://github.com/PavelLizunov/VPNRouter/actions/runs/47904547651/job/146925678605)
[Windows CI](https://github.com/PavelLizunov/VPNRouter/actions/runs/47904547651/job/146925677914)

The signed lab APK from `a86fc27e` upgraded r5 on Android 16 x86_64. The
Hysteria2 candidate passed HTTPS and UDP. Passive inventory captured the
authenticated TCP verifier in 10 of 145 samples and no UDP listener. Chrome
followed Include and Exclude, and Stop cleared the tunnel and local listeners.
Android product inputs match the checked head. [Lab build](https://github.com/PavelLizunov/VPNRouter/actions/runs/47835698817)

Independent review found no blockers. #785 merged as `ca8fd55e` and GitHub
closed #689. The public r5 APK predates this change.
[Issue #689](https://github.com/PavelLizunov/VPNRouter/issues/689)

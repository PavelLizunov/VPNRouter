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

Pending implementation and verification. Original report and scope: [issue #689](https://github.com/PavelLizunov/VPNRouter/issues/689).

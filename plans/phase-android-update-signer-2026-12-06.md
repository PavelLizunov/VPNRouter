# Android update signing preflight

- Branch `t3/android-update-signer-guard`
- Base `efda983f38ca7e59c37f884980b8d61deeb8402b`
- Risk is limited to incorrectly rejecting an otherwise eligible in-app update.
- Roll back by reverting the guard and its tests. Installed packages and settings stay intact.

## Why

The lab's debug-signed installation downloaded the production APK. Android rejected the update because the certificates differed. Explain the mismatch before the app stages the download or starts the permission and installer flow.

## What and how

Read the running package and verified APK identities through PackageManager, using legacy signature flags on Android 23–27 and SigningInfo from Android 28. Require the same package ID and either equal current signer sets or a forward single-signer lineage. Android decides whether an otherwise eligible APK can install, including its rotation capabilities and ABI. Use the existing banner and localized text for a mismatch or unreadable identity. Release selection, ABI policy, certificates, package IDs and installed data are outside scope.

## Verification

1. Build through the existing Android compile check at the draft PR head.
2. Add focused xUnit cases for same and different signers, rotation, multiple signers and invalid metadata. The existing PR test workflow runs the cases.
3. Update this brief and run scoped diff checks.
4. Trace compatibility and failure paths during implementation. Independent review stays with the parent.
5. The parent owns the emulator check. This task changes banner text without changing layout.
6. No mechanical refactor. Inspect the checksum, staging, permission and install boundaries together.

## Outcome

Pending implementation.

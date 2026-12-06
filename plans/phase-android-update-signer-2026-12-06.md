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

- Status: PARTIAL. Implementation and static verification are complete. CI and device acceptance are pending at handoff.
- Build: PENDING. The existing Android compile workflow is configured to check out the PR head and build the ARM64 APK.
- Tests: PENDING. Added 15 xUnit cases for exact signers, forward rotation, unrelated and partial signer sets, and invalid package identity. The PR test workflow includes the new class.
- Docs: PASS. Recorded the reproduced failure and verification limits. `git diff --check` passed, the project XML parsed and the linked test source resolved.
- Review: Source inspection confirmed that Android 9 and 10 need the legacy `Signatures` flag for archive certificate collection even when reading `SigningInfo`. Also traced the checksum, staging, permission and installer call sites. Independent review is with the parent.
- Device: PENDING. The parent owns the lab scenario. No SDK installations, builds or device operations ran on the workstation.
- Integration: The guard runs after the sideload download returns and before staging. A rejected archive leaves the offer un-staged and shows one of the two localized messages. Android still decides whether to install an eligible archive.
- The first Android compile found that the legacy binding exposes signatures as an `IList<Signature>`. The reader now accepts `IEnumerable<Signature>` for both the legacy list and the arrays returned by `SigningInfo`.

### Download identity

Independent review found that the installer reads its granted URI
asynchronously. Reusing `update.apk` could delete or replace the verified
bytes after dispatch. Each attempt now creates a distinct cache file.
Failed, rejected and superseded downloads are removed. An accepted download
stays in Android's app cache so the installer can open it after dispatch.
The focused regression checks that a second attempt cannot change the first
attempt's path or bytes.

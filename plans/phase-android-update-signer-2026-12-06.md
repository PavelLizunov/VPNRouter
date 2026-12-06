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

- All eight PR checks passed on `ff693591765e3c1a1fc2d1ed39d5ec2eaf45bbba`,
  including [Android compile](https://github.com/PavelLizunov/VPNRouter/actions/runs/47625741797/job/146006663396)
  and [16 focused xUnit cases](https://github.com/PavelLizunov/VPNRouter/actions/runs/47625741950/job/146006663700).
- Independent review confirmed that Android 9 and 10 need the legacy
  `Signatures` flag for archive certificate collection even when reading
  `SigningInfo`. It also identified the separate download identity issue below.
- The guard runs after checksum verification and before staging the APK.
  Android decides whether to install an eligible archive.
- The first Android compile found that the legacy binding exposes signatures as an `IList<Signature>`. The reader now accepts `IEnumerable<Signature>` for both the legacy list and the arrays returned by `SigningInfo`.

### Download identity

Independent review found that the installer reads its granted URI
asynchronously. Reusing `update.apk` could delete or replace the verified
bytes after dispatch. Each attempt now creates a distinct cache file.
Failed, rejected and superseded downloads are removed. An accepted download
stays in Android's app cache so the installer can open it after dispatch.
The focused regression checks that a second attempt cannot change the first
attempt's path or bytes.

### Android 16 Lab result

[Lab CI](https://github.com/PavelLizunov/VPNRouter/actions/runs/47627115226)
built `ff693591` for x86_64. WINBRAT signed the APK with the existing lab
identity using APK Signature Schemes v2 and v3. The installed APK's SHA-256
matched the signed artifact. Android accepted the in-place installation,
retained the original first-install time and continued using the experimental
update channel. WINBRAT signing staging was removed and the lease released.

On `VPNRouter_Lab_API36_x86_64`, downloading the official `v2.51.4-r2` APK
showed the Russian signer-mismatch message with a Retry action. VPNRouter
stayed in the foreground and Logcat recorded zero installer or unknown-source
Settings launches during the observed interval.

The same-key replacement used Android's direct install path. The positive
in-app install with a matching catalog APK, the legacy API 23–27 path, and the
production ARM64 upgrade from `v2.51.3` remain unverified.

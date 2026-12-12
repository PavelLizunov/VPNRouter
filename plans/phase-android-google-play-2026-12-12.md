# Phase - Android Google Play distribution

- Branch `dsh/android-google-play-20261212`
- Base `a0d1d70257f4b6b9ad9d60833aa17928042a840e`
- Risk HIGH because packaging changes can break installs, updates or diagnostic sharing, and Play policy can block distribution.
- Blast radius covers Android packaging, updater entry points and Play readiness. The GitHub release pipeline retains its [canonical 18 assets](../docs/release-strategy.md#canonical-inventory-18-assets).
- Rollback is to revert the Play-specific build and code changes. Keep the GitHub APK path available with its existing signer and version progression.

## Why

Prepare an Android App Bundle (AAB) for Google Play through an explicit build opt-in. Preserve the current GitHub sideload and upgrade path.

## What

- Scope the channel split to `VPNRouter.Android.csproj`, manifest and provider resources, `AndroidUpdater.cs`, `AndroidInstallerAdapter.cs` and their `AndroidApp` callers, UI and tests.
- Keep the default signed GitHub sideload APK, its production signing identity, updater behavior and the 18-asset release inventory. Preserve `com.ninitux.vpnrouter` in both channels. Confirm Play App Signing and version codes support the intended same-package upgrade paths before any store submission.
- Exclude the self-updater, APK install permissions and actions, automatic and manual update checks, and update UI from the Play build. Keep the FileProvider authority and URI grants needed by `ShareDiagnosticsZip` in `AndroidApp.Notifications.cs`.
- Keep Play readiness open until app visibility (including `QUERY_ALL_PACKAGES`), prominent VPN disclosure and affirmative opt-in consent, end-to-end encryption to the tunnel endpoint across all allowed configs (including arbitrary user imports), 16 KB page support and runtime, and organization, privacy and account declarations are verified.

## How

1. Add an explicit Play AAB build setting and compile the distribution-specific updater code and UI accordingly. Separate the updater's APK paths from the diagnostics FileProvider configuration.
2. Build both channels from the same exact revision on an authorized, preflighted worker. Inspect the default APK's final manifest and the Play AAB's actual base manifest and generated APK manifests. Verify the package, version metadata, relevant permissions and provider declarations in those artifacts.
3. Exercise both channels on Android. Verify GitHub update discovery and install, Play's absent update controls and checks, and diagnostic ZIP sharing in both. Verify native library and generated APK alignment and run VPN and sharing smoke tests on a device using 16 KB pages.
4. Review allowed tunnel configs and their encryption boundaries, including arbitrary imports. Resolve any unsupported config paths in the Play build and gather evidence for the remaining declarations.
5. Investigate the Android 16 lab Play Protect verdicts separately. Record the artifact hashes, signer, core and install conditions. The observed verdicts leave the cause open.

## Verification

1. **Build - BLOCKED** pending an implementation revision and prepared worker. Run the Release solution build and both Android channel builds. Inspect the packaged manifests and artifacts.
2. **Tests - BLOCKED** pending an implementation revision. Run focused Android and packaging regressions plus the full Release suite. Cover both channels' update and diagnostics contracts.
3. **Docs - BLOCKED** pending implementation evidence. Complete channel build instructions, policy evidence and this Outcome.
4. **Review - BLOCKED** pending a diff. Independently review channel isolation, release compatibility, diagnostics and Play policy evidence.
5. **UI and device - BLOCKED** pending built artifacts. Check the Android update surfaces, consent and diagnostics, and record the 16 KB runtime smoke results.
6. **Integration - BLOCKED** pending built artifacts. Check default GitHub release inventory and signed in-place upgrade, Play bundle outputs and signing compatibility, and encrypted tunnel admission for allowed configs.

## Outcome

- Status **PARTIAL**. Brief and two open ledger entries record the planning scope and pending evidence.
- Android 16 lab observations supplied for this brief report that Play Protect blocked stable v2.52.0 and candidate v2.51.3-r2, and allowed stable v2.51.3. The allowed stable and r2 share the same older core and signer. The investigation remains open.
- Build, test, device and independent review evidence is pending. No commits, PR or CI results are associated with this brief.
- Follow-ups are tracked in the [open defect ledger](OPEN-DEFECTS.md#open). Merge, release and Play Console submission require explicit owner authorization.

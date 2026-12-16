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

1. **Build - BLOCKED** pending exact-revision evidence for the Release solution build and both Android channels, including the hosted restore check and packaged artifacts.
2. **Tests - PARTIAL**. Python verifier fixtures passed 24/24, including nine FileProvider tests. The restore shell check accepted the isolated case and rejected five invalid assets states with a stubbed build. The focused xUnit regressions and full Release suite await hosted evidence.
3. **Docs - PASS**. Channel build instructions, review findings and open store gates are recorded.
4. **Review - PARTIAL**. Three independent static reviews completed and their fixes were checked in source. Real package evidence remains pending. [Independent review](#independent-review).
5. **UI and device - BLOCKED** pending built artifacts. Check the Android update surfaces, consent and diagnostics, and record the 16 KB runtime smoke results.
6. **Integration - BLOCKED** pending built artifacts. Check default GitHub release inventory and signed in-place upgrade, Play bundle outputs and signing compatibility, and encrypted tunnel admission for allowed configs.

## Outcome

- [Android CI on ae124c10](https://github.com/PavelLizunov/VPNRouter/actions/runs/48956883452/job/150576854094) built both channels, verified the packaged provider paths and checked the generated APKs. The AAB lacked an explicit alignment for direct loading. Set `PAGE_ALIGNMENT_16K` through the Play-only `AndroidBundleConfigurationFile` and repeat the unchanged archive checks. The other seven jobs passed.

- Status **PARTIAL**. The app change uses `-p:VpnRouterDistribution=Play` for a Release `android-arm64` AAB under `bin/Play/` and `obj/Play/`. The Play compiler inputs exclude the Android updater, installer and source-linked Core update sources. Play omits the startup check, banner, menu action and settings tab. A saved Updates tab selection falls back to Routing. With the default GitHub build, the APK updater uses the dedicated `CacheDir/updates/` directory and the existing signing and version properties.
- The shared manifest keeps `QUERY_ALL_PACKAGES`, the VPN service and the private diagnostics FileProvider. Both builds share ZIPs from a dedicated `diagnostics/` directory under app external files or Android `CacheDir`. The GitHub overlay declares the install permission and selects `@xml/file_paths`. Play removes the install permission and uses `@xml/file_paths_play`.
- Hosted CI builds the default APK and then the opt-in Play AAB with implicit restore. The Play command passes `VpnRouterDistribution` on the command line. `VPNRouter.Android/Directory.Build.props` imports the root props and sets the Play paths early. MSBuild imports the nearest `Directory.Build.props` before deriving `MSBuildProjectExtensionsPath`. The job hashes `obj/project.assets.json` before the Play build, then requires a new nonempty `obj/Play/project.assets.json` and verifies the original hash. [Microsoft.Common.props lines 26-60](https://github.com/dotnet/msbuild/blob/main/src/Tasks/Microsoft.Common.props#L26-L60).
- PR #809 follow-up uses prepared index tree `97bcc11df7c0eece6a8cf1c0854433942939f62c` on HEAD `a67ba3988cf1bc881e367c560b707c777f81a551`. Python fixture tests, YAML parsing, Bash syntax, XML parsing and `git diff --check` passed. The fixtures use synthetic inputs. The reported 7/7 CI checks cover the plan commit. Exact-revision builds, compiled tests, real package checks and device behavior remain pending.
- Android 16 lab observations supplied for this brief report that Play Protect blocked stable v2.52.0 and candidate v2.51.3-r2, and allowed stable v2.51.3. The allowed stable and r2 share the same older core and signer. The investigation remains open.
- Follow-ups are tracked in the [open defect ledger](OPEN-DEFECTS.md#open). Merge, release and Play Console submission require explicit owner authorization.

### Independent review

Three independent static reviews examined prepared index tree `8c5939bee72bb6fdc1b72f68c81cadc6a1b85c15`. The fixes below were checked against the prepared PR #809 patch and the restore follow-up. Hosted verification with real packages remains pending.

- **P1 fixed in source in #809.** The verifier resolves the exact FileProvider resource and decodes the packaged roots for both channels. The AAB manifest reference is checked against the universal and arm64 base APK resources.
- **P1 fixed in source in #809.** Native checks cover the GitHub APK, Play AAB, universal APK and bundletool-generated arm64 splits. They check ELF alignment, APK compression and ZIP offsets for direct loading, and matching `libbox.so` digests across outputs.
- **P2 fixed in source in #809.** The verifier checks min/target SDK, `QUERY_ALL_PACKAGES` and `versionCodeMajor`, and derives expected manifest versions from `AppVersion.cs` independently of MSBuild. The signed GitHub tag workflow also compares the stamped source with the tag. The device-test APK upload follows distribution validation.
- **P2 fixed in source in #809.** The RID test reads project XML to check both channel defaults and the explicit RID guard. The test-hook guard requires a single assignment with the explicit opt-in condition and covers the duplicate multiline case. Hosted xUnit remains pending.
- **P2 fixed in source in #809.** The implicit restore comparison adds the missing CI check for the two paths. A project misconfiguration remains unproven.
- **P2 fixed in source in #809.** The repeat review of `97bcc11d` found wildcard artifact uploads. Both workflows now upload the exact verified APK from a step output, with its matching SHA-256 sidecar in the release workflow artifact. YAML and Bash syntax checks passed and the GitHub Release upload was verified unchanged. Hosted CI and `AndroidWorkflowArtifacts_UploadOnlyExactPaths` execution are pending.
- **P3 deferred.** Exported ZIPs can remain after chooser cancellation or share failure. Cleanup awaits an agreed retention policy that preserves the receiving app's read grant.

### Store readiness

Store readiness remains open. Before submission, collect the following evidence.

- Verify encryption from the device to the VPN tunnel endpoint for every admitted config, including custom imports and cached configs. Show prominent in-app disclosure of data access and use and obtain informed, affirmative consent. [VpnService policy](https://support.google.com/googleplay/android-developer/answer/12564964).
- Confirm the organization developer account and D-U-N-S number, privacy and Data safety declarations, and eligibility and declaration for broad package visibility. [Developer account type](https://support.google.com/googleplay/android-developer/answer/13634885) and [`QUERY_ALL_PACKAGES` policy](https://support.google.com/googleplay/android-developer/answer/10158779).
- Verify the Play signing certificate, version-code progression and intended same-package upgrades with signed artifacts. [Play App Signing](https://support.google.com/googleplay/android-developer/answer/9842756).
- Install the Play arm64 split set on a device running with 16 KB pages and verify VPN operation and diagnostics sharing. Verify GitHub update discovery and signed in-place install, and confirm the Play build omits the updater controls and checks.


### Signed APK retest on v2.53.0-r2

The [replacement prerelease](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.53.0-r2)
at d000e9b278f3c6e66a86477104d3ff308c9b9567 used the production-signed
ARM64 APK with SHA256 `82e054f4f9e415f21f94196fe17ca1e75f5e9182d9ab808e29aa2706797ae300`.
The local test copy and the public asset digest match. Android 16 and 17 Google
Play images installed it over 2.51.3 through Files with protection enabled.
Android 17 requested an extra scan and reported "This app looks safe".
Both subsequent Play Protect scans reported "No harmful apps found" with
VPNRouter among recently scanned apps.

The x86 translation layer failed on launch, also reproduced on r1. A separate
Android 14 ARM64 emulator verified a clean install, upgrade retaining the Apps
setting and two cold launches of the signed r2 APK. No physical phone was tested.

This resolves the observed installation blocker for the replacement version.
The original reason for Google's decisions on the two older binaries remains
unknown. Their past verdicts still apply to those observations. This result
does not cover another APK, every phone, or Play Store submission.

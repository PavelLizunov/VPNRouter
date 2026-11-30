# Android ARM64 update discovery

- Branch: `t3/android-arm64-updater-fix`
- Base: `5ebc42e7959e0ef154976ac8412242c9328b6a6e`
- Risk: Low. The change affects asset selection in the Android update check.
- Rollback: Revert the updater fix and its regression tests together.

## Why

Manual Check for Updates reports that Android is up to date when the latest
release offers only the canonical ARM64 APK. GitHub's v2.51.2, v2.51.3-r2 and
v2.51.3 release inventories each contain `VPNRouter-v<version>-android-arm64.apk`
and its `.sha256` sidecar. `SideloadSource` currently recognizes the older asset
names, so its check returns null and the Android UI shows the up-to-date message.

## What and how

Select the canonical ARM64 APK for the selected release before both legacy
formats. Preserve release ordering, channel filtering, checksum lookup and
verification, and the existing UI treatment of check failures. Exercise the
stable upgrade from v2.51.2 and the candidate-to-stable upgrade from v2.51.3-r2
with the v2.51.3 inventory format. Cover legacy fallback and exclude unrelated
architectures, ZIP files, and checksum files as install candidates.

The reported releases contain installable assets. Giving missing assets and
network errors distinct results would require a separate update-check and UI
contract change.

## Verification

1. Build the Release solution and unsigned ARM64 APK in GitHub Actions.
2. Run the update-source contracts and the applicable hosted suite.
3. Record the defect and the outcome here.
4. Provide the exact revision and CI evidence to the reviewing parent.
5. UI verification is N/A because the change is in release asset selection.
   An end-to-end device update requires a future release.
6. Mechanical characterization is N/A. The update-source tests cover both
   legacy naming formats and the canonical release format.

## Outcome

- `SideloadSource.FindApkAsset` now checks the exact ARM64 filename for the
  selected release before the legacy matches. The selected APK supplies the
  checksum sidecar name.
- `IUpdateSourceContractTests` covers the affected upgrades, match priority,
  checksum lookup, legacy fallback and inventories without a compatible APK.
- The published inventories and the affected source at all three release tags
  established the regression. `git diff --check` passed locally.
- Hosted build and runtime results are tracked in
  [PR #764](https://github.com/PavelLizunov/VPNRouter/pull/764). The parent
  reviews the implementation revision. A device upgrade is outside this PR.

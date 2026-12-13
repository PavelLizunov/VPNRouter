# VPNRouter release strategy

## Rolling candidates and stable cuts

Work on `X.Y.Z` ships as successive `vX.Y.Z-r1`, `vX.Y.Z-r2`, etc.
This policy replaced repeated patch releases during one testing cycle.
[Tag and release retention](../docs/tag-retention-policy.md) owns permanent tag
history, the verified-candidate safety net, retirement windows and service
exceptions. Publication does not authorize deleting older releases or tags.

The experimental updater channel discovers prereleases; the stable channel
ignores them. `UpdateChecker` orders `X.Y.Z-r1 < X.Y.Z-r2 < X.Y.Z`, so
released binaries must embed the complete tag version in `AppVersion.Version`, including `-rN`.

- Iterate within the same logical release by incrementing `rN`.
- After a stable release, a new fix starts a new patch cycle at `-r1`.
- A stable cut tags the accepted commit of the verified candidate. GitHub-hosted
  builds compile fresh packages with the no-suffix version from the stable tag.
  The candidate and stable retain distinct tags, binaries and updater channels.
- Every tag, release, merge and stable cut needs explicit owner authority.
  A hotfix does not waive tests, candidate verification or the live-update gate.

`docs/agent-contract.md` is canonical. Executable procedures live in
`.dsh/skills/ship-rolling-candidate/SKILL.md`,
`.dsh/skills/cut-stable/SKILL.md` and
`.dsh/skills/post-ship-mcp-verify/SKILL.md`.

## Prepare a coordinated draft

Run the repository command from an exact, clean accepted checkout with Git,
Python 3.11 or newer and an authenticated GitHub CLI. The account needs release
and Actions write permissions and access to inspect repository signing settings.
Follow the authorization and test preconditions in the release skills. The first
release using this procedure is a candidate from a main commit containing the
preparation command and workflows.

```sh
python3 .github/scripts/prepare_release.py vX.Y.Z-rN --notes /path/to/release-notes.md
python3 .github/scripts/prepare_release.py vX.Y.Z --from-candidate vX.Y.Z-rN --notes /path/to/release-notes.md
```

A new candidate uses current GitHub `main` and `business`. Both branches
must contain the coordinated tooling. The coordinator verifies all three
desktop native runtime versions and archive hashes before creating a tag.
The annotated tag points to Standard and records the full Business SHA in
the `Business-Commit` trailer. A retry reads the same trailer. A stable cut
keeps that exact Business commit even when the branch advances. A tag with
no binding cannot be promoted by this coordinator. Verify historical
releases with their tagged workflow and scripts (18 files through
`v2.52.1-r2`). Never add packages to a historical release.

A stable cut uses the verified candidate commit in accepted main history.
The command
creates or validates the annotated tag, then creates or validates the
correct-channel draft. Only after that does it dispatch the macOS, Linux and
Android builds, Corp matrix and both test workflows against the exact tag. The build
workflows stamp the full tag version in their temporary checkouts before
compilation. Ordinary development builds read the checked-in version.

Without SignPath configuration, the Windows update integration job builds the
installer and both True Split ZIPs. The command stages the six files from that
job's successful run and attempt after checking their hashes. When signing is
configured, the command dispatches Sign Windows instead. The current SignPath
workflow stages the signed ZIPs and their sidecars. Signed preparation stops
there until an approved installer signing path can prove the installer
provenance. Partial signing enrollment blocks staging.

The read-only Corp workflow checks out only the accepted Business commit
for each native build. It stamps the same version and runs package tests.
Preparation verifies the three pairs from one run attempt before staging
missing files. A mismatched existing digest blocks retry. Rerun the entire
Corp matrix if a fresh attempt is needed before staging.

After the platform and test runs pass and all 24 assets exist, the command
dispatches the read-only integrity check. Its success verifies the checksums,
Windows embedded version and both True Split bundles. Keep the exact
tag/SHA/run evidence and apply the strict checks in the release skills before
publication.

## Publish and verify

1. Use the explicit owner authorization and the applicable release skill.
   For a candidate only, publish the existing draft as a prerelease.

   ```sh
   gh release edit TAG --draft=false --prerelease --latest=false
   ```

   For a stable cut, use the [combined publication command](#stable-windows-corp-delivery).

2. Verify the public state and tagged download URLs. Await the postpublication
   integrity and APT runs. For a stable, also await the Homebrew notification
   and confirm the tap updates to the same version and DMG hash. The workflows
   start together on publication. The already verified Windows integration
   run stays bound to the tag and its tested packages. If publication suppresses events, dispatch
   the missing workflow at the published tag.

   ```sh
   gh workflow run verify-release-integrity.yml --ref TAG -f tag=TAG -f auto_draft_on_failure=false
   gh workflow run publish-pages.yml --ref TAG -f tag=TAG
   gh workflow run notify-homebrew.yml --ref TAG  # stable only
   ```

   APT selects the latest published canonical stable before validating its
   assets. Missing assets fail the job. A candidate run checks provenance and
   the stable feed. Homebrew verifies that the tag is the public Latest stable
   before dispatching to the tap.
3. Run the full fixed-WINBRAT gate after every publication. Stable also
   requires the previous-stable to candidate live-update gate before the cut.

## Stable Windows Corp delivery

Run only after the stable gates and owner authorization for publication
and feed deployment. Keep the `Verified stable inventory` hash printed by
successful stable preparation. It identifies both commits, the release ID
and all verified assets. Use the same clean checkout. The configured SSH
alias must have an already trusted host key and write access to the existing
feed directory on the Linux file server. The host needs Python 3.8 or newer.
No deployment credentials are passed to GitHub Actions.

```sh
python3 .github/scripts/publish_stable.py vX.Y.Z --verified-inventory "$INVENTORY_HASH" --feed-host "$FEED_HOST"
```

The default directory is `/srv/vpnrouter-business-updates/windows-x64`.
Use `--feed-directory` for a different absolute path serving the same public
endpoint. Preflight compares the public manifest with the file on the host,
checks access and verifies the draft ZIP and its sidecar. A conflicting
ZIP or a newer stable blocks publication.

The command publishes the complete GitHub draft once. Only after confirming
GitHub Latest does it stage the versioned Business ZIP, verify its public
HTTPS bytes and atomically replace `latest.json`. It preserves up to 12
rollback entries and leaves previous archives intact. Prereleases never
enter this channel.

GitHub and the feed are separate systems. After an interruption GitHub
may already be public while the feed still offers the previous version.
Inspect both, then retry with the same tag and inventory hash. The command
can finish delivery for the matching public Latest without republishing it.
A changed inventory, concurrent feed edit or failed public hash check needs
investigation. Do not bypass a withdrawal or overwrite a versioned package.

## Recovery and integrity

Use one preparation command at a time per tag. To resume after interruption,
rerun it with the same tag, accepted SHA and candidate input. It reuses
successful runs when the expected staged assets are present. Use
`--wait-minutes` to allow more time for queued or approval-bound workflows.
For hosted Windows and Corp it reuses the exact retained artifacts,
compares existing bytes using GitHub
asset digests and uploads only matching-run files that are missing.

Missing, extra, malformed or partial assets fail closed. Inspect names, hashes
and exact-tag provenance before explicitly staging only missing verified files;
never overwrite existing release assets or silently delete partial uploads.
If consistency cannot be proven, STOP. Published corrections require a new
version/tag; never move a tag, replace public binaries or bypass failed gates.

`verify-release-integrity.yml` checks the exact inventory, validates every
sidecar and recomputes all twelve hashes before inspecting archive contents.
Windows embedded AppVersion is a hard gate. Other platforms retain limited
embedded-version inspection because trimming/compression can remove literals;
AppImage payloads are never executed to inspect their version. SHA sidecars
prove consistency, not publisher authenticity or reproducibility.

The integrity workflow runs on publication and explicit dispatch, not asset
upload or `release: edited`. Do not assume an upload causes a final recheck.
`auto_draft_on_failure=false` disables all release mutations for the explicit
prepublication check. Automatic failure handling can flag/draft a corrupt
release; this is containment, not authority to remove a failure banner and
republish without a verified correction.

## Stable readiness gates

A published candidate is ready for a separately authorized cut only after:

1. Clean Release solution build and full regression/headless suite on the
   authorized preflighted exact-SHA worker.
2. Canonical tag-bound macOS/Linux/Android, tests, Windows update, integrity and
   postpublication APT runs succeed.
3. Exactly 24 canonical assets with matching hashes and both True Split bundles.
4. Full fixed-WINBRAT post-ship verification passes, including two connection
   cycles and strict sanitized lifecycle/log checks.
5. Previous-stable -> candidate real live-update gate passes, including helper
   completion, exact installed version, receipt, relaunch and two connection
   cycles. Preserve the procedure in `cut-stable`; no local VPN fallback.
6. `tools/check-open-p0.ps1` exits 0, or an explicit owner waiver is recorded.

Any failure blocks stable. Fix it in a new candidate and repeat the gates;
rebuild and verify the final no-suffix stable tag after the authorized cut.

## Canonical inventory

Each binary has a same-name `.sha256` sidecar, for twelve binaries and twelve
sidecars. Replace `X.Y.Z` with the full version, including `-rN` when applicable.

| Platform | Binary | Producer |
|---|---|---|
| Windows | `VPNRouter-vX.Y.Z-win.zip` | hosted `test-windows-update.yml` or `sign-windows.yml` |
| Windows | `VPNRouter-update-vX.Y.Z-win.zip` | hosted `test-windows-update.yml` or `sign-windows.yml` |
| Windows | `VPNRouter-Setup-vX.Y.Z.exe` | hosted unsigned Inno Setup package from `test-windows-update.yml` |
| macOS | `VPNRouter-vX.Y.Z-mac.dmg` | `build-mac.yml` |
| macOS | `VPNRouter-vX.Y.Z-mac.zip` | `build-mac.yml` |
| Linux | `VPNRouter-vX.Y.Z-linux-amd64.deb` | `build-linux.yml` |
| Linux | `VPNRouter-vX.Y.Z-linux-x86_64.AppImage` | `build-linux.yml` |
| Linux | `VPNRouter-vX.Y.Z-linux.tar.gz` | `build-linux.yml` |
| Android | `VPNRouter-vX.Y.Z-android-arm64.apk` | `build-android.yml` |
| Corp Windows x64 | `VPNRouterBusiness-update-vX.Y.Z-win-x64.zip` | `build-corp.yml` |
| Corp Linux x64 | `VPNRouterBusiness-vX.Y.Z-linux-x64.tar.gz` | `build-corp.yml` |
| Corp macOS arm64 | `VPNRouterBusiness-vX.Y.Z-osx-arm64.zip` | `build-corp.yml` |

Publish the single GitHub draft once for all seven targets. Only the three
shared Corp archives belong in it. Keep private enrollment and employee
configuration external. The Windows ZIP updates provisioned installations.
The Windows Business client requires its own same-origin stable manifest
and ZIP. Use the [stable publication procedure](#stable-windows-corp-delivery)
for that server. Unix upgrades are administrator-managed. See the
[Corp distribution guide](https://github.com/PavelLizunov/VPNRouter/blob/business/docs/corp-desktop.md).

Android production signing uses the long-lived `ANDROID_KEYSTORE_BASE64` and
`ANDROID_KEYSTORE_PASSWORD` secrets. Preserve that keystore: changing it blocks
installed APK upgrades. Enrollment/backup guidance remains in
`git show 6491be4c:plans/vpnrouter-android-platform-parity-roadmap.md` Phase A. Windows enrollment
is documented in `docs/code-signing-signpath-runbook.md`.

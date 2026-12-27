# .github/workflows zone guidelines

`.github/workflows/` contains GitHub Actions workflows for continuous integration, multi-platform builds, release publishing, and automated checks.

## Key workflows

- Platform builds/signing: macOS DMG/ZIP (`build-mac.yml`), Linux DEB/AppImage/tarball (`build-linux.yml`), Android ARM64 APK (`build-android.yml`; `sign-android.yml` is retired and always fails), Windows SignPath (`sign-windows.yml`) and hosted Windows unsigned packages (`test-windows-update.yml`).
- Automation & verification: C# regression suite (`test.yml`), Android compile check on pull requests (`android-compile.yml`, unsigned, no secrets), CodeQL (`codeql.yml`), placeholder fingerprint guard (`grep-placeholder-fingerprints.yml`), release integrity (`verify-release-integrity.yml`), public config pool aggregation (`build-free-pool.yml`), APT publishing (`publish-pages.yml`), and Windows update smoke tests (`test-windows-update.yml`).

## Release asset contract

- A complete release requires 18 total assets: 6 Windows (zip, update zip, installer), 4 macOS, 6 Linux, and 2 Android files.
- Every binary release artifact must be accompanied by its `.sha256` sidecar.
- The [macOS release path](../../docs/release-strategy.md#macos-on-the-private-worker) keeps one canonical build job. Verify owner-staged packages on hosted Linux or build on hosted macOS. Never run public PRs on the private Mac.

## Safety and guidelines

- Do not force-update published release tags.
- Follow canonical safety rules in [`docs/agent-contract.md`](../../docs/agent-contract.md).

## Zone checks

```powershell
dotnet test VPNRouter.Tests/VPNRouter.Tests.csproj -c Release --filter "FullyQualifiedName~ReleaseToolingContractTests|FullyQualifiedName~PostShipVerifierContractTests|FullyQualifiedName~BratVerifierContractTests"
```

# Ship VPNRouter v2.51.4-r5

- Base: `9f1326e8fd8be9aa4939a0d09430be49d96d91c3`.
- Integration branch: `dsh/retire-slipstream-20261207` (PR #784).
- Scope: Desktop Home Auto-select from #783, Slipstream retirement from #784,
  duplicate test removal from #782, and monotonic Android APK version codes.
- Risk: A stale Android version code or changed production signer can prevent
  in-place updates. Verify the emitted manifest and the production certificate.
- Rollback: Retain r4 and the previous stable release. Correct any published
  package with a new immutable candidate.

## Why

The owner explicitly requested publication of the official r5 prerelease.
The Android r3 and r4 release manifests both reported code `2051004` because
the project strips the candidate suffix before calculating `ApplicationVersion`.

## What

Integrate the agreed source and the matching CI fixes. Keep Android package ID,
signing identity, and full tag name. Encode the candidate order in the manifest
and reserve a higher code for the matching stable. Check the emitted APK code
and preserve reproducibility across retries. Omarchy's plugin has its own
release and bundle lifecycle.

## Verification

1. Build the Release solution and Android APK in hosted CI on the integrated SHA.
2. Run the exact-head regression, characterization, and Windows update checks.
   Verify Android candidate ordering, stable ordering, and the emitted manifest.
3. Record resolved defects and remaining acceptance in the ledger and this plan.
4. Independently review the version-code migration and combined integration.
5. Verify the Desktop layout and use the fixed WINBRAT post-ship verifier.
   Record Android emulator and native ARM64 evidence separately.
6. Prepare the exact-tag draft, verify all 18 assets and checksums, then apply
   the strict prepublication gate and verify the published prerelease channel.

## Outcome

Desktop #783 merged as `9f1326e8`. Candidate integration and verification are
in progress.

The owner asked to carry forward the earlier decision to publish after all
available gates pass and defer native ARM64 device acceptance. T3 listed the
local x86_64 lab. On the linked Mac mini it returned `Agent device access is
turned off for this environment.` The production Android signer and manifest
code checks still apply to r5.

The integration branch includes #783 and the #782 test consolidation. The
P1 source fixes from #784 are backed by the Android build, Java ownership
checks, .NET test receipts, and Headless contracts at `0bd39955`. The lab
device verification remains separate from those compiled checks.

The Android version code uses the core version times 100, with the candidate
number in slots 1 through 98 and stable in slot 99. The r5 code is `205100405`,
followed by r6 `205100406`, stable `205100499`, and the next patch candidate
`205100501`. Static verification passed. Hosted CI checks the ordering and
limits. The Android release build reads back the signed APK manifest.

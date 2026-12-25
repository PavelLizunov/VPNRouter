# Share desktop consent file operations

- Branch: `dsh/shared-desktop-consent-20261225`
- Base: `3cf0ac03d1ff2343627ccc1c3a2afa8ba1b91b87`
- Risk: medium. Confusing the two opt-ins could enable an unwanted report or lose an existing choice after upgrade.
- Rollback: revert this extraction. The on-disk formats and locations must remain compatible in both directions.

## Why

Desktop background probes and connection reports duplicate the same file operations.
A future fix to one copy could leave the other with weaker privacy protections.

## What

Keep the two typed consent stores in VPNRouter.Core/Services and share their file handling.
Preserve the nullable directory constructor, ForCurrentUser, ClearForCurrentUser,
Read and Write. Keep settings, imports, UI, network code and Android out of scope.

## How

1. Compare the two implementations and trace the desktop callers before extraction.
2. Keep each filename paired with its original UTF-8 bytes, without a BOM or newline.
   BackgroundProbeConsent uses `background-probes.v1` with `opt-in-probes-v1`.
   ConnectionReportConsent uses `connection-reports.v1` with `opt-in-v1`.
3. Share current-user path selection and file operations. Keep invalid reads off,
   reject linked paths as before, preserve Unix permissions, flush and atomically
   replace only the requested marker. A failed write must clean up only its own temporary file.
4. Verify both independent choices and compare the extracted code with the base.

## Verification

1. Build - BLOCKED until GitHub runs the Release build on the implementation commit.
2. Tests - BLOCKED until the implementation CI runs both consent classes and the full suite.
3. Docs - PASS. The privacy notice already names both markers and remains accurate.
4. Review - PASS. Independent review of tree 581d1cab found no defects in the
   marker pairs, callers, reset, concurrent writes, permissions or test coverage.
5. UI - N/A. No screens, controls or release changes.
6. Characterization - PASS. Both wrappers match the v1 file pairs and factory signatures.
   The shared read/write bodies match both originals after normalizing the filename
   parameter. The path selector matches after removing the constructor calls.

## Outcome

PR [#846](https://github.com/PavelLizunov/VPNRouter/pull/846). Baseline checks
passed on main (8) and on the planning commit 731ca4e3 (7).
The two desktop stores now share DesktopConsentMarker (60 fewer production lines).
The desktop startup and settings callers retain separate typed factories and reset
methods. No migration or cleanup is needed.

Extended OptInIsSeparateFromConnectionReportsAndSettings to start with each v1
file independently and verify both choices before removing it. The original
empty-directory, enable and revoke checks still run. A static comparison of the
fixtures against the two wrappers rejected three in-memory mutations (swapped
pairs, renamed file and changed payload). This did not run mutated C# binaries.
The Windows worker was leased by another job and the Mac had SDK 8.0.125.
Use the implementation commit's GitHub checks for the Linux and Windows results.

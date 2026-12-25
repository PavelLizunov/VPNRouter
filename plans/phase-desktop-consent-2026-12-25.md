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

1. Build - BLOCKED pending the implementation revision and Release CI.
2. Tests - BLOCKED pending both consent test classes and the full suite on that revision.
3. Docs - BLOCKED pending the outcome. The privacy notice already names both markers.
4. Review - BLOCKED pending independent review of isolation, failure handling and coverage.
5. UI - N/A. No screens, controls or release changes.
6. Characterization - BLOCKED pending post-change comparison against the baseline below.

## Outcome

PARTIAL. Compared the two stores at the base commit. All method bodies from
ForCurrentUser through Write match exactly. The desktop startup and settings
callers use separate typed factories and reset methods. The existing tests cover
independent opt-in, revocation, malformed markers and inaccessible locations.
Check the two exact filename and payload pairs during extraction as well.

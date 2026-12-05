# Restore Flowseal Zapret 1.10.4 on Windows

- Branch: `dsh/windows-zapret-flowseal-1-10-4-20261206`
- Base: `fcf210ce0661bc107b8fe2e338e29516cbc9f2ab`
- Risk: low, scoped to Zapret package selection and its OneTap caller.
- Rollback: revert the implementation commit to restore upstream discovery.

## Why

On stable `2.51.3`, OneTap tried to replace working Flowseal `1.10.4` with
`2.0.0`. The update aborted because `2.0.0` supplies `bin/winws2.exe` and the
current integration expects `bin/winws.exe` under its package contract.

## What and how

Use the official Flowseal `1.10.4` release for manual download, first install,
and OneTap's update decision. Continue directly with installed `1.10.4`.
Use the existing ZIP integrity, layout, package publication, runtime ownership,
and settings preservation checks. Scope stays within Windows Zapret. The
original ZIP SHA-256 matches GitHub's asset metadata, its four required PE
files are AMD64, and `service.bat` declares `1.10.4`.

## Verification

1. Build: Windows Release solution build on an authorized worker or in CI.
2. Tests: pinned archive selection, intact installation on rejection, and
   OneTap with installed `1.10.4`. Run the existing Zapret and CI suites.
3. Docs: record the observed outcome and the field defect disposition.
4. Review: independent checks of package selection and update error handling.
5. UI: reuse the existing OneTap entry point and ViewModel test path. Any live
   Windows verification uses the fixed WINBRAT test VM.
6. Characterization: no mechanical extraction. Compare existing package
   validation and publish behavior at the affected entry points.

## Outcome

The updater requests the official `1.10.4` tag and checks the canonical ZIP
name, exact URL, metadata digest, and downloaded payload before publication.
OneTap installs the pin when the package is missing or its recognized version
is older. A usable package at `1.10.4`, a newer version, or an unknown version
goes straight to the existing strategy probe.

Static archive and PE checks passed on the official asset. The tests cover
first install, unsupported layout, existing-version decisions, and preservation
of the installed package when metadata names `2.0.0`. WINBRAT was offline at
the preflight. The Windows build and runtime regression tests use hosted CI.

Independent review found that a failed upgrade request would prevent OneTap
from using an older installed package. The fallback checks that the package
still exists and that the driver remains available. A first install continues
to require a successful download.

Hosted Windows CI reached the regression tests at `5a3240de`. Two cases
expected a single metadata request, but the existing retry policy makes three
attempts. The fixture now checks whether a request was made and asserts the
package, probe, and driver-conflict outcomes independently of the retry count.

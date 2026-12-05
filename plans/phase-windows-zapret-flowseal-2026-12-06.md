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

## Astra subsystem audit

Reviewed baseline `fcf210ce` and green PR head `fb61a079`. The official ZIP
contains an Off IPSet sentinel and a populated restore list. Preserve the
installed Loaded list when the replacement would change its mode, and retain
the user restore list ahead of the shipped default on first migration. Cover
the real two-file layout with synthetic package fixtures.

Treat update-lock contention as a terminal OneTap outcome. Keep the fallback
for failed acquisition when a usable installed package remains. Cover a lock
acquired after OneTap has already read the installed version. A package with
`winws2.exe` can belong to an existing Windows service. Keep it intact when
the updater cannot establish that replacement is safe.

Review pre-existing SCM, settings presentation, and diagnostics findings
independently of these package changes. Hosted tests do not validate live
WinDivert or an installed Windows service on WINBRAT.

The exact `fb61a079` Windows CI suite passed 5,508 tests with 47 skips,
including all 281 Zapret tests. Ubuntu passed 5,277 tests with 108 skips.
The added OneTap test confirmed the first-install, driver-conflict, and
installed-version fallback outcomes. The Astra audit identified contention,
partial installations, and the stock archive's IPSet layout as gaps in
those fixtures. The malformed hosts block and SCM issues predate this PR.

The compatibility follow-up separates failed acquisition from blocked
updates. OneTap uses a nonblocking package pin and validates the retained
installation before changing settings. Publication leaves Winws2 files in
the active and previous runtime intact. The added fixtures cover lock
contention after metadata lookup starts, partial installations, and the
official archive's IPSet layout. First-install controls read the effective
game filter, IPSet and update flag from the installed package. The final
source review also added coverage for a missing strategy input, a previous
Winws2 directory without an active package, and an imported game filter.

Windows CI at `afd9bd99` passed 296 Zapret cases and failed one assertion in
the legacy filter fixture. A missing legacy IPSet list and update flag mean
`Any` and disabled, respectively. The test now distinguishes those migrated
settings from clean-install defaults and still requires the imported `TcpOnly`
selection in the picker and on disk. Product code is unchanged by this fix.

The next candidate tag is provisionally `v2.51.4-r3`. The visible T3 Android
inventory contains two x86_64 devices. The native ARM64 upgrade remains an
open release-ledger item; the owner waiver applied to r2 only.

### Follow-up verification

- Hosts: a malformed or ambiguous managed block leaves the original file intact.
  Complete blocks still remove only their own entries.
- Installer and service: desktop shutdown confirms helper exit before file
  replacement. Driver-only migration keeps a retryable state until the target
  image exists. Manual and automatic launch respect the same owner, and a failed
  SCM restart remains retryable without changing an intentionally stopped service.
- Probe and UI: measured successes and failed attempts have separate timestamps.
  Manual starts report process state without creating a verified score. Late
  exit and cancellation with an owned running trial converge on the right state.
- Settings and metadata: installed controls reflect the effective settings.
  The update flag and its description agree with runtime behavior. Malformed
  release metadata preserves the existing package and returns a typed error.

### WINBRAT verification route

The harness confirmed fixed VM 100 was stopped with no live lease. Acquire a
fresh worker lease through the permanent-worker mutex after the tested commit
is green. Run the identity, capacity and conflicting-job preflight before the
build. Use a detached checkout at the exact SHA, retain the Windows ZIP and
checksum, and deploy through the canonical verifier.

Use a temporary test baseline for settings and hosts. Exercise official
Flowseal download, update with a non-default IPSet and synthetic list entry,
OneTap with an installed 1.10.4, and Stop. Confirm package identity, retained
settings and process exit. Restore the test baseline and release the lease.

# Windows Zapret P1 verification for v2.51.4-r3

## Scope

Verify the three open Windows P1 records against the detached release source
`efda983f38ca7e59c37f884980b8d61eb8402b` and the fixes from PR #777.
Check malformed managed hosts blocks, owned helper shutdown during update,
and driver-only WinDivert migration with a missing protected image.
Use synthetic fixtures and restore WINBRAT artifacts before releasing its lease.
The ledger records which entry points and operating-system effects were observed.

## Existing evidence

- [Exact main CI, Windows characterization](https://github.com/PavelLizunov/VPNRouter/actions/runs/47584824061/job/145877291215)
  passed 5,585 tests and skipped 47. The in-memory hosts fixtures covered
  12 malformed uninstall cases, two complete-block controls and five malformed
  reconciliations. The installer preparation fixture passed. Driver-only repair
  passed with a missing and an empty image using a simulated SCM registration.
  The boot-start fixture rejected an unsafe reboot.
- [Exact tag Windows Update CI](https://github.com/PavelLizunov/VPNRouter/actions/runs/47585772145/job/145880312341)
  passed. Its installer publisher fixture uses controlled stop outcomes.
- Earlier WINBRAT runs proved cold Flowseal install, update retention, OneTap
  HTTPS and explicit Stop. Product sources for these paths are identical from
  `f28cf969` to `efda983f`. A successful explicit Stop leaves the separate
  update shutdown scenario unverified.

## WINBRAT acceptance

- Hosts removal of both malformed block types preserves the whole file,
  including unrelated entries after the open marker. A valid-block control
  removes only the managed block.
- The update shutdown gate waits for the owned helper before payload replacement.
  When orderly stop cannot be confirmed, publication aborts with the payload intact.
- A missing protected driver leaves the prior registration and pending repair
  state intact. A retry can commit once the correct protected image is available.

## Outcome

Exact tag CI evidence recorded. The focused WINBRAT scenarios are in progress.

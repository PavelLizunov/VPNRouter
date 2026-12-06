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

The three focused scenarios passed on WINBRAT with the draft
`v2.51.4-r3` Windows artifacts from
`efda983f38ca7e59c37f884980b8d61deeb8402b`. The Windows install and update ZIPs
and Setup EXE matched their SHA-256 sidecars. The draft contained all 18
expected files. [Tag tests](https://github.com/PavelLizunov/VPNRouter/actions/runs/47585768540) ·
[Release integrity](https://github.com/PavelLizunov/VPNRouter/actions/runs/47586681378).

### Malformed hosts blocks

The shipped Hosts Manager passed six live cases with synthetic NTFS files.
Four malformed removal and reconciliation cases preserved bytes and
timestamps. Two complete-block controls removed only their managed block.
Both unrelated entries survived in all six cases. The native system hosts
checksum and ACL matched the baseline after the test.

### Owned helper during update

The embedded Windows publisher passed both cases with live processes. With
Desktop and its owned helper running, it requested an orderly quit, exited
with code 1, copied zero files and preserved both processes. In the
service-owned case, both the VPNRouter Service and its helper had exited at
the first of three observed write events. The publisher copied the payload
and restarted the service and helper with new process IDs.

The standalone Setup EXE passed SHA-256 verification. Its shutdown gates
passed the [Windows characterization fixture](https://github.com/PavelLizunov/VPNRouter/actions/runs/47584824061/job/145877291215).
The live cases invoked the embedded publisher.

### Driver-only WinDivert migration

When the protected image was absent, the shipped code reported
`NeedsPackage=true` and preserved the disabled, stopped `WinDivert15` SCM
registration. Explicit `--migrate-zapret` acquired Flowseal `1.10.4`.
The installed driver hash matched the archive. SCM then reported the
protected image path for the same registration, still disabled and stopped.
The installed image and SCM readback confirm the repair. The harness did not
capture the repair exit code and the driver was never started.

### Cleanup

The worker restored four original paths. The app hash, hosts hash and ACL,
and scheduled tasks matched baseline. Test staging and three attributable
launcher-log lines were removed. Zero test processes, VPNRouter service
records or WinDivert registrations remained. Shell-menu registry values
were outside the baseline. Lease receipt 291 was released and VM 100 stopped
with no reservation.

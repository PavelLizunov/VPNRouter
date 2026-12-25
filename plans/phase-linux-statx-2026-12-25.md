# Share Linux statx declarations

- Branch: dsh/linux-statx-20261225
- Base: 97febad19f9138eeb9985458546a45cd81dbbc28
- Risk: Layout drift could misread file ownership or mode. Preserve the entire 256-byte buffer and the 16-byte timestamps, including padding.
- Rollback: revert this extraction alone. No data migration is required.

## Why

LinuxTunOwnership and SingBoxRuntimePolicy duplicate the native statx buffer and entry point.

## What and how

Move only the shared Linux statx declarations to a Core Services helper. Retain the native signature, layout, flags, last-error semantics and all descriptor, path and ownership checks at the callers.

## Verification

1. Build - BLOCKED pending Release CI on the implementation.
2. Tests - BLOCKED pending focused and full CI results. Compare field order, widths, offsets and native signatures to both originals and Linux UAPI. Exercise runtime policy and TUN lock checks.
3. Documentation - BLOCKED pending outcome. No public contract change planned.
4. Review - BLOCKED pending independent review of the implementation.
5. UI - N/A. No UI changes.
6. Characterization - BLOCKED pending comparison against the base.

## Outcome

Planning only. Rechecked the duplication on the accepted main revision.
Record the implementation and source comparison here and final checks on the PR.

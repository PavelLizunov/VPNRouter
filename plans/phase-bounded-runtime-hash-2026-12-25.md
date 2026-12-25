# Share the bounded runtime checksum loop

- Branch: dsh/bounded-runtime-hash-20261225
- Base: 97febad19f9138eeb9985458546a45cd81dbbc28
- Risk: Accepting a changed or oversized executable would invalidate the trust decision. Preserve the size limit and the before/after checks on the open descriptor.
- Rollback: revert this extraction alone. No data migration is required.

## Why

Both runtime verification paths in SingBoxRuntimePolicy repeat the same bounded file read and checksum logic.

## What and how

Share just the stream checksum loop in SingBoxRuntimePolicy. Preserve the one-byte growth probe, 64 KiB reads, byte count, lower-case output, exception classification and each caller’s metadata checks. The caller owns the stream and descriptor.

## Verification

1. Build - BLOCKED pending Release CI on the implementation.
2. Tests - BLOCKED pending focused and full CI results. Compare both loops and callers and check empty, exact-limit, growth and mismatch handling with the existing runtime policy coverage.
3. Documentation - BLOCKED pending outcome. No public contract change planned.
4. Review - BLOCKED pending independent review of the implementation.
5. UI - N/A. No UI changes.
6. Characterization - BLOCKED pending comparison against the base.

## Outcome

Planning only. Rechecked the duplication on the accepted main revision.
Record the implementation and source comparison here and final checks on the PR.

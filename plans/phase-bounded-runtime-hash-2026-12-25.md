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
3. Documentation - PASS. No public contract change.
4. Review - PASS. Independent review of tree c9d4d2ed found no regressions in the loop, caller checks or interaction with #849.
5. UI - N/A. No UI changes.
6. Characterization - PASS. Both original loops match after moving failure classification to the callers and renaming the result.

## Outcome

[PR #850](https://github.com/PavelLizunov/VPNRouter/pull/850) shares the bounded
read loop. Each caller retains its own file handle, metadata checks and exception
handling. The planning commit passed all seven checks.

Compared both loop bodies, checked the combined diff with #849 and modeled
18 read sequences with full and partial chunks. Cases included empty files,
the 64 KiB boundary, the 256 MiB limit and input growing beyond it. The model
stopped after at most one byte over the limit. This is a source and arithmetic
check. The implementation CI runs the runtime policy cases, including oversized
sparse files, hash mismatch and same-size replacement.

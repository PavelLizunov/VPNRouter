# Share headless configuration path checks

- Branch: dsh/headless-storage-20261225
- Base: 97febad19f9138eeb9985458546a45cd81dbbc28
- Risk: A weaker check could expose settings. Preserve path traversal, symlink rejection, private modes and error mapping at each call site.
- Rollback: revert this extraction alone. No data migration is required.

## Why

ConfigStorage and CustomConfigStorage duplicate ancestor and link checks and private file creation settings.

## What and how

Share matching path and permission primitives in VPNRouter.Headless/Storage. Preserve distinct error messages, storage formats, atomic writes and cleanup. Keep strict permission verification for regular configuration and the existing best-effort chmod policy for custom files.

## Verification

1. Build - BLOCKED pending Release CI on the implementation.
2. Tests - BLOCKED pending focused and full CI results. Compare both sets of guards and error paths. Exercise headless storage, protocol tests and the package checks.
3. Documentation - BLOCKED pending outcome. No public contract change planned.
4. Review - BLOCKED pending independent review of the implementation.
5. UI - N/A. No UI changes.
6. Characterization - BLOCKED pending comparison against the base.

## Outcome

Planning only. Rechecked the duplication on the accepted main revision.
Record the implementation and source comparison here and final checks on the PR.

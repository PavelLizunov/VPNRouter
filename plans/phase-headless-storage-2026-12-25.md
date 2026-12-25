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
3. Documentation - PASS. The protocol, error codes and storage format are unchanged.
4. Review - PASS. Independent review of tree 7b9532f0 found no regressions.
5. UI - N/A. No UI changes.
6. Characterization - PASS. The target and ancestor checks match both originals, including the two distinct error messages.

## Outcome

[PR #847](https://github.com/PavelLizunov/VPNRouter/pull/847) shares the path
walk, private file creation options and Unix mode constants. All original call
sites still invoke the guards. ConfigStorage retains its permission readback
and cleanup. CustomConfigStorage retains its best-effort permission updates.

The planning revision passed all seven checks. Compared each guard and its call
sites to the base. Existing storage checks cover link rejection and strict Unix
permissions. Custom import and removal coverage is indirect. The two error
messages were checked by source comparison. See the implementation CI on the PR.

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
3. Documentation - PASS. No public contract change.
4. Review - PASS. Independent review of tree 1b9d07ff found no regressions.
5. UI - N/A. No UI changes.
6. Characterization - PASS. All six calls and both declarations match the base after normalizing the managed name and visibility.

## Outcome

[PR #849](https://github.com/PavelLizunov/VPNRouter/pull/849) shares LinuxStatx
between the TUN lock and runtime checks. The original caller-specific policy,
descriptor lifetime, error handling and flags are unchanged. No new dependencies.

The planning revision passed all seven checks. A field-by-field comparison with
both originals and linux/stat.h confirmed a 16-byte timestamp, a 256-byte result
and matching offsets and widths throughout the consumed prefix. No build ran
on the development workstation. See the implementation revision's CI results
on the PR for the build, Linux lock and runtime tests.

# Wave 1 P1 security and mutation safety

- Branch: `dsh/fix-p1-security-boundaries-20261210`
- Base: `a0d1d70257f4b6b9ad9d60833aa17928042a840e`
- Risk: high. The changes affect LocalSystem startup, elevated diagnostics, and SCM mutations.
- Rollback: revert the implementation commit. Keep the installer and service changes together.

## Why and scope

Prevent unprivileged modification of inputs used by the Windows service, restrict diagnostic PowerShell execution, omit malformed structured configs from diagnostics, and bind Zapret mutation to inspected registrations.

## Implementation

1. Replace the installer data-directory DACL and verify the service's settings and sing-box paths before use.
2. Restrict diagnostic child process paths and environment. Use the structured-redaction omission notice for malformed YAML.
3. Recheck Zapret registration identities before each mutation and retain the snapshot shown for consent.
4. Add deterministic regressions for the four boundaries. Actual Windows ACL inheritance and installer behavior require hosted Windows verification.

## Verification

1. Build: hosted PR CI. Workstation builds are prohibited.
2. Tests: hosted Windows and Linux CI with focused ACL, diagnostics, and resolver regressions.
3. Docs: this brief and the defect ledger.
4. Review: inspect the complete scoped diff. The assignment prohibits further delegation.
5. UI: exercise the existing confirmation command through its headless ViewModel test.
6. Characterization: N/A. The four changes intentionally alter behavior.

## Outcome

- The Inno installer replaces the data-directory DACL. The PowerShell installer uses the same principals when installing or restarting the service.
- LocalSystem checks protected settings and sing-box paths, including the core used for feature detection. Existing settings or runtime files with unsafe ownership or ACLs cause refusal.
- Diagnostics use a system-only process environment and retain a fixed notice in place of unparseable config contents. Zapret keeps the consent snapshot and rechecks registrations before mutation.
- Source review and `git -c core.whitespace=cr-at-eol diff --check` passed. The PR provides hosted compilation and test results. No workstation build or test ran.
- Independent review and live service installation were outside the delegated assignment. The Windows ACL cases use deterministic security descriptors and skip on Linux.

# Wave 4B - Desktop Zapret, tray, IPC, and launcher

- Base: `a0d1d70257f4b6b9ad9d60833aa17928042a840e`
- Branch: `dsh/fix-p2-desktop-zapret-tray-ipc-gui-20261210`
- Risk: Medium. Changes touch Desktop process ownership, startup, and update recovery.
- Rollback: Revert the implementation commit. A failed bootstrap still retains its staged files for recovery.

## Why

Cover W2-P2.5 through W2-P2.8 and W2-P3.1 from the v2.52.0 audit. A failed Zapret switch should preserve or restore the working edition. Desktop activation and Windows update recovery need bounded failure paths. Narrow Zapret pages should keep long statuses readable.

## What and how

- Prepare and pin the replacement package before a Zapret handoff. Retain the running configuration for rollback and respect process ownership when stopping either edition.
- Keep non-Windows windows on the taskbar when tray availability is unknown and hand Linux relaunches to the existing window.
- Bound the entire single-instance message read. Preserve the existing Windows message format and ACL.
- Retain failed Windows bootstrap staging and verify bundled executable integrity before launch.
- Bound the width of both Zapret status text blocks and cover the changed behavior with regression tests.
- Keep connection orchestration, conflict resolution, Android, packaging, CI workflows, and the defect ledger outside this task.

## Verification gates

1. Build: GitHub Actions on the pushed head. Local builds and compilation are excluded by the task.
2. Tests: C# regressions and Windows Go launcher tests in GitHub Actions. Local runs are excluded by the task.
3. Docs: Record the outcome here and check the scoped diff.
4. Review: Inspect correctness, lifecycle, recovery, and coverage directly. The task prohibits delegation.
5. UI: Check AXAML syntax and add narrow-status coverage. Live WINBRAT verification requires a shipped candidate and is outside this PR task.
6. Characterization: N/A for mechanical splits. Preserve existing handoff protocol and Desktop binding contracts.

## Outcome

- Zapret validates the target runtime and strategy under the package lock. The previous edition stays active during download and is restarted with its original arguments if the replacement fails. Fresh probes use the same handoff.
- Linux relaunches use the existing raise-window message through a per-user mutex and pipe. Unsupported tray checks keep non-Windows windows on the taskbar.
- The trampoline checks the staged and installed payload, retains failed staging, and checks native app hosts against the managed release revision. `build.ps1` supplies the expected bundled sing-box version. Local engine overrides retain the executable format check.
- Regression coverage includes selected and OneTap failures, stalled and truncated pipe frames, native payload mismatches, retained bootstrap files, tray decisions, and narrow status tooltips.
- Static checks passed for the scoped diff, Go formatting and parsing, C# syntax, and AXAML XML and status bindings. The released Windows update archive was inspected to confirm its executable version metadata.
- Build and test execution belongs to PR CI. The task calls for handing back the open PR without a watch. Independent review and live device verification were outside the authorized implementation workflow.

# Task record: Security and dependency updates (2026-12-23)

## Intent and scope
Consolidate the pending security and maintenance dependency updates into one up-to-date branch against `main` so exact-SHA CI validates the combined set once:
- Fix Dependabot security alerts #1 and #2 (`CVE-2026-142212` in `YamlDotNet`, high severity) in both `VPNRouter.Core` and `VPNRouter.Android` (`18.1.1` -> `18.1.2`), keeping `Vecc.YamlDotNet.Analyzers.StaticGenerator` in lockstep at `18.1.2` in both projects (supersedes `#833`).
- Apply the 7 Avalonia `12.2.1` -> `12.2.2` desktop/test/tooling updates (supersedes `#824`).
- Apply the 4 GitHub Actions SHA updates including the CodeQL Action v4.39.7 security fix (supersedes `#828`).

## Invariants
- `YamlDotNet` and `Vecc.YamlDotNet.Analyzers.StaticGenerator` stay pinned to identical versions across `VPNRouter.Core.csproj` and `VPNRouter.Android.csproj` (Android source-links Core without a ProjectReference).
- `VPNRouter.Android.csproj` keeps its Avalonia `12.0.3` pin untouched.
- No local builds or tests on the workstation; full verification runs in GitHub Actions CI on the pushed head SHA.

## Verification
- Review exact `git diff` across all 9 modified project/workflow files.
- Push branch, open PR targeting `main`, wait for all required and platform CI checks (including `dotnet test`, `Android compile check`, `Android split-tunnel leak test`, and `characterization-windows`) to pass on exact `headRefOid`.
- After merge, confirm Dependabot alerts #1 and #2 close and supersede PRs `#833`, `#828`, `#824`.

# Integrate accumulated updates and ship v2.54.1-r4 prerelease

## Intent and scope

Collect all ready, verified VPNRouter changes accumulated after `v2.54.1-r3` (`8a903209`), merge them into `main` through the standard protected PR flow, and publish the next rolling prerelease `v2.54.1-r4` without altering the stable channel (`v2.54.0`) or any installed owner binaries.

### Already in `origin/main` (`82cfd6eb`) since `v2.54.1-r3`

- PR #886 (`4f0c919d`): desktop performance cycle 1 (startup, idle polling, Windows update staging).
- PR #887 (`08a24565`): checkpoint test-dependency preparation (`tools/prepare-tests`).
- PR #888 (`aab30142`): desktop performance cycle 2 (launch, server lists, compact offline IP-to-country tables, removed extra flag font).
- PR #891 (`d0fc1c44`): Arch/Omarchy Headless package approval verification and restricted runtime access.
- PR #890 (`82cfd6eb`): AWG subscription profile fidelity and cross-platform manual selection preservation.

### Included in this integration PR

1. **PR #893 (`793d7990`, `dsh/perf-desktop-cycle-3`)**: desktop performance cycle 3 (single-pass streaming YAML validation + typed `SettingsCloner`, startup regex/span fast paths, Windows lightweight Toolhelp32 process snapshot, smaller per-OS desktop publishes). Independently re-reviewed by Neon; 16/17 PR checks passed (1 macOS check cancelled only due to hosted runner capacity).
2. **PR #889 (`1ffe10d3`, `dsh/android-ten-priority-fixes-20261229`)**: ten Android priority fixes (saved profile/link preservation, legacy cleanup, category deletion scope, external control consistency, custom prep retirement, server probe cancellation, service error session matching, bounded network retry, guarded tunnel replacement). 15/15 PR checks passed including Android 9 and 14 split-tunnel leak tests.
3. **PR #892 (`e9daf412`, `perf/first-request-1229`)**: Linux x64 Release self-contained ReadyToRun composite precompilation (`VPNRouter.App.csproj`) cutting cold first-response latency by ~45-54%, plus the repeatable `tools/performance-rounds` measurement harness. 11/11 PR checks passed.
4. **Reviewed detached-panel fix from PR #894 (`a8b92e69`, `WINLEAK-ASSISTANT-DETACH`)**: `AssistantSetupPanel.axaml.cs` guards `DataContextChanged` with `IsAttachedToVisualTree()` (matching all peer pages, reducing detached retention from 5/5 to 0/5; explicitly passed independent Neon review), plus focused headless regression test.

### Material exclusions (preserved untouched in original branches/worktrees)

- **PR #894 COM firewall rewrite (`t3/windows-resource-leak-check`, dirty worktree `t3-704091bb-143949f69c04dada`)**: committed head `a8b92e69` has a confirmed 15x firewall enumeration regression (`1.1s -> 15.2s`, `8.2 MB -> 533 MB` allocations) rejected on review; the follow-up typed COM fix in the worktree is incomplete (tests, plan wording, WINBRAT repeat measurement and re-review pending; three P2 review findings open).
- **PR #870, #874**: superseded by merged CI/release improvements in PR #880, #881, #882.
- **PR #872, #877**: unfinished CI drafts (#877 failing checks), not product fixes.
- **PR #816, #817**: Corp (`business` branch) client and coordinated Corp+Standard release work.
- **PR #808**: failing Dependabot `xunit.v3` 4.0.4 bump.
- **PR #714, #715, #729, #768, #778**: stale December 2-6 drafts with conflicts/failures.
- **Older local branches and dirty worktrees (Nov-Dec 23)**: already merged (`#832`, `#837`, `#846`, `#878`, `#886`-`#891`) or superseded historical drafts; preserved untouched.
- **UI 02-03 audit report**: read-only UI review report, not an instruction for redesign.

## Invariants

- Do not touch any other worktrees, branches, active user VPN connections, installed binaries, or the stable release (`v2.54.0`).
- Preserve all conflict resolutions semantically: keep both PR #893 OS-specific Avalonia backends / no-PDB publish settings and PR #892 Linux x64 ReadyToRunComposite in `VPNRouter.App.csproj`, and preserve all ledger entries in `plans/OPEN-DEFECTS.md` with zero open P0/P1 items.
- Use standard protected PR flow and exact-SHA GitHub CI + `prepare_release.py` + `verify-release-integrity.yml` + `publish-pages.yml` + `owner-release-journal` + WINBRAT post-ship verification.

## Verification

- All PR CI workflows green on the integration PR head (Linux `dotnet test`, 4 Windows test shards, `characterization-windows`, `go-test-windows`, `headless-publish`, `headless-contract`, `packaging-arch`, `Android compile check`, `Android split-tunnel leak test`, `macOS privileged helper contract`, `macOS privileged system`, `grep`).
- Zero open P0/P1 entries in `plans/OPEN-DEFECTS.md`.
- Exact tag `v2.54.1-r4` pointing to accepted `main` commit, 18 canonical assets + sidecars + True Split bundles verified by `prepare_release.py` and `verify-release-integrity.yml`.
- Prerelease published (`prerelease=true`, `latest=false`, `v2.54.0` remains Latest), post-publication integrity & APT checks green, `owner-release-journal record` and `evidence` saved.
- Fixed-WINBRAT post-ship verification executed and recorded.

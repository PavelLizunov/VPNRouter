# Codebase half cut

- Branch: dsh/deepseek-rust-20261204; accepted base: `353a2873` (dsh/business-pilot).
- Risk: HIGH. Deletes tests, plans, docs, CI, most developer tooling and most
  packaging. This is intended: the owner chose "all text, accepting
  infrastructure loss". The next section names every shipped feature that loses
  its producer or its verification.
- Scope: lower the repository text by at least 50% under a rule that counts
  every UTF-8 text file, not a hand-picked extension list.
- Rollback: revert the branch. Every removed file stays in Git history; no tag,
  release artifact or live system is touched. One row is restored with
  `git checkout 353a2873 -- <path>`.

## Why

The owner asked to cut the codebase in half without changing the application,
and chose the denominator "all text, accepting infrastructure loss" rather than
a structural product redesign.

Measured on `353a2873` with the script at the end of this file. It counts every
UTF-8 text file in the tree, including blank and comment lines, and skips only
binary, NUL-containing and non-UTF-8 files. This is deliberately wider than an
extension allowlist: the earlier draft of this brief used one and it silently
missed `.iss`, `.html`, `.template` and extensionless text, which overstated the
reduction. Both numbers are kept below so the claim cannot drift again.

| Basis | Base | Half | Head | Reduction |
|---|---:|---:|---:|---:|
| Every text file (authoritative) | 232,815 | 116,408 | 114,627 | **50.76%** |

An earlier draft counted a hand-picked extension list instead. That rule misses
`.iss`, `.html`, `.template` and extensionless text, and it hides about 410 lines
of real content here, so it is not used for the claim.

Shipped product code is **107,073 lines (46.0% of the base)**: App 27,307, Core
46,932, Android 20,846, Headless 8,416, CLI 1,991, Service 892, GUI 689. So half
is unreachable by deleting product code without a structural redesign: both
presentation layers are large and live (`App/ViewModels/MainWindowViewModel*`
10,558, `App/Views/*.axaml` 6,377, `Android/AndroidApp*` 11,911).

A search for removable product code found none: 2,388 declared public symbols,
18 unreferenced (partial-class and interface members), zero TODO/FIXME markers,
zero import cycles. Product duplication is 552 identical 10-line blocks; 606 of
them are the App and Android localization facades forwarding to
`Core/Localization`.

## What was removed

| # | Removed or changed | Effect |
|---|---|---|
| A1 | `VPNRouter.Tests/`, `VPNRouter.Headless.Tests/` | all automated regression coverage |
| A2 | `plans/` except this brief | defect ledger and task history; archived at `b3091884` |
| A3 | `docs/` except `guide/` and `images/`; contract folded into `AGENTS.md` | agent contract, worker and release documents |
| A4 | `.github/` except `workflows/build-free-pool.yml` | CI, release, signing, integrity and CodeQL workflows |
| A5 | `.dsh/` | project skills and in-tree audits |
| A6 | `tools/` except `build-installer.ps1` | live harness, WINBRAT verifier, CI watchers, icon and method scripts |
| A7 | `packaging/arch`, `apt-repo`, `business-support`, `help-page`, `android-page` | Arch packages, APT publication, support receiver, help media, Android landing page |
| A8 | `samples/`, `.githooks/`, `Setup-Hooks.ps1`, `deploy-to-testpc.ps1` | sample config, hook enforcement, deploy script |
| A9 | `VPNRouter.Tools/` except `PoolAggregator/` | UI probes, layout linter, live MCP server |
| A10 | `profiles/default-android.json` | an unrouted profile with no reader |

Kept on purpose, because a shipped path consumes it: `packaging/windows/`
(the installer inputs), `packaging/linux/` (`build-linux.ps1`), `profiles/`
(linked into App and Headless), `packaging/windows/business-rules.json`
(embedded into App), `tools/build-installer.ps1` (called by `build.ps1`),
`VPNRouter.Tools/PoolAggregator/` and its six-hour workflow (the Free Configs
pool producer), `docs/guide/` and `docs/images/` (the public README), and every
root build script.

A10 of the original plan, generating the localization facades, was dropped. The
target is met without editing 900+ call sites that cannot be compiled here, and
an unverified rewrite of that surface would be a real behavior risk.

## Product surface

No shipped C# or XAML file was deleted. Product edits are:

1. `VPNRouter.App/ViewModels/MainWindowViewModel.cs` — reverted to the original
   literal. An earlier attempt renamed the `VPNRouter.Tests.DisableBackgroundServices`
   switch; it is back exactly as at `353a2873`, so any host that sets it behaves
   as before.
2. `VPNRouter.Core/VPNRouter.Core.csproj`, `VPNRouter.App.csproj`,
   `VPNRouter.Headless.csproj` — the `InternalsVisibleTo` grants are kept, so the
   archived test suite can still reflect over the trimmed tree.
3. One stale code comment about Arch packaging.

## Feature costs

These are real and must be stated before merge:

- **Free Configs pool.** The client fetches `free-pool-latest`. Its producer
  (`VPNRouter.Tools/PoolAggregator` plus `build-free-pool.yml`) is kept, so the
  pool can still be rebuilt; every other workflow that shipped it is gone.
- **Android build.** `Lib/libbox.aar` is untracked and was always provisioned by
  CI. That step is gone; the exact release, file and SHA-256 are recorded in
  `VPNRouter.Android/AGENTS.md` so it can be restored.
- **No automated tests, no CI, no signing or integrity gates, no APT and Arch
  publication, no CodeQL, no WINBRAT verifier, no headless screenshot and layout
  tooling.** All are readable in Git at `b3091884` and earlier.

## Verification and pending gates

Nothing below ran. The project forbids builds and tests on the development
workstation, and the suite was itself deleted.

1. **Release build.** `VPNRouter.App`, `VPNRouter.Core`, `VPNRouter.Android`,
   `VPNRouter.Headless`, `VPNRouter.CLI`, `VPNRouter.Service`; zero errors.
2. **Archived regression suite.** Export `VPNRouter.Tests`, `VPNRouter.Headless.Tests`
   and `VPNRouter.Tools/UiProbe` from `353a2873` into a scratch checkout, point
   them at the trimmed tree and run the suite. `UiProbe` is a hard project
   reference, so exporting the tests alone is not enough. Tests that assert
   intentionally deleted infrastructure will fail and must be classified, not
   silently skipped.
3. **Localization.** RU/EN switch, restart persistence, formatted members, and
   XAML namespace compile for App and Android.
4. **Live run.** After restoring `tools/brat-verify.ps1`: clean install, connect,
   disconnect, restart on WINBRAT with the real account.
5. **Budget.** Rerun the script below and assert at most 116,408.

Measurement script, run at the repository root:

```python
import os

SKIP = {'.git', '.vs', 'bin', 'obj', 'node_modules', '.graphify'}
total = 0
for dirpath, dirnames, filenames in os.walk('.'):
    dirnames[:] = [d for d in dirnames if d not in SKIP]
    for name in filenames:
        data = open(os.path.join(dirpath, name), 'rb').read()
        if b'\x00' in data:
            continue
        try:
            total += len(data.decode('utf-8').splitlines())
        except UnicodeDecodeError:
            pass
print(total)
```

Status: IMPLEMENTED on `dsh/deepseek-rust-20261204`; gates above are pending.
`plans/OPEN-DEFECTS.md` is archived at `b3091884`. Land rows as separate commits
so one row can be reverted alone.

## Outcome

- Files: 540 text files remain, down from 1,383.
- Tests: not run, see Pending gates.
- Review: one independent pass at `18571709` reported the arithmetic as sound and
  found the Free Configs producer, the switch rename, the unusable regression
  gate, the Android provisioning record and seven broken documentation links.
  All five are addressed above or fixed in the tree.
- Surprises: 50% was reachable only through infrastructure. The two test
  projects alone are 63.9% of the reduction, so what shrank was verification,
  not shipped code.
- Follow-ups: a product-level reduction still needs the structural
  presentation-model redesign, not deletion.

# Codebase half cut

- Branch: dsh/deepseek-rust-20261204; accepted base: 353a2873e369 (dsh/business-pilot).
- Risk: HIGH. Deletes tests, plans, docs, CI, developer tooling and most
  packaging. The shipped application source and its runtime behavior do not change.
- Scope: lower the measured text-line count at the repository root from 228,007
  to 114,004 or fewer. The first figure includes this brief.
- Rollback: revert the branch. Every removed file stays in Git history; no tag,
  release artifact or live system is touched.

## Why

The owner asked to cut the codebase in half without affecting the application or
its features, and chose the denominator "all text, accepting infrastructure loss"
rather than a structural product redesign.

All numbers come from one script, reproduced at the end of this file. It counts
UTF-8 text files by extension, including blank and comment lines, and skips
binary, NUL-containing and non-UTF-8 files. The table is the accepted base
(227,799); this brief adds 208 lines.

| Area | Lines | Share |
|---|---:|---:|
| `VPNRouter.Tests/` | 64,831 | 28.5% |
| `VPNRouter.Core/` | 46,932 | 20.6% |
| `VPNRouter.App/` | 27,307 | 12.0% |
| `VPNRouter.Android/` | 20,846 | 9.2% |
| `packaging/` | 15,644 | 6.9% |
| `plans/` | 9,940 | 4.4% |
| `VPNRouter.Headless/` | 8,416 | 3.7% |
| `VPNRouter.Headless.Tests/` | 8,198 | 3.6% |
| `tools/` | 7,385 | 3.2% |
| `.github/` | 3,152 | 1.4% |
| root files and build scripts | 2,977 | 1.3% |
| `docs/` | 2,959 | 1.3% |
| `VPNRouter.Tools/` | 2,483 | 1.1% |
| `VPNRouter.CLI/` | 1,991 | 0.9% |
| `.dsh/` | 1,722 | 0.8% |
| `profiles/` | 1,278 | 0.6% |
| `VPNRouter.Service/` | 892 | 0.4% |
| `VPNRouter.GUI/` | 689 | 0.3% |
| `samples/`, `.githooks/` | 157 | 0.1% |
| **Total** | **227,799** | |

Shipped product code is **107,073 lines (47.0%)**: App 27,307, Core 46,932,
Android 20,846, Headless 8,416, CLI 1,991, Service 892, GUI 689. No amount of
deleting product code reaches half without a structural redesign, because both
presentation layers are large and live: `App/ViewModels/MainWindowViewModel*`
10,558, `App/Views/*.axaml` 6,377, `Android/AndroidApp*` 11,911.

A search for removable product code found none: 2,388 declared public symbols,
18 unreferenced (partial-class and interface members), zero TODO/FIXME markers,
zero import cycles. Product duplication is 552 identical 10-line blocks; 606 of
them are the App and Android localization facades forwarding to
`Core/Localization`.

Half is therefore reachable only by removing what surrounds the product. This
plan does that and states plainly what is lost: no tests, no CI, no installer or
release workflow, no development tooling, no project history.

## What and how

Delete whole directories. Keep the product projects, `profiles/`, the source
file the build embeds, and the root build scripts.

| # | Remove or replace | Lines | Effect |
|---|---|---:|---|
| A1 | `VPNRouter.Tests/`, `VPNRouter.Headless.Tests/` | 73,029 | none at runtime; loses all regression coverage |
| A2 | `plans/` except this brief | 9,940 | none; loses defect ledger and task history |
| A3 | `docs/` except `guide/` and `images/` | 2,473 | none shipped; agent rules moved into `AGENTS.md` |
| A4 | `.github/` | 3,152 | none; loses CI, releases and private jobs |
| A5 | `.dsh/` | 1,722 | none; loses project skills |
| A6 | `tools/` except `build-installer.ps1` | 7,274 | none at runtime; loses dev, live and release scripts |
| A7 | `packaging/` except `windows/business-rules.json` | 15,341 | none at runtime; loses Windows installer, Arch, APT, support, help pages |
| A8 | `samples/`, `.githooks/`, `Setup-Hooks.ps1` | 269 | none |
| A9 | `VPNRouter.Tools/` | 2,483 | none; build-only UI probes and pool aggregator |
| A10 | Generate both localization facades instead of hand-listing forwarders | 1,806 | none; same members, same RU/EN values |
| **Total** | | **117,975** | **51.7% of 228,007** |

After A1-A10 the tree holds **110,032 lines**, 3,972 under the ceiling.

Keep unchanged: `VPNRouter.App`, `VPNRouter.Core`, `VPNRouter.Android`,
`VPNRouter.Headless`, `VPNRouter.CLI`, `VPNRouter.Service`, `VPNRouter.GUI`,
`profiles/` (1,278), `packaging/windows/business-rules.json` (303, embedded into
`VPNRouter.App`), `tools/build-installer.ps1` (111, called by `build.ps1`), all
root build scripts, `global.json`, `VPNRouter.sln`, `Directory.Build.props`, and
the license, notice and readme files.

A7 keeps only `business-rules.json`, so the Windows installer pipeline is gone.
Restoring the remaining `packaging/windows/` costs 1,580 lines and still fits.

A9 caveat: `VPNRouter.sln` and `VPNRouter.Tests.csproj` reference
`VPNRouter.Tools`. A1 removes the project reference; A9 removes the solution
entries.

A10 detail: both facades are forwarders, 740 and 907 lines of
`global::VPNRouter.Core.Localization.Strings.X`. Each also defines a small local
block that must stay: `Lang`, `Ru`, `Connected`, True Split strings, Apps mode
strings, protocol-use strings and status labels, 167 lines in total. Generate the
forwarders at build time from the Core member list, or alias the App and Android
namespaces onto Core and keep the XAML `xmlns:loc="using:VPNRouter.App.Localization"`.
Net saving is 1,806 lines, not 1,973.

### Budget

After A1-A10 the tree holds 110,032 lines against a ceiling of 114,004. The
margin is 3,972 lines, and that is the only room for anything brought back:

| Restore | Cost | Remaining headroom |
|---|---:|---:|
| nothing | 0 | 3,972 |
| full `packaging/windows/` | 1,580 | 2,392 |
| `VPNRouter.Tools/` | 2,483 | 1,489 |
| both | 4,063 | -91, breaks the ceiling |

The current suite is 73,029 lines; even one large test file plus its fakes and a
test project exceeds the remaining margin, so no meaningful coverage survives.
Any restored file must be paid for by a matching deletion. This brief is 208
lines and is already inside the total.

### Risks

1. No tests and no CI remain. Every later product change is unverified.
2. `plans/OPEN-DEFECTS.md` is the release-gating ledger. A2 archives it by
   SHA and records that in the same commit. Archive revision: `b3091884`
   (`git show b3091884:plans/OPEN-DEFECTS.md`).
3. After A6/A7 no Windows, macOS, Linux or Arch package can be built from this
   branch.
4. `AGENTS.md` links `docs/agent-contract.md`, `docs/test-workers.md`,
   `plans/AGENTS.md` and `docs/REVIEW_AGENT_PROMPT.md`. All become dangling and
   must be rewritten in the same commit.
5. `VPNRouter.Android.csproj` conditionally includes
   `tools/slipstream-android-cache/`, which is untracked; removing `tools/`
   changes no tracked file, but Android packaging must be confirmed.
6. `Directory.Build.props` cites `plans/methodology-audit-2026-06-25.md` in a
   comment only.

## Verification and outcome

All gates run on a trusted worker or exact-SHA CI, never the development
workstation.

1. Baseline at 353a2873: Release build of the solution and the full discovered
   test suite; record pass/skip counts.
2. Post-change build: Release build of `VPNRouter.App`, `VPNRouter.Core`,
   `VPNRouter.Android`, `VPNRouter.Headless`, `VPNRouter.CLI`,
   `VPNRouter.Service`; zero errors.
3. Behavior: export the tests from 353a2873 into a scratch checkout, point them
   at the new product build, run the same suite. The suite leaves the tree but
   must still pass against the trimmed product.
4. Localization: RU/EN switch, restart persistence, formatted members, XAML
   namespace compile for App and Android.
5. UI: desktop headless smoke and a live WINBRAT run on the real account: clean
   install, connect, disconnect, restart.
6. Budget: rerun the script below; assert at most 114,004.

Measurement script, run at the repository root:

```python
import os

TEXT = {'.cs','.axaml','.xaml','.md','.py','.ps1','.sh','.json','.yml','.yaml',
        '.txt','.csproj','.sln','.props','.targets','.xml','.kt','.java','.cfg',
        '.toml','.in','.bat','.cmd','.go','.nsi','.desktop','.spec','.rb',
        '.editorconfig','.gitattributes'}
SKIP = {'.git','.vs','bin','obj','node_modules','.graphify'}

def counted(name):
    return (os.path.splitext(name)[1].lower() in TEXT
            or name == '.gitignore' or name.startswith('LICENSE'))

def lines(path):
    try:
        data = open(path, 'rb').read()
    except OSError:
        return 0
    if b'\x00' in data:
        return 0
    try:
        return len(data.decode('utf-8').splitlines())
    except UnicodeDecodeError:
        return 0

total = 0
for dirpath, dirnames, filenames in os.walk('.'):
    dirnames[:] = [d for d in dirnames if d not in SKIP]
    for name in filenames:
        if counted(name):
            total += lines(os.path.join(dirpath, name))
print(total)
```

Status: IMPLEMENTED at 7a510c76 on dsh/deepseek-rust-20261204. Tree text fell
from 228,062 to 113,759 lines (50.12%). Product projects were not edited except
for repointed instructions and one comment; both installer inputs, both
distribution packaging inputs and the Linux guide pages were kept because the
README and the build scripts consume them.

Executed rows: A1, A2 (archive b3091884), A3 (kept `docs/guide` and
`docs/images`, moved the contract into `AGENTS.md`), A4, A5, A6, A7 (kept
`packaging/windows` and `packaging/linux`), A8 plus `deploy-to-testpc.ps1`,
A9. A10 was dropped: the 50% target was met without touching 900+ localization
call sites that cannot be compiled on this workstation.

Outcome notes this plan did not predict:

- Deleting the tests also orphans `InternalsVisibleTo` and the two
  solution entries; that cleanup is inside the same commit.
- `tools/build-installer.ps1` still needs `packaging/windows/vpnrouter.iss`, so
  A7 could not delete the whole Windows package.
- The zone `AGENTS.md` files carried test commands and characterization pins.
  They now describe the removed automation instead of pointing at it, so an agent
  does not chase a missing file.
- `.gitignore` held a long re-include list for the deleted scripts; it is now a
  single exception for `tools/build-installer.ps1`.

## Outcome

- Files: 577 tracked files remain, down from 1,439. Delta: -114,303 text lines.
- Tests: not run. This workstation must not build or test; the gates below are
  pending on a trusted worker or exact-SHA CI.
- Review: not run. The half-cut removed the project's own safety net, so the first
  product change after it needs an independent review.
- Surprises: 50% was reachable only through infrastructure. A1 alone is 64% of
  the removed lines, so the "codebase" that shrank was mostly verification, not
  shipped code.
- Follow-ups: restoring any row is `git checkout 353a2873 -- <path>`. A
  product-level reduction still needs the structural presentation-model
  redesign described in the Astra research.

## Pending gates

Run these before treating the branch as shippable:

1. Release build of `VPNRouter.App`, `VPNRouter.Core`, `VPNRouter.Android`,
   `VPNRouter.Headless`, `VPNRouter.CLI`, `VPNRouter.Service`, zero errors.
2. Export the tests from `353a2873` into a scratch checkout, point them at the
   trimmed product and run the suite; the source is gone from the tree but must
   still pass.
3. RU/EN switch, restart persistence, formatted members, App and Android XAML
   compile.
4. Live WINBRAT run after restoring the removed verifier: clean install, connect,
   disconnect, restart.
5. Text budget: rerun the script above and assert at most 114,031.

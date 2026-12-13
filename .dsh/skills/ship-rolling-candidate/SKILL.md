---
name: ship-rolling-candidate
description: Ship a rolling vX.Y.Z-rN candidate through branch/PR/CI, all platform assets and fixed-WINBRAT verification.
whenToUse: The user explicitly authorizes a rolling candidate release. Never tag, release, deploy, merge or cut stable autonomously.
---

# Ship a rolling release candidate

Read `docs/agent-contract.md` first. This skill grants no release authority: an
explicit owner command is required for every candidate, and stable cut is never
autonomous. Use `cut-stable` only after a separate explicit stable command.
Read [tag and release retention](../../../docs/tag-retention-policy.md) before
creating tags or proposing cleanup; release approval is not deletion approval.

## Hard preconditions

1. Work from the current clean task worktree, not an absolute path or another
   checkout. Verify the branch, repository root and exact `HEAD`.
2. `harness-test` is control plane only. Before any build, test, or package job,
   select an authorized build worker, verify the exact repository SHA, and run
   the read-only identity/active-job/CPU/RAM/disk/SDK preflight from
   `docs/test-workers.md`. Queue on conflict, allow one mutable scenario per
   worker, and STOP on a missing SDK; do not provision or clean shared caches.
3. Run `tools/verify-last-commit-ci.ps1`; any red or in-progress result is STOP.
4. Run the Release solution build, full tests, relevant visual tests and an
   independent review. Record every surviving finding in `plans/OPEN-DEFECTS.md`.
5. `tools/check-open-p0.ps1` must pass unless the owner explicitly records a
   waiver.
6. The release builds must embed `X.Y.Z-rN` from their exact tag.

## Branch and accepted commit

Commit without bypassing hooks, push only the task branch with
`git push -u origin HEAD`, open/update its PR to `main`, and wait for all checks.
Do not push `HEAD:main`, do not use a `github` remote and do not treat `origin`
as Forgejo. Merge requires explicit owner authorization. After merge, continue
only from a clean checkout whose `HEAD` equals accepted `origin/main`; use
repo-relative scripts from that checkout.

## Prepare the draft

After explicit release authorization, set `$sha` to accepted `main` and use its
clean checkout. Prepare the exact tag, draft and parallel hosted builds.

```powershell
python .github/scripts/prepare_release.py vX.Y.Z-rN --notes <notes-file>
```

Record the returned tag, both source SHAs and successful run IDs. See
[release strategy](../../../docs/release-strategy.md) for signing, retry and
partial staging recovery. Require exactly 24 canonical assets, both True Split
bundles, and a successful read-only integrity job before publication. Apply
the strict CI check below.

## Prepublication gate and authorized publication

Run the prepublication strict gate with explicit requirements, because the
default strict requirements include postpublication APT:

```powershell
powershell -ExecutionPolicy Bypass -File tools/verify-last-commit-ci.ps1 `
  -Commit $sha -ReleaseTag $tag -Strict `
  -RequiredSuccess "build=3,verify=1,test-update=1,test=1,go-test-windows=1,characterization-windows=1,corp-win-x64=1,corp-linux-x64=1,corp-osx-arm64=1" `
  -RequiredWorkflows "Build macOS DMG,Build Android APK,Build Linux AppImage + .deb,Build Corp Desktop,Verify Release Integrity,Auto-Update Integration Test (Windows),dotnet test"
```

Require canonical platform/test/update/integrity runs and jobs, not unrelated
same-SHA checks. Inspect the exact-tag Sign Windows run separately when signing
is configured. Do not require APT or post-ship verification before publication.
After inspecting the successful integrity run and reconfirming owner authority:

```powershell
gh release edit $tag --draft=false --prerelease --latest=false
```

Confirm the candidate is public/prerelease and the previous stable remains
Latest. Asset uploads are not `release: edited` completion signals. After
publication, await integrity and APT runs; if token-trigger suppression leaves
them absent, explicitly dispatch at the published tag:

```powershell
gh workflow run verify-release-integrity.yml --ref $tag -f tag=$tag -f auto_draft_on_failure=false
gh workflow run publish-pages.yml --ref $tag -f tag=$tag
```

Candidate APT runs verify provenance and reindex the latest published stable;
they do not add candidates to APT. The Homebrew workflow dispatches only
for the published Latest stable. Retention is a
separate owner-approved action under the linked policy, not a ship step.
Preserve the candidate safety net, grace period and immutable tags.

## Mandatory post-ship gate

Immediately delegate to the canonical post-ship verifier:

```powershell
powershell -ExecutionPolicy Bypass -File tools/post-ship-verify.ps1 `
  -Version X.Y.Z-rN -Cycles 2
```

It must return exit 0 and `"Status":"PASS"`. This performs the fixed-WINBRAT
identity check, clean deploy, UIA/applicable headless checks, two complete
proxy HTTPS/UDP connection cycles, lifecycle/log classification and cleanup.
There is no developer-machine fallback. A Core-only change is labelled not
UI-testable but still runs every applicable binary/dataplane/log gate.

On the maintainer PC this is the whole gate. An agent without that PC (no credential file, no local SDK) runs the
binary/dataplane part on WINBRAT itself and reports the rest separately:

```powershell
# on windows-worker (WINBRAT), Windows PowerShell 5.1, as the user that owns the interactive desktop
powershell -NoProfile -ExecutionPolicy Bypass -File tools\post-ship-local.ps1 -Version X.Y.Z-rN
```

It checks out the tag commit, downloads the published zip, then runs identity, clean deploy, two cold UI connect
cycles and the lifecycle check with the unchanged verifier scripts (the output ends in `POSTSHIP-LOCAL: PASS` or
`FAILED`; the transcript is `post-<version>.log`). It replaces the installed VPNRouter on that VM. The report must
list what it did not run: the screenshot gate (known failing, `PAGESCREENSHOT-RENDER-INVALIDATION`), the strict commit
CI gate and the 24-asset inventory/hash checks (run `tools/verify-last-commit-ci.ps1 -Strict` and the integrity
workflow as in the publication steps).

Only after this PASS may the report call the candidate verified. Report the
both source commits, 24 assets, workflow status, WINBRAT cycles, log scan, cleanup and
any owner-blocked external step. Candidate PASS is readiness evidence only; it
does not authorize stable.

After a user-facing candidate ships, the READMEs and `docs/guide/` need no version bump
(they use `{version}` placeholders). Touch them only when public behavior, setup or
commands change.

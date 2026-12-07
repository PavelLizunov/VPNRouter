# README and current release state

- Branch: `dsh/repo-readme-release-state-20261207`
- Base: `3b2938e7c7ec7d75930b24ba443f7af58f4909af`
- Risk: low. Public documentation and recorded validation status.
- Rollback: revert the documentation commit.

## Why

The READMEs call earlier Windows fixture renders current. The live state summary omits the published r5 candidate and its exact acceptance outcome.

## Scope

Keep the English and Russian front pages aligned. Clarify the stable and candidate entry points, describe the bundled captures as examples, and retain canonical install commands. Record the stable and candidate baselines and the outstanding Windows and Android validation in `CURRENT_STATE.md`. Reconcile only defect entries with confirmed r5 evidence. Preserve binary assets and release tags.

## Verification

1. Check the public release identity, availability and version claims.
2. Check both front pages for links and translation structure. Run the owning repository contract tests in CI.
3. Retain install commands, package names, asset paths and evidence links.
4. Review the diff against the actual published build and acceptance receipts.
5. UI and live runs are not needed for a documentation change. Cite the completed and blocked checks they describe.
6. No code, version stamping or package changes are in scope.

## Outcome

The implementation starts from brief head
`0233dd147ec7bc00c4f848597da9042ac9c4b808` for PR #786 (7/7 brief checks).
Both READMEs point to stable downloads and label the Windows sample renders.
The install commands, canonical package names, security caveats, and image
paths and bytes are preserved. `CURRENT_STATE.md` records stable v2.51.3 and
the public r5 candidate. Only the two P2 entries backed by signed-manifest and
collapsed Home evidence were closed.

GitHub release metadata confirmed that v2.51.3 is Latest and r5 is a public
prerelease with 18 assets. The r5 release and sanitized WINBRAT receipts
support the candidate record. WINBRAT completed 0/2 cycles after the first
Phase B warm-up timed out, and native Android ARM64 upgrade acceptance remains
deferred for r5.

Static documentation links and anchors, bilingual structure, install commands,
image blobs, scoped diff and `git diff --check` passed. The README checker
reported zero failures for both 97-line front pages. Implementation CI is
pending. The docs-only changes required no SDK, build, or runtime execution.

## r6 follow-up

From `f66fac21`, update `CURRENT_STATE.md` and the defect ledger using the
public release metadata and sanitized WINBRAT receipt. Preserve the r5
observations and keep the #765 field check distinct from the r6 failure.
Verify the candidate, stable, links and documentation-only diff.

GitHub confirmed r6 with 18 public assets and v2.51.3 as Latest. Both
linked release runs succeeded on the tagged commit. WINBRAT completed
0/2 cycles with no observed core or active TUN. The documentation-only
diff and local link target passed verification.

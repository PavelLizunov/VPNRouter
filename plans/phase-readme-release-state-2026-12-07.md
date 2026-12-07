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

Pending documentation changes and exact-head CI.

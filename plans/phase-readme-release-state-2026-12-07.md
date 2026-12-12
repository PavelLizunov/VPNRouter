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

Preserve the publication and failed Windows acceptance as historical
evidence. Keep the newer stable release in CURRENT_STATE.md. Check the
original receipt against the later WINBRAT results and verify local links.

The [v2.51.4-r6 prerelease](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.51.4-r6)
shipped from `f66fac21343605baae1f955b13e6f5382ba057cf` with 18 assets
while v2.51.3 was stable. [Integrity](https://github.com/PavelLizunov/VPNRouter/actions/runs/47944701541),
APT, Pages and 28 Windows visual checks passed. The [production ARM64 APK](https://github.com/PavelLizunov/VPNRouter/actions/runs/47942588140)
passed signature and version code checks (`205100406`). The native ARM64
upgrade test was deferred for r6.

WINBRAT completed 0 of 2 cycles. After UI Automation invoked Connect,
287 observations showed no core process or active TUN. Traffic probes
were never reached. The original app and profile were restored and the VM
stopped. The cause remains unknown. This run did not verify the stale TUN
field case in #765.

The [subsequent release receipt](phase-stable-2.52.0-2026-12-09.md)
records two successful cold cycles each on v2.52.0-r4 and v2.52.0.
The r6 result applies only to that older candidate. The current release
summary remains unchanged.

# Desktop and Omarchy release documentation

- Branch `dsh/docs-2541-r4-omarchy` from `4c13c8b9ece2d499392056b107fbed594c40dbde`.
- Risk is low. Revert this documentation commit to restore the previous guidance.

## Why

Users need to know which download includes the desktop speed improvements
and whether an Omarchy plugin update changes the installed system service.

## What

Refresh both README entry points, the installation and feature guides and
the release and platform summary. Keep stable downloads as the default.
Exclude software, package changes, installations and release operations.

## How

Compare published releases with their tags and the Arch build. Check the
plugin bundle against its own release. Verify installed versions separately
without changing a running session or recording personal data in the repository.
Check links, download names and the scoped diff before PR checks.

## Verification

1. Build - N/A for Markdown only.
2. Tests - PASS for release metadata, file names and 15 local links and anchors.
3. Documentation - PASS for both README links and guide commands.
4. Review - PASS for independent workflow analysis, cross-checked with both release feeds.
5. UI - N/A for unchanged software and no release.
6. Characterization - N/A for unchanged code.

## Outcome

The README files and guides now distinguish desktop downloads from the
Omarchy panel and its system service. The platform summary records stable
and preview releases separately. GitHub listed nine downloads and matching
checksum files for v2.54.1-r4. The Arch build from the same revision passed.
The v2.53.0-r3 plugin bundle references an earlier Headless package.
The two read-only version checks returned separate plugin and package versions.
No software was installed. PR checks track the submitted revision.

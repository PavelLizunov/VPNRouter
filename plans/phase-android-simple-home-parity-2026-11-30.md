# Phase - Android Simple Home parity

- Branch: t3/android-simple-home-parity
- Base: PR #762 at `0eaae163701b05d74fe5e6bc4aba5a815a85f6b6`
- Reference: Windows Simple Home at v2.51.3-r1, `448ffcc3`
- Risk: medium. Home and Advanced share persisted server and routing state.
- Rollback: revert this branch's UI and test commits while retaining #762.

## Why

Android Simple Home in the accepted baseline hides the selected server and groups routing and Android startup settings behind a generic disclosure. The owner wants the same visible controls and order as Windows Home, including the eligible Assistant.

## What and how

| Windows Simple Home | Android behavior |
| --- | --- |
| Brand, VPN status, quick add, menu | Keep Android's working equivalents. Keep Android-specific tools in their existing Advanced and system surfaces. Zapret and TG desktop chips are platform-specific. |
| Connection hero and primary connect/disconnect | Keep the existing Android lifecycle, state ring and status feedback. Tighten portrait spacing and keep the CTA independent of disclosures. |
| First-run link field, source icon, subscription count and current server | Keep link and QR onboarding when there is no saved source. Identify the effective source and selection when configured. |
| Show servers | Expand the categorized picker across enabled subscriptions, as on Windows. Reuse #762 grouping and Android selection and persistence. Keep manual and custom source management reachable. |
| Routing, Apps/All help and Configure apps | Show the Android per-app policy inline and open the existing application picker. Preserve include/exclude and engine application semantics. |
| Eligible Assistant above Autostart | Use the shared eligible-subscription rule. Supply Settings and Diagnostics in a dismissible bottom sheet. Keep routing changes local and confirm them before saving. The shared online assistant can propose navigation after the user approves the request disclosure. Android diagnostics use the existing local report, log viewer and export flow. |
| Autostart, Videos and Advanced | Open the Android reliability settings, shared video destinations and existing Advanced shell in that order. |
| Conditional warnings, active source, rollback and repair | Keep Android's live health, error and update paths. Windows drivers, desktop repair and desktop rollback are platform-specific. |

Use themed semantic resources and a bounded scrolling sheet. Preserve the system Back path, Android safe areas, VPN permission, and all existing QR and selected-source APIs.

## Verification

1. Build. Pending GitHub-hosted Release ARM64 build at the PR head.
2. Tests. Pending focused Home and subscription regressions and repository CI.
3. Docs. Record outcome and defect disposition in this plan and the ledger.
4. Review. Lead owns the separate correctness, privacy and UI review.
5. UI. Lead verifies the exact APK against private synthetic references on Android. Exercise eligible and ineligible sources, switching groups and selecting a server across restart, Apps/All and persisted rules, Assistant confirmation and dismissal, Autostart, Videos, Advanced, empty and QR onboarding, and connection transitions. Include portrait dark/light and increased font size.
6. Characterization. No mechanical split. Verify #762 Advanced navigation and protocol groups at the stacked head.

## Outcome

- The documentation-only baseline at `96822500` passed the hosted dotnet and fingerprint workflows. The stacked base filters automatic runs to main, so the same hosted workflows also need explicit dispatch for the implementation head.
- Home has a fixed hero and connection action, an inline source and categorized picker, a per-app routing segment, the eligible Assistant, and the Autostart, Videos and Advanced rows. The Autostart row opens Android's reliability subsection. The video route uses the same locale-aware destination as desktop.
- Closing Advanced and reloading an import now read the Android per-app preference without writing it from the independent network routing mode. Source regression tests cover persistent duplicate-name selection, disabled and empty feeds, manual/custom distinction, and Assistant selection.
- Static XML validation and `git diff --check` passed. The exact-head ARM64 build and test workflows are pending. Independent review and device flows are assigned to the lead. The first ARM64 CI run stopped at the old Home summary assertion in the Java characterization. The updated check follows the new routing card and keeps the active/saved summary, wrapping, and read-only refresh contract.

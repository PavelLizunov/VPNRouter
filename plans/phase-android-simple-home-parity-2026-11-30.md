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
- Closing Advanced and reloading an import now refresh without programmatically invoking a setter. The existing network routing getter was already a projection of the per-app preference. Source regression tests cover persistent duplicate-name selection, disabled and empty feeds, manual/custom distinction, and Assistant selection.
- Static XML validation and `git diff --check` passed. The exact-head ARM64 build and test workflows are pending. Independent review and device flows are assigned to the lead. The first ARM64 CI run stopped at the old Home summary assertion in the Java characterization. The updated check follows the new routing card and keeps the active/saved summary, wrapping, and read-only refresh contract.


## Review follow-up

- The Windows Autostart getter reports on when the service is both installed and running. On Android use the actual Always-on VPN configuration when observable, with explicit unknown and unsupported states. Refresh after returning from system settings.
- Converge Home hero copy for lifecycle, source updates, language changes and error expiry. Keep the pending CTA unavailable and preserve command ownership, genuine failure detail, and Android's reconnect during retirement.
- Favor recognized local Assistant commands, confirm any local VPN or routing change, and advertise only actions the Android gateway can propose. Derive connection data from the resolved, owned tunnel, including stopping and preparation states.
- Route both Home and Advanced writes through the existing per-app mode mapping, verify readback, and preserve the package list and remembered include/exclude mode.
- At 3aea1974 the matched synthetic capture verified row order and exposed the inverted art and squared segments. The next device pass rechecks the light-ground hero art, header, rounded segments, and disabled chrome with the Assistant open in both themes.
- Prior head 3aea1974 passed the hosted Android ARM64, .NET and fingerprint workflows. Repeat the exact-head workflows for the grouped follow-up. Device acceptance of the revised APK remains pending.
- Source dimensions are in logical pixels. Windows uses a 400-wide Home column, 96-diameter hero ring, 40-square logo and 44-high CTA. Android now caps Home content at 400 dp with 16 dp side insets, a 96 dp hero, a 40 dp shared logo tile, and 48 dp primary/header action targets. Home and the app bar use distinct semantic surfaces with safe-area padding.
- The Windows header gates Zapret and TG on Windows support. Android shows VPN status and keeps Android DPI and Telegram controls in their existing surfaces. The Windows-specific status chips are omitted.
- The Assistant still disables Home while open. The backdrop style restores disabled presenter colors from their semantic roles so the modal scrim dims the app without drawing filled gray boxes behind the header icons or source row.

## Final visual corrections

- Exact head ffe2aa14 passed the hosted Android ARM64, .NET and fingerprint workflows. Its matched Pixel captures in both themes verified the header, hero artwork, Home proportions and inert backdrop.
- Match the Windows Settings sheet at first open: one outlined composer with embedded Send, a notice only after relevant text, and no duplicated Home routing shortcuts. Keep local app routing through recognized requests, consent before changes or remote sharing, and dismissal and keyboard navigation. Give consent its own sheet content, restore its top after IME dismissal, and preserve the draft on Cancel or Back.
- Match remaining desktop Home roles at equal logical content width: round selected protocol disc, app rules ghost link, muted routing hint, 14 dp cards, inset quiet-row separator and 28 dp power badge with a 13 dp Lucide glyph. Use shared routing copy for a populated include list and retain explicit Android empty, exclude and all-traffic semantics.
- The visual follow-up at c239bf76 passed [Release ARM64 and Java checks](https://github.com/PavelLizunov/VPNRouter/actions/runs/46321566713), [.NET CI](https://github.com/PavelLizunov/VPNRouter/actions/runs/46321579200) and [fingerprint checks](https://github.com/PavelLizunov/VPNRouter/actions/runs/46321579215). The Autostart follow-up below supersedes that APK for final device acceptance.
- Verify the new Release ARM64 APK against the ffe2aa14 before captures in both themes on the same synthetic profile. Repeat the focused routing, compose, confirmation, dismissal and keyboard scenarios on the device. Keep capture artifacts private.

## Autostart ownership follow-up

- At c239bf76, an attached service returned a definitive negative whenever Android's native Always-on query returned false. Android can return false when VPNRouter no longer owns the VPN. Require the same live tunnel across a native negative read. Retain the affirmative native result and resolve ambiguity through the readable API 24–30 setting or the API 31+ unknown state.
- At afd607c4, all 13 Autostart cases passed in the [hosted .NET run](https://github.com/PavelLizunov/VPNRouter/actions/runs/46322409994). The Java characterization and [Release ARM64 build](https://github.com/PavelLizunov/VPNRouter/actions/runs/46322397235) passed. Pixel 6 on API 34 confirmed the neutral state after resume while idle, the live off and on states after changing Android settings, and a return to neutral after losing the VPN. API 29–30 fallback has hosted regression coverage.
- The same APK passed the private light and dark Home and Assistant comparison at native Pixel 6 and 360 x 640 dp. The narrow consent step remained readable after keyboard dismissal and retained the draft after Cancel or Back.

## Assistant draft and contrast follow-up

- Keep an idle draft in the existing composer for the same resolved eligible subscription. Scope it to registration ID and URL, revalidate on open and submit, and clear text and undo history on context loss. Clear prior transient status whenever a new confirmation opens.
- Use the shared secondary text brush at full opacity for the Assistant placeholder. The expected contrast on the backgrounds sampled at afd607c4 is 8.04:1 in light and 8.47:1 in dark. Confirm the rendered result on the next exact APK.
- Verify same-subscription close/reopen through X, Android Back and Escape, context changes, cancel and retry, and placeholder contrast in the private device scenario. No release or publication is in scope.

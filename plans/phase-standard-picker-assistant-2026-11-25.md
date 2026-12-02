# Desktop server categories and Assistant follow-up

PR #733 addressed missing server category headings and a crowded inline
Assistant on Standard v2.51.1-r1. The current picker already groups selectable
rows by protocol and preserves feed and row identities. PR #761 replaced the
inline Assistant with a bottom sheet with Settings and Diagnostics tabs.

Carry forward explicit consent before sending classified crash codes to the
model provider. Use the existing Diagnostics confirmation and keep all
settings and connection state unchanged when consent is declined. Recheck
the selected subscription before transmission and again before showing the
response. Keep Undo's routing comparison aligned with the normalized editor
state so disabling the last eligible feed does not prevent Undo.

1. Build the Release solution in hosted CI.
2. Test the diagnostic confirmation, declined requests, changed subscriptions
   and restoration of saved routing after disabling the feed.
3. Check RU and EN labels and record exact-head results here.
4. Review the provider boundary, cancellation, and saved routing comparison.
5. Exercise the Diagnostics tab and consent through the existing headless UI.
6. Preserve the current picker, Assistant sheet and public ViewModel surface.

Revert the integration commit to roll back. The change needs no data migration.

## Review follow-up

Crash consent rechecks the selected feed in memory and on disk before provider
dispatch and again before showing the response. The panel distinguishes an
approved prompt from invocation of the provider. Undo recognizes the profile
order actually written by the editor and still preserves later routing edits.
Headless cases cover consent, decline, immediate cancellation, saved feed
changes, and restored routing with the macOS profile order simulated on any
host. Hosted checks on the integration revision are pending.

The saved-feed check also accepts a legacy `subscription_url` and a modern
entry without an `id`. It compares the saved URL and representation across
reads and still rejects a replacement or removal during confirmation.

# Android subscription loss on reopening the app

- Branch `dsh/android-preserve-subscriptions-20261215`
- Base `48a664fbc5cb3ad4d62e657309045dab4ce4f3e5`
- Reported version `v2.51.3` (`5ebc42e7`), Standard Android
- Risk is high for saved profiles and per-app routing. The change is local to Android startup.
- Revert the implementation commit to roll back. Reverting cannot restore data already removed.

## Why

After a stalled connection and attempts to reconnect, two saved subscriptions
disappeared together twice. The user saw the empty subscription tab and an
apparent settings reset. The diagnostic archive contains an engine restart
and no contemporary managed crash report. Its server count covers standalone
rows only. It cannot establish which path ran on the phone.

Both the released code and the base count every MainActivity creation but
mark a launch stable from a one-shot Avalonia view attachment. Recreating
the activity in a surviving process can accumulate false strikes. At five
unacknowledged launches, the next startup can delete all feeds, the legacy
URL and app routing preferences via ResetUserSettings without a backup.

## Scope and approach

Pair launch accounting with the Android lifecycle. Make automatic recovery
non-destructive at every threshold, including counters left by older builds.
Keep intentional user actions and desktop recovery separate. Verify the
Android activity, app initialization, storage reset boundaries and the
subscription connection path. Check whether the existing diagnostic summary
can distinguish saved feeds from standalone servers without disclosing data.

## Scenarios and gates

1. Build the Release solution and Android APK at the exact implementation revision.
2. Run focused regressions and the applicable full suite. Exercise repeated
   successful returns, interrupted launches at and beyond the reset threshold,
   two subscriptions, legacy data, per-app selection and deliberate edits.
3. Record the confirmed cause, limits of the device evidence and verification here.
4. Review the diff for lifecycle races, lost settings, secret handling and test
   coverage. The owner's Astra policy requires self-review only.
5. Exercise the Android scenario with synthetic data where available. No release
   or Windows UI change is planned.
6. Check all launch and reset callers and preserve existing desktop behavior.
   Mechanical split characterization is inapplicable.

## Outcome

Investigation in progress. The automatic deletion path is confirmed in source.
The exact sequence on the reporting device remains unverified.

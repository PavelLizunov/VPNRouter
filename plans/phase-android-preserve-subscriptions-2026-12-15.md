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
5. Exercise the Android scenario with synthetic data, including an in-place
   upgrade from the affected version. Keep the Windows UI unchanged.
6. Check all launch and reset callers and preserve existing desktop behavior.
   Mechanical split characterization is inapplicable.

## Target and field evidence

The owner subsequently requested 2.53.0. Include the manual update check,
repeated Connect, confirmation of saved app choices and an upgrade retaining
data. Check the signing, Play Protect and stable release gates separately.
Do not present an emulator-only build as an installable production update.

On an isolated Android 16 x86_64 AVD with the 2.51.4-r4 lab build
(`57d6cd36`), two synthetic feeds and the selected second server were
visible. Back finished the Activity while the process survived. After three
unacknowledged reopens the next open cleared caches. After five the next
open ran the settings reset. Home still showed two servers. Connect failed
twice with the profile and app-selection error. A cold restart showed the
empty Home and "No subscriptions yet" in Subscribe. This reproduces the
reported symptoms without tapping Connect until after the data loss.
The local UI host had 32 CPUs, load 2.36/2.66/2.53, 40490 MiB available,
3227 MiB swap used, 125 GiB free, no competing job and adb 37.0.3.

WINBRAT preflight had 8 CPUs at 2%, 2829 MiB available, 637 MiB pagefile
used, 137.91 GiB free and no conflicting job. Its private Android workload
is on SDK 10.0.301. The separate 10.0.404 installation lacks Android packs.
Use hosted CI with the pinned SDK and exact source SHA for build/test,
including a separate, short-lived x86_64 upgrade pair signed only for QA.

## Outcome

The first UI startup per process is paired with the first successful resume.
Warm activity recreation no longer changes the counter. The Android mapping
can clear named caches or suggest local diagnostics. The automatic preference
wipe and the generic registration deletion in the selection reset are gone.
Diagnostics read profile counts without quarantine writes and distinguish
unreadable data. The desktop launch policy is unchanged.

Self-review checked callback order, stale command invalidation, legacy
registration preservation and diagnostic privacy. Added lifecycle wiring
checks, counter and profile summary tests and strengthened the explicit
selection reset test. Static checks passed. Hosted and upgraded-device
verification are pending. The exact sequence on the reporting phone cannot
be determined from a post-recovery archive.

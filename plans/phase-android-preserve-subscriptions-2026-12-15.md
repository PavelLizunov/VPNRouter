# Android subscription loss on reopening the app

- Branch `dsh/android-preserve-subscriptions-20261215`
- Base `48a664fbc5cb3ad4d62e657309045dab4ce4f3e5`
- Reported version `v2.51.3` (`5ebc42e7`), Standard Android
- Risk is high for saved profiles and per-app routing. Scope is Android and the Android installation notes.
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

## Subscription and retry checks

Exercise Add, refresh one and all, a slow first connection, repeated taps,
cancel and retry, cold restart, unavailable source and partial failure. Use
the existing command and cache validity checks. An explicit removal, import
or rejected transport must still supersede older work. Only clear a new
entry field after persistence succeeds. Preserve selections and previously
usable rows on a network failure. Count the built-in manual list separately.
Check the existing recovery options before giving backup advice. Document
the one-time manual update for the old client without changing asset names.

## Distribution evidence

The 2.51.3 UI reported latest despite 2.52.0 being stable. Compare its
APK predicate with #764. Its old predicate cannot be changed remotely.

Verified released ARM64 artifacts against both the release digest and the
published checksum file. The four packages use the same package name, signer
and permissions. Signature certificate SHA-256 is
`6e50af0f51ff021db30883eca9fd5d4e66c18d7d64fab3b1b346942bf045a221`.

| Version | APK SHA-256 | Code | libbox SHA-256 prefix |
|---|---|---:|---|
| 2.51.3-r2 | `e4c0ce69443719de168f95cc532b1ac919dcaa5b22af63182a4623359533cc6b` | 2051003 | c1a656c4 |
| 2.51.3 | `9e646d8b03e8921074edd7a225c638bc014d0d3fa12f5ab35c6634b88d1a81ea` | 2051003 | c1a656c4 |
| 2.52.0 | `da85c879a4db9cd485cf8552044059c5db19660ad54036ba415722eac6e12526` | 205200099 | 2a3adae9 |
| 2.52.1-r2 | `f35d4fbf458e03f97e65f56831b9169ec32fa1c90cd980a3858a0858006bb35c` | 205200102 | 2a3adae9 |

The first pair shares source and DEX. Android 16 Google APIs accepted
2.51.3-r2 to 2.51.3 and, in a separate install, 2.51.3 to 2.52.0 to
2.52.1-r2, retaining first-install time. The host had 32 CPUs, load
1.78/1.97/2.19, 35476 MiB available, 3274 MiB swap used, 124 GiB free,
no conflicting job and adb 37.0.3. This installation check used the
official packages. It does not exercise the ARM runtime or Play Protect.
The image has the license checker only. The Android 16 Play Protect
finding stays open. A connected Android 17 ARM64 Pixel was unavailable.

## Outcome

The isolated [first unfiltered run](https://github.com/PavelLizunov/VPNRouter/actions/runs/49428223151)
on Windows had 401/401 targeted checks, then 6130 passed, 51 skipped and
two failed visual comparisons for Tools and DPI bypass. All 118 page
captures, nine headless GUI tests and 345 Android tests passed. The worker
had 4 CPUs at 2%, 13898220 KiB free RAM, 0 MiB pagefile usage, 225088 MiB
free disk, no other build and SDK 10.0.405. Reproduce the visual differences
on the unmodified base and compare the isolated renders before deciding
whether an intentional layout change needs its reference image updated.
Desktop behavior and the 2% threshold remain unchanged.

Isolated comparisons on [main](https://github.com/PavelLizunov/VPNRouter/actions/runs/49430773381)
and [the Android fix](https://github.com/PavelLizunov/VPNRouter/actions/runs/49430778491)
produced byte-identical PNGs on all three screens, including the two
failures. Both runners had 4 CPUs, no competing jobs, no pagefile usage
and SDK 10.0.405. The first had 7% CPU, 14052868 KiB RAM and 150480 MiB
disk free. The second had 5% CPU, 13985552 KiB RAM and 150481 MiB disk
free. Inspected both comparisons. The reference images predate the new
Zapret 2 tab, the Classic label and revised buttons introduced by
`0c72a31a` and [`bcf6dace`](phase-windows-zapret2-ux-2026-12-09.md).
Take only the two changed references from main's isolated run.

The first UI startup per process is paired with the first successful resume.
Warm activity recreation no longer changes the counter. The Android mapping
can clear named caches or suggest local diagnostics. The automatic preference
wipe and the generic registration deletion in the selection reset are gone.
Diagnostics read profile counts without quarantine writes and distinguish
unreadable data. The desktop launch policy is unchanged.

Self-review checked callback order, stale command invalidation, legacy
registration preservation and diagnostic privacy. Added lifecycle wiring
checks, counter and profile summary tests and strengthened the explicit
selection reset test. Static checks passed. The exact sequence on the
reporting phone cannot be determined from a post-recovery archive.

## Device pass on 7b28a66a

The x86_64 emulator pair came from the same isolated hosted run. Builds
used SDK 10.0.405, 4 CPUs, 14 GiB available RAM and zero swap usage with
no other build process. The older checkout had load 0.93/0.36/0.16 and
87616 MiB free disk. The newer checkout had 3.96/1.98/0.79 and 85879 MiB
free disk. Verified exact source SHAs, SHA-256 hashes, v2/v3 signatures and
the common disposable signer. The UI host had 32 CPUs, load 1.26/1.26/1.64,
36146 MiB available, 3272 MiB swap in use, 123 GiB free and adb 37.0.3.
No competing builds. No test receiver or production key.

- Also reproduced the reset on 2.51.3 itself. Six warm reopens cleared
  app routing. Home retained the two-server label until Connect reported
  no server. A cold launch confirmed an empty subscription list.
- Repeated on a clean install with two distinct synthetic subscriptions,
  the second server selected and a single test application included.
  After five warm reopens, updated in place to the 2.53.0 test build.
  First-install time was unchanged. The exported summary showed five
  unfinished starts, ClearCaches, two subscriptions, two cached servers
  and zero standalone servers. No feed names or addresses in the summary.
- Ten more warm reopens, cold restart and inspecting both tabs retained
  both sources, the second server and the single selected app. Denied
  consent once. Cancelled a slow subscription check after granting consent.
  No late connection. Retried, observed the tunnel device, include mode,
  two outbound web probes on the selected relay, three warm reopens while
  connected, Stop and reconnect. With HTTP 503 on the selected subscription
  at cold start, Connect used the cache and the tunnel came up.
- Also reproduced misleading refresh results with one and two failing
  sources. An unavailable first source was reported as empty. After
  restart it hid the input and offered to connect without an endpoint.
  Three taps while fetching a new source made three serial requests.

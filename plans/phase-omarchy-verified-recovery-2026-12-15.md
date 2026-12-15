# Omarchy connection status and verified connect

Branch `dsh/omarchy-verified-recovery-20261215` starts at
`be188f7693d48d7ac3e15c700ef4fd8cc123f5f3`. This is an owner-reported
Linux session defect. No mobile release or Windows UI change is in scope.

## Why

In the installed Headless variant, three consecutive snapshots reported
`connection_lost` after the engine child changed. The service still owned a
live tunnel with bidirectional traffic. The saved subscription row subsequently
differed from the runtime endpoint. Home offered Connect and no way to stop
the running tunnel. The exact trigger of the earlier replacement is unknown.

## What and how

Follow Core's health-driven restarts through the Headless session guard.
Preserve ownership and reject stale or unconfirmed replacements, including
after cancellation or disconnect. Reuse the verified subscription picker
from 1f8a59fb on the current branch. Provide one cancellable Home operation
that checks the exact subscription row, starts or applies it and reports the
verified session. Keep explicit manual selection and older clients working.
Protect revocation, application routing, strict modes and configuration edits.
Exercise no candidates, failed probes, a failed apply, a busy session, process
replacement and an unchanged winner. Verify the installed Arch contract.

Risk is high for false connection status or loss of the current route.
Roll back the coordinated plugin and backend together with the daemon stopped.
Keep the original settings and restore the working selection on failed
deployment. Never infer connected from a process or interface alone.

## Verification

1. Build the Release solution and Arch package in hosted CI.
2. Run Headless lifecycle, protocol, service, Core and package regressions.
3. Update the Headless contract and record measured outcomes here.
4. Review lifecycle, cancellation, test coverage and privacy locally. Independent
   agent review is unavailable under the owner's model policy.
5. Verify the Omarchy client separately with an inert QML backend and then
   check the owner's actual connection, selection, traffic and panel status.
6. Characterization of a mechanical split is not applicable.

## Outcome

Initial reproduction confirmed. No live tunnel restart during diagnostics.

Additional scenario found during installed runtime verification. With a
three-second health interval and a five-second first retry, periodic checks
cancelled the pending retry twice and spent three attempts on one crash.
Keep a scheduled restart until it is consumed or explicitly cancelled.
Verify repeat checks, failure, stop and a later fresh session in Core and
repeat the same isolated crash on the Arch package. Do not relax rule-set
checks, ownership, controller or firewall guards to make a fixture pass.

The same replacement remained in error when only the trace host failed,
although its proxy served the HTTPS no-content endpoint. Reuse that second
HTTPS target only for rechecking a previously accepted session. Keep the
stronger dual-probe admission policy for new subscription candidates.

## Results for the first installed build

- Headless and Core at 743320b3 passed all ten checks in PR #819. Linux
  discovered 5,888 tests, passed 5,769 and skipped 119. The Headless contract,
  Arch package (run 49574393287), Windows and macOS checks passed.
- Plugin eec67254 passed its CI run 49578978891. Eighteen regular and six
  narrow offscreen checks passed in English and Russian. A test reproduces
  a click lost between the disconnect event and the reply. The panel now
  keeps both actions disabled until it can accept the next request.
- On Omarchy the first available Home auto-select click connected in 9.17 s.
  The selected row matched the running endpoint. One controller, one child,
  bidirectional TUN traffic, no interface errors and working HTTPS requests
  via the proxy to Google, Telegram and GitHub were confirmed. The feed,
  all 18 rows, eight app selections, ten custom rules and shell settings
  survived the update. Transient deployment interruptions were recovered.
- An offline namespace with an isolated PID tree, a real TUN, a local TLS
  fixture and the packaged engine reproduced loss and recovery in 5.4 s.
  A running child without proxy HTTPS remained in error, with no telemetry,
  Disconnect available and Connect blocked. Later success restored readiness
  on the same child. Manual disconnect during recovery prevented revival.
  The synthetic network had no rule downloads. Explicitly turning off unused
  geographic rules in its test data enabled regeneration. Real settings and
  rule validation were untouched.
- The dedicated Omarchy VM lacked available pool memory. No Windows UI,
  Android release or mechanical split is involved. Local review covered
  retry lifetime, stale events, selection identity, rollback, data privacy
  and loss of the control channel. No independent agent review was performed
  under the owner's model policy. Hosted CI supplies the build toolchains.

## Follow-up verification

Keep one pending timer until consumed or stopped. A later real failure can
schedule another attempt. Test duplicate crash notifications, repeated
health ticks, the retry limit and a stale callback after restart. Recheck
both HTTPS destinations under one seven-second deadline on the same
accepted child. Repeat the isolated scenarios with the new package.

## Final outcome

All ten PR checks passed at d0d88699. Linux passed 5,769 of 5,888 tests
with 119 skipped. Windows passed 6,042 of 6,093 tests with 51 skipped.
Headless reported 42 passed and zero failed. The macOS system contract
and the Arch package and install checks passed. PowerShell was unavailable
on the control machine. GitHub checks were verified against the exact head.

Arch run 49583023018 produced 0.1.0.r175.gd0d8869-1. The plugin at
6a5d21d3 passed CI run 49585554591 and bundles that package. The last
plugin change only updates the package, its metadata and the outcome.
The following checks used its real executables inside private network,
PID and mount namespaces with synthetic data and local TLS fixtures.

- Repeated three-second health checks now allowed recovery in 5.4 s,
  down from 25.3 s in the same fixture. A failed first HTTPS destination
  succeeded through the second. When both failed, no connected state or
  traffic telemetry appeared until the proxy worked. Disconnect during
  recovery prevented a subsequent restart.
- A generated subscription with split routing and strict DNS recovered
  through both actual child changes, during failover and rearming. The
  active row and the strict DNS preference remained intact.
- Auto-connect skipped an unavailable row and used a second verified
  candidate when the first failed at live startup. All probes failing
  preserved the settings bytes. A repeated request was busy and cancelling
  the first request preserved the previous state both online and offline.
- Reselecting the current working row retained its process. A successful
  live change used the chosen endpoint. A failed live probe restored the
  running route and persisted selection after an actual rollback.

The final service upgrade returned to the same selected endpoint and
verified its proxy within 10.2 s of stopping. The VPN configuration and
shell layout matched the immediate pre-upgrade files byte for byte. The
installed plugin matched its Git tree. All 20 runtime payload hashes and
permissions matched. The only pacman check warning was the pre-existing
stricter mode on the shared sudoers directory. Its permissions were
preserved and the installed helper policy passed visudo. Super-strict
mode was left off.

The visible Omarchy indicator read connected, and Disconnect and Auto-select
were both enabled. Plain Qt Quick text was absent from the native accessibility
tree, so the separate Home title assertion used the QML consumer. The live
check observed one controller, one child, no TUN errors and successful
requests through that proxy to Google, Telegram and GitHub. The connection
was left running. Retain private rollback copies separately from the repo.
No new release or main-branch merge is part of this fix.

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

# Windows one-click automatic VPN

Branch dsh/windows-one-click-auto-20261216 starts at d000e9b278f3c6e66a86477104d3ff308c9b9567.
The owner reported the problem on 2.52.0 and requested Android-style automatic connection on desktop.

## Why

A user who taps Auto needs a verified connection, including on the second attempt. A server that worked earlier can stop carrying data during the day. A cached selection or a listening port cannot establish that traffic still works.

## What

Trace SubscriptionServerPicker, MainWindowViewModel connection and subscription preference, startup verification, HealthMonitor and AutoFailoverEngine. Compare Android behavior. Preserve deliberate manual pins, scoped categories, split routing, existing VPN protection and original paired routes. Keep service and cancellation boundaries. No changes to provider infrastructure or release channels.

High risk of racing disconnect, losing a pin, or claiming a dead tunnel is connected. Revert the task changes together to restore the previous flow. Do not change the persisted settings schema unnecessarily.

## How

Trace all Auto entry points. Separate user intent from the previously selected server. Reuse protected HTTPS verification, bounded candidate search and existing restart machinery. Check repeated presses, no candidates, failed startup and loss of a live route. Record actual causes in the defect ledger before fixes.

## Verification

1. Release solution on an authorized worker or CI, pending.
2. Dispatcher interaction, subscription, recovery and full regression suites, pending.
3. Update outcome and any changed user guidance, pending.
4. Review correctness, cancellation, fail-closed behavior and tests. Self-review only per owner policy.
5. Exercise isolated UI interaction and screenshot tests. Live WINBRAT verification follows an authorized release only.
6. Mechanical characterization is not applicable to this behavior change. Preserve existing binding checks.

## Outcome

The owner requested integration and a test release for all platforms. Keep stable unchanged. Neon identified selection without connection, split-mode warmup outside the VPN and missing checks after a silent outage. Confirmed each in source. The affected second PC has not been observed directly.


## Implementation and review

Home Auto saves an explicit mode and submits the stored subscription once. Closing the server list leaves the connection under the main Cancel action. Advanced settings retain their selection preview. A failed candidate does not cancel its peers. Disconnect retires the displayed measurement. Automatic startup and replacement require HTTPS through the accepted proxy. Super-strict startup tries distinct rows inside its guard.

The engine schedules at most one automatic check per health policy. Two failed rounds across both HTTPS targets can start a search. Paired exits first wait for the path monitor. A search excludes disabled feeds and the failed outbound, checks alternatives with bounded concurrency and rechecks the original route. A successful replacement requires the exact registration and row, a live session and a proxy response. Stop, Apply and manual changes invalidate work. Disconnected networks retain the current tunnel and back off. The service uses its accepted session, and only the desktop editor updates the saved hint after a successful automatic switch.

Static review completed against the current source. Checked the guard lifetime across PauseForApply, rollback and stale UI callbacks. git diff --check passed. Build, live traffic and UI validation pending on CI and WINBRAT. Stable is outside this task.

## Follow-up

Linux CI on 5157cb10 passed 5787 cases and failed two cases of the old
measurement reuse expectation. Keep fresh verification after disconnect.
Check both that the next launch uses the saved working row and that the
displayed latency comes from the new probe. See [the failed run](https://github.com/PavelLizunov/VPNRouter/actions/runs/49845200296/job/153589179446).

Reconciled the Android installation ledger against the published production
APK digest, Play Protect results and native ARM64 launch evidence for r2.
Keep the new signed APK's own checks independent. No waiver for r3.

[Full Windows run](https://github.com/PavelLizunov/VPNRouter/actions/runs/49845579657)
on 5157cb10 used a dedicated GitHub runner with four CPUs, 1 percent load,
13864180 KiB free RAM, 0 MiB pagefile use, 150480 MiB free disk and SDK
10.0.405. The Release build and 439 Android regression tests passed. The
full suite passed 6187, skipped 53 and failed three. Two failures match
Linux. The additional failure was a missing restart reservation immediately
after Stop and Start. A cancelled delay could enter the settings lock while
the new ProbeNow uses TryEnter. Schedule the continuation only on success
and retain the generation and token checks for already completed delays.

Require HTTPS on the common Auto apply path including guarded service
changes. Home can submit a verified choice to the running Windows service
using the existing receipt path when there are no other pending edits.
Keep other edits under explicit Apply. The WINBRAT route planner now
recognizes an exact pair of VPN members and still requires UDP attribution.
Both PowerShell scripts parsed, all 20 route fixtures passed and the open
P0/P1 check passed. Repeat the CI and full Windows suites on the new SHA.

## Windows recovery coverage

All nine PR checks passed on 41cc9575. The first macOS job received no
runner. The same commit passed on retry. Linux TRX showed 5789 passed and
119 skipped, including both reconnect cases. [Full Windows QA](https://github.com/PavelLizunov/VPNRouter/actions/runs/49849644212)
used four CPUs, 5 percent load, 14029032 KiB free RAM, 0 MiB pagefile use,
150481 MiB free disk, a dedicated runner and SDK 10.0.405. The solution built.
The targeted Android suite passed 439. The full suite passed 6190 and skipped
53, including 26 passing page screenshots and three passing visual comparisons.
All three previous failures passed. Inspected compact manual, checking,
exhausted pool and connected states.

Add an isolated Windows test from a guarded Auto apply through the actual
health callback and a second guarded replacement. Simulate only the physical
interface, selection probe, local proxy controller and processes. Check
confirmed replacement, rollback on a failed proxy and pinning during selection.
Avoid fault injection on provider servers or the WINBRAT network.

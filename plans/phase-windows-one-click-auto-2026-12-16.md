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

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

Investigation in progress. No release authorized for this change.

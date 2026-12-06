# Omarchy subscription server auto-select

- Branch: `dsh/omarchy-autopick-20261206`
- Base: `efda983f38ca7e59c37f884980b8d61deeb8402b`
- Risk: medium. A verified choice can reapply an active tunnel.
- Rollback: revert the additive Headless endpoint and its Omarchy consumer.

## Why

The Omarchy panel lists subscription servers and verifies one server at a time.
Users need a single action that checks and selects a working server.

## Scope and behavior

Add `servers.autoSelect` to the existing protocol version. Use the desktop
subscription eligibility rules and real HTTPS probes, limit probing to two
concurrent requests and a 20-second budget, and save the exact winning row.
Keep the previous selection on failure, cancellation or a stale configuration.
Use the same connected-tunnel apply and rollback path as manual selection.
Older backends do not advertise the optional capability. Omarchy exposes the
action in the server picker. Picking a server explicitly remains available.

## Verification

Run simulator-free tests for result ordering, failed probes, revision conflicts
and cancellation. Verify the named Headless job and full CI. Run the plugin's
isolated Node and applicable QML fixtures. Native acceptance belongs on
omarchy-test. No mechanical extraction or Windows UI change is in scope.

## Outcome

Pending implementation and checks.

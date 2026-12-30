# Time to the first usable connection

## Why and scope

Start from 8a903209 on the prepared local branch. The older vpnrouter-core
campaign measured URI batches, not time to the first routed response. Measure
the Linux Avalonia application, the actual bundled core and a controlled
endpoint. Keep startup and first action separate. No Android, updater rollout,
publication, production profiles or interaction with a user's active tunnel.
Preserve the existing storage, consent, routing and startup checks.

## How

Use the existing automation driver, launch a new process in a dedicated
network namespace, submit the first connection immediately, require an
independent response that cannot be delivered over the direct route. Capture
process-tree CPU, memory, idle cost and complete installed bytes. Run
counterbalanced pairs. Keep individual hypotheses, source patches, finished
pairs, failures and the reason for each decision in the campaign history.
Compare combinations against the single leader, then remove each part and
exercise previously unseen inputs. Recheck absence of a surviving service.

Risks include accepting stale status, measuring automation overhead and
overlapping changes to settings. Record the launch to first response and the
click to response separately. A missing or stale response invalidates the
sample. Roll back by reverting the relevant local change. No schema change
or installation on a user's system is planned.

## Gates and outcome

1. Build the desktop and the full Linux payload on the dedicated guest.
2. Check the affected behavior, lifecycle and older settings.
3. Record evidence and the repeat command.
4. Compare independent readiness criteria against failure experiments.
5. Use an isolated Linux display. No Windows publication or desktop session.
6. Rebuild the selected revision and compare end-to-end against the base.

## Evidence from the first series

The pilot stopped after a saved pair and one side of the following pair.
The combined pilot resumed without duplicating the saved pair and completed
both applications. The main series used 4f0c919d and ten distinct source
changes. Five combinations competed directly with the fastest single
change. Removing each part of the leading pair left the Linux composite
ReadyToRun image. An earlier status update did not independently improve
the first response enough to retain it.

On the isolated Linux desktop with 24 servers, six paired launches gave
median cold button times of 2025 and 1095 ms and first HTTP responses at
2678 and 1432 ms. Warm relaunches took 1487 and 514 ms to the button,
2011 and 782 ms to the response. Ten fresh pairs confirmed a 54.4%
reduction in normalized response time. Total installed bytes grew by
59,987,672 and median resident memory by about 7%. No result from Android,
Windows or a build-time benchmark contributes to these figures.

On the updated d0fc1c44 base, six fresh pairs with b8a2c704 gave cold
medians of 2055 and 1215 ms to the button and 2711 and 1502 ms to the
first response. The installed footprint grew by 60,082,400 bytes.
The application files are unchanged by the follow-up to the runner.
It preserves the original release if a required correction would
restore a rejected set. It also tries bounded speech preparation first
when the measured delay points to loading the model.

Use [the runner](../tools/performance-rounds/README.md) to repeat the
comparison. No guest image, local configuration or voice data is committed.

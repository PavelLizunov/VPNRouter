# Android priority fixes from the December audit

- Branch: dsh/android-ten-priority-fixes-20261229
- Base: 08a245657cd9c6564475451a48a88923cf51bf3c (main)
- Scope: ten high-impact Android findings from the [audit](audit-2026-12-26/README.md).
- Risk: high. A failed write, a stale selection or an extra command can affect the next connection.
- Rollback: revert this change. Keep existing preferences and migration keys. A revert cannot recover previously deleted rows.

## Why

Keep the last accepted selection when a write fails, preserve distinct routes and
avoid silently converting a manual list into a subscription. Keep subsequent UI
actions consistent with durable settings and the current connection request.

## What and how

1. AndroidStorage, AndroidSubscriptionRefresh, SubscribePage and ServerList:
   reject uncommitted profiles (A04-06), narrow legacy cleanup (A04-07), and
   protect manual rows on edit (A02-23). Check memory, disk, reopen, restart,
   unrelated writes, retries and revoked sources.
2. PerAppFilter, Permissions and related handlers: scope delete confirmation to
   the current view (A01-35) and reflect failed permission writes (A01-41).
3. ServerList, QuickAdd and the home input: retire pending custom JSON on clear
   (A02-31), handle cancellation in the probe queue (A02-09), and reject failed
   paired inputs without dispatch (A03-14).
4. MainActivity, VpnRouterService and settings: align verified-network events
   (A06-28) and apply changes to a running connection (A02-06). Do not resume
   after stop, launch when idle or resurrect a withdrawn source.
5. Add behavioral regressions. Use synthetic inputs only. No changes to host
   networking, deployment, release, or unrelated audit observations.

## Verification

1. Build: isolated Release handler harness compiled on mac-worker. The PR gates
   own the solution build, APK and AAB. Check the PR head for their final results.
2. Tests: the ten scenarios below and both stock Java tunnel test programs
   passed. The full xUnit suite, including the linked regression tests, runs on CI.
3. Docs: this outcome and the ten entries in OPEN-DEFECTS.
4. Review: three independent reviews covered lifecycle, user data and tests.
   See the follow-ups below.
5. UI: simulated events and controls only. Check headless CI separately. There
   is no release or post-ship installation in this task.
6. Characterization: N/A. This changes behavior and does not split a UI file.

## Outcome

The change covers 17 Android files and 7 test/project files (+651/-131).
The first three scenarios ran before work on the remaining seven. A synthetic
preferences file, simulated process restarts, stub controls, blocked probes and
service events exercised extracted production handlers and linked storage code.
No real VPN, external input, device installation or host network changes.

| ID | Action and result in the isolated checks |
| --- | --- |
| A04-06 | Reject B before or after memory changes. Reopen, next command, unrelated save and fresh process all chose A. Explicit retry chose B. Revoked rows and their recovery data stayed absent. |
| A04-07 | Run cleanup twice. The TLS name, transport and port variants survived. Rejected cleanup left a retry possible. |
| A02-23 | Opening URL edit and a stale direct edit both failed to convert Manual. Both rows survived restart. Changing a real URL discarded its previous cache. |
| A01-35 | Recreate the category label after a long press. A tap selected the category. Confirming the visible prompt in place deleted it. |
| A01-41 | Reject both toggle directions. The display and persisted choice agreed after a later write and reload. If the read also failed, the receiver denied access and the UI kept the last confirmed choice or an indeterminate first read. |
| A02-31 | Clear after JSON read or dispatch. Java rejected the obsolete start before claim and commit. An active session, unrelated request, inactive profile and failed clear did not cancel the current owner. |
| A02-09 | Cancel four running probes with and without a fifth waiter via both buttons and exit. No exception or stale total. Retry succeeded. Reloading the list cleared progress. |
| A03-14 | Reject a pair in Home and Quick Add. Both kept the draft, showed failure and sent no request. The next successful save persisted both rows. |
| A06-28 | Change the verified network. Error record and broadcast agreed on the absent session. Stale messages were ignored. A retained connection kept its session. A repeated error after recreation ended the retry. |
| A02-06 | Apply twice with a live tunnel. One replacement was requested. Rejection allowed retry. A confirmed new session completed it. Idle, write failure and a newer Stop sent nothing. |

The lifecycle review of 8de36451 identified a tile fallback reusing an error
command, a lost retry after activity replacement, a cancelled QR reservation
blocking Apply and a previous session hiding a failed replacement. These are
covered in the next snapshots. Storage review of 89f6aa50 added simultaneous
read/write failure and list replacement during cancellation. Both passed on
the final snapshot. Delivery review identified one more case on a4f513fd.
An unavailable first read must not turn into a displayed revocation on a
failed tap. The final run covered that path and reloading after recovery.
The review also checked the earlier audit corrections and order of work.

The rollback restores edited profile keys only. After a failed save the tile
may need to open the app until the next successful start recreates the recovery
cache. Never restore a withdrawn route to avoid that extra step. The migration
cannot recreate rows removed by earlier releases. Device-specific timing,
physical storage failure and real tunnel replacement remain unmeasured.

### Worker evidence

Each temporary Git snapshot was checked out by exact SHA after a fresh read-only
preflight. All runs used 10 CPUs, zero competing jobs, 1212/2048 MiB swap used,
macOS SDK 26.5, .NET 10.0.404 and Java 17.0.15. The final harness build had 49
warnings and zero errors. The offline SDK reported a workload verification
warning. No workload was installed. The last four runs also passed
AndroidTunnelCloseTest and AndroidTunnelLifecycleTest. Every run removed its
temporary directory and left tracked source unchanged.

| Snapshot | Load 1/5/15 min | Free RAM | Free disk MiB |
| --- | --- | --- | --- |
| 91e077f80b649ab67a4d34dc9f5b8deb94fcdfad | 1.29/1.69/1.96 | 66% | 14133 |
| 8de36451a560bed021f7b0289686b65daa396eab | 1.75/1.57/1.78 | 64% | 14130 |
| 44f5744008c45825e32aa65725764b0cd5580981 | 1.70/1.49/1.67 | 66% | 14122 |
| 89f6aa50a5306237c0925a8b430b8a64f36c20aa | 1.64/1.53/1.67 | 66% | 14120 |
| a4f513fd0de1453be6395f301d724b80c19739cc | 1.06/1.33/1.55 | 66% | 14116 |
| f0c96990896b121156d5115eca34120460dcdd6d | 1.16/1.29/1.50 | 66% | 14125 |

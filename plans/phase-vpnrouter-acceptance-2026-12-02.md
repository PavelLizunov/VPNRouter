# VPNRouter acceptance queue

## Scope and evidence

### Android update failure and ARM64 integrity

Base: tree `6dc83531ad668ce550d272779c6be06ee2b19962`. PR #764 recognizes
the canonical ARM64 APK, but the sideload check still conflates failed
metadata or a missing compatible asset with a confirmed current version.
The canonical APK can also proceed without a usable SHA-256 sidecar. Return
no update only after reading a usable catalog with no newer eligible
release. Report manual check failures using localized text, without raw
exception details. Require a valid checksum for canonical ARM64 and reject
unusable declared checksums; retain legacy APK compatibility when no sidecar
was declared. Leave stable/experimental ordering, Windows and Android's
system installer/signature authority unchanged.

Verify an up-to-date release, stable filtering, missing asset, failed or
malformed catalog, missing/unreadable/invalid canonical checksum, legacy
compatibility, and a wrong download digest using the focused contracts.
Run Release builds, including ARM64, and the full suite on an exact commit.
Native ARM64 must separately show the right status and install an authorized
signed post-fix APK with settings retained. No shipment, Slipstream or broad
updater redesign. Roll back by dropping this patch; combine independent
review with the next material acceptance checkpoint.

Outcome: the Android sideload source returns a no-update result only from a
usable catalog, refuses unusable checksums for canonical ARM64 before
download, and reports manual failures with the existing localized message.
The December 3, 2026 public catalog sample contained ten canonical ARM64
APKs with sidecars; all ten sidecar tokens matched the GitHub asset digest
fields. That comparison does not rehash the APKs or test this patch.
PR #764's successful checks apply only to its own head. The new fixture,
Release build, native UI, and signed in-place installation remain unverified.

### Shared config exact manual selection

Base: tree `67a0bd15f4d81a9fcabd4d0d86d7b4d9e93e5a21`. The desktop
test currently writes the exact row key itself and uses an in-memory desktop
store. It cannot establish that Headless selection and an ordinary desktop
save agree on the same YAML. Exercise actual Headless import, listing and
selection by ID, then change MTU in the desktop ViewModel and reopen the
file. Use same-name TCP rows with different synthetic hosts. Check the saved
MTU and exact row, the sole selected ID and the sole resolved outbound server.

Use a temporary data directory and restore process-wide settings after the
test. No production, network, Slipstream or release changes. The test-only
project reference adds Headless to the test build; its two copied profiles
have the same canonical source paths as the App's. Check output copying in
the exact-commit Release build. Run the focused and full suites and include
the result in the next combined review. No layout change or real device
traffic is claimed by the fixture. Roll back by dropping the scoped patch.

Outcome: replaced the simulated selection test with `SharedConfigSelectionTests`.
It checks the Headless result before desktop loads, then checks the actual
autosave and both readers after reopening. Static project checks confirmed the
reference is one-way, the duplicate profile inputs have identical source
paths, and the test name is included by the Linux CI filter. The fixture has
not run, and build/output copying remain unverified. The candidate is a tree,
not an exact commit. Device access is still disabled in this session; no
WINBRAT, native ARM64, traffic or signed-install gate changed status.

### Android Auto-pick cache generation

Base: tree `fad4820fc4f2bc998741a406203f6f066374e99a`. An Android
Auto-pick probe can start on one cache generation and publish after refresh
has replaced it with an identical row. The commit currently checks registration
ID, URL, enabled state and row identity, but not the refresh timestamp. The
latency badge also omits the timestamp from its source identity.

Check the probed generation under the existing preference transaction and bind
the badge to the verified generation. Leave explicit manual selection and VPN
config generation unchanged. Slipstream is outside this slice. Roll back by
dropping the scoped patch. Verify unchanged and replaced generations through
the preference file, then run the focused and full suites and Release build at
an exact commit. On native ARM64, verify refresh and network changes during
Auto-pick, then check the chosen outbound with real HTTPS and applicable UDP.
Bundle any independent review at the next substantial acceptance checkpoint.

Outcome: the Android preference path validates the timestamp against the
stored feed before committing a verified choice. The badge keeps the probed
timestamp and DPI mode rather than rereading them from a potentially newer
selection. The file-backed regression covers the unchanged generation, a
refresh with identical rows, and explicit manual selection after rejection.
Only source and patch checks were run here; keep the defect open pending the
focused test and native confirmation.

### Cache generation and helper dispatch follow-up

Base: tree `0ef2a4d6dc07630c118e596068d6be63be47bbdf`, rejected in Astra
review. Capture a matching legacy pool independently of a distinct dated
same-URL registration. Compare the scalar fields old editors actually copied
before inferring a mirror; do not discard a distinct manual profile, and keep
implicit TLS flag normalization. Emit the Slipstream self-exception only when
the emitted outbound uses the helper. Do not restore destination-only bypasses
or change helper arguments, public selection behavior, or live settings.

Verify journal capture and settings reload, actual Headless rejection/eviction,
and generated JSON for both helper and plain VLESS with residual DNS fields.
The build, focused/full tests, runtime schema/native check, independent review,
platform traffic and update gates remain separate. Roll back by dropping this
scoped patch; preserve the previous snapshot and working checkout.

Outcome: source changes and offline fixtures cover the same-URL dated and
unversioned markers independently, Headless eviction followed by reopening,
manual TLS/Flow/Reality distinctions, and ordinary VLESS with leftover DNS
fields. No fixture or native binary was run here. Keep the defect ledger
open pending independent review and an authorized exact-commit test run.

### DNS-tunnel route scope

Base: tree `369d74d15557e060b1a1dba171480bd76cb02a4f`. The generator adds a
destination-only direct rule for configured resolver and authoritative IPs,
even when Slipstream actually uses OS resolvers. Remove the destination-only
exception, retain the existing process-name exception before DNS interception,
and only emit it when the generated outbounds use Slipstream. Do not change
helper arguments, other DNS policy, or the user's split/full selection.

Use generated-config fixtures with literal and system resolver settings, an
authoritative address, and a normal VLESS control. On authorized Windows and
Linux hosts verify both helper DNS transport and actual application traffic to
the same public IP in full mode. Native config validation and live process
attribution are separate gates. Roll back by dropping this scoped patch, not
by rewriting a running instance's config.

Implementation removes resolver addresses from the route builder entirely;
the process-name exception is derived from the actual emitted outbounds.
The two resolver modes are covered by the generated-config theory. The native
config check and data-plane checks were not run on the workstation.

### Desktop and Headless choice round-trip

Base: tree `2ffcc213ae4b0b3820e47a5864c629237b1294ed`. Preserve an independent
legacy scalar during ordinary saves; match historical projections even when
the editor has normalized implicit TLS. Carry exact manual rows through
desktop saves and scalar-only selection through generated resolution. Capture
legacy cache generations and freeze a legacy subscription choice only when it
becomes unavailable. Cover these transitions across actual saves and reloads.

Keep the original snapshot and checkout intact. Roll back by discarding this
patch. DNS-tunnel self-exclusion policy is a separate finding: checking the
helper's arguments does not validate the generated route or live egress.
Exact-commit build, test, and platform gates remain open.

Implementation and offline fixtures cover implicit TLS with the flag unset
or normalized by an ordinary GUI save, a separate WS scalar behind a list
mirror, duplicate TCP names, old-field journal admission, an explicit scalar
selection with a populated feed, and an unrelated rejection between two
successful legacy detour rotations. The fixtures have not been executed.

### Exact selection and transport follow-up

Base: tree `98b1e0195a4ab199aa1c84070b5c2cf574bbe22a`. Retire a
legacy scalar mirror with its source in either mode without retiring a
separate route with the same credentials. Persist manual selection by row,
keep legacy detour rotation distinct from strict pinning, and check the whole
DNS tunnel pool against the resolver snapshot used at reuse or spawn.

Use reload-based fixtures and a synthetic resolver transition. Keep the
original candidate and the main checkout intact. Roll back by discarding
the scoped patch, not by changing runtime settings or journal records.
Release, focused/full tests, exact-commit CI and the platform gates below
remain separate from static patch validation.

### Mirror and exact-selection follow-up

Base for this pass: tree `3f791b8dc0a9efc0b87175f7e2518e4bbc500045`.
Use the same provenance test in launch admission and Headless eviction. Cover
the desktop scalar-to-list save and Headless rejection with a renamed mirror,
an independent route, and an unavailable exact selection. Only explicit
selection may replace that pin with a manual exit. Compare the DNS helper's
effective resolver arguments, not configured fallback addresses that were
never passed to the process. Preserve the separate macOS report below.

Rollback is discarding this scoped patch, not deleting journal entries or
changing users' settings. Use deterministic fixtures and isolated patch checks;
Release builds, focused/full tests, exact-commit CI, independent review, and
test-host acceptance are not replaced by those checks. No release or ranking
change is part of this pass.

Implementation evidence: the legacy mirror must match the actual scalar
projection and share its host, port, and credential with an evicted VLESS
row. A different manual transport with the same host and credential is not a
match merely because of those fields. The same rule handles the desktop's
scalar-to-list save without adding a settings field. Detached rows use route
identity rather than display names; an independently retained, unrevoked exact
route may keep its manual mirror. An unavailable scoped pin remains in effect
and is not displayed as a selected manual row. DNS fixtures exercise both
unused fallback changes and changes to the resolver addresses passed at spawn.
The actual uplink change, build, and test runs remain unverified.

### Revocation follow-up

Base for this pass: tree `9bc004641c7cbf106fa84c41bb132f071e3a6471`.
Preserve admission for an unrelated manual exit or enabled feed, but reject a
revoked fallback copy even if its registration is disabled. Headless must
record the exact generations of every cache removed from an expected YAML
revision before publishing eviction. Recheck admission at failover retirement,
retain protection on refused recovery, and reuse DNS helpers only when their
effective parameters match. Roll back by discarding this scoped patch; do not
delete rejection markers or alter saved settings as a rollback.

Add offline regression fixtures in Core and Headless. Build, focused/full
tests, exact-commit CI and live acceptance remain blocked in this checkout;
the documentation and independent review gates remain open. No release,
runtime migration, ranking change, or workstation build is part of this pass.

Outcome: added fixtures for list and scalar mirrors with a 503 neighbor, an
independent manual exit, dated same-URL Headless eviction, retirement with the
same live handle, a refused last-good restart, and reuse with a different inner
VLESS UUID. A fallback pool containing a matching revoked mirror is refused;
an unrelated manual pool or enabled neighbor remains eligible. Retirement
rechecks under the manager gate without holding the interprocess spawn lock
across shutdown. Verify the separate post-stop case with firewall rule counters
and traffic; a refused replacement does not prove firewall continuity.

### Acceptance baseline

Use upstream `main` at `7339b7c679f3593b401633d573437378fb488d38`, checked on
2026-12-02. Keep the media worktree untouched. This queues the implemented
or already merged fixes related to Home, Auto-select, connectivity, and
updates. The broader Hiddify comparison is an idea backlog, not a claim that
every idea was approved or implemented.

| Work | Source status | Acceptance still needed |
| --- | --- | --- |
| Home picker layout | Merged in #767; older ARM64 AVD capture of a manual choice, no VPN used | Matched new build, narrow Windows and native ARM64 Android, same fixture, states, and themes |
| Windows panel icons | Owner requested Android parity; exact panel to confirm | Match icon choice and alignment; capture the same panel on both platforms |
| Verified Auto-select row | Isolated patch; shared HTTPS and optional UDP predicate | Focused tests; capture idle, checking, selected, no result; prove actual exit after Connect |
| Legacy sing-box urltest policy | Local Core patch, offline schema fixtures only | Generator/injector tests and a running pool: no blocked member, authored custom URLs unchanged, no manual override, no churn for minor improvement |
| Home help | Local Diagnostics-first presentation patch; earlier Assistant improvements are already merged | Open without network or action, read Diagnostics, switch to Commands, retain draft, dismiss; capture both platforms |
| Android TurnRelay affordance | Local inline feedback patch | Hop-only feed is explained, hop cannot connect alone, chained exit stays selectable; prove chain traffic on ARM64 with a controlled fixture |
| Windows exit recovery | Local recovery patch | Keep Disconnect available when the TUN is up but the exit fails; retry through the accepted VPN, no direct fallback and no silent server change |
| Android ARM64 updater | Selector fix merged in #764 (`0013718`) | Old client recovery and fixed-client update on a test device; verify signature, checksum, settings retention, stable/prerelease rules |
| Protocol import and stable traffic | [WS and Hysteria2 source work with Astra follow-up](phase-protocol-import-parity-2026-12-02.md); focused tests not yet run | Verify the fixes, handle port hopping and remaining options, then measure repeated traffic after Connect |

The independent inventory run failed before returning a complete review. The
statuses above were checked directly against Git and the saved receipts. The
five local patches were applied together to an isolated Git index without
conflicts. This is a test input, not a built or released candidate.

### Android ARM64 signed inputs, 2026-12-03

Checked three existing public APKs against their published `.sha256` sidecars
and GitHub asset digests. Verified APK v2 and v3 RSA/SHA-256 signatures and
the protected content digests offline, including a one-byte mutation control.
This was a narrow verifier for these fixtures, not an Android install or
`apksigner` run. All three contain only `arm64-v8a` native libraries and have
package ID `com.ninitux.vpnrouter` and signer certificate SHA-256
`6e50af0f51ff021db30883eca9fd5d4e66c18d7d64fab3b1b346942bf045a221`.

| APK version | Version code | Public tag commit | APK SHA-256 |
| --- | ---: | --- | --- |
| 2.51.2 | 2051002 | `314ca0c7684384feb0c30c37b2579d7007551bce` | `3dcb4361decd85acfa5fe37d8eeed0d891719cba1826d23b1d55a571b49f8ee0` |
| 2.51.3-r2 | 2051003 | `5ebc42e7959e0ef154976ac8412242c9328b6a6e` | `e4c0ce69443719de168f95cc532b1ac919dcaa5b22af63182a4623359533cc6b` |
| 2.51.3 | 2051003 | `5ebc42e7959e0ef154976ac8412242c9328b6a6e` | `9e646d8b03e8921074edd7a225c638bc014d0d3fa12f5ab35c6634b88d1a81ea` |

The updater fix's PR head `55deefd3e0be060a13cc33f34d549342f16f73c0`
has successful hosted test and Android compile runs (GitHub Actions
`46758444710` and `46758444893`). This evidence is for PR #764 only.
None of the APKs above includes the fix merged in `001371809ce1`; the newest
published stable release in the observed inventory was 2.51.3. The unchanged
version code for r2 to stable makes that a separate install scenario. A green
compile and a shared signer do not prove update discovery, an in-place install,
channel rules, or settings retention. Android agent device access is disabled
in the current session. Keep those gates open until a signed post-fix artifact
and an authorized native ARM64 target are available; no release was made.

### Windows service revocation follow-up

Guard the active service tunnel at its config watcher, independent of which
GUI instance saves the file or what cache generation the new YAML contains.
After a new revocation, only an explicit Apply to the running service may
submit a replacement. Bind that request to the same atomic YAML write and the
journal observed by the GUI; normal saves must carry no request. Keep the
barrier on failed or stale Apply. Confirm on WINBRAT with separate GUI, CLI,
and service processes: quit, reopen, and refresh without Apply leave the
service tunnel PID unchanged. Also check that a healthy explicit Apply still
works. Do not infer this from a passing source-level test.

WINBRAT preflight on `8f60c946` found exact App, CLI, Service and Core binaries,
but no registered service and no running TUN. No service or saved settings were
changed. The exact Linux CI TRX has 25 passing service-receipt cases and one
not executed; it does not cover separate GUI/CLI/SCM processes with a live PID.

WINBRAT cross-account check on exact `8f60c946`: a LocalSystem scheduled
fixture and the interactive test account used the same on-disk journal in
separate processes. In both directions, the reader first captured an allowed
generation, the other account committed its revocation, and the actual
`AdmitSpawn` rejected the captured admission. A new capture also rejected.
This verifies writer-first persistence and cross-account access on the fixture
ACL. It does not cover the live SCM watcher or the GUI Apply action. The
temporary SCM host failed to start; a separate environment control could not
prove isolation, so the installed service was not started against a test
configuration. Installed settings were unchanged and the stand was removed.

The December 3 follow-up on exact `8f60c946` advanced past the isolation
blocker. A real SCM test service running as LocalSystem received the fixture
`ProgramData`; the exact VPNRouter service then reported `Running` in session
0 and wrote to the isolated data directory. WINBRAT preflight: 8 logical CPUs,
2% load, 13,590 MiB available RAM, no pagefile use, 28.59 GiB free, no competing
VPN or build jobs, and fixture SDK .NET 10.0.301. Two instrumented attempts,
including one with an explicit split-app selection, never observed a child
core or fixture TUN. Allowlisted log markers show `InvalidOperationException`
during startup and exhaustion of autostart retries, but do not establish the
underlying cause. No Apply request ran. The installed settings hash did not
change, and the transient service and fixture were cleaned up.

The next isolated run identified the prelaunch rejection in
`ConfigPipeline.ValidateGeneratedConfig`. The loopback VLESS relay was plain
TCP, but the fixture omitted `Security` and inherited REALITY without a public
key. Setting `security=none` in that synthetic row brought up the actual TUN
and let the exact CLI report the service running. The fixture runner was then
corrected to use the helper exit code rather than treating its diagnostic
stderr as a failed settings save. Neither change touched the candidate.

On exact `8f60c946`, the live SCM watcher then passed all three cases after a
new journal revocation: an ordinary save and a stale Apply kept the same core
PID and creation time and published no Apply receipt; a fresh Apply through
the actual settings writer produced a matching `applied` receipt, replaced the
child under the same service manager, and changed the live TUN MTU from 1420
to 1412. The fixture drove the writer directly, not the Desktop GUI. GUI
quit/reopen/refresh and late-revocation recovery remain open. The exact worker
preflight had 8 logical CPUs, 0% load, 13,503 MiB available RAM, no pagefile use,
28.57 GiB free, and no competing VPN or build jobs. The installed settings hash
stayed unchanged and the transient service, child, TUN, and files were removed.

The exact Desktop-on-SCM follow-up on WINBRAT did not pass. The first run
missed the Network tab because the app opens in Simple mode. Using the real
Advanced action reached Network > Leak Protection and found Apply enabled.
In the instrumented run a journal revocation preceded Desktop launch and
the service still owned the original child with TUN up. At Desktop launch
that same pinned process still lived but TUN was no longer Up. After opening
Advanced it had exited; by the Apply inspection the same SCM manager owned
a new child and TUN was Up again. No Apply receipt or watcher-ignore marker
was observed at those checkpoints. The scenario stopped before editing MTU
or clicking Apply. This establishes a pre-Apply interruption on the isolated
fixture, not its cause or any direct egress. A matched time-window control
without Desktop, then service stop/restart reason markers, are needed to
distinguish background recovery from a Desktop-triggered transition. The
direct SCM-writer pass above is not a Desktop UI pass. Final worker preflight:
8 logical CPUs, 1% load, 13,599 MiB available RAM, no pagefile use, 28.57 GiB
free, SDK 10.0.301, no competing jobs. Installed settings stayed unchanged.
Cleanup found no remaining test services, tasks, processes, TUN or fixture
files; the WINBRAT lease was released.

The matched exact-commit run then observed 66 stable service-only samples
over 32 seconds after revocation. From the same elevated interactive user
about to launch Desktop, `TunOwnershipLock.ProbeOwnership()` returned
`Unavailable` while the original service child and TUN were still up. At
Desktop launch the old handle was still alive but TUN was no longer Up, then
the old handle exited and the same service manager brought up a replacement.
The isolated logs reported a crash and HealthMonitor restart, not a watcher
Apply; no Apply was clicked or acknowledged. The worker had 8 CPUs at 1%,
12,824 MiB free RAM, no pagefile use, 28.55 GiB free disk, and SDK 10.0.301.
Cleanup independently found no remaining fixture services, interactive tasks,
processes, TUN or files. Installed settings were unchanged; lease released.

The leading code path is Desktop startup `OrphanCleanup`: its boolean
ownership check collapses `Unavailable` into false and then considers a
matching installed sing-box eligible for termination. The startup firewall
cleanup is unconditional on Windows; the exit hook uses the same ambiguous
boolean. This run did not record the initiating kill or rule changes, so it
does not establish the exact ACL failure, the terminating caller, or direct
egress. The next change should require an acquired Windows TUN reservation
before destructive Desktop startup/exit cleanup, following the service's
existing reservation pattern. Test held and unavailable reservations without
touching product processes; then repeat the live Desktop save/stale/fresh
Apply sequence with the same LocalSystem setup and compare child creates,
receipt revision and firewall state. Do not weaken runtime identity checks.

### Windows cleanup reservation follow-up

Keep Windows orphan-process cleanup and Desktop startup/exit firewall cleanup
under a real TUN reservation. A held, unreadable, or otherwise unavailable
reservation must not authorize destructive cleanup, even if the legacy
startup acquisition API permits continuing without a lock. Preserve ordinary
stale cleanup when the reservation is acquired; do not change non-Windows
paths, explicit recovery, process identity checks, or protocol settings.

Verification: reserve an isolated semaphore in focused tests for free, held,
and exception cases; run the affected suites and Windows Release build on an
authorized worker. Repeat the isolated LocalSystem/Desktop scenario against
the exact new candidate; require the old process and TUN to survive Desktop
open, ordinary save, and stale Apply, then verify a fresh receipt and live
MTU change. Keep the open ledger entry until that reproduction is green.

WINBRAT built the scoped patch in Release and passed all 25 focused tests
on .NET SDK 10.0.404, including the three reservation cases. The exact base
was `8f60c946331ad2fbc6b69964d179657d7d2b2029`; the patched tree was
`4dae7e72e0ecb2a30c6fcbc0d20a1aad721d2bf3`, not a published commit. The
worker preflight was 8 CPUs at 0%, 13,626 MiB free RAM, no pagefile use,
28.57 GiB free disk and no competing jobs. The first preflight sample after
boot reported 68% CPU; no build ran until the second sample cleared.

The patched Desktop build then passed the staged WINBRAT UI scenario against
the existing exact `8f60c946` LocalSystem service without replacing installed
files. With the GUI ownership probe still `Unavailable`, Desktop startup
skipped tunnel process cleanup. The original handle and TUN survived opening
Advanced, saving MTU, and submitting the stale Apply. Clicking Apply in the
real UI produced a matching `applied` receipt, replaced the child under the
same service manager, and changed the live TUN MTU from 1420 to 1412. The
installed settings hash did not change; fixture cleanup reported clean. This
is live evidence for the patched Desktop against the baseline service, not
for a published candidate, late-revocation recovery, or attributed egress.

Follow-up on PR #769: the normal WINBRAT hook passed on SDK 10.0.404 with
zero Release build errors, 545 tests passed and 7 skipped. The 25 focused
tests passed again. The published commit is `e8512cb527cd3fb2e2001cdf4a36c26dda522d95`;
its tree is `7adb3dd2c26ca7edebb3937af5aa6a2fb276084d`, matching the generated
merge tree. A post-commit Release rebuild embedded the exact commit SHA.
All ten PR checks passed on that commit, including both required checks.
Hosted macOS coverage is not the native Desktop readiness reproduction.

The rebuilt Desktop passed the same WINBRAT GUI sequence against the
stock `8f60c946` LocalSystem service registered at its canonical path. With
ownership still `Unavailable`, opening Desktop, saving, and stale Apply
preserved the original process and TUN; fresh Apply returned the matching
`applied` receipt and changed MTU from 1420 to 1412 without changing the
service manager or installed settings. An attempted exact Service/GUI pair
used a noncanonical service image path: Desktop's existing ownership check
rejects that registration, so the negative Apply result does not cover a
normal exact-candidate install. Keep that installation check, late-revocation
firewall continuity and attributed egress open.

### macOS readiness and process ownership

The sanitized report `vpnrouter-diagnostic-2026-12-03.md` separates the
`connected=true`/unconfirmed Stop incident at 01:59 (UTC+03:00, before the
change from `2.50.6-r2` to `2.51.3`) from the 02:14 and 02:15 readiness
timeouts on `2.51.3`. Exact process cleanup succeeded in both later attempts.
An independent system HTTPS proxy remained enabled. Neither the proxy nor
the old Stop incident is established as the cause of the later timeouts.

- A log entry reported `connected=true`, but Disconnect could not confirm
  which sing-box process belonged to VPNRouter.
- In two attempts sing-box created `utun99`, but readiness did not reach
  `Connected` within 20 seconds. The server probe also timed out. A TUN device
  alone does not prove readiness, and the probe timeout does not establish why
  the readiness check failed.
- No stuck VPNRouter TUN was observed at the time of the capture. The remaining
  sing-box process used a separate temporary configuration. No connection or
  process was changed during evidence collection.

Acceptance on an authorized macOS test host:

1. Correlate app version, macOS version, time zone, connection attempt, managed
   launch identity, TUN creation, readiness check, server probe, and Disconnect
   using the sanitized timeline. Keep engine state, UI state, and probe results
   separate. Record whether `connected=true` belongs to the failing attempt.
2. Exercise normal readiness, a readiness timeout, and an ownership mismatch
   with an unrelated sing-box present. Publish `Connected` only for the current
   owned launch after readiness succeeds. A timeout or stale completion must
   not leave or restore a `Connected` state; surface the failure in the UI.
3. On Disconnect or failed startup, confirm cleanup of the owned runtime and
   its TUN. When ownership cannot be established, report that cleanup could not
   be confirmed. Never adopt or stop the unrelated process. For the positive
   control, confirm traffic through the intended tunnel before disconnecting.

Exact `8f60c946` hosted macOS acceptance (run `47094777073`, artifact
`15713435400`) passed helper migration, fixture TUN start/stop under a
standard user, wrong-launch refusal, DNS restoration and PF recovery. The
downloaded package matched its SHA-256 sidecar and the App assembly embedded
the exact commit. This does not cover GUI readiness or the owner's proxy path.
The package embeds .NET `10.0.15`, whose Unix semaphore implementation rejects
non-null names. Managed `TunOwnershipLock` on macOS catches that failure and
reports acquisition without setting ownership. The helper's separate native
launch binding still rejected a wrong launch in CI. Treat the managed lock as
an independent defect; do not infer that it caused either incident.

## What a working candidate means

1. The **exact eligible exit** is probed from the device's current network via
   a temporary single-candidate proxy. A socket opening, a direct internet
   check, a quick `urltest` measurement, or a running TUN does not qualify.
2. Require a valid HTTPS trace and an independent HTTPS `204` with no body;
   validate TLS normally, do not follow redirects or retry via direct. For the
   Games/Voice group require a matching STUN UDP response as well. A blocked
   control site, captive portal, wrong credentials or missing UDP response
   means unconfirmed, not proof that the server is broken everywhere.
3. A result is tied to the same operation, feed and route identity. Close,
   cancellation, a newer tunnel command or a changed/removed choice cannot
   overwrite a newer selection. The previous choice survives when no candidate
   passes, and the previous tunnel is not stopped merely to check candidates.
4. **Selected** means the check passed at that time. **VPN working** requires
   a separate device acceptance after Connect, using a traffic-generating app
   included in the routing policy. Record expected vs observed egress on
   controlled HTTPS and UDP targets where applicable, not the test device's raw
   credentials, feed URL or IP in screenshots or notes.

## First test pass

Astra review of `bf172bcd128e` found that CLI/service legacy projections lost
their cache generation, Headless omitted the journal, and omitted proxy chains
did not retire older flattened rows. Preserve the source generation through
startup and recovery without persisting a new YAML field. Test offline reload
after all-chain and mixed refreshes. Refuse hot DNS-tunnel replacement when the
prepared configuration needs a different helper; keep the accepted child until
an explicit cold reconnect. Cover post-stop rejection in recovery state tests.
Headless refresh now records the same marker as Core before publishing its
replacement. Disabled registrations do not participate in launch admission.

Astra review of `ec93c1dcfbba` requires a per-settings cross-process order:
publish each rejection and start the OS child under the same short lease,
and revalidate within that lease. Include CLI, service backoff and nested
startup, and test writer-first versus launch-first without probing live
addresses. A child that was merely retired is not evidence of a replacement
spawn. Do not restore an old generation without an independent admission
check. Correct the PnP and restart ordering fixtures. Keep the previous
candidate intact for rollback of this implementation; do not remove its
existing early refusal or network publication checks. Native privileged
helper handoff and service/user access to the lock remain live gates.

The isolated follow-up orders persisted rejection and direct process spawn,
including the DNS-tunnel helper, and preserves a separate accepted-generation
check for rollback. Added source fixtures cover both orders at hot/cold spawn,
generation capture, and a Windows preparation failure after the old process
stops. These fixtures are not a test run. The lease covers the managed spawn
of `sudo` or `pkexec`, not their later privileged runtime exec. Failure to
persist a rejection remains a same-process safeguard, not a durable guarantee.

Astra review of `6ab287f989b2` requires a guard at the actual child launch,
after retiring the old child and completing TUN cleanup. Rejection at that
point must not start the candidate or an unvalidated rollback; loss of the
old child is a stopped outcome, not a confirmed apply. Delay permission past
the pre-stop check in a process-runner fixture and assert no candidate spawn.
Also cover network invalidation during selection-file staging (not merely
during probe), and verify the Windows uplink with both Ethernet and Wi-Fi
active. Roll back only this follow-up if it regresses the accepted launch
lifecycle; do not weaken the journal, TLS, or the probe isolation contract.
Release, focused/full tests, independent review, isolated UI, live exit/PID,
and signed updater evidence remain separate acceptance gates.

The follow-up stages the child configuration before the launch boundary and
leaves the engine stopped if the candidate is rejected after retirement. The
desktop and Android publication gates order the final write against network
events received by the app; they cannot order an undelivered OS event. While a
Windows VPN is active, Auto-pick abstains when more than one plausible uplink
exists instead of overriding the operating system with Ethernet preference.
This is not a platform routing oracle; the dual-interface and physical network
transition cases still need live verification.
The Astra follow-up on `c55ec8e33479` extends the Windows scenarios to saving
the same registered URL with an unavailable pin, revocation after a confirmed
pick but before runtime replacement, and an open picker losing its revoked badge.
Service-managed problem fixes must not treat pending Apply as a failed MTU restart.

The Astra follow-up on tree `04435edddd0e` requires regressions for legacy GUI
and CLI cache identity, whitespace-normalized GUI selection, external rejection
before and during Auto-pick, and service Apply at its replacement boundary.
Exercise A → B → A for accepted and rejected B, receipt failure, automatic
split/full changes, and an unchanged service tunnel PID when replacement is
denied. A missing journal write is not a cross-process guarantee.

Invalidate a verified badge and any in-flight Auto-pick on an OS-reported
network change, without changing the user's saved server. Test desktop network
notifications around the probe and Android Wi-Fi/mobile transitions on device;
a VPN state event alone does not cover a change of the physical uplink.

The Windows headless test should capture the initial row, the pending probe,
the verified result and the failed retry at the same viewport. Hold the pending
probe with a test seam; on failure assert that the saved row is unchanged.

Use the same synthetic feed ordering on both platforms and collect three
screens per platform (idle, selection success, none verified) plus checking
if it can be captured reproducibly. Use distinct healthy, socket-open but
bad-auth, selective-control-failure and HTTPS-good/UDP-bad fixtures. Verify
the previous choice, active tunnel and routing on failure, manual override,
VPN starting mid-check, feed refresh and transport change. Exercise Wi-Fi and
mobile data for the real ARM64 phone check, not for headless image comparison.
Measure operation latency, which step failed, whether the choice changed,
and whether Connect produced the expected exit; do not treat 31 ms in a
mockup as evidence.

Start with `DeepVerifySelectionTests`, `VlessDeepVerifierTests`,
`SimpleConnectStatusTests`, `AndroidSubscriptionRefreshTests`,
`AndroidVerificationSessionTests`, the generator/injector tests and
`IUpdateSourceContractTests`. Follow with the full suite and release builds
on authorized infrastructure. Existing GitHub PR checks use the Windows
desktop screenshot artifact and same-repository ARM64 APK artifact; they
do not establish Android or Windows live egress by themselves. Run the live
acceptance on an authorized native ARM64 device/AVD and on WINBRAT. Keep the
Android updater's signed end-to-end test separate from the unsigned PR APK.

No new commit, PR, build, runtime test or APK was created in preparing this
queue. The Device hub reported agent access disabled for the current session.

## Acceptance review follow-up

The independent review rejected tree `49c043c2b4d21b7c262319c22d638e96da0ae973`.
Fix its shared-config test import, Android update channel and feedback races,
release catalog pagination, Auto-pick import identity and ambiguous Clash
HTTPUpgrade flags in a private snapshot. Leave legacy Slipstream out of scope.

An offer and staged APK must belong to the current channel and offer instance;
one joined manual check gets one result. An incomplete catalog must not prove
that an install is current. Reimporting the same snapshot must invalidate a
measurement without changing its selected row. Reject only the ambiguous Clash
row. Keep the real shared-YAML scenario intact.

Verify the two-page catalog, delayed check and stale download order, reimport,
both Clash flag orders and the real Headless-to-Desktop save. Roll back by
discarding this scoped delta, not by rewriting the source tree or shared checkout.
Keep exact-commit CI, Release builds, focused/full tests, Windows and Android UI,
and native traffic and signed update gates open until observed. The macOS report
remains diagnostic evidence, not a reproduction on this candidate.

Outcome: the private delta adds cases for stale check and download completions,
manual feedback joining an existing check, a stable release and a failure on
page two, an identical reimport, and both orders of conflicting upgrade flags.
It restores the missing test namespace without replacing the shared-YAML test.
The bounded catalog scan reports an error rather than "up to date" if it cannot
finish. Channel invalidation applies before Android installer handoff; it does
not recall an already-dispatched system intent. No build, test executable,
device check, commit, or release was run for this delta. Keep the ledger open
until the focused checks and applicable live gates are observed.

### Runtime schema gate

The import and parity fixtures prove object shape, not native schema acceptance.
Add a focused check for imported VLESS WS, HTTPUpgrade from JSON and Clash, and
Hysteria2 with multiple port ranges. Use the CI-provisioned pinned sing-box to
check the generated tunnel and desktop/embedded probe JSON without starting
a tunnel. Linux GitHub CI must not silently skip this check. Rollback removes
only this focused test; application and release sources stay unchanged.

Require an exact candidate commit, a Release build, these and the affected
tests, and the full authorized suites. Retain Windows/Android UI, loaded
Windows/Android runtime and HTTPS/UDP gates: a successful Linux `sing-box check`
does not prove the Android library or device transport behavior. No additional
model review is needed before the test is runnable; bring the actual results
to the consolidated acceptance review.

Outcome: `ImportedTransportRuntimeSchemaTests` adds four import fixtures and
checks three configurations per fixture. All four synthetic literals parsed
with external JSON/YAML parsers; the C# test and sing-box were not run here.
The Linux test job provisions `VPNROUTER_TEST_VERIFIER_RUNTIME`; its test
filter includes the new class. The Windows job also discovers the class, but
does not provision that variable, so an authorized Windows run still needs
the shipped executable supplied explicitly.

WINBRAT transport check on exact `8f60c946`: the installed Core and pinned
sing-box matched the verified hashes. Four synthetic imports (VLESS WS with
early data, VLESS HTTPUpgrade from JSON and Clash, and Hysteria2 with two port
ranges) passed both HTTPS and UDP in all 12 combinations of tunnel-generated
outbound, desktop probe and embedded-generated config. On every combination,
stopping the relay prevented both requests while both origins still answered
directly. HTTPS pinned the independent fixture origin. The full TUN config
was schema-checked; its outbound ran behind a loopback entry rather than a
system TUN. The probe UDP destination was replaced with the loopback echo
fixture. No Android library, real subscription, or public exit was used.

The December 3 public catalog check found 119 releases; the latest publication
was v2.51.3 on November 30, before the updater fix merged on December 1. No
public post-fix ARM64 APK was found. The production signing workflow rejects a
branch ref even with release upload disabled, and Android PR compile is not a
production-signed build. An authorized private signed artifact is required;
do not create a release, tag, or signing-policy exception for this check.

### Exact-candidate build

WINBRAT's pre-commit Release build of tree `f007e0e4924f` with SDK 10.0.404
reported CS1503 in the desktop Auto-pick failure fixture. Use the existing
`DeepVerifyResult.Failed` factory for the negative probe, preserving its error
path and selected-row assertions. Re-run the unmodified pre-commit build and
scoped tests on the corrected tree before attributing any result to a commit.

### Candidate CI follow-up

PR #769 verified the merge tree for `4d7fa625`. Linux CI reported 5,245
passes, 100 skips, and 10 failures. All four pinned-runtime import cases ran
and passed. Keep scalar Hysteria2 authority compatibility and error privacy
while accepting valid port hopping. Exercise category headers as disclosures
and keep exact row activation explicit; preserve refresh generation guards and
the behavior tested by the stale invocation contracts. Re-run the standard
hook and the failed Linux suite before calling the candidate green.

WINBRAT follow-up preflight: 8 logical CPUs, 0% CPU load, 13,574 MiB RAM
available, 0 MiB pagefile in use, 28.79 GiB free, and no conflicting build or
test process. The shared SDKs were 10.0.302 and 10.0.400; use the verified
10.0.404 SDK from a task-owned directory without changing the shared SDKs.

WINBRAT passed the four native schema cases and six loopback cases; the
existing HTTPS fixture failed before TLS with an ephemeral Schannel key. This
does not establish live HTTPS or UDP on a chosen exit. Keep live Windows and
Android UI, traffic, and the production-signed ARM64 update gates open.

### WINBRAT WireGuard verification

On `695c0188`, the real UI Auto-pick reported a verified winner, saved a
changed selection, and connected with one owned core and an active TUN.
After disconnect, the retained generated configuration confirmed a canonical
WireGuard `proxy` endpoint, not a `proxy` outbound. The verifier searches only
outbounds. Teach the probe to recognize supported endpoint metadata without
changing the product, probe targets, or exact-socket and chain requirements.
Check fixtures for WireGuard, bypass, unknown and ambiguous routes; repeat
control and boundary probes on the same installed binary. A 1392-byte STUN
timeout is a separate observation, not proof of a leak. Android device checks
are deferred to the owner; the production-signed update remains unverified.

Outcome: all 10 PR checks passed on the product commit `695c0188`. WINBRAT
preflight for the verifier-only retry showed 8 logical CPUs, 0% load,
13,631 MiB RAM available, 0 MiB pagefile use, 28.48 GiB free and no competing
build jobs. The Windows route-plan self-test passed all 14 fixtures. On the
same hash-verified installed package, the amended probe verified a real HTTPS
request via the WireGuard endpoint (controller HTTP 200, 440 ms) and one exact
proxy-attributed UDP socket at each of 20, 64, 512 and 1200 bytes. The 1392-byte
case still timed out at 8 seconds with no matching socket. Do not waive the
boundary check or infer a direct leak. Final state: no owned core and no TUN.
No product binaries, release signing or Android device state changed as part
of the verifier fix.

The Linux check on `da95ddf7` failed one source-contract assertion that still
required raw `config.outbounds` for HTTPS. Update the assertion to require the
shared endpoint-aware list for both HTTPS and exact-socket UDP; keep the
fixed destinations and fail-closed checks unchanged.
Hook preflight on WINBRAT: 8 logical CPUs, 1% load, 12,702 MiB RAM free,
0 MiB pagefile used, 28.52 GiB free and no build jobs. Use the previously
verified task-local 10.0.404 SDK archive, not the shared 10.0.302 or 10.0.400.

### Padded WireGuard UDP boundary

On exact product `10101765`, WINBRAT reproduced the 1392-byte timeout through
WireGuard while the direct control passed. The timed-out socket was attributed
to WireGuard by exact tuple, with upload but no download; the stock probe
does not look up sockets after a receive timeout. The local interface MTU was
1500. In a separate loopback-only relay using the same endpoint and verified
core, MTU 1420 timed out, MTU 1373 returned a valid reply, and restoring 1420
timed out again. The app settings and TUN were not touched in that experiment.

Budget the endpoint against a 1500-byte underlay using the outer IP family,
UDP and transport overhead, actual transport prefix, and maximum configured
content padding. Use IPv6 overhead for a non-literal address; leave profiles
without a usable padding budget on the existing default. Keep the IPv6 MTU
floor and treat this as a standard-link budget, not path-MTU discovery. Use
the common endpoint builder for the tunnel and both probe configurations;
keep imported options, the app TUN MTU, and the 1392-byte acceptance boundary.
Verify fixtures, the normal hook and CI, then cold-connect the exact candidate
on WINBRAT and require attributed HTTPS/UDP, including 1392 bytes. Roll back
the endpoint MTU calculation alone if it regresses connectivity.

Fix preflight on WINBRAT: eight logical CPUs, 1% load, 12,614 MiB RAM free,
0 MiB pagefile used, 28.57 GiB free and no competing build or tunnel jobs.
Use the verified task-local .NET 10.0.404 and Go archives.

Outcome for PR #769 at `8f60c946331ad2fbc6b69964d179657d7d2b2029`: all 10
checks passed, and the generated merge used the same tree. The Linux TRX
records all four pinned-runtime schema fixtures passing in tunnel, desktop
probe and embedded probe configurations; that is not live egress per import.
On WINBRAT, the verified package passed the padded WireGuard boundary twice
on the same cold connection (TUN MTU 1420, endpoint MTU 1373). In a separate
live session, the exact installed App/Core reported a fresh Auto-pick winner
and saved a changed selection. That run stopped in the traffic stage with
`ItemNotFoundException`; it is evidence for selection, not traffic. A separate
reconnect without changing the saved selection showed the connected UI with
one owned core and an Up TUN. The verifier
attributed HTTPS and UDP payloads of 20, 64, 512, 1200 and 1392 bytes to the
proxy, with one exact socket per UDP probe and no observed direct route for
those probes. Disconnect left no owned core or TUN. This does not close the
Windows service recovery or native macOS diagnostic. Android device testing
is deferred to the owner; the production-signed ARM64 update is unverified.

### Exact-candidate handoff

- The draft head and generated merge both resolve to tree `4c8d1da4f305`.
  The exact Linux CI TRX records 5,260 passed, 100 not executed and no failures.
- WINBRAT cross-account journal checks and the isolated live SCM watcher
  passed. The actual settings writer was exercised with an ordinary save, a
  stale Apply, and a successful fresh Apply over a live TUN. Desktop GUI
  interaction and recovery after a late revocation remain open.
- On December 3, 2026, the native macOS preflight found VPNRouter and sing-box
  already running in the console user's session. Nothing was stopped or
  replaced. The hosted helper scenarios are not the native GUI reproduction.
- No Android device verification was run in this follow-up. The owner will
  verify it separately; the signed ARM64 in-place update has no receipt.

The consolidated review route did not start. This handoff is a direct
receipt reconciliation, not a second independent approval. Keep the PR a
draft; these results do not authorize merging or shipping.

### Windows firewall continuity across automatic replacement

Keep the accepted Windows block policy armed from automatic retirement until
a replacement startup is accepted or the user explicitly stops. An admission
rejection before retirement must not change the old process or firewall.
An admission rejection after retirement must neither spawn nor remove,
disable or recreate the old rules. Reuse that policy during retry and clean
it up on explicit Stop or Dispose. Do not change the Unix policy or weaken
any admission check. Rollback is limited to this lifetime change.

Verify the actual monitor dispatch with a fake owned handle and two journals
sharing one path. Exercise before-stop and after-stop rejection, then a
successful retry and explicit cleanup. Require wire-level Windows evidence
separately: compare rule state and attributed traffic during the blocked
window on WINBRAT. The normal Release hook, focused and full tests, scoped
review and exact-head CI remain required; no source-only result proves live
firewall enforcement or closes the native UI gate.

WINBRAT preflight: eight logical CPUs, 1% load, 13,514 MiB available RAM,
0 MiB pagefile used, 28.55 GiB free, and no build jobs. The shared SDKs do
not match `global.json`; reuse the verified, isolated 10.0.404 archive.

Outcome for `b7d343b1b6fc`: the normal Windows hook produced a Release build
with zero errors and reported 606 tests passed, seven skipped. The focused
Windows run passed 58 tests, including all four revocation cases. These are
fake-process and fake-firewall checks, not proof of Windows firewall packet
enforcement. The PR generated merge `5d6436a66c17` used the exact candidate
tree `846bbe801e9c`; hosted checks were still running at handoff. WINBRAT
task artifacts were removed, its lease released, and the worker stopped.
All 10 hosted checks subsequently passed on exact head `b7d343b1b6fc`.

### Canonical same-head Windows verification

Build the local Windows ZIP at the exact PR head without upload, signing,
or release. Verify its sidecar and revision on App, Core, CLI and Service.
Temporarily exercise the canonical WINBRAT install with an isolated
LocalSystem service and Desktop session, using the synthetic loopback relay.
Require stable handle, TUN and service identity on opening, ordinary save
and stale Apply; require a matching fresh Apply receipt, a new owned child
under the same service process, and live MTU change. Restore the original
install, verify the file manifest and settings hash, and release the worker.
This scenario does not prove public egress or packet blocking during rejection.

New preflight: eight logical CPUs, 1% load, 13,590 MiB available RAM,
0 MiB pagefile use, 28.57 GiB free, no build jobs, no product processes,
no registered VPNRouter service, no named TUN and no VPNRouter firewall rules.

Outcome: the local `b7d343b1b6fc` ZIP SHA-256 was
`2c4bbdbc6e8f9319a480241b2f37835502cf70f19bc3440197078ecb4b999a03`.
App, Core, CLI and Service matched the package and exact revision. A fresh
LocalSystem isolation control passed; the isolated service held one Up TUN
through 66 service-only samples. Opening Desktop, its ordinary settings save
and stale Apply preserved the exact live child handle, TUN and service, with
no new Apply receipt. Fresh UI Apply returned a matching `applied` receipt
and replaced the child under the same service manager, with an Up TUN at
MTU 1412. The prior install file manifest and settings hash matched after
restoration. This closes the canonical-pair cleanup-reservation case, not
public HTTPS/UDP for each import, live firewall enforcement in the late-reject
window, or every GUI re-open/refresh combination. Cleanup found no remaining
service, core or TUN; the WINBRAT lease was released and its VM stopped. No
release was made.

The refreshed macOS preflight still found one Desktop process and one
sing-box process in use or present on the active worker. No native VPN
scenario was started and no process or setting was changed there. Android
remains owner-run; production-signed ARM64 in-place update remains open.

### Same-head WINBRAT Auto-pick and public traffic

Repeat on `b7d343b1b6fc` using the SHA-256 verified Windows ZIP above and the
already configured test exit. Require a fresh UI `VerifiedWinner`, the owned
core and Up TUN, a successful public HTTPS request through the canonical proxy,
and exact-tuple proxy attribution for STUN at 20, 64, 512, 1200 and 1392 bytes.
Keep a byte-identical settings backup on WINBRAT only; restore and verify it
and the canonical install before releasing the worker. Preflight: eight
logical CPUs, 3% CPU load, 12,700 MiB available RAM, 0 MiB pagefile use,
28.64 GiB free, no jobs, product process, service, TUN or named firewall rule.

The exact GitHub test artifact from run `47224960618` names generated merge
`5d6436a66c17`; its tree matches head `b7d343b1b6fc` and the head is its
parent. The TRX has 5,260 passed and 107 not executed results, with no
failures. Each of the four pinned-runtime import cases (VLESS WS early data,
JSON and Clash HTTPUpgrade, Hysteria2 port ranges) passed the three generated
configurations: tunnel, desktop probe and embedded probe. This closes schema
acceptance for those four fixtures, not their live public-egress matrix.

WINBRAT outcome at 23:48 UTC on December 3, 2026: the exact App and Core
binary hashes and the running pinned sing-box hash matched. Auto-pick went
from Idle to `VerifiedWinner` and saved a changed selection. The UI showed
Disconnect with one owned core and an Up TUN. On that same connection, the
canonical proxy completed public HTTPS and each UDP probe found exactly one
matching proxy tuple, with no direct or other chain observed. The saved
selection stayed unchanged through the connection. Normal Disconnect removed
the core and TUN. The baseline install manifest and settings bytes and ACL
matched after restoration; no product process, service, named rule or test
archive remained. Scratch was removed, the lease released, and WINBRAT
confirmed stopped. This proves the configured exit and sizes exercised, not
public egress for each imported transport or enforcement during revocation.

Separate late-revocation gate: `brat-verify` can check process/TUN state and
attribute forwarded packets, but has no deterministic post-retirement
revocation barrier or protected-flow drop observation. The fake-process tests
are not live enforcement evidence. Use an isolated WINBRAT fixture with the
real child, TUN and Windows firewall, and record rejection of the exact feed
generation after the old owned child exits and before candidate start. Require
the same enabled outbound block, no replacement child, attributable drops for
a protected exact-path process and zero matching sink receipts while an
unprotected control reaches the test-owned sink. Explicit Stop must remove the
rule and let the protected process reach the same sink. Do not substitute a
timeout or an unrelated public target for those observations.

#### Exact Windows firewall packet control

As a separate prerequisite, measure whether the exact Windows Core's existing
per-process firewall rule is enforced at the socket layer. On an idle WINBRAT,
use two disposable processes with distinct executable paths against the same
existing verifier STUN target. Require valid replies from both before and after
the block, and an attributable Windows Filtering Platform (WFP) drop only for
the protected process while the exact outbound block is enabled. Do not count
a UDP timeout as proof.
This measures the native rule only; it does not drive the late-revocation
callback or replace the test-owned sink and no-egress checks above.

Outcome on December 4, 2026: preflight found eight logical CPUs, 1% load,
12,692 MiB available RAM, 0 MiB pagefile use, 28.66 GiB free, and no competing
job, product process, service, TUN or named firewall rule. A standalone probe
built with the existing 10.0.400 SDK called the byte-verified `b7d343b1b6fc`
Core. No product build or install was necessary. The protected process received
a valid reply before and after the block. In the blocked interval, its request
timed out and WFP reported one classify drop for its exact path and UDP tuple;
that event's filter ID resolved to the same VPNRouter outbound block rule.
The control process received valid replies in all three phases. The task did
not change audit policy, canonical binaries or settings. Cleanup found no
remaining rule, process or TUN, removed its scratch directory, and released
WINBRAT; the hypervisor confirmed it stopped. Late-revocation continuity
remains open because this probe ran with no TUN or replacement in progress.

#### Real Windows late-revocation lifecycle

Run the same packet observer inside a disposable lifecycle harness using
the exact Core and sing-box, a loopback VLESS relay and isolated settings.
Verify the original TUN is Up, record the rule identity before its owned child
exits, and write the exact feed-generation rejection at the post-retirement
callback. Require a drop attributed to the same rule during the callback;
then require launch rejection, no persisted replacement, and the same rule
present until explicit Stop. Startup, journal admission, firewall and routing
must be real.
The existing verifier STUN target does not replace a test-owned packet sink.

Outcome on December 4, 2026: the isolated harness loaded the exact
`b7d343b1b6fc` Core and package sing-box, and the primary TUN was Up. The
sole standby was selected for replacement; the real VPNRouter firewall armed
while the original held process handle was still alive. At the post-retirement
callback the child had exited, the feed-generation marker was persisted, and
admission changed from allowed to denied. Rejected startup left no replacement
tunnel and restored the in-memory choice without changing the fixture YAML.

The same enabled, exact-path ActiveStore rule retained its identity before
retirement, at the callback and after the rejected launch. VPNRouter called
create and arm once; it did not disable, delete or dispose the rule until
explicit Stop. WFP assigned different underlying filter IDs across the
transition; exact-path, exact-tuple drops in both sampled windows mapped back
to that same rule. The unprotected control received valid STUN replies in
both windows. Explicit Stop removed the block, and the protected process
received a valid reply again. The package was unpacked only into task scratch;
canonical settings remained byte-identical. This proves the real dispatch,
journal and WFP enforcement for the sampled path, not a continuous external
capture or the separate test-owned sink requirement. Cleanup removed scratch,
found no remaining test process, rule or TUN, released the WINBRAT lease, and
confirmed the VM stopped.

### Exact platform artifact handoff

On December 4, 2026, draft PR #769 still had 10 successful checks on
`b7d343b1b6fc`. Hosted macOS run `47224960595` checked out that exact head;
three managed stop tests passed and one was skipped. The system step passed
helper migration, standard-user TUN start/stop, unrelated-launch refusal, DNS
restore and PF recovery. Artifact `15782204212` matched its GitHub archive
digest and the inner Mac ZIP matched its sidecar. The App and Core assemblies
both embed the exact head. Fresh mac-worker preflight found one Desktop and
one sing-box in the console session; neither was interrupted. This is current
exact-head helper evidence, not native Desktop readiness or proxy-path proof.

Android CI artifact `15784516597` from run `47224960640` is retained locally
for the owner's device check. The GitHub archive digest matched, and its APK
SHA-256 is `a3147e322d9054a1191c012215a47c59b0e1fefa7547f63c4a5b253a72ddc4bc`.
It contains only `arm64-v8a`; package `com.ninitux.vpnrouter`, version
`2.51.1-r1`, code `2051001`. The narrow offline v2/v3 verifier checked its
signatures and rejected a one-byte mutation. The signer is not the known
production signer. Use a spare ARM64 device without the production app; do
not uninstall production to test this APK. Record only the version, result
of fresh Auto-pick and selected-row continuity, Connected/Disconnect states,
HTTPS and UDP route-attribution results, and the final teardown result. Do not
send profiles, private logs, IP addresses or subscription URLs.

The public GitHub catalog had 119 published releases; the newest with a
canonical ARM64 APK was `v2.51.3`, published November 30, 2026. No public tag
points to the exact PR head. A PR APK cannot be used as an in-place production
update; the normal production-signing workflow requires an exact tag. There
is no production-signed artifact for this acceptance candidate and no device
receipt proving an in-place update with settings retained. Do not create a
tag, change signing policy, or publish to close this gap.

### Exact-head Astra reconciliation

Astra completed the review of `b7d343b1b6fc`. Draft PR #769 has 10/10 green
checks; the tested merge and head both have tree `846bbe801e9c`. Count the
12 native schema checks and the successful Windows Auto-pick/HTTPS/UDP path.
Keep Windows failure and network-change UI, and live Windows/Android
HTTPS/UDP for all four imports (WS early data, JSON and Clash HTTPUpgrade,
Hysteria2 port hopping), open. Late revocation passed at sampled WFP
checkpoints only; uninterrupted enforcement needs an independent sink.
Hosted macOS helper results do not cover native Desktop readiness or ownership.

On December 4, T3 returned device access disabled; the previous Android 14
ARM64 emulator observation on mac-worker does not establish current access.
After device access is enabled in a new session, verify that an isolated ARM64
target has no production install before installing the checksum-verified PR
APK. For each controlled import, record Auto-pick success/failure, selected
row continuity, Connected and Disconnect, HTTPS and UDP through the expected
exit, and teardown. A clean install does not count as a signed update; that
gate still needs a production-signed, upgrade-eligible APK and before/after
settings checks over stable. The draft remains open; no release is authorized.

### Windows Auto-pick visual acceptance

On December 4, verified the archive SHA-256 for Windows CI artifact
`15784222259` from exact-head run `47224960618` and inspected all eight
Auto-pick captures. Idle, checking, verified winner, and no verified server
render at both 360x850 light and 450x850 dark. The failure message says the
choice did not change; the displayed server stays the same and the latency
badge is gone. The fixture also asserts no settings write on the failed
retry. The exact merge-tree Linux TRX independently passed both picker
fixture variants and all three injected network-change timings (while
probing, before publication, and after acceptance).

This closes the planned headless Windows screenshot check, not the native
failure or OS-reported uplink-change check. The visual fixture injects probe
results and is not latency or routing evidence. WINBRAT was leased by an
unrelated job; no additional native run or configuration change was made.
Keep the Android side-by-side comparison and live gates open.

### Exact-head regression and ARM64 upgrade eligibility

Compared the failed Linux CI TRX at `4d7fa625` with the green exact-tree TRX
for `b7d343b1`: nine failed cases now pass under their original names and
the superseding ordinary-refresh/Connect case also passes. The shared-file
Headless select/Desktop save/reopen case passed, as did all three Android
update-session state cases, 21 sideload contract cases, the identical-reimport
case and all six ambiguous or unsupported Clash HTTPUpgrade cases. These
results do not substitute for Android UI, installer or traffic evidence.

Independently downloaded stable ARM64 asset `812140691` for `2.51.3`; its
bytes matched both the GitHub digest and the published sidecar. Offline APK
v2/v3 verification of stable and the exact PR APK confirmed the same package
ID and different signers. The manifest version codes are `2051003` (stable)
and `2051001` (PR), so re-signing the same PR APK would not make it an
upgrade. The current build strips the `-rN` suffix for version-code purposes.
Require an authorized production-signed ARM64 artifact for the fix with a
version code above `2051003`, then verify in-place install and retained
settings on the isolated stable baseline. No install or release attempted.

### Native Windows Auto-pick failure fixture

Prepare a cached synthetic subscription with two closed IPv4 loopback exits.
The native scenario must start with the first local row selected and no
tunnel, invoke the real Auto-pick control, report no verified server, preserve
the selection and settings, and leave no core or TUN. Keep the actual expiry,
bad-auth, live uplink change and per-transport traffic scenarios separate.
Use the canonical WINBRAT workflow after lease and preflight; on failure
restore and verify the original install and settings before releasing it.

The local fixture kit is retained in task scratch. Its generator passed an
offline round-trip check for the subscription selection, fresh cache stamp,
unique synthetic IDs, distinct nonprivileged ports and loopback-only addresses;
invalid and overlapping ports were rejected. The runbook requires the UI to
show both eligible rows before the click, and separates a true rejected probe
from a no-op. WINBRAT was still leased by another job; no native launch,
settings change, or test result was recorded for this case.

On the next attempt the official WINBRAT lease was acquired and the machine
identity matched. Read-only preflight found eight logical CPUs, 1% load,
12,655 MiB available RAM, no pagefile use, 26.15 GiB free, no conflicting job,
and no product process, service, TUN or named firewall rule. The three chosen
fixture ports had no listener. The WinRM service was stopped and the verifier
endpoint did not answer; no credential marker was found in the checked
locations. The canonical scenario stopped before staging or changing settings.
No remoting service was changed and no bypass was used. The lease was released
and the hypervisor confirmed WINBRAT stopped. Retry only after the approved
verifier endpoint and usable credentials are restored.

### Transport evidence carry-forward

Compared the older `8f60c946` Windows loopback receipt with `b7d343b1`.
All 12 parser, outbound-generation, and verifier files in the scoped
comparison are unchanged, and the Windows sing-box executable in the
hash-verified package has the same SHA-256. The old receipt records all
12 HTTPS/UDP combinations and failed traffic after the relays were stopped.
The exact-head hosted TRX adds the four native schema cases, four TrustTunnel
and Mieru traffic cases, and the owned HTTPS and STUN probe loopback cases.
This supports the shared parser and generated configurations. It does not
transfer the old runtime pass to the new commit or exercise the changed
startup/ownership code, TUN routing, Android's embedded library, or public
egress for each of the four imports. The historical Hysteria2 case started
both relays; it does not prove traffic survives a disabled hopping port.

The Linux worker was leased for a possible exact replay. The preferred SSH
path timed out; the hypervisor confirmed the current LAN route and SSH
accepted the pre-existing host key there. Read-only preflight found four
CPUs, load 0.13/0.10/0.04, 11,520,096 KiB available RAM, no swap use or
conflicting job, and only 727,836 KiB free disk. The pinned .NET SDK was
absent. No build, SDK install, cleanup of shared data, or test was attempted.
The worker was released and confirmed stopped.

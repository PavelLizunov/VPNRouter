# Wave 4C core networking and Android P2 fixes

## Why

Generated tunnels and imports must honor the requested routing and address
families. Android must admit a verified connection on the network that was
probed and identify the full effect of its UID-based app policy.

## What and how

Use the assigned base a0d1d70257f4b6b9ad9d60833aa17928042a840e. Align
generated TUN and DNS families with leak validation. Mirror explicit domain
routing into split DNS. Reject WireGuard profiles and Hysteria2 hop
intervals the model cannot represent. Bind Android verification to network
identity through start admission, map DNS preference into generated config,
and expose shared-UID effects. Add cross-platform regression tests.

Keep unrelated applications, packaging, workflows, the defect ledger, and
the assigned parallel Android files outside this change. Preserve IPv4
defaults, existing profile storage, and Android's include/exclude semantics.
Rollback is a revert of the task code commit.

## Verification gates

1. Build pending. Use the PR's Release solution and Android compile jobs.
2. Tests pending. Add focused regressions and use the PR test workflow.
3. Documentation pending. Record scope and outcomes here.
4. Independent review blocked in this worker. The task prohibits delegation.
5. Device verification pending. No local device or workstation build.
6. Characterization not applicable to mechanical splits. These are targeted
   behavior changes. Trace callers and verify emitted config and policy data.

## Outcome

- Generated dual-stack TUNs carry both address families and pass the matching
  DNS strategy to startup validation. Custom domain DNS rules follow route
  order while preserving global query-type rejection and strict DNS.
- WireGuard import accepts one peer with an explicit IPv4 default AllowedIPs.
  Native and share-link Hysteria2 import reject unsupported hop intervals.
- Android dispatch checks the verification handle and generation. Service
  admission rechecks the handle. A changed network can trigger one fresh
  verification for the same Connect command before surfacing an interruption.
- Android DNS preference reaches generated config. The app picker and active
  connection summary report packages affected through a shared UID.
- Added C# regressions across all seven fixes and updated the Android lifecycle
  contract checks. All 25 changed C# files and both Java files passed syntax
  parsing. The scoped diff passed `git diff --check`. The Release build and
  test gates are assigned to the PR workflows. Independent review and device
  behavior have no verification evidence in this worker.

## Final TUN admission follow-up

Review of PR #804 at 188827c0 found that the last network check ran on the
lifecycle executor before libbox invoked the platform callback. The verified
network can change in that interval. Recheck it at the first
VpnService.Builder.establish() boundary and preserve the typed interruption
reason if JNI propagates the callback failure. Keep the existing early
check and later opens of an already admitted session. The existing Android
lifecycle test will pin the ordering. Validate the updated head in hosted
Android compile and test workflows. Revert the follow-up commit to roll back.

The Android callback checks the probed handle immediately before first TUN
establishment, and the lifecycle executor reports network interruption
even when the native API wraps the callback error. Source-order verification
failed on the original code and passed on the patch. Diff validation passed.
Hosted gates and native device exercise remain pending.

# Test workers and resource contract

This is the repository source of truth for VPNRouter worker roles. Homelab documentation remains authoritative for credentials, network topology, hypervisor details, and current connectivity. Always use the trusted aliases below rather than copying volatile LAN endpoints into plans or commands.

## Control plane

### `harness-test`

- Control plane only: coordinates DSH sessions, subagents, and remote worker jobs.
- Never install platform SDKs here to compensate for a missing worker dependency.
- Never run VPNRouter, platform packaging, heavy builds, or mutable VPN/UI scenarios here.
- Lightweight repository inspection and orchestration checks are allowed.

## Verified worker observations

Snapshot as of 2026-12-25. VM capacities come from the hypervisor. Check actual
free resources and the SDK selected by [global.json](../global.json) before each job.

| Alias | Identity and role | Capacity | Tool observations |
|---|---|---|---|
| `windows-worker` | WINBRAT, VM 100, Windows UI and traffic checks | 8 vCPUs, 6 GiB RAM | Git 2.55.0 and a private .NET SDK 10.0.404 worked on 2026-12-23. Check the SDK path in the job session. |
| `linux-worker` | VM 101, Debian build and test worker | 4 vCPUs, 6 GiB RAM | Guest tools were not rechecked on 2026-12-25. Confirm the required SDK before use. |
| `mac-worker` | Apple Silicon Mac mini, macOS 26.5.2 and ARM64 Android emulator | 10 CPUs, 16 GiB RAM | Private .NET 10.0.404 and macOS SDK 26.5 verified on 2026-12-27. The default .NET 8.0.125 is unchanged. |

The fixed post-ship verifier may pin WINBRAT's canonical address and MachineName as a fail-closed identity check. Other worker access details come from the homelab runtime, not this repository.

## macOS release worker

Only the enrolled controller uses the [private release path](release-strategy.md#macos-on-the-private-worker).
Both SSH hops need trusted host keys. The Mac needs an ARM64 private SDK
matching `global.json` under `~/.local/share/vpnrouter-mac/dotnet`,
Apple command line tools and `sandbox-exec`. The worker root must be
owned by the operator with mode 0700. For worker setup, verify Microsoft's
SDK archive against its official SHA-512 before extracting. No service,
administrator access, GitHub credentials or changes to the default SDK
are needed. Keep optional NuGet packages in `feed/` and the pinned core
archive in `runtime/` under that root. Use only trusted sources during
setup. Each job reads those inputs and writes to fresh temporary storage.
The core hash is checked even when the archive is local.

The release preflight logs CPU, memory pressure, swap, disk, build jobs
and SDKs. It reserves a single build lock and declines a competing job,
one-minute load at or above 80% of logical CPUs, less than 25% free by
memory pressure or under 6 GiB free on the build volume. These are
worker scheduling thresholds. Recheck them when the toolchain changes.

## Mandatory preflight

Before a build, deployment, package operation, or test scenario:

1. Resolve the requested trusted alias through the homelab tooling.
2. Confirm the exact repository commit SHA to be tested. Never use a shared mutable source tree or an unspecified branch tip.
3. Inspect load and capacity with read-only commands and record the numbers before any compile or test:
   - CPU: load average against the logical CPU count, and whether a `dotnet`, `msbuild`, `java` or `VBCSCompiler` process is already running.
   - Memory: available RAM and swap in use. Run one build at a time on `linux-worker` with no parallel test runs.
   - Disk: free space on the build volume, with headroom for outputs and NuGet/Android caches.
   - Required SDK/tool availability and conflicting jobs.
   Start only when the numbers show clear headroom; otherwise stop and report them.
4. Treat Pulse/Beszel and hypervisor metrics as read-only observations. Do not add host memory and guest memory as though they were separate capacity.
5. Stop before heavy work when the required SDK is absent or free resources are insufficient; report the concrete blocker instead of provisioning or cleaning automatically.

## Execution and mutation limits

- Allow only one mutable VPN/UI/deployment scenario on a worker at a time.
- Do not change VM CPU, RAM, disk allocation, lifecycle, networking, monitoring, firewall topology, or DSH services.
- Do not install SDKs, workloads, package managers, or persistent services unless the owner explicitly authorizes that infrastructure change.
- Do not use the development workstation or `harness-test` as a fallback for WINBRAT verification.
- Do not install SDKs or run builds, packaging or full test runs on the development workstation as a substitute for a worker. A local "does it compile" check counts. If no authorized worker fits, report the blocker or use GitHub CI.
- All install, launch, connect, stop, UIA, and live-log operations for shipped Windows builds go through `tools/brat-verify.ps1`; identity mismatch is a hard stop.

## Cleanup rules

- Always remove artifacts created by the current deployment/test scenario from the exact task-owned paths, including temporary install folders and transient test payloads, on both PASS and FAIL paths.
- Never run broad cache, TEMP, Docker, Cargo, NuGet, package-manager, or system cleanup automatically.
- When capacity is low, first report cleanup candidates with path/category, size, and age. Clean only after explicit owner permission or after a confirmed blocker approval that names the exact targets.
- Never delete credentials, shared caches, unrelated worktrees, logs outside the scenario window, or another job's artifacts.

## Scheduling guidance

Windows, Linux and Omarchy share a sequential pool. Follow the homelab
permanent-worker lease procedure before using a VM. Release it after cleanup.

- `windows-worker`: main worker for Windows verification and, by owner decision on 2026-09-29, for Android builds. Android builds use the private toolchain in `C:\android-build\` (own .NET, JDK 17, Android SDK 36; the shared `C:\dotnet` is not touched), run unsigned on an exact SHA, one job at a time and never during a WINBRAT live scenario. Remove the per-run source checkout afterwards.
  Standard unsigned Windows release packages build in the hosted Windows update
  workflow. WINBRAT remains the live verification worker.
- Post-ship on the `windows-worker`: `tools/post-ship-local.ps1 -Version X.Y.Z-rN` (see the ship skill) runs the deploy and the cold connect cycles on the VM itself. Start it through `Invoke-CimMethod Win32_Process Create` (a process started from an ssh session dies with it) and read the transcript `C:\android-build\post-<version>.log`; the interactive desktop session of the same user must exist (console session).
- `linux-worker`: use only after confirming the required SDK/toolchain and sufficient disk/RAM; keep parallelism conservative.
- `mac-worker`: use only after a fresh disk check; its internal free space is constrained, so do not start heavy builds until dependencies and output headroom are proven. Its external SSD `/Volumes/ssd_512gb/android-build` holds the ARM64 Android 14 emulator (`avd/pixel6-arm34.avd`, `system-images/android-34/google_apis_playstore/arm64-v8a/`) used for signed ARM64-only APK upgrade verification; driving it through T3 Devices (`device_list` / `device_open`) requires **Device hub** and **Agent device access** enabled in T3 `Settings -> Integrations -> Devices` on Mac mini.
- Local workstation Android AVDs (`VPNRouter_Lab_API36_x86_64`, `VPNRouter_API36_x86_64`, `VPNRouter_Stable2513_Upgrade_API36`) are `x86_64` Android 16 emulators for UI/functional runs only — they cannot install ARM64-only release APKs (`pixel6-arm34` on `mac-worker` is the ARM64 target).

# Phase: Windows Desktop Resource and Memory Leak Verification and Fixes (Post-PR #888)

Date: 2026-12-29
Branch: `t3/windows-resource-leak-check`
Baseline tested commit: `aab30142b8bcf4aad6225e27e4f36e5138344959` (`main`, tree identical to verified PR #888 head `1a95a9d150db35072c8d06fb096b558988554078`)
Fix verified on WINBRAT commit: `d093b6541aa96570a530af57436416e270e21546` (then rebased onto `origin/main` `82cfd6eb` with identical C# source and test tree; only `plans/OPEN-DEFECTS.md` and this plan updated)

## Why

The two-cycle WINBRAT check for PR #888 recorded GUI WorkingSet `183.3 -> 200.8 MiB` and handles `775 -> 1032`, which is too short to separate one-time warmup/retention from unbounded per-cycle accumulation. We needed:

1. A real long-duration connect/disconnect series in a single `VPNRouter.App` process on fixed `WINBRAT` (`100.115.182.0`) using only official `tools/brat-verify.ps1` and `tools/brat-stability.ps1`, with post-warmup trend analysis, kernel handle-type breakdown, `.NET 10` managed-heap telemetry, and an end idle soak window.
2. Isolated Windows tests covering UI page unloading (`DeferredPage`), secondary windows, `SimplePage` / `AssistantSetupPanel` / `SubscriptionServerPicker`, list churn and cancellation (`MainWindowViewModel`, `FreeConfigsPageViewModel`), and native Windows resources (`ComFirewallRuleStore`, `EtwProcessMonitor`, `PowerEventListener`, `ClashLogStream`, `ClashSingBoxApi`, `ConfigSanityCheck`, read-only network/TUN diagnostics).
3. Targeted root-cause fixes strictly limited to proven leaks (never suppressing symptoms with forced `GC.Collect`), followed by paired post-fix verification on the same WINBRAT path.

## Pre-change Baseline CI (`aab30142b8bcf4aad6225e27e4f36e5138344959`)

All 5 GitHub Actions workflows / 14 check runs on `aab30142b8bcf4aad6225e27e4f36e5138344959` passed before any plan or code edits:
- `dotnet test` (run `52522101095`): `test`, `build`, `characterization-windows`, `Windows tests (reload|archives|reports|rest)`, `headless-publish`, `headless-contract`, `go-test-windows` — all `success`.
- `Build UI MCP` (`52522101155`), `macOS privileged helper contract` (`52522101185`), `grep placeholder fingerprints` (`52522101141`), `Arch headless package` (`52522101209`) — all `success`.

## Phase 1 Baseline Measurements on WINBRAT (`aab30142b8bcf4aad6225e27e4f36e5138344959`)

- PVE1 VM 100 lease: `vpnrouter-winleak-aab30142-m9k4p2q7` (sequence `503`, released cleanly after baseline restore and 7-file SHA-256 verification).
- `owner-release-journal` record: `44dff8e89ce24c0130bd6ff4cad68aa2ee49f617de13441daacd715e67b25ca0` (`CI-WINLEAK-503-longcycles-aab30142b8`).
- Private sanitized evidence stored outside Git in the local operator state folder (`winleak-aab30142.m9k4p2q7`).

### Worker Preflight Samples (WINBRAT, Baseline Run)
- Prepare (`2026-12-29T12:53:16Z`): 8 vCPU, CPU 8%, free RAM 7588 MB, swap 0 MB, free C: 9 GB, jobs `[]`, lock `false`, SDK `10.0.404`.
- Build (`12:54:56Z`): CPU 0%, free RAM 8709 MB, swap 5 MB, free C: 9 GB, jobs `[]`.
- Live 12-cycle series (`13:02:18Z`): CPU 1%, free RAM 9094 MB, swap 270 MB, free C: 9 GB, jobs `[]`.
- Isolated suite run 2 (`13:25:00Z`): CPU 2%, free RAM 9195 MB, swap 547 MB, free C: 8 GB, jobs `[]`.

### Scenario A: Real 12-Cycle Live Series + 4-Minute Idle Soak (Baseline, Single PID `3284`)
- Package deployed via `brat-verify.ps1 -Action deploy`: `VPNRouter-vperf-aab30142b8bcf4aad6225e27e4f36e5138344959-win.zip` (`sha256: a1a83545906ad816b8206d029c0b19b7ce1c95fbab26aacd8cdb40cde5109afd`, 7/7 files verified).
- Official `brat-stability.ps1 -Mode ColdCycles -Cycles 12`:
  - `12 / 12` cycles passed (`BoundaryProbe`: 12/12 `RouteScope=Tunnel`, HTTP via tunnel, all 5 UDP sizes `20,64,512,1200,1392` via proxy and not direct; `HeldState`: 12/12; `CycleLifecyclePassed`: 12/12; lifecycle errors: `0`; `brat-verify.ps1 -Action logs`: `ok`; total duration `1093s`, GUI CPU `68.89s`).
  - `VPNRouter.App` PID stayed `3284` from deploy through Cycle 12 and 240s idle soak; `sing-box` exited cleanly on every cycle (`CoreCount=0`, `TunState=Absent`; `HeldState` core `Priv 84.8-86.6 MB`, `Handles 473-484`, `Threads 20-22`).
- Checkpoints (`VPNRouter.App` PID `3284`, `.NET 10` EventPipe `System.Runtime` + kernel handle-type breakdown):
  - `pre_series` (30s post-deploy, zero UIA): `WS 139.38 MB`, `Priv 98.68 MB`, `gc-heap 21.26 MB`, `gc-committed 29.62 MB`, `gen2 3.29 MB`, `LOH 12.74 MB`, `timers 1`, `assemblies 79`, `Handles 768`, `Threads 35`, `NonPaged 118.4 KB`.
  - Cycles 1-2 warmup `CleanState`: `brat WS 198.4 -> 204.8 MiB`, `obs Priv 121.85 -> 120.70 MB`, `brat Handles 1028 -> 1048`, `Threads 46 -> 42`.
  - Post-warmup Cycles 3-12 `CleanState` (10 cycles):
    - `brat WorkingSet` slope: `-0.102 MiB/cycle` (`152.9 -> 153.6 MiB`).
    - `obs PrivateBytes` slope: `+0.602 MB/cycle` (`126.18 -> 130.97 MB`; `post_series_0s = 130.93 MB`).
    - `Handles`: 2-cycle sawtooth (`odd ~1065`, `even ~1030`; `brat +1.297/cycle`, `obs +0.515/cycle`), driven by `Event` (`326..354`) and `Thread` (`81..104`) pool worker retirement; non-pool kernel types (`Key=59`, `WaitCompletionPacket=46`, `Mutant=15`, `Section=24`, `Semaphore=51`, `IRTimer=8`, `TpWorkerFactory=4`, `File=124..126`, `EtwRegistration/Type#49=235`) stayed flat from Cycle 1 through Cycle 12.
    - `NonPagedSystemKB`: `154.5 -> 159.7 KB` (`+0.578 KB/cycle`), settling to `157.0 KB` in soak.
  - Post-series 240s idle soak (zero UIA calls):
    - `soak_60s`: `WS 153.79 MB`, `Priv 125.20 MB`, `Handles 1038`, `Threads 34`.
    - `soak_120s`: `WS 124.26 MB`, `Priv 124.86 MB`, `Handles 991`, `Threads 25`.
    - `soak_180s`: `WS 73.96 MB`, `Priv 124.86 MB`, `Handles 987`, `Threads 26`.
    - `soak_240s`: `WS 64.89 MB`, `Priv 120.57 MB`, `gc-heap 17.36 MB`, `gc-committed 32.72 MB`, `gen2 16.72 MB`, `LOH 2.03 MB`, `timers 1`, `assemblies 97`, `Handles 901` (`Event 362->264`, `Thread 101->37`, `EtwRegistration 235->231`), `Threads 24`.

### Scenario B: Isolated UI, List, Cancellation, and Native-Resource Suite on WINBRAT (Baseline)
- **Clean / No leak observed**:
  - `Probe01_DeferredPages_WhileWindowOpen`: all 7 pages (`ApplicationsPage`, `FreeConfigsPage`, `NetworkPage`, `ServersPage`, `SimplePage`, `SubscribePage`, `ToolsPage`) `0/3` alive after `ReleaseInactivePages()` + GC while `MainWindow` remained open.
  - `Probe03_SecondaryWindows`: `AboutWindow` `0/5`, `ConnectionReportsWindow` `0/5`, `BackgroundProbesWindow` `0/5` alive after close (after clearing Avalonia's single last-focused slot).
  - `Probe04_MainVmAndListChurn`: `MainWindowViewModel` `0/10` alive after 2.5s settle + GC; removed `AppGroupViewModel` `0/30` alive; removed `AppItemViewModel` `0/30` alive.
  - `Probe05_FreeConfigsVm`: cancelled search + tab switches + `Dispose()` `0/6` alive.
  - `Probe07_EtwProcessMonitor`: 20 real Windows `VPNRouterETW` start/stop cycles: `handles 615 -> 618 (noGC) -> 615 (GC)`, `threads 30 -> 30`, `privMB 58.95 -> 53.85`, `0/20` alive, session inactive at end.
  - `Probe08_SupportServices50Cycles`: 50 cycles of `PowerEventListener`, `ClashLogStream`, `ClashSingBoxApi`, `ConfigSanityCheck`: `0/50` alive for all four, `privMB 69.80 -> 66.80`, `managedMB 12.47 -> 12.50` (sub-linear `+28` IOCP/socket pool handles from burst loopback connects).
  - `Probe09_ReadOnlyDiagnostics`: 50 cycles of `NetworkInterfaceDetector` + `TunAdapterDiagnostics`: `handles 396 -> 392 (GC)`, `privMB 31.47 -> 23.04`.
- **Proven Leak 1 (`WINLEAK-ASSISTANT-DETACH`)**:
  - `Probe02_SimplePage_And_Assistant`: `caseA` (attach -> open/close picker -> detach): `0/5` alive; `caseB` (`DataContext = vm` set while detached): **`5/5` permanently alive** after 3x full compacting GC; `caseC` (attach -> detach -> `DataContext` changed while detached): **`5/5` permanently alive** after 3x full compacting GC.
  - Root cause: `VPNRouter.App/Views/Pages/AssistantSetupPanel.axaml.cs:49` subscribed unconditionally in `DataContextChanged`, unlike all six peer controls (`SimplePage`, `ServersPage`, `ApplicationsPage`, `SubscribePage`, `SubscriptionLinkEditor`, `SubscriptionServerPicker`), which guard `DataContextChanged` with `if (this.IsAttachedToVisualTree())`.
- **Proven Leak 2 (`WINLEAK-COM-FIREWALL-RCW`)**:
  - `Probe06_ComFirewallRuleStore`: 30 read-only `FindByPrefixes` calls accumulated **`+57.11 MB` PrivateBytes** (`77.18 -> 134.29 MB`, **`+1.90 MB/call`**) while managed heap grew only `+5.19 MB` (`14.41 -> 19.60 MB`), until GC ran at cycle 40.
  - A/B `Probe06b_ComFirewallWithExplicitRelease`: releasing `FWRule`, `Rules`, and `FwPolicy2` RCWs via `Marshal.FinalReleaseComObject` cut 30-call PrivateBytes growth in half (`+57.11 MB -> +30.32 MB`), proving that: (a) unreleased `HNetCfg.FWRule` RCWs accounted for ~0.95 MB/call, and (b) `IEnumerable.GetEnumerator()` / IDispatch `DISPID -4` hid the COM `IEnumVARIANT` firewall snapshot inside `.NET`'s managed `EnumeratorViewOfEnumVariant` wrapper for the remaining ~0.95 MB/call.

## What and How

1. **`VPNRouter.App/Views/Pages/AssistantSetupPanel.axaml.cs`**:
   - Guarded `DataContextChanged` with `if (this.IsAttachedToVisualTree()) BindViewModel(DataContext as MainWindowViewModel);`, matching all six peer controls.
2. **`VPNRouter.Core/Services/ComFirewallRuleStore.cs` & `VPNRouter.Core/Services/FirewallManager.cs`**:
   - Extended `IFirewallRuleStore : IDisposable` and implemented idempotent `Dispose()` in `ComFirewallRuleStore` releasing `_policy` via `Marshal.FinalReleaseComObject`.
   - Added exact `netfw.idl` vtable interface `INetFwRulesDual` (`IID 9C4C6277-5027-441E-AFAE-CA1F542DA009`, `ComInterfaceType.InterfaceIsDual`) to call `get__NewEnum` directly and obtain the raw COM `IEnumVARIANT` firewall policy snapshot (with safe `IEnumerator` fallback), releasing every `HNetCfg.FWRule`, `IEnumVARIANT`, and `Rules` RCW deterministically in `finally` across `AddOutboundBlockRule`, `AddRule`, `Describe`, `SetEnabled`, `Remove`, and `FindByPrefixes`.
   - Disposed `_store` in `FirewallManager.Dispose()` (after `DeleteAllRules()`), on COM fallback catches, and via `using var store = TryStaticStore(log)` in `EnableDnsLockdownAsync` and `DisableDnsLockdownAsync`.
3. **Tests (`VPNRouter.Tests/`)**:
   - Updated `FirewallManagerRuleStoreTests` and `FirewallDnsLockdownSpecTests` for `IFirewallRuleStore : IDisposable`.
   - Added `VPNRouter.Tests/WindowsResourceLeakRegressionTests.cs` covering detached `AssistantSetupPanel` collection (pre-attach + post-detach + attached positive control), `FirewallManager` dispose order and COM fallback disposal, and 50-call Windows `ComFirewallRuleStore` direct `IEnumVARIANT` enumeration + bounded PrivateBytes without forced GC.

## Risk and Rollback

- Risk: Low. `AssistantSetupPanel` matches all peer visual-tree guards. `ComFirewallRuleStore` preserves rule semantics, COM error propagation (`Marshal.ThrowExceptionForHR`), and `netsh` fallback while deterministically releasing private COM wrappers.
- Rollback: Revert the PR commit (`git revert <sha>`); no settings schema, migration, or installer changes.

## Verification Gates

1. Release build on Windows (`WINBRAT`, SDK `10.0.404`), zero errors — PASSED (`d093b654`).
2. Focused tests on `WINBRAT` (`WindowsResourceLeakRegressionTests`, `AssistantSetupPanelTests`, `FirewallManagerRuleStoreTests`, `FirewallDnsLockdownSpecTests`, `DeferredPageMemoryTests`, `DeepOptimizationRegressionTests`, `SingBoxManagerProcessExitLeakTests`) — PASSED (`69 / 69` passed, `0` failed, `0` skipped on `d093b654`) plus full GitHub PR CI on exact PR head SHA.
3. Paired post-fix 12-cycle live stability series + 4-minute idle soak on `WINBRAT` using official `tools/brat-verify.ps1` and `tools/brat-stability.ps1` — PASSED (`d093b654`, `12/12` HTTP+UDP probes, `0` errors, single GUI PID `1780`, baseline `v2.54.1-r3` restored and 7/7 files SHA-256 verified, VM 100 released).
4. Solo correctness/test/security self-review on the exact diff (no subagents or other models per task rules; single-model review scope recorded explicitly).
5. Plan Outcome and `plans/OPEN-DEFECTS.md` updated with paired results and zero home-folder paths.
6. No secrets, raw configs, live screenshots, or user logs in Git, plans, or PR.

## Outcome

### Files Changed
- `VPNRouter.App/Views/Pages/AssistantSetupPanel.axaml.cs` (+4/-1)
- `VPNRouter.Core/Services/ComFirewallRuleStore.cs` (+234/-35)
- `VPNRouter.Core/Services/FirewallManager.cs` (+22/-7)
- `VPNRouter.Tests/FirewallDnsLockdownSpecTests.cs` (+1/-1)
- `VPNRouter.Tests/FirewallManagerRuleStoreTests.cs` (+6/-1)
- `VPNRouter.Tests/WindowsResourceLeakRegressionTests.cs` (new, +226)
- `plans/OPEN-DEFECTS.md` (+2 resolved entries)
- `plans/phase-windows-resource-leaks-2026-12-29.md` (this brief and outcome)

### Post-Fix WINBRAT Preflight & Verification (`d093b6541aa96570a530af57436416e270e21546`)
- PVE1 VM 100 lease: `vpnrouter-winleak-58c1c5a3-x7v3r9n2` (sequence `505`, restored to `v2.54.1-r3` with 7/7 SHA-256 verification and `gui=1, core=0, tun=Absent`, temporary artifacts and private dir removed, VM 100 released).
- `owner-release-journal` record: `09bd977d3efffb2ec76b13d2831af754424a4ea78b9f154c87b3b7f9a1270d0b` (`VPNRouter-vperf-d093b6541aa96570a530af57436416e270e21546-win.zip`, `sha256: dd120a580efcea3671ad88b730e03ccec8ba91cc5b2c09a32df1b80810f2bc12`).
- Preflight before focused tests (`13:41:01Z`): 8 vCPU, CPU 1%, free RAM 9185 MB, swap 317 MB, free C: 8 GB, jobs `[]`, SDK `10.0.404`.
- Preflight before live build (`13:44:43Z`): CPU 1%, free RAM 9312 MB, swap 521 MB, free C: 9 GB, jobs `[]`.
- Preflight before live 12-cycle run (`13:46:49Z`): CPU 0%, free RAM 9344 MB, swap 521 MB, free C: 9 GB, jobs `[]`.

### Paired Comparison: Synthetic Isolated Suite (`aab30142` vs `d093b654`)
- `AssistantSetupPanel` detached retention (`Probe02`):
  - `caseB` (pre-attach `DataContext`): `5/5` alive -> **`0/5` alive**.
  - `caseC` (post-detach `DataContext`): `5/5` alive -> **`0/5` alive**.
- `ComFirewallRuleStore` 50 read-only enumerations without forced GC (`Probe06`):
  - Baseline `aab30142`: `77.18 -> 134.29 MB` peak at cycle 30 (**`+57.11 MB`**, `+1.90 MB/call`), `102.36 MB` at cycle 50 (`+25.18 MB`), `77.41 MB` after GC.
  - Fix `d093b654`: `83.58 -> 83.04 -> 73.61 -> 76.58 -> 77.92 -> 66.07 MB` (**`<= 0 MB` net growth**, `-17.51 MB` vs post-warmup), `63.16 MB` after GC; `LastEnumerationUsedDirectEnumVariant == true`.
- Focused test slice (`d093b654`): `69 / 69` passed (`WindowsResourceLeakRegressionTests` 4/4, `AssistantSetupPanelTests`, `FirewallManagerRuleStoreTests`, `FirewallDnsLockdownSpecTests`, `DeferredPageMemoryTests`, `DeepOptimizationRegressionTests`, `SingBoxManagerProcessExitLeakTests`).

### Paired Comparison: Live 12-Cycle WINBRAT Series + 4-Minute Idle Soak (`aab30142` vs `d093b654`)

| Metric (single GUI process) | Baseline `aab30142` (PID 3284) | Fix `d093b654` (PID 1780) | Interpretation |
| --- | --- | --- | --- |
| Cycles / HTTP+5 UDP probes / errors | `12/12`, `12/12`, `0` errors (`1093s`) | `12/12`, `12/12`, `0` errors (`1096s`) | Identical pass & duration, clean `sing-box` teardown |
| `PrivateBytes` `pre_series` | `98.68 MB` | `96.68 MB` | Cold post-deploy baseline |
| `PrivateBytes` cyc 3 -> cyc 12 slope | `+0.602 MB/cyc` (`126.18 -> 130.97 MB`) | **`+0.127 MB/cyc`** (`121.42 -> 122.64 MB`) | ~5x flatter; COM backlog eliminated |
| `PrivateBytes` `post_series_0s` | `130.93 MB` | **`120.10 MB`** (`-10.83 MB`) | No +10 MB deferred COM buildup |
| `PrivateBytes` `soak_240s` | `120.57 MB` (`-10.36 MB` drop in soak) | `119.99 MB` (`119.93-120.02 MB` flat) | Reached steady state immediately on disconnect |
| `WorkingSet` `post_series_0s` -> `soak_240s` | `147.52 -> 64.89 MB` | `137.05 -> 40.75 MB` | Clean working-set trim in idle |
| Managed `gc-committed` (`pre -> post0s -> 240s`) | `29.62 -> 39.26 -> 32.72 MB` | `29.43 -> 36.53 -> 36.53 MB` | Stable; `gen2=14.91 MB`, `loh=3.28 MB` unchanged in soak |
| `active-timer-count` / `assembly-count` | `1` / `79 -> 97` | `1` / `79 -> 97` | Zero timer leak; +18 lazy assemblies once |
| `Handles` (`pre -> post0s -> 240s`) | `768 -> 1080 -> 901` | `766 -> 1038 -> 952` | One-time Cyc-1 warmup + draining `Event`/`Thread` pool |
| Non-pool kernel handles (`Key/Wait/Mutant/Sec/Sem/File/ETW`) | Flat Cyc 1-12 (`59/46/15/24/51/124/231`) | Flat Cyc 1-12 (`59/46/15/24/51/124/231`) | Zero accumulation in non-pool kernel object types |
| `Threads` (`pre -> post0s -> 240s`) | `35 -> 40 -> 24` | `35 -> 39 -> 26` | Bounded; returns below initial startup count in soak |
| `NonPagedSystemKB` (`cyc 3 -> cyc 12 -> 240s`) | `154.5 -> 159.7 -> 157.0 KB` (`+0.578 KB/cyc`) | `157.2 -> 162.4 -> 160.0 KB` (`+0.592 KB/cyc`) | Small residual (~250 B/cyc after soak); monitor if multi-hour runs occur |

### Review, Limitations, and Caveats
- **Review**: Solo correctness/test/security self-review completed (single-model review per task scope, no subagents). Verified `Marshal.ThrowExceptionForHR` preserves COM error propagation into `netsh` fallback, `finally` blocks release every `FWRule`, `IEnumVARIANT`, `Rules`, and `CoTaskMem` buffer on normal exit, early break (`Describe`), and exception paths, and `AssistantSetupPanel` remains fully responsive when attached.
- **Limitations**:
  - A 12-cycle (~18 min) series plus 4-minute idle soak in Simple mode cannot rule out leaks in unexercised UI workflows, multi-hour connected soaks, or rare error-recovery paths.
  - The passive observer ran in SSH Session 0, where Windows Session 0 isolation returns `0` for cross-session `EnumWindows`/`GetGuiResources` on the Session 1 GUI process; interactive window state was instead verified every cycle via Session 1 UIA `Inspect`/`Invoke` inside `tools/brat-stability.ps1`.
  - `NonPagedSystemKB` showed a small `+0.58..+0.59 KB/cycle` rise across Cycles 3-12 in both baseline and fix, partially dropping during the 4-minute soak (~2.5-2.8 KB residual over 10 cycles); this is too small over 12 cycles to distinguish bounded Windows kernel pool/UIA accounting from a tiny sub-KB retention.
  - `Probe08_SupportServices50Cycles` showed sub-linear `+28` IOCP/socket pool handles during burst refused loopback connects; live 12-cycle handle-type breakdown confirmed `IoCompletion`, `File`, and `ALPC Port` remained flat across real cycles.

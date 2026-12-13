# Super-strict mode

Task brief and implementation plan for Standard (`origin/main` at `b5d101ba`), structured for parity port to Corp (`origin/business`). Covers Core, Desktop (Windows, macOS, Linux), Omarchy Headless + Arch packaging, Windows Service, CLI, and Android. Existing installations start with `super_strict_mode: false`.

## Why

On Omarchy, `store.epicgames.com` showed a Russian IP with Full Traffic and "Strict Routing" enabled because `category-games -> direct` matched inside sing-box before `route.final`. Adding a higher-priority `proxy` rule routed Epic through the VPN.

Source audit at `b5d101ba` also exposed critical existing gaps that the initial stale-branch draft (`c344b444`, 64 commits behind `origin/main`) missed:

1. `TunSettings.StrictRoute` (`strictRoute` in Headless `SettingsFeature`) is hardcoded to `false` in [ConfigGenerator.cs](../VPNRouter.Core/Services/ConfigGenerator.cs), [CustomConfigInjector.Compat.cs](../VPNRouter.Core/Services/CustomConfigInjector.Compat.cs), and [AndroidConfigBuilder.cs](../VPNRouter.Android/AndroidConfigBuilder.cs), and rejected by [LeakProtection.cs](../VPNRouter.Core/Services/LeakProtection.cs). Meanwhile `AppConfig.StrictMode` only changes `HealthMonitor` check interval from 30s to 5s.
2. [LinuxFirewallManager.cs](../VPNRouter.Core/Platform/Linux/LinuxFirewallManager.cs) and [MacFirewallManager.cs](../VPNRouter.Core/Platform/macOS/MacFirewallManager.cs) are crash-only kill-switches without TUN allow rules (`oifname "VPNRouter-TUN"` / `on utun99`), allow broad LAN CIDRs and whole server IPs, and delete their rules on `DisableBlockRules()`/`Dispose()`/`CleanupOrphanedRules()`. Linux only hooks host `output` (missing `forward` and L2 `bridge` for Docker/VMs), and macOS `validate_pf_rules()` in [vpnrouter-privileged.c](../packaging/macos/vpnrouter-privileged.c) rejects TUN and port/protocol-scoped rules.
3. Windows [FirewallManager.cs](../VPNRouter.Core/Services/FirewallManager.cs) is per-process `netsh`/COM only (`_ = isFullTunnel;`) with no host-wide WFP or IP-forwarding enforcement for WSL2/Docker Desktop/Hyper-V.
4. [ConfigGenerator.Dns.cs](../VPNRouter.Core/Services/ConfigGenerator.Dns.cs) sets `vpn-dns` `domain_resolver: "local-dns"` and switches `BlockAds` to hostname `dns.adguard-dns.com`, while [ConfigGenerator.Route.cs](../VPNRouter.Core/Services/ConfigGenerator.Route.cs) sets `default_domain_resolver: "local-dns"` (`dns-direct` -> `8.8.8.8`) and `IpIsPrivate = true -> direct`. [TunSettings.cs](../VPNRouter.Core/Models/TunSettings.cs) unconditionally excludes RFC1918/link-local/ULA and auto-detected WG subnets from TUN.
5. [HealthMonitor.cs](../VPNRouter.Core/Services/HealthMonitor.cs) has fail-open paths (`StrictDnsFailover` falling back to `local-dns`, lifting `DnsLeakLockdown` on crash, and regenerating with `ValidationMode.Advisory`).
6. [ConfigGenerator.Rules.cs](../VPNRouter.Core/Services/ConfigGenerator.Rules.cs) can evaluate custom `proxy` rules ahead of `BlockAds` or later `block` rules, and silently skips missing `BlockAds` rule-sets when `onMissingRuleSet` is null.
7. On Android, [VpnRouterService.java](../VPNRouter.Android/VpnRouterService.java) applies per-app include/exclude filters in `establishTun` and excludes `getPackageName()`, allowing VPNRouter's own background HTTP requests and `AndroidDeepVerifyBox` to bypass the TUN; `VpnService.isAlwaysOn()` and `isLockdownEnabled()` (API 29+) are only queryable on a live service instance.

## What

Add an independent toggle **Super-strict mode** (`app.super_strict_mode`, default `false`):

- Forces full-tunnel VPN routing for all served apps/devices while preserving user's saved `routing_mode`, `bypass_russian_traffic`, `custom_rules`, `resolve_lan_via_system_dns`, `route_exclude_address`, and per-app lists untouched.
- Ignores all `direct` rules (including `category-games -> direct`), RU/country geo-bypass, LAN exceptions, and per-app exclusions.
- Preserves all blocking rules (`block` custom rules, `block_ads`, managed blocks) with strict deny-before-allow precedence and fail-closed missing rule-set behavior.
- Enforces DNS, IPv4, IPv6, and UDP under the same policy: zero `direct`/`dns-direct` outbounds, tunnel-only DNS with IP-literal or tunnel-bootstrapped resolver, LAN/private/multicast rejected, unsupported IPv6 and TCP-only UDP rejected.
- Installs a persistent, verified OS-level always-on guard before startup that allows only loopback, the owned TUN (family-gated), minimal DHCP/NDP link control, and exact first-hop `(IP, port, protocol)` VPN endpoints. Blocks all other host output, pre-existing direct flows, and forwarded/bridged guest traffic (Docker/VMs). Keeps blocking during startup, crash, reconnect, failed Apply, manual Stop, UI/shell exit, and reboot until Super-strict mode is explicitly turned off.
- Surfaces truthful status (`Protected`, `Network blocked`, or activation/unverified failure when OS protection cannot be confirmed) across Desktop UI, Headless (Omarchy), CLI, Windows Service, and Android (requiring API 29+ verified Always-on + Lockdown).
- Turning Super-strict mode off restores all saved rules and exclusions verbatim and releases only VPNRouter-owned guard rules.

## How

1. **Core Policy & Config Compilation (`VPNRouter.Core`)**:
   - Add `AppConfig.SuperStrictMode` (`super_strict_mode`), `SuperStrictPolicy`, `SuperStrictState`, and structured first-hop `FirewallEndpoint` extraction + hostname IP pinning (preserving TLS SNI and transport Host headers).
   - Update `ConfigGenerator` (`.cs`, `.Route.cs`, `.Rules.cs`, `.Dns.cs`, `.Outbounds.cs`), `CustomConfigInjector` (new `.SuperStrict.cs` graph compiler/validator), `LeakProtection`, and `ConfigPipeline` (strict-only validation).
   - Update `VpnEngine`, `StartupPipeline`, `HealthMonitor`, `WindowsDnsHardening`, and `VpnEngine.ProfileSources` (fingerprint, no fail-open, persistent guard across Stop/crash/restart/failed Apply, explicit release on disable).
2. **OS-Level Persistent Guards**:
   - Extend `IFirewallManager` with `ISuperStrictFirewall` (`ApplySuperStrict`, `VerifySuperStrictActive`, `ReleaseSuperStrict`, `SupportsSuperStrict`).
   - **Linux / Omarchy**: dedicated `table inet vpnrouter_ss` (`input`, `output`, `forward` policy drop, TUN allow, scoped first-hop endpoints, minimal DHCP/NDP) + `table bridge vpnrouter_ss_br` (`forward` policy drop blocking L2 bridged VM bypass while permitting NAT Docker/VM via `inet forward` into TUN); boot persistence unit & helper in `packaging/arch/`.
   - **Windows**: `WindowsSuperStrictWfpGuard` using `fwpuclnt.dll` persistent transactional WFP provider/sublayer (`ALE_AUTH_CONNECT_V4/V6`, `OUTBOUND_IPPACKET_V4/V6`, `IPFORWARD_V4/V6` for WSL2/Docker/Hyper-V NAT, `sing-box.exe` AppId + first-hop endpoint scoping, TUN LUID allow) + `VPNRouter.Service` startup/reload orchestration.
   - **macOS**: extend `packaging/macos/vpnrouter-privileged.c` `validate_pf_rules()` for `utun99`, scoped `(proto, ip, port)` endpoints, and minimal DHCP/NDP; implement `ISuperStrictFirewall` in `MacFirewallManager` + C contract tests.
   - **Android**: `AndroidStorage`, `AndroidConfigBuilder` (strict LeakProtection enforcement), `VpnRouterService.java` (ignore per-app filter in Super-strict, API 29+ `isAlwaysOn()` + `isLockdownEnabled()` check, capture `0.0.0.0/0` + `::/0`), guard own underlay HTTP/DeepVerify requests, and Android Network settings UI + VPN Settings shortcut.
3. **Surfaces**:
   - Bilingual localization (`Strings.cs`), Desktop `NetworkPage.axaml` + `MainWindowViewModel.*`, Headless `SettingsFeature.cs` + `RouterSession.cs` + `PlatformCapabilityVerifier.cs`, CLI `StartCommand`/`StopCommand`/`StatusCommand`/`CleanupCommand`, Windows Service `VPNRouterService.cs`.
   - Note: the separate `omarchy-vpnrouter` QML plugin repository is outside this repository; `VPNRouter.Headless` exposes the full protocol contract (`superStrictMode`, `superStrictState`, `superStrictSupported`) for it. Corp (`origin/business`) follow-up ports the identical Core/platform contract with `BusinessPolicySnapshot` deny preservation.

## Risks and rollback

- A firewall ruleset bug can strand a host offline if first-hop endpoints or TUN interface matching is wrong. Mitigate via atomic transactions, dedicated VPNRouter-owned table/provider/anchor, strict unit/contract tests, and explicit privileged recovery via `VPNRouter.CLI cleanup` / `nft delete table inet vpnrouter_ss` / WFP provider removal / macOS `pf-recover`.
- Rollback: revert PR commit(s) on branch; default `super_strict_mode: false` ensures zero behavior change for existing users when disabled.

## Six tailored gates

1. **Release build (zero errors)**: exact-SHA GitHub CI (`test.yml` Linux + Windows Release build, `android-compile.yml` Release APK, `macos-privileged.yml` `clang -Werror`, `arch-headless.yml`).
2. **Focused + full automated test suites**: `VPNRouter.Tests` (including new Super-strict policy/custom-config/firewall/lifecycle tests), `VPNRouter.Headless.Tests`, `packaging/macos/tests/contract-tests.c`, `packaging/arch/tests/`.
3. **Acceptance contract verification**: automated tests proving `category-games -> direct` routes via `proxy` in Super-strict, proxy/block overlap denies in both orders, LAN/IPv6/UDP/DNS fail closed, tunnel drop keeps OS guard armed with zero physical leak rules, and disable restores `category-games -> direct`.
4. **Adversarial bug-hunt audit**: correctness, security, and test-coverage review across every modified file before finalizing PR.
5. **Documentation & outcome**: update `plans/phase-super-strict-mode-2026-12-13.md` Outcome and `plans/OPEN-DEFECTS.md` with exact SHA and observed CI results.
6. **Live installed dataplane / UI verification (deferred gate)**: WINBRAT installed scenario, physical-capture Epic/Docker/VM bridged/NAT matrix, and Android device Always-on/Lockdown testing require prepared workers and an installed test build.

## Outcome

Standard implementation in [PR #812](https://github.com/PavelLizunov/VPNRouter/pull/812), based on `b5d101ba`. At `b21fd78f`, four checks passed and six failed. The .NET build stopped on Headless CS0103 errors and the Android lifecycle check rejected the missing callback forwarding contract.

The repair restores the callbacks and Headless APIs, checks rollback and release results, protects startup before preparing a candidate, and prevents an old Android tunnel from being reported as strict. Linux installs host and bridge filters together and checks both. Transport sockets use the same mark as the endpoint allow rules. The Windows change corrects WFP types and layer conditions and rejects an unavailable application identity. Custom DNS denies precede interception. Tests cover both orders of the Epic block and games proxy, port 53, lost bridge enforcement, and rejected release while disconnected.

Local source checks passed for whitespace, NetworkPage XML parsing, four JSON fixtures and both Android callback call sites. Hosted build and runtime verification remain pending. No installed Epic IP, mid-request disconnect, DNS capture, Docker or VM result is claimed. Follow-up work includes Arch boot policy, uncached first-hop resolution, macOS PF verification, and the separate Corp port to `business`.

Android CI on `2fede7e9` reached the C# compiler and failed on CS0104 in AndroidApp.UiBindings.cs. The new VPN settings button now names Avalonia.Controls.Button explicitly, matching the other two controls wired to OnReliabilityAlwaysOnClicked. Source checks found no further ambiguous button or checkbox constructions in that file. Release APK verification awaits the next hosted build.

Linux CI at `993b0586` ran 5,821 tests. The TRX recorded 5,702 passes, 118 skips and one failure in `Apply_PausesRecoveryBeforeCapturingReplacementIdentityAndSnapshot`. All 15 SuperStrictModeTests cases passed. The failure concerned the position of policy reconciliation relative to CommitTunnelInfo. The repair verifies the replacement guard before committing the tunnel, reconciles the prior firewall only after commit and restores the prior accepted tunnel if guard release fails. A Windows fake-runtime test covers failed release and successful retry with saved split routing. The original lifecycle assertions remain intact and passed a source-order check. Hosted verification is pending.

## Linux installed guard

All ten hosted checks passed on Standard 4b0354d6 and all sixteen on Corp 9c91fa5d. The former Arch boot unit had no installed rules or activation path. Ship a fixed privileged helper in the Arch and Debian packages. Authorize only that program with no arguments for local administrator groups. Do not grant arbitrary nft access. Accept bounded typed endpoint data, enforce the TUN type, require a root-owned activation record, restore a disconnected policy before networking, keep host and bridge changes atomic, and limit first-hop DNS to dedicated encrypted bootstrap sockets. Preserve normal-mode behavior. Check package byte and mode pinning, hostile input rejection, boot and release, and actual isolated network namespace traffic. Hosted CI follows. External Epic, live Docker and full guest OS evidence remain separate.

The Arch and Debian build paths now install the same isolated Python broker and early systemd unit. A no-argument sudoers rule is limited to wheel on Arch or sudo on Debian. The broker owns the nft policy, boot owner record and live table fingerprint, and limits encrypted first-hop bootstrap to marked root sockets to Cloudflare. Headless restores disconnected protection after obtaining the session leases, checks the live guard for snapshots and retains a recovery toggle after a failed release. The Arch workflow builds and checks the PR head package on same-repository packaging changes. Standalone Linux archives require separately installed helper files.

Verification before push:

- 22 targeted Python guard, package integrity, staging and lifecycle checks passed. Both sudoers variants parsed with visudo. All three changed workflows parsed. Verified the staged unit and sysinit drop-in with systemd-analyze against an isolated root.
- Linux packet checks passed in an unprivileged, isolated user and network namespace with three peer namespaces. An already-open TCP flow stopped carrying data. Host, NAT guest and bridge peer reached a synthetic WAN before activation and after release only. Unmarked UDP failed even at the allowed endpoint. The marked UDP transport worked only at the approved port. IPv4 and IPv6 DNS stayed off the physical route. Host and NAT guest packets reached a real TUN, failed to reach the physical receiver after TUN removal and entered the recreated TUN. Boot policy removed previous endpoint access. Removing the bridge filter failed verification and reapplication repaired it. Release preserved an unrelated NAT table.
- These tests used real nftables, TUN and veth interfaces. No desktop VPN, actual Docker engine, hypervisor guest, machine reboot or external Epic session ran here. Hosted checks and the new Arch artifact are pending.

## Arch installed capability check

At 2e5b26d0 the Arch package built and installed, visudo accepted the shipped grant and the builder's noninteractive helper probe returned ready. The installed snapshot assertion still expected three capabilities, so the new fourth key prevented artifact upload. Keep the exact object comparison, validate the default disabled state and check that hiding the helper makes only the new capability unavailable. Replay the observed response and negative cases locally without launching the installed client. Use the next hosted Arch job for package verification.

The smoke check now expects superStrict separately from connect, requires superStrictMode=false and superStrictState=off on a clean install, and temporarily moves the helper aside in the CI container with restoration in finally. Seven local snapshot contract cases passed using only the observed capability and mode fields, including malformed responses and a missing helper. The scoped whitespace check passed. The next Arch build will exercise the installed package.

## Generated HTTPS and guest bridge verification

All 11 Standard checks passed at fda708b1, including the installed Arch capability and negative probe. The Omarchy bundle at a168806 matches the resulting package byte for byte. Corp passed all 17 checks at 45bac9a1, including its generated HTTPS fixture. Apply the same fixture to Standard's pinned sing-box and compare the Arch manifest dependencies against PKGBUILD. Only the isolated test changes DNS steering to match Headless. The synthetic HTTPS origin must see the proxy source, lose the incomplete response and recover the proxy source after restart.

Also run a real Docker container and QEMU network boot on an isolated bridge in GitHub CI. Verify guest reachability before and after protection and observe attempted guest frames on the protected bridge. Use a private container network with no pre-existing external connectivity. Keep the existing NAT guest and TUN tests. No public Epic session or changes to the workstation network.

The HTTPS harness is identical to Corp 45bac9a1. CI also boots QEMU with an emulated Ethernet NIC and attaches a container made from the Ubuntu static BusyBox package to a test-owned bridge. Packet capture checks the guest and uplink ports for the same source MAC and IP protocol. QEMU coverage is limited to network boot DHCP and Docker coverage to ICMP on this bridge. The separate NAT and TUN fixtures use namespaces.

All 22 scoped Python tests passed including dependency parity. The packet observer passed with a veth stand-in inside a fresh user and network namespace, with delivery before protection and after release, and ingress only during protection. Both Python harnesses and the embedded HTTPS server parsed, as did the workflow YAML and changed shell steps. Actual QEMU, Docker and Standard sing-box execution is pending hosted CI.

## Candidate preparation and routing checkbox

All 11 hosted checks passed on 4c641c6e. The HTTPS run confirmed the generated routing policy, source IP, interrupted response, restart and release. With the same nft helper, the Docker container and QEMU VM transmitted before, during and after blocking. The uplink saw guest traffic only before activation and after release. QEMU exercised DHCP and the container exercised ICMP.

The owner requested merge, a prerelease and a demonstration of the independent checkbox. GitHub requires new checks after the documentation merge on main. Integrate d708e1e1, reconcile earlier findings against the fixes and the hosted results, and capture the Russian routing page at two widths with in-memory settings. Use isolated CI without activating a real guard. Keep the unrelated Android 16 Play Protect investigation open. Check actual layout, the checkbox name, clean merge and the resulting CI. The fallback is to revert the added test and workflow step without touching the saved settings.

The owner explicitly approved an exception for the one remaining P1, Android 16 Play Protect verdicts on previous versions, for v2.52.1-r1 only. Keep the issue open and warn in the prerelease notes. No exception applies to another issue or release. The three previous Super-strict P1 entries describe b21fd78f. Rechecked the corrected activation and rollback handlers, WFP layer and application identity checks, Android active tunnel checks, packaged boot guard and bridge verification against 4c641c6e. Live platform coverage remains limited as stated above.

Added two Russian captures using the real NetworkPage and an in-memory store. Reviewed merge scope, parsed workflow YAML, verified the label and binding against the source and ran git diff --check. Hosted screenshot generation and merge verification follow the push.

## Candidate follow-up after external review

The merged tree d956d194 passed all 10 checks. Draft v2.52.1-r1 has all 18 files but the Ubuntu 26.04 inspection tool setup failed in runs 49100469845 and 49100572545. Keep the tag and draft untouched. The owner approved merging the repair and releasing v2.52.1-r2 with the same narrowly scoped Play Protect exception and warning. Use 7zip-standalone on distributions where 7zip does not provide 7zz. Verify both package layouts and fail closed when the tool remains missing.

The owner authorized one Gemini 4 Neon review. Reproduce the reported cold-start hostname, preflight probe, saved guard, and effective routing state issues against source. Fix those paths without relaxing physical egress. Cover the policy, UI and package contracts, preserve subscriptions and user preferences, and repeat hosted CI before the new tag. Verify Omarchy and Corp in their own repositories or branches. Roll back with a corrective PR, never by retagging. A successful hosted build cannot establish behavior on a physical OS.

Implemented hostname bootstrap for cold starts only. Windows and macOS reserve the socket and verify temporary permissions and restoration. Android uses the HTTPS resolver without a desktop firewall exception. A guard failure cannot fall back to an endpoint cache. The desktop now restores disconnected protection before autostart, shows unverified status until confirmation and uses cached subscription choices without pre-tunnel discovery. New tests exercise failure and rollback, cache isolation and the restored Russian UI. The exact workflow shell fragment passed with stub tools for bundled, split and absent 7zz (exit 0, 0, 1). XML parsing, shared DNS and WFP parity with Corp and git diff checks passed. Full tests and screenshots require the hosted revision. No public Epic or physical platform assertion.

## Language changes with persisted protection

The restored Russian screenshot in Standard run 49103811725 showed the previous English protection message. Both desktop editions stored translated text. Keep state and error codes, translate on read, and test a live language switch without touching the firewall. Verify source bindings and hosted desktop tests.

Verified both expected strings against the locale catalog. Status and error properties now use the current translation on each read. The language refresh already notifies all bindings. Hosted checks pending.

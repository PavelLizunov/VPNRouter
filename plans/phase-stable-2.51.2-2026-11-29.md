# Standard v2.51.2

The owner approved promoting v2.51.2-r2 after verifying the selected-app and slow-stop fixes on Android and the update path on Windows. The release uses the common Standard channel for Android, Windows, macOS and Linux.

## Release

GitHub published v2.51.2 as Latest on 29 November 2026 at 16:50 UTC. The stable and v2.51.2-r2 annotated tags both resolve to `314ca0c7684384feb0c30c37b2579d7007551bce`. The previous stable was v2.51.1. The release contains nine binaries and nine SHA-256 sidecars. The unsigned Windows packaging path was used.

- PR #756 preserves the Android application's saved selection across uninstall and reinstall. VPN startup applies the installed subset of picker exclusions. An empty effective inclusion list still prevents a connection.
- PR #758 keeps the Android status at Disconnecting while the old VPN is retiring. A new Connect can wait for it. If retirement exceeds 30 seconds, the app reports the timeout and clears it when the old session actually closes.

[Published release](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.51.2) · [Per-app fix](https://github.com/PavelLizunov/VPNRouter/pull/756) · [Slow-stop fix](https://github.com/PavelLizunov/VPNRouter/pull/758)

## Candidate verification

- The Android 14 ARM64 emulator reproduced the stuck error on r1 using a controlled Mieru peer. The production-signed r2 APK passed six per-app scenarios with 78 assertions and four slow-close scenarios, including Disconnect and Connect on Home. It upgraded both v2.51.1 and r1 in place. An inherited r1 error cleared on the first Connect.
- On the owner's chosen disposable Windows 11 VM, the real updater took v2.51.1 to r2. Two post-update cold cycles passed, followed by a separate fresh deployment and two more cycles. All accepted cycles verified HTTPS through the proxy and UDP at five packet sizes. Some subscription entries stopped relaying traffic during earlier runs. The successful tests used a verified entry and a temporary guest firewall rule, removed afterwards.
- On a hosted Mac, the published r2 archive passed a standard-user TUN start and stop after helper migration. The helper rejected another launch ID, stopped its own runtime, accepted a repeat stop and released the TUN. DNS and packet-filter state were recovered. The owner's morning incident predated r2 and its exact version is unknown. [macOS package test](https://github.com/PavelLizunov/VPNRouter/actions/runs/46285787745/job/141417985982)

## Stable verification

All 11 prepublication checks passed on the stable tag, including package builds, tests, Windows update integration and release integrity. The Windows visual suite passed 28 of 28 cases. Integrity verified the AppImage hash. Its embedded version was unavailable to the static inspector.

[Exact-tag tests](https://github.com/PavelLizunov/VPNRouter/actions/runs/46284990615) · [Release integrity](https://github.com/PavelLizunov/VPNRouter/actions/runs/46285836755) · [Visual suite](https://github.com/PavelLizunov/VPNRouter/actions/runs/46284980666)

The published Android APK (SHA-256 `3dcb4361decd85acfa5fe37d8eeed0d891719cba1826d23b1d55a571b49f8ee0`) upgraded r2 in place on Android 14 ARM64. The signing certificate, application UID, first-install time and saved selection survived the upgrade. All 12 upgrade checks passed. The per-app suite passed six scenarios and 78 assertions, including the previous stable baseline. Four slow Mieru close scenarios passed on stable. Home accepted Connect 2.50 seconds after Stop, and the new session was observed at 8.73 seconds with at most one VPN in every sample. The reporting Android 17 device supplied diagnostic evidence for the original issue.

On the disposable Windows 11 installation, the updater took r2 to stable. The receipt was consumed, the GUI relaunched and the installed App and Core DLLs matched the public ZIP. All five True Split bundle members matched across the full and update ZIPs. Two cold cycles passed after the update. A separate clean installation from the public ZIP passed two more. Each cycle returned HTTPS 200 through the proxy, proxied UDP at 20, 64, 512, 1200 and 1392 bytes and stopped cleanly. The five-minute scan found zero error patterns in 141 entries. The driver was absent in the guest, so runtime testing exercised the fallback. Two earlier attempts timed out on intermittent subscription relays. The accepted runs used a tested relay and a guest-only firewall rule, removed after the checks. The guest, test mounts, temporary disk and Android emulators were cleaned up.

Across both .NET test jobs, 9,870 tests passed, 133 were skipped and zero failed. The installed Android and Windows runs above exercised the signed APK and published Windows ZIPs. Linux passed the package builds, tests and signed APT delivery. The macOS system runtime test used the published r2 ZIP at the stable source commit. The stable macOS build, DMG hash and Homebrew cask passed their publication checks.

## Distribution

All 18 public asset URLs returned HTTP 200. The Android download page resolves the current ARM64 APK. The Homebrew cask points to the 2.51.2 DMG and matches its SHA-256. The signed APT index advertises 2.51.2 and the downloaded Debian package matches the GitHub asset (`cb1dd01238f56b3b6a3f5b2da2f535f0a4cf5c3754883f2084e75f4fd32abae7`).

Two Pages runs at the stable commit reported success while the public APT site still served 2.51.1. Redeploying from the r1 workflow revision refreshed the site. The packaging and workflow files at that revision match the stable revision. The workflow selected the public Latest stable for the index. The release tag and package digests stayed intact. GitHub was the publication target for this cut.

[Postpublication integrity](https://github.com/PavelLizunov/VPNRouter/actions/runs/46286200769) · [Public APT deployment](https://github.com/PavelLizunov/VPNRouter/actions/runs/46290582528) · [Homebrew update](https://github.com/PavelLizunov/homebrew-vpnrouter/actions/runs/46286213194)

# Stable cut: v2.51.1 from the candidate v2.51.1-r8

Documentation receipt for the already-published stable. This change adds no
product or Android code and performs no release, tag or VM action. It is
independent of the Android 2.51.2 hotfix. Docs base: `origin/main` at `10f25c96`.

## Release identity

- Stable `v2.51.1`, annotated tag object `9a6f9abb`, peeled commit
  `d0bb6283aece8cfbde1ef75b2beacc6a3441a4db`, public, non-prerelease and Latest
  at 2026-11-29 10:20:42 UTC.
- Candidate `v2.51.1-r8` (2026-11-28), annotated tag object `af019f84`, same
  peeled commit. No later candidate was in flight at the cut.
- Exactly 18 assets: 6 Windows, 4 macOS, 6 Linux and 2 Android. The published
  set matches the verified draft by asset ID, size and SHA-256. Both Windows
  ZIPs carry the five True Split files under their expected prefixes.

Public release: [v2.51.1](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.51.1)

## Gates

| Gate | Result | Evidence |
|---|---|---|
| Candidate strict CI | PASS, 13 green, 0 red | `d0bb6283` |
| Prepublication strict CI | PASS, 11 green | [run 46251751741](https://github.com/PavelLizunov/VPNRouter/actions/runs/46251751741) |
| Postpublication strict CI | PASS, 13 green | [run 46251855410, attempt 2](https://github.com/PavelLizunov/VPNRouter/actions/runs/46251855410/attempts/2) |
| 18 assets and sidecars | PASS | [release](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.51.1) |
| Windows packages and transports | PASS | [run 46251003349](https://github.com/PavelLizunov/VPNRouter/actions/runs/46251003349) |
| Linux suite | PASS, 4,822 executed and passed, 0 failed | [run 46251000050](https://github.com/PavelLizunov/VPNRouter/actions/runs/46251000050) |
| Windows visual tests | PASS, 28/28 | [run 46251112775](https://github.com/PavelLizunov/VPNRouter/actions/runs/46251112775) |
| Installed updater and cycles | PASS with the endpoint limit below | external acceptance evidence |
| APT and Pages | PASS | [run 46251855445](https://github.com/PavelLizunov/VPNRouter/actions/runs/46251855445) |
| Homebrew cask | PASS, 2.51.1 and matching DMG hash | [tap run 46251864489](https://github.com/PavelLizunov/homebrew-vpnrouter/actions/runs/46251864489) |
| Open P0/P1 gate | PASS, no waiver | `tools/check-open-p0.ps1` |

The public Linux and Windows transport checks use loopback endpoints. Windows
passed TrustTunnel over HTTP/2 and HTTP/3 and Mieru over TCP and UDP, plus both
generated-config checks. The Linux run records the same four transfers, both
config checks and 67 TurnRelay cases. These are packaging and core-acceptance
results, not production TrustTunnel or Mieru endpoint claims.

The Windows visual run used the exact stable source plus a CI-only workflow
delta and passed all 28 tests, including all three committed baselines.

## Installed acceptance

On the owner-selected Omarchy Windows 11 guest, the real updater installed
`v2.51.1-r8` from `v2.50.5` before the cut and `v2.51.1` from `r8` after
publication. Both runs completed the helper, installed the exact version,
consumed the receipt, relaunched the app and matched the installed App/Core
bytes to the published archives for their respective versions.

Each accepted two-cycle gate passed HTTPS and UDP sizes 20, 64, 512, 1200 and
1392 through the tunnel, with zero error, fatal or unknown-error lifecycle
counts and a clean bounded log scan. Some subscription endpoints stopped
answering at the upstream VLESS layer (`context deadline exceeded`). The
accepted runs used a reachable entry of the same authorized subscription after
independent canonical passes; no updater, provenance, traffic, lifecycle,
receipt or cleanup assertion was relaxed.

## Consumers and cleanup

- The signed APT index was deployed, a stable-tag reindex and one additional
  Pages reindex succeeded, and the public signed `Packages` file lists 2.51.1
  with the tagged DEB hash. The additional reindex ran from the r7 workflow
  ref; its workflow and packaging directory are byte-identical to stable, while
  source, release assets and the stable tag remain bound to `d0bb6283`.
- The Homebrew tap updated its cask to 2.51.1 with the release DMG SHA-256.
- The installer, DEB and APK direct URLs returned HTTP 200.
- The acceptance guest was stopped, both temporary bind mounts were unmounted
  and the disposable copy was removed. The original disk and firmware stat
  matched preflight. No private host, credential, subscription, personal-file or
  raw-log detail is recorded here.

## Platform status

| Platform | Result | Scope |
|---|---|---|
| Windows | PASS | 18-asset packaging, 28/28 visual, local-endpoint transports, installed update and two cycles |
| Linux | PASS, CI and packaging | 4,822 tests and the APT feed; no real-device run |
| macOS | PASS, CI and packaging | DMG/ZIP and Homebrew; no real-device run |
| Android | PASS, CI and packaging | APK asset and download page; no real-device run |

## Limits

- macOS, Linux and Android were not run on real devices; their PASS covers
  packaging, CI and public feed verification only.
- The transport tests prove generated profiles against the released core on
  local endpoints, not against production TrustTunnel or Mieru servers.
- No external mirror publication was requested or performed.
- No README version example was stale: both READMEs use `{version}` placeholders,
  so only `CURRENT_STATE.md` and this receipt changed.

External acceptance evidence is held outside the repository; its evidence hashes
and public run links were rechecked for this receipt.

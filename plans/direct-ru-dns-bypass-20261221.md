# Direct and Russian bypass DNS routing fix

- Date: 2026-12-21
- Branch: `dsh/direct-ru-dns-bypass-20261221`

## Intent

Stop routing DNS for explicitly bypassed (`direct`) custom rules and Russian geo-bypass domains (`vpnrouter-geosite-ru`) through `vpn-dns` (foreign VPN proxy + AdGuard DNS when `block_ads` is enabled). Keep unmatched traffic, `proxy` rules, and Super-strict mode on `vpn-dns`.

## Scope

1. `VPNRouter.Core/Services/ConfigGenerator.Rules.cs`:
   - Route `ApplyCustomRules` `direct` domain/geosite rules and `process_name` custom rules (`direct`/`proxy`/`block`) to `local-dns` / `vpn-dns` / `reject` when `local-dns` exists (Super-strict mode continues to omit `local-dns` and skip non-block custom rules).
   - Route `ApplyGeoBypass` (`vpnrouter-geosite-ru`) DNS rule to `local-dns` when `local-dns` exists instead of hardcoding `vpn-dns`.
2. `VPNRouter.Tests/ConfigGeneratorTests.cs` & `VPNRouter.Tests/CustomRulesV2_30_GeneratorTests.cs`:
   - Update geo-bypass DNS expectations to `local-dns` (`detour: dns-direct`).
   - Add regression tests covering `StrictDns = true` + `BlockAds = true` + `BypassRussianTraffic = true` + custom `direct` domain (`avito.ru, avito.st`) and `process_name` (`yandex_browser`) rules, verifying direct/RU DNS resolves via `local-dns` ahead of `vpnrouter-adblock` while unmatched traffic and `proxy` rules remain on `vpn-dns` and Super-strict remains sealed.

## Verification

- GitHub Actions CI (`dotnet test`, `Android compile check`, `Android split-tunnel leak test`).

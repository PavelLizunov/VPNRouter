# Сборка из исходников

Часть [README VPNRouter](../../../README.ru.md).

## Сборка из исходников

Установите .NET SDK из [`global.json`](../../../global.json). Стандартная сборка solution не собирает Android-приложение. Для Android также нужны workload, Android SDK, JDK и локальные нативные библиотеки; см. [инструкцию сборки Android](../../../VPNRouter.Android/AGENTS.md).

```bash
git clone https://github.com/PavelLizunov/VPNRouter.git
cd VPNRouter
dotnet build VPNRouter.sln
dotnet run --project VPNRouter.App
```

Release-сборка + упаковка:

```powershell
# Windows (PowerShell) — производит full + update ZIP'ы + их .sha256
powershell -ExecutionPolicy Bypass -File build.ps1 -Version "{version}"
```

```bash
# macOS DMG — запускается на любом Mac с .NET 10 SDK
./build-mac.sh {version}
```

```bash
# Linux — .deb + .AppImage + .tar.gz через тот же GitHub Actions pipeline
# локально: dotnet publish -c Release -r linux-x64 --self-contained -o out/
```

[Команда подготовки релиза](../../release-strategy.md) создаёт черновик и параллельно запускает сборки Standard для Windows, macOS, Linux и Android и сборки Corp для Windows, macOS и Linux в GitHub Actions по точному тегу. Задание Windows собирает неподписанный установщик и проверяет ZIP обновления. Для подписи Windows используется [SignPath](../../code-signing-signpath-runbook.md). Владелец разрешает публикацию после сборок, тестов и проверки всех 24 файлов. Кандидаты остаются prerelease, а стабильные релизы обновляют APT и Homebrew. См. [актуальную матрицу платформ](../../../CURRENT_STATE.md).

## Каналы распространения Android

По умолчанию Android-сборка создаёт GitHub APK с обновлениями в приложении.
Чтобы собрать Play App Bundle, используйте подготовленный Android-воркер
с тем же SDK и библиотекой `VPNRouter.Android/Lib/libbox.aar`.

```bash
dotnet build VPNRouter.Android/VPNRouter.Android.csproj -c Release \
  -p:RuntimeIdentifier=android-arm64 -p:VpnRouterDistribution=Play
```

Play-сборка использует каталоги `bin/Play/` и `obj/Play/` внутри Android-проекта.
Для этого канала доступны только Release и Android arm64. Из сборки исключены
тестовый приёмник и механизм обновления приложения. Оба канала используют
`com.ninitux.vpnrouter`, одинаковые правила вычисления версии и FileProvider
для отправки диагностических ZIP-архивов.

Перед отправкой в Play нужно проверить Play App Signing и совместимость
обновлений, видимость пакетов, заметное уведомление об использовании VPN
и явное согласие, шифрование до конечной точки туннеля для всех допустимых
конфигураций, включая произвольный импорт, работу на устройстве со страницами
16 КБ и сведения об организации, приватности и аккаунте.
[План проверки](../../../plans/phase-android-google-play-2026-12-12.md#verification).

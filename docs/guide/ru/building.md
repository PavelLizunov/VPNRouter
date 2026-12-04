# Сборка из исходников

Часть [README VPNRouter](../../../README.ru.md).

## Сборка из исходников

Установите .NET SDK из [`global.json`](../../../global.json) (10.0.301, с разрешённым переходом на новые патчи). Стандартная сборка solution не собирает Android-приложение. Для Android также нужны workload, Android SDK, JDK и локальные нативные библиотеки; см. [инструкцию сборки Android](../../../VPNRouter.Android/AGENTS.md).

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

**macOS (DMG)**, **Linux** (.deb/.AppImage/.tar.gz) и **Android ARM64 APK** собирались автоматически через GitHub Actions на каждый `v*` push тега. Эти workflow удалены из этой ветки вместе с сокращением дерева; восстановите их из Git (`git show b3091884:.github/workflows/`), прежде чем рассчитывать на автоматическую сборку. Локальная сборка **Windows** — `build.ps1`. Актуальная матрица сборки и платформ — [`CURRENT_STATE.md`](../../../CURRENT_STATE.md).

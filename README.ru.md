<p align="center">
  <img src="VPNRouter.App/Assets/penguin_logo.png" width="96" alt="VPNRouter logo"/>
</p>

<h1 align="center">VPNRouter</h1>
<p align="center"><b>Virtual Penguin Network</b> — split-tunnel VPN-роутер: вы выбираете, какие приложения идут через VPN. Windows, macOS, Linux и Android.</p>

<p align="center">
  <a href="README.md">English</a> · <a href="README.ru.md"><b>Русский</b></a>
</p>

<p align="center">
  <b><a href="https://github.com/PavelLizunov/VPNRouter/releases/latest">Скачать последний стабильный релиз</a></b> ·
  <a href="https://github.com/PavelLizunov/VPNRouter/releases">Все релизы, включая экспериментальные сборки</a> ·
  <a href="#установка">Установка</a>
</p>

<p align="center">
  <img src="docs/images/home-connected-dark-ru.png" width="46%" alt="Главный экран VPNRouter: подключено, тёмная тема"/>
  <img src="docs/images/home-ready-light-ru.png" width="46%" alt="Главный экран VPNRouter: готов к подключению, светлая тема"/>
</p>
<p align="center"><sub>Примеры интерфейса VPNRouter для Windows с вымышленными серверами и аккаунтами.</sub></p>

<p align="center">
  <a href="https://github.com/PavelLizunov/VPNRouter/releases/latest"><img src="https://img.shields.io/github/v/release/PavelLizunov/VPNRouter?color=7C3AED" alt="Последний стабильный релиз"/></a>
  <a href="https://github.com/PavelLizunov/VPNRouter/releases"><img src="https://img.shields.io/github/downloads/PavelLizunov/VPNRouter/total?color=22C55E" alt="Загрузки"/></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/PavelLizunov/VPNRouter?color=2563EB" alt="Лицензия"/></a>
  <img src="https://img.shields.io/badge/platform-Win%20%7C%20macOS%20%7C%20Linux%20%7C%20Android-lightgrey" alt="Платформы"/>
</p>

[Preview v2.54.1-r4](https://github.com/PavelLizunov/VPNRouter/releases/tag/v2.54.1-r4) · [Release channels](CURRENT_STATE.md#releases)

## Установка

**Windows 10/11 (x64)**, в PowerShell:

```powershell
iwr -useb https://vpn.ninitux.com/install.ps1 | iex
```

Или мастер установки `VPNRouter-Setup-v{version}.exe` из [последнего стабильного релиза](https://github.com/PavelLizunov/VPNRouter/releases/latest). Windows-сборки не подписаны, поэтому сверяйте загрузку с файлом `.sha256` ([почему](docs/guide/ru/privacy-and-trust.md)).

**macOS (Apple Silicon)**:

```bash
brew install --cask pavellizunov/vpnrouter/vpnrouter
```

**Debian, Ubuntu, Mint** (подписанный apt-репозиторий):

```bash
curl -fsSL https://vpn.ninitux.com/install.sh | sudo sh
```

**[Omarchy Quattro (Arch x86_64)](docs/guide/ru/install.md#omarchy-quattro)** · [Linux AppImage](docs/guide/ru/install.md)

**Android 6.0+ (ARM64)**: скачайте `VPNRouter-v{version}-android-arm64.apk` из [последнего стабильного релиза](https://github.com/PavelLizunov/VPNRouter/releases/latest) и установите его вне Google Play. Приложение само предложит обновление.

ZIP, DMG, AppImage, `.deb` и `.tar.gz`, требования и контрольные суммы: [Установка и загрузка](docs/guide/ru/install.md).

## Что делает

Если подписка предлагает два адреса одного сервера VLESS с REALITY или gRPC с TLS, в списке будет один сервер. VPNRouter проверяет, работают ли запросы через VPN по IPv6. Если нет, он использует исходный маршрут, в том числе через входной узел. Переключение между адресами работает и при закреплённом сервере.

- **Маршрутизация по приложениям.** Выберите приложения, которые идут через прокси, или все, кроме них. Работает через TUN-режим [sing-box](https://github.com/SagerNet/sing-box), настраивать прокси в приложениях не нужно.
- **Ваши серверы.** VLESS+Reality или собственный sing-box JSON (TUIC, Hysteria2, Shadowsocks). Подписки сливаются в один пул серверов. Для серверов Hysteria2 из HTTPS-подписки VPNctl приложение при подключении проверяет открытый ключ сервера.
- **Подписки AWG на компьютере.** Если выбранный вручную сервер исчезнет, VPNRouter предложит выбрать другой. Если прежний профиль вернётся до смены выбора, приложение снова его узнает.
- **Проверка серверов.** TCP+TLS-проба в один клик и глубокая проверка (HTTP-запрос и тест скорости на 5 МБ).
- **Для десктопа.** Мастер настройки и диагностики, безопасный откат на предыдущую стабильную версию, интерфейс на русском и английском.
- **Необязательно на Windows.** Обход DPI (Zapret) и Telegram-прокси.
- **Free Configs.** Вкладка с публичными VLESS-точками третьих лиц; успешная проверка не делает оператора надёжным.

Подробнее: [Возможности](docs/guide/ru/features.md).

## Обзор интерфейса

<p align="center">
  <img src="docs/images/tour-ru.webp" width="640" alt="Короткий тур: подключение одной кнопкой и выбор приложений, идущих через VPN"/>
</p>
<p align="center"><sub>Примеры интерфейса для Windows с анимированным курсором.</sub></p>
<p align="center">
  <img src="docs/images/apps-dark-ru.png" width="46%" alt="Экран маршрутизации приложений VPNRouter, выбрана категория Браузеры"/>
</p>

## Документация

- [Возможности](docs/guide/ru/features.md)
- [Установка и загрузка](docs/guide/ru/install.md)
- [Сборка из исходников](docs/guide/ru/building.md)
- [Архитектура и принцип работы](docs/guide/ru/architecture.md)
- [Приватность, доверие и подпись кода](docs/guide/ru/privacy-and-trust.md)
- [Благодарности](docs/guide/ru/credits.md)
- [Текущее состояние сборок и платформ](CURRENT_STATE.md)

Английские версии страниц лежат в [docs/guide](docs/guide/install.md).

## Приватность и доверие

**Автовыбор** может сначала проверить серверы, которые недавно работали у вашего провайдера. Приложение проверит подключение на вашем устройстве. Чтобы получать подсказки, не нужно отправлять отчёты.

**Отчёты о подключении на компьютере и Android выключены по умолчанию.** В Windows есть ещё одна добровольная функция «Помочь проекту». Она проверяет серверы в фоне и тоже выключена по умолчанию.

В меню «Диагностика» или на компьютере в разделе «Настройки → Обновления → Поддержка» можно увидеть, что получит ninitux.com. Для каждой функции нужно отдельное согласие. После запуска обе ждут обновления официальной подписки без перенаправлений. Чтобы остановить отправку отчётов, нажмите на подсвеченную строку и выберите «Выключить отчёты». Для фоновых проверок есть отдельная кнопка «Выкл.». [Как обрабатываются данные](docs/guide/ru/privacy-and-trust.md).

Это VPN-клиент, поэтому перед доверием проверьте код. Отчёты о сбоях остаются на вашем компьютере и никогда не отправляются автоматически. Настройки и сгенерированные конфигурации содержат параметры доступа: не публикуйте их и необработанные логи. SHA256-файлы подтверждают, что загрузка совпадает с хешем, но не кто её опубликовал. О проблемах безопасности сообщайте приватно: см. [SECURITY.md](SECURITY.md).

## Лицензия

[GPL-3.0-or-later](LICENSE) © 2026 Pavel Lizunov. Форки, распространяющие бинарники, должны публиковать свой исходный код под той же лицензией.

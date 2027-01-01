namespace VPNRouter.Core.Localization;

public static partial class Strings
{
    public static string TabTelegram => "Telegram";
    public static string TgProxyDescription => Ru
        ? "MTProto прокси для обхода блокировки Telegram. Работает локально, трафик идёт напрямую к серверам Telegram через WebSocket."
        : "MTProto proxy to bypass Telegram blocking. Runs locally, traffic goes directly to Telegram servers via WebSocket.";
    public static string TgProxySetupHint => Ru
        ? "Вручную в Telegram: Настройки \u2192 Продвинутые \u2192 Тип соединения \u2192 MTProto Proxy"
        : "Manual setup in Telegram: Settings \u2192 Advanced \u2192 Connection type \u2192 MTProto Proxy";
    public static string TgProxyPort => Ru ? "Локальный порт" : "Local port";
    public static string TgProxySecret => Ru ? "Секретный ключ прокси" : "Proxy secret";
    public static string TgProxyLink => Ru ? "Ссылка для подключения:" : "Proxy link:";
    public static string TgProxyCopy => Ru ? "Копировать" : "Copy";
    public static string TgProxyCopied => Ru ? "Скопировано!" : "Copied!";
    public static string TgProxyRegenerate => Ru ? "Заменить ключ…" : "Replace secret…";
    public static string TgProxyStart => Ru ? "Запустить Telegram-прокси" : "Start Telegram proxy";
    public static string TgProxyStop  => Ru ? "Остановить Telegram-прокси" : "Stop Telegram proxy";
    public static string TgProxyOpenInTelegram => Ru ? "Открыть в Telegram" : "Open in Telegram";

    public static string TgProxyStartAndOpen => Ru
        ? "Запустить и открыть Telegram"
        : "Start & open Telegram";
    public static string TgProxySetupOnce => Ru
        ? "1. Нажмите «Запустить и открыть Telegram».\n2. Подтвердите подключение в Telegram. Пока прокси работает, здесь можно открыть ссылку ещё раз."
        : "1. Select “Start & open Telegram”.\n2. Confirm the connection in Telegram. While the proxy is running, you can reopen the link here.";
    public static string TgProxySetupRunning => Ru
        ? "Подтвердите подключение в Telegram. Если окно не появилось, откройте ссылку ещё раз."
        : "Confirm the connection in Telegram. If the prompt did not appear, open the link again.";

    public static string TgProxySetupNoKey => Ru
        ? "Прокси запущен, но ключ для ссылки недоступен. Проверьте ключ на вкладке «Настройки»."
        : "The proxy is running, but the key for the link is unavailable. Check the key on the Settings tab.";
    public static string TgProxyReopenInTelegram => Ru
        ? "Открыть в Telegram повторно"
        : "Reopen in Telegram";

    public static string TgProxyCopySecretA11y => Ru ? "Скопировать ключ прокси в буфер обмена" : "Copy MTProto secret to clipboard";
    public static string TgProxyRegenerateSecretA11y => Ru ? "Создать новый ключ прокси" : "Generate new MTProto secret";

    public static string TgProxyRuntimeBusy => Ru
        ? "Telegram-прокси используется. Остановите его в службе или другом экземпляре VPNRouter и дождитесь завершения обновления."
        : "The Telegram proxy runtime is in use. Stop the proxy in the service or other VPNRouter instance and let any update finish.";
    public static string TgProxyUpdateRequired => Ru
        ? "Для запуска нужна однократная загрузка. Подключитесь к интернету и обновите Telegram-прокси на вкладке Telegram."
        : "A one-time download is required. Connect to the internet and update the proxy on the Telegram tab.";

    public static string TgProxyPortBusy => Ru
        ? "Порт {0} занят другим приложением. Закройте его или поменяйте порт в настройках."
        : "Port {0} is busy. Close the other app or change the port in settings.";
    public static string TgProxyPortBusyWithOwner => Ru
        ? "Порт {0} занят: {1}. Закройте его или поменяйте порт в настройках."
        : "Port {0} is busy (owner: {1}). Close the other app or change the port in settings.";
    public static string TgProxyExitedImmediately => Ru
        ? "Ошибка: tg-ws-proxy завершился сразу."
        : "Error: tg-ws-proxy exited immediately.";
    public static string TgProxyTelegramNotInstalled => Ru
        ? "Не удалось открыть Telegram. Проверьте, установлен ли Telegram Desktop."
        : "Could not open Telegram. Check that Telegram Desktop is installed.";

    public static string TgProxySchemeMissingWarning => Ru
        ? "Не удалось открыть Telegram Desktop. Скопируйте ссылку и откройте её в Telegram на этом компьютере."
        : "Could not open Telegram Desktop. Copy the link and open it in Telegram on this computer.";

    public static string TgProxyOneTapTitleStopped => Ru ? "Прокси для Telegram" : "Telegram proxy";
    public static string TgProxyOneTapTitleRunning => Ru ? "Прокси запущен" : "Proxy running";
    public static string TgProxyOneTapLedeStopped => Ru
        ? "Прокси MTProto запустится на этом компьютере. Затем подтвердите подключение в Telegram."
        : "The MTProto proxy will start on this computer. Then confirm the connection in Telegram.";
    public static string TgProxyOneTapLedeRunning(int port) => Ru
        ? $"Локальный порт {port}. Проверьте подключение в Telegram."
        : $"Local port {port}. Check the connection in Telegram.";
    public static string TgProxyOneTapStep1 => Ru
        ? "поднимется локально"
        : "starts locally";
    public static string TgProxyOneTapStep2 => Ru
        ? "откроется t.me / proxy"
        : "opens t.me / proxy";
    public static string TgProxyOneTapStep3 => Ru
        ? "Telegram настроится сам"
        : "Telegram configures itself";
    public static string TgProxyOneTapTune => Ru
        ? "Тонкая настройка"
        : "Advanced settings";
    public static string TgProxyOneTapAirPill(int port) => Ru
        ? $"В эфире · :{port}"
        : $"On the air · :{port}";

    public static string TgProxyTabSettings => Ru ? "Настройки" : "Settings";
    public static string TgProxyTabVersion  => Ru ? "Версия"    : "Version";
    public static string TgProxyTabHelp     => Ru ? "Помощь"    : "Help";

    public static string ZapretOneTapTitleStopped => Ru
        ? "Zapret 1 (классический)"
        : "Zapret 1 (classic)";
    public static string ZapretOneTapTitleProbing => Ru
        ? "Подбираю стратегию..."
        : "Picking strategy...";
    public static string ZapretOneTapTitleRunning(string strategy) => Ru
        ? $"Активна стратегия: {strategy}"
        : $"Active strategy: {strategy}";
    public static string ZapretOneTapTitleFallback => Ru
        ? "Стратегия не подобрана"
        : "No strategy matched";
    public static string ZapretOneTapLedeStopped => Ru
        ? "Автоматический подбор стратегии для Discord и YouTube. При необходимости VPNRouter скачает пакет."
        : "Automatic strategy selection for Discord and YouTube. VPNRouter downloads the package if needed.";
    public static string ZapretOneTapLedeProbing(int index, int total, string strategy) => Ru
        ? $"Тестирую ({index}/{total}): {strategy} — проверяю Discord и YouTube..."
        : $"Probing ({index}/{total}): {strategy} — checking Discord and YouTube...";
    public static string ZapretOneTapLedeProbingScored(int index, int total, string strategy, int pass, int totalProbes) => Ru
        ? $"Тестирую ({index}/{total}): {strategy} — {pass}/{totalProbes} ok"
        : $"Probing ({index}/{total}): {strategy} — {pass}/{totalProbes} ok";
    public static string ZapretOneTapLedeRunning => Ru
        ? "Zapret запущен."
        : "Zapret is running.";
    public static string ZapretOneTapLedeFallback => Ru
        ? "Ни одна стратегия не подошла. Выберите другую вручную или откройте диагностику."
        : "No strategy matched. Select another one manually or open diagnostics.";
    public static string ZapretOneTapStep1 => Ru
        ? "скачаем zapret"
        : "download zapret";
    public static string ZapretOneTapStep2 => Ru
        ? "настроим Discord hosts"
        : "configure Discord hosts";
    public static string ZapretOneTapStep3 => Ru
        ? "подберём стратегию"
        : "pick strategy";
    public static string ZapretOneTapTune => Ru
        ? "Тонкая настройка"
        : "Advanced settings";
    public static string ZapretOneTapStartButton => Ru ? "Подобрать и запустить" : "Auto-select and start";
    public static string ZapretOneTapStopButton => Ru
        ? "Остановить Zapret 1"
        : "Stop Zapret 1";
    public static string ZapretOneTapAirPill(string strategy, int pid) => Ru
        ? $"В эфире · {strategy} · PID {pid}"
        : $"On the air · {strategy} · PID {pid}";
    public static string ZapretOneTapAirPillScored(string strategy, int pass, int total) => Ru
        ? $"В эфире · {strategy} · {pass}/{total}"
        : $"On the air · {strategy} · {pass}/{total}";
    public static string ZapretOneTapDownloading => Ru
        ? "Скачивание zapret..."
        : "Downloading zapret...";
    public static string ZapretOneTapInstallingHosts => Ru
        ? "Установка Discord hosts... (потребуется UAC)"
        : "Installing Discord hosts... (UAC required)";
    public static string ZapretOneTapAllFailedToast => Ru
        ? "Авто-подбор не сработал. Открой «Тонкую настройку» и выбери стратегию вручную."
        : "Auto-pick failed. Open \"Advanced settings\" to choose a strategy manually.";

    public static string OpenFolder => Ru ? "Открыть папку" : "Open folder";
    public static string OpenGitHub => "GitHub";

}

using Finding = VPNRouter.Core.Services.HealthCheck.Finding;

namespace VPNRouter.Core.Localization;

public static partial class Strings
{
    public static string SmpMenuSetupWizard => Ru ? "Мастер настройки и диагностики" : "Setup and diagnostics wizard";
    public static string TipSmpMenuSetupWizard => Ru
        ? "Проверить подключение и безопасно восстановить MTU и режим маршрутизации."
        : "Check the connection and safely restore MTU and routing mode.";

    public static string SetupWizardTitle => Ru ? "Мастер настройки VPN" : "VPN setup wizard";
    public static string SetupWizardSubtitle => Ru
        ? "Проверит конфигурацию и поможет восстановить безопасные сетевые настройки."
        : "Checks the configuration and helps restore safe network settings.";
    public static string SetupWizardProgress(int step) => Ru ? $"Шаг {step} из 4" : $"Step {step} of 4";

    public static string SetupWizardRoutingTitle => Ru ? "Как направлять трафик?" : "How should traffic be routed?";
    public static string SetupWizardRoutingBody => Ru
        ? "Выберите режим. Мастер применит его только после явного восстановления настроек."
        : "Choose a mode. The wizard applies it only when you explicitly restore settings.";
    public static string SetupWizardSplitTitle => Ru ? "Только выбранные приложения" : "Selected apps only";
    public static string SetupWizardSplitHint => Ru
        ? "Остальной трафик идёт напрямую. Подходит для игр, мессенджеров и банков."
        : "Other traffic stays direct. Good for games, messengers and banking apps.";
    public static string SetupWizardFullTitle => Ru ? "Весь трафик" : "All traffic";
    public static string SetupWizardFullHint => Ru
        ? "Все приложения используют VPN. Проще, но может увеличить задержку."
        : "Every app uses the VPN. Simpler, but latency may increase.";
    public static string SetupWizardKillSwitchTitle => Ru ? "Блокировка при сбое" : "Block on VPN failure";
    public static string SetupWizardKillSwitchBody => Ru
        ? "Зависит от активного профиля и платформы. Мастер не меняет правила firewall и не имитирует аварию."
        : "Depends on the active profile and platform. The wizard does not change firewall rules or simulate a failure.";

    public static string SetupWizardChecksTitle => Ru ? "Проверка соединения" : "Connection check";
    public static string SetupWizardChecksBody => Ru
        ? "Проверим конфиг, TUN, DNS, сервис и доступность сети. Проверку безопасно запускать в подключённом и отключённом состоянии."
        : "Checks config, TUN, DNS, service and network reachability. It is safe while connected or disconnected.";
    public static string SetupWizardRunChecks => Ru ? "Запустить проверку" : "Run checks";
    public static string SetupWizardChecksNotRun => Ru ? "Проверка ещё не запускалась." : "Checks have not run yet.";
    public static string SetupWizardChecksRunning => Ru ? "Проверяю…" : "Checking…";
    public static string SetupWizardChecksPassed => Ru ? "Критических проблем не найдено." : "No critical problems found.";
    public static string SetupWizardChecksSummary(int warnings, int errors) => Ru
        ? $"Предупреждений: {warnings}, ошибок: {errors}."
        : $"Warnings: {warnings}, errors: {errors}.";
    public static string SetupWizardCheckFailed => Ru ? "Не удалось выполнить проверку." : "The check could not be completed.";
    public static string SetupWizardCheckInfo => Ru ? "СПРАВКА" : "INFO";
    internal static string SetupWizardFinding(Finding kind) => kind switch
    {
        Finding.Installation => Ru ? "Проверьте установку VPNRouter. Сведения о версии не совпадают." : "Check the VPNRouter installation. The version information differs.",
        Finding.Settings => Ru ? "Настройки прочитаны." : "Settings loaded.",
        Finding.Migration => Ru ? "При следующем запуске формат настроек обновится." : "Settings will be upgraded at the next launch.",
        Finding.NewerSettings => Ru ? "Настройки созданы в более новой версии. Обновите VPNRouter." : "These settings need a newer version of VPNRouter.",
        Finding.CachedServers => Ru ? "Серверы подписки сохранены на устройстве." : "Subscription servers are available on this device.",
        Finding.EmptyFeed => Ru ? "Обновите список серверов или проверьте ссылку подписки." : "Refresh the server list or check the subscription link.",
        Finding.MissingProfile => Ru ? "Выбранный файл недоступен. Выберите другой профиль." : "The selected file is unavailable. Choose another profile.",
        Finding.Profile => Ru ? "Файл выбранного профиля найден." : "The selected profile is available.",
        Finding.NoServers => Ru ? "Добавьте сервер, чтобы подключиться." : "Add a server to connect.",
        Finding.InvalidSettings => Ru ? "Не удалось прочитать настройки. Проверьте файл настроек." : "Could not load settings. Check the settings file.",
        Finding.FirstRun => Ru ? "Добавьте подписку или сервер." : "Add a subscription or a server.",
        Finding.InvalidCatalogue => Ru ? "Личный список приложений повреждён или неполон. Проверьте группы приложений." : "The custom application list is damaged or incomplete. Check your app groups.",
        Finding.Catalogue => Ru ? "Список приложений доступен." : "The application list is available.",
        Finding.Runtime => Ru ? "Компонент VPN доступен." : "The VPN component is available.",
        Finding.RuntimeMissing => Ru ? "Компонент VPN недоступен. Переустановите VPNRouter из официального пакета." : "The VPN component is unavailable. Reinstall VPNRouter from the official package.",
        Finding.RuntimePending => Ru ? "Компонент VPN будет скопирован при первом запуске." : "The VPN component will be copied on first launch.",
        Finding.Privileges => Ru ? "Для запуска VPN доступны системные разрешения." : "System permissions for starting the VPN are available.",
        Finding.Restricted => Ru ? "Среда ограничивает создание туннеля. Используйте системный пакет VPNRouter." : "The environment restricts tunnel creation. Use the system package.",
        Finding.Polkit => Ru ? "Установите polkit для обновления и остановки VPN с правами администратора." : "Install polkit to allow updates and privileged stops.",
        Finding.Running => Ru ? "Процесс VPN работает." : "The VPN process is running.",
        Finding.Stale => Ru ? "Предыдущее подключение завершилось некорректно. Подключитесь снова." : "The previous connection ended unexpectedly. Try reconnecting.",
        Finding.NoState => Ru ? "Активное подключение в приложении не записано." : "The app has no recorded active connection.",
        Finding.StateUnreadable => Ru ? "Не удалось проверить сохранённое состояние подключения." : "Could not check the saved connection state.",
        Finding.ActiveOwner => Ru ? "Подключением управляет работающий процесс." : "A running process controls the connection.",
        Finding.Stopped => Ru ? "Процесс VPN не запущен." : "The VPN process is not running.",
        Finding.MultipleProcesses => Ru ? "Запущено несколько процессов VPN. Проверьте другие подключения." : "Several VPN processes are running. Check other connections.",
        Finding.ProcessCheck => Ru ? "Не удалось проверить запущенные процессы VPN." : "Could not check the running VPN processes.",
        Finding.Folder => Ru ? "Рабочая папка ещё не создана." : "An application folder has not been created yet.",
        Finding.Timeouts => Ru ? "Сервер долго не отвечает. Попробуйте другой сервер или протокол." : "The server is taking too long to respond. Try another server or protocol.",
        Finding.LogCheck => Ru ? "Не удалось проверить журнал подключений." : "Could not check the connection log.",
        Finding.MtuSkipped => Ru ? "Чтобы проверить MTU, сначала отключите VPN." : "Disconnect the VPN before checking the MTU.",
        Finding.MtuProbe => Ru ? "Не удалось измерить MTU сети. Сеть может блокировать проверку." : "Could not measure the network MTU. The network may block this check.",
        Finding.MtuLimit => Ru ? "MTU туннеля близок к пределу сети или выше него. При обрывах уменьшите MTU." : "The tunnel MTU is near or above the network limit. Try a lower MTU if connections drop.",
        Finding.ServiceCheck => Ru ? "Не удалось определить состояние службы Windows." : "Could not determine the Windows service state.",
        Finding.UserMode => Ru ? "VPNRouter работает без службы Windows." : "VPNRouter runs without a Windows service.",
        Finding.ServiceOn => Ru ? "Служба Windows запущена." : "The Windows service is running.",
        Finding.ServiceConflict => Ru ? "Приложение и служба работают одновременно. Проверьте, где запущен VPN." : "Both the app and service are running. Check which started the VPN.",
        Finding.ServiceOff => Ru ? "Служба Windows остановлена." : "The Windows service is stopped.",
        Finding.SplitConflict => Ru ? "Драйвер True Split занят. Проверьте другие установки VPN и перезапустите Windows." : "The True Split driver is in use. Check other VPN installations and restart Windows.",
        Finding.SplitAmnezia => Ru ? "Проверьте раздельное туннелирование Amnezia. Оно может мешать True Split." : "Check Amnezia split tunneling. It may interfere with True Split.",
        Finding.SplitIdle => Ru ? "Драйвер раздельного туннелирования Amnezia не запущен." : "The Amnezia split tunnel driver is idle.",
        Finding.SplitNote => Ru ? "Если сеть блокирует проверку MTU, проверьте драйверы VPN в Windows." : "If an MTU check is blocked, check the VPN drivers in Windows.",
        Finding.SplitCheck => Ru ? "Не удалось проверить готовность True Split." : "Could not check True Split readiness.",
        Finding.GameTransport => Ru ? "Для игр попробуйте протокол с поддержкой UDP." : "For games, try a protocol that supports UDP.",
        Finding.TryServer => Ru ? "Соединение было нестабильным. Попробуйте другой сервер." : "The connection was unstable. Try another server.",
        Finding.Voice => Ru ? "При сбоях голосовой связи в Discord попробуйте другой сервер." : "Try another server if Discord voice calls drop.",
        Finding.Privacy => Ru ? "В режиме приватности Roblox автоматически не обходит VPN." : "Privacy mode keeps Roblox on the VPN unless you exclude it.",
        Finding.LowMtu => Ru ? "Низкий MTU может мешать играм. Попробуйте 1350." : "A low MTU can disrupt games. Try 1350.",
        _ => Ru ? "Подробности есть в отчёте диагностики." : "See the diagnostic report for details.",
    };

    public static string SetupWizardCheckOk => Ru ? "ГОТОВО" : "OK";
    public static string SetupWizardCheckWarning => Ru ? "ВНИМАНИЕ" : "WARN";
    public static string SetupWizardCheckError => Ru ? "ОШИБКА" : "ERROR";

    public static string SetupWizardRepairTitle => Ru ? "Безопасное восстановление" : "Safe network repair";
    public static string SetupWizardRepairBody => Ru
        ? "Сбросьте только MTU или примените выбранный режим вместе с безопасным MTU. Остальные настройки мастер не тронет."
        : "Reset only MTU, or apply the selected routing mode together with a safe MTU. Other settings are untouched.";
    public static string SetupWizardCurrentMtu(int mtu) => Ru ? $"Текущий MTU: {mtu}" : $"Current MTU: {mtu}";
    public static string SetupWizardMtuDefault => Ru ? "Стандартное безопасное значение — 1420." : "The safe default is 1420.";
    public static string SetupWizardMtuSuspicious => Ru
        ? "Значение нестандартное. Если связь нестабильна, верните 1420."
        : "This is a custom value. If the connection is unstable, restore 1420.";
    public static string SetupWizardResetMtu => Ru ? "Сбросить только MTU" : "Reset MTU only";
    public static string SetupWizardRestore => Ru ? "Восстановить безопасные настройки" : "Restore safe settings";
    public static string SetupWizardRestoreHint => Ru
        ? "Установит MTU 1420 и выбранный выше режим. При активном VPN потребуется переподключение."
        : "Sets MTU to 1420 and applies the selected mode. An active VPN may need to reconnect.";
    public static string SetupWizardSafeModeDifference => Ru
        ? "Безопасный режим — временный аварийный запуск без пользовательских настроек. Этот мастер исправляет выбранные настройки постоянно и позволяет отменить изменение."
        : "Safe Mode is a temporary emergency start without user settings. This wizard repairs selected settings persistently and lets you undo the change.";

    public static string SetupWizardResultTitle => Ru ? "Результат" : "Result";
    public static string SetupWizardApplied => Ru
        ? "Настройки сохранены. Переподключите VPN, если он был запущен."
        : "Settings saved. Reconnect the VPN if it was running.";
    public static string SetupWizardMtuResetApplied => Ru
        ? "MTU сброшен до 1420. Режим маршрутизации не изменён."
        : "MTU reset to 1420. Routing mode was not changed.";
    public static string SetupWizardUndone => Ru ? "Исходные настройки восстановлены." : "Original settings restored.";
    public static string SetupWizardApplyFailed => Ru
        ? "Не удалось сохранить настройки. Исходные значения оставлены без изменений."
        : "Settings could not be saved. Original values were left unchanged.";
    public static string SetupWizardUndo => Ru ? "Отменить изменение" : "Undo change";
    public static string SetupWizardExport => Ru ? "Собрать диагностику" : "Export diagnostics";

    public static string SetupWizardBack => Ru ? "Назад" : "Back";
    public static string SetupWizardNext => Ru ? "Далее" : "Next";
    public static string SetupWizardClose => Ru ? "Закрыть" : "Close";
    public static string SetupWizardFinish => Ru ? "Готово" : "Done";
}

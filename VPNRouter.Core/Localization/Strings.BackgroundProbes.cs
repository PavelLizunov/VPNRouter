namespace VPNRouter.Core.Localization;

public static partial class Strings
{
    internal static string HelpProjectTitle => Ru ? "Помочь проекту" : "Help the project";

    internal static string HelpProjectStatus(bool enabled) => Ru
        ? enabled ? "Помочь проекту · Вкл." : "Помочь проекту · Выкл."
        : enabled ? "Help the project · On" : "Help the project · Off";

    internal static string HelpProjectActiveBanner => Ru
        ? "Помочь проекту: вкл. · ninitux.com"
        : "Help the project: on · ninitux.com";

    internal static string HelpProjectQuickOff => Ru ? "Выкл." : "Turn off";

    internal static string HelpProjectAction(bool enabled) => Ru
        ? enabled ? "Выключить фоновые проверки" : "Включить на этом устройстве"
        : enabled ? "Turn off background probes" : "Enable on this device";

    internal static string HelpProjectIntro => Ru
        ? "Добровольные фоновые проверки помогают замечать блокировки прямых VPN-серверов в разных сетях. Функция выключена по умолчанию, не зависит от отчётов о подключении и не включает автозапуск ОС. Просмотр окна и примера ничего не отправляет."
        : "Voluntary background probes help detect network blocks on direct VPN servers. This feature is off by default, separate from connection reports, and does not enable OS autostart. Viewing this window or example sends nothing.";

    internal static string HelpProjectScope => Ru
        ? "Пока приложение открыто на Windows, примерно раз в 15 минут оно последовательно проверяет реальную передачу HTTPS через до 3 прямых VLESS REALITY IPv4 серверов из вашей официальной подписки ninitux.com в изолированной проверке. Расход трафика — несколько десятков КБ за цикл (меньше 1 МБ за несколько часов). Сторонние профили, обязательные relay, произвольные цели и команды не используются; активный VPN, TUN, DNS, firewall и выбранный сервер не меняются."
        : "While the app is open on Windows, about once every 15 minutes it sequentially checks real HTTPS transfer through up to 3 direct VLESS REALITY IPv4 servers from your official ninitux.com subscription in an isolated check. Typical traffic is a few dozen KB per cycle (under 1 MB over several hours). Third-party profiles, mandatory relays, and arbitrary targets or commands are never used; your active VPN, TUN, DNS, firewall, and saved selection are never changed.";

    internal static string HelpProjectGuards => Ru
        ? "Проверка запускается только при однозначном физическом маршруте в интернет и исправном контрольном HTTPS. При смене сети, сомнении в независимости маршрута, ошибке проверки, активном Full Tunnel, Super-strict, другом VPN или Zapret цикл пропускается и не считается отказом."
        : "Probes run only when a single physical internet route and a healthy control HTTPS check are confirmed. If the network changes, route independence cannot be confirmed, an internal error occurs, or Full Tunnel, Super-strict, another VPN, or DPI bypass is active, the round is skipped and never counted as a failure.";

    internal static string HelpProjectData => Ru
        ? "Результат отправляется напрямую через ваш физический интернет без прокси, cookie, токенов, редиректов и повторов на ninitux.com (JSON из 5 полей: версия формата, SHA-256 IPv4 узла, протокол vless, маршрут direct и итог verified/failed/unverified). Без идентификаторов устройства и пользователя, ссылок подписки, ключей, конфигов, логов и трафика."
        : "Each result is sent directly over your physical internet without proxies, cookies, tokens, redirects, or retries to ninitux.com (5 JSON fields: schema version, SHA-256 of server IPv4, protocol vless, route direct, and result verified/failed/unverified). No device or user IDs, subscription links, keys, configs, logs, or traffic are sent.";

    internal static string HelpProjectNetwork => Ru
        ? "Сервер видит исходный IP запроса только для локального определения страны/сети (ASN) и ограничения частоты. В памяти хранятся агрегаты за текущие сутки UTC; данные по отдельной сети показываются при 5 и более отчётах."
        : "The server sees the request IP only to estimate country/network (ASN) locally and limit request rates. In-memory aggregates cover the current UTC day, and per-network details appear only at 5 or more reports.";

    internal static string HelpProjectStop => Ru
        ? "Отключение немедленно отменяет текущую проверку и отправку; очереди и повторов нет. Уже учтённые суточные агрегаты нельзя отозвать."
        : "Turning this off immediately cancels any running probe and upload; there is no queue or retry. Already counted daily aggregates cannot be withdrawn.";

    internal static string HelpProjectWindowsOnly => Ru
        ? "Фоновые проверки «Помочь проекту» сейчас поддерживаются только на Windows, где можно подтвердить прямой физический маршрут. На этой системе включение недоступно."
        : "Background \"Help the project\" probes are currently supported on Windows only, where direct physical-route binding can be verified. Enabling is unavailable on this platform.";

    internal static string HelpProjectExample => Ru
        ? "Пример отправки · прямой VLESS REALITY IPv4, HTTPS-передача подтверждена"
        : "Example payload · direct VLESS REALITY IPv4, HTTPS transfer verified";

    internal const string HelpProjectSampleJson = """
        {"schema":1,"node":"37fcff24bf62035b2b08020afc08b4fecd4fcffce57ab23518e3561ff0fe76b9","protocol":"vless","route":"direct","result":"verified"}
        """;

    internal static string HelpProjectResetError => Ru
        ? "Сброс настроек отменён. Не удалось сохранить отключение «Помочь проекту». Повторите сброс до перезапуска приложения."
        : "Settings reset cancelled. The app could not save turning off \"Help the project\". Retry the reset before restarting the app.";

    internal static string HelpProjectSaveError(bool enabling) => Ru
        ? enabling ? "Не удалось сохранить выбор. Фоновые проверки выключены."
            : "Фоновые проверки остановлены. Не удалось сохранить выбор. Повторите отключение до перезапуска приложения."
        : enabling ? "Could not save your choice. Background probes are off."
            : "Background probes stopped. Could not save your choice. Try turning them off again before restarting the app.";
}

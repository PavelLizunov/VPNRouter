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
        ? "Проверки помогают подобрать сервер для вашей сети. Они выключены по умолчанию и не зависят от отчётов о подключении. Открытие окна ничего не отправляет."
        : "These checks help find a server for your network. They are off by default and independent of connection reports. Opening this window sends nothing.";

    internal static string HelpProjectDetails => Ru ? "Как работают проверки в Windows" : "How checks work on Windows";
    internal static string HelpProjectWhen => Ru ? "Когда идут проверки" : "When checks run";
    internal static string HelpProjectShared => Ru ? "Какие данные уходят" : "What gets shared";
    internal static string HelpProjectStopping => Ru ? "Что изменится при отключении" : "When you turn checks off";

    internal static string HelpProjectScope => Ru
        ? "Пока VPNRouter запущен на Windows, раз в 15 минут он проверяет до трёх прямых профилей VLESS REALITY IPv4 из подписки ninitux.com. Проверки расходуют трафик. Ваше подключение и выбор сервера сохраняются."
        : "While VPNRouter is running on Windows, it checks up to three direct VLESS REALITY IPv4 profiles from your ninitux.com subscription every 15 minutes. Checks use data and leave your connection and server choice unchanged.";

    internal static string HelpProjectGuards => Ru
        ? "Для проверки интернета приложение обращается к www.gstatic.com напрямую. Через каждый тестируемый профиль оно запрашивает www.gstatic.com и www.cloudflare.com. При полном туннелировании, строгом DNS или неясном маршруте проверки приостанавливаются."
        : "The app contacts www.gstatic.com directly to check connectivity. It requests www.gstatic.com and www.cloudflare.com through each tested profile. Checks pause for full tunnels, strict DNS or an uncertain route.";

    internal static string HelpProjectData => Ru
        ? "VPNRouter отправляет на ninitux.com версию формата, код сервера, протокол, тип маршрута и результат. В отчёте нет ваших ключей, ссылки на подписку, идентификаторов пользователя или устройства и истории посещений."
        : "VPNRouter sends the format version, server code, protocol, route type and result to ninitux.com. Reports exclude keys, subscription links, user and device IDs, and browsing history.";

    internal static string HelpProjectNetwork => Ru
        ? "Прямые запросы идут вне VPN. Сервисы www.gstatic.com и ninitux.com видят ваш внешний IP. Панель определяет страну и сеть (ASN) и ограничивает частоту запросов. Она хранит в памяти счётчики за текущие сутки по UTC и показывает сеть после 5 отчётов по профилю."
        : "Direct requests go outside the VPN. Both www.gstatic.com and ninitux.com see your public IP. The dashboard uses it to estimate country and network (ASN) and limit requests. It keeps counters in memory for the current UTC day and shows a network after 5 reports for that profile.";

    internal static string HelpProjectStop => Ru
        ? "Отключение отменяет текущую проверку и отправку. Уже учтённые результаты остаются в суточной статистике."
        : "Turning this off cancels the current check and upload. Results already counted stay in the daily totals.";

    internal static string HelpProjectWindowsOnly => Ru
        ? "На этой системе фоновые проверки недоступны. VPNRouter пока может проверить прямой маршрут через физический адаптер только в Windows."
        : "Background checks are unavailable on this system. VPNRouter can currently verify a direct route through the physical network adapter on Windows only.";

    internal static string HelpProjectExample => Ru
        ? "Пример отправки · прямой VLESS REALITY IPv4, HTTPS-передача подтверждена"
        : "Example payload · direct VLESS REALITY IPv4, HTTPS transfer verified";

    internal const string HelpProjectSampleJson = """
        {"schema":1,"node":"37fcff24bf62035b2b08020afc08b4fecd4fcffce57ab23518e3561ff0fe76b9","protocol":"vless","route":"direct","result":"verified"}
        """;

    internal static string HelpProjectQuitPending => Ru
        ? "VPNRouter ещё останавливает фоновую проверку. Через несколько секунд снова нажмите «Выход»."
        : "VPNRouter is still stopping a background check. Choose Quit again in a few seconds.";

    internal static string HelpProjectResetError => Ru
        ? "Сброс настроек отменён. Не удалось сохранить отключение «Помочь проекту». Повторите сброс до перезапуска приложения."
        : "Settings reset cancelled. The app could not save turning off \"Help the project\". Retry the reset before restarting the app.";

    internal static string HelpProjectSaveError(bool enabling) => Ru
        ? enabling ? "Не удалось сохранить выбор. Фоновые проверки выключены."
            : "Фоновые проверки остановлены. Не удалось сохранить выбор. Повторите отключение до перезапуска приложения."
        : enabling ? "Could not save your choice. Background probes are off."
            : "Background probes stopped. Could not save your choice. Try turning them off again before restarting the app.";
}

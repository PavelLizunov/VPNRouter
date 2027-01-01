namespace VPNRouter.Core.Localization;

public static partial class Strings
{
    internal static string ReportsTitle => Ru ? "Отчёты о подключении" : "Connection reports";
    internal static string ReportsStatus(bool enabled) => Ru
        ? enabled ? "Отчёты о подключении · Вкл." : "Отчёты о подключении · Выкл."
        : enabled ? "Connection reports · On" : "Connection reports · Off";
    internal static string ReportsActiveBanner => Ru
        ? "Отчёты о подключении включены · ninitux.com"
        : "Connection reports on · ninitux.com";
    internal static string AndroidReportsOn => Ru ? "Отчёты вкл. · ninitux.com" : "Reports on · ninitux.com";
    internal static string ReportsShowExample => Ru
        ? "Показать пример данных (JSON)"
        : "Show example data (JSON)";
    internal static string ReportsHideExample => Ru
        ? "Скрыть пример данных (JSON)"
        : "Hide example data (JSON)";
    internal static string ReportsAction(bool enabled) => Ru
        ? enabled ? "Выключить отчёты" : "Включить на этом устройстве"
        : enabled ? "Turn off reports" : "Enable on this device";
    internal static string ReportsIntro => Ru
        ? "Общая статистика помогает автовыбору решить, какие серверы проверить первыми у вашего провайдера. Подсказки работают и без отправки отчётов. Отчёты по умолчанию выключены. Просмотр примера ничего не отправляет."
        : "Combined results help Auto decide which servers to check first on your network. You can receive hints with reporting off. Reports are off by default. Viewing the example sends nothing.";
    internal static string ReportsScope => Ru
        ? "При ручном подключении по официальной подписке VPNRouter может отправить на ninitux.com версию формата, код VPN-сервера, протокол, маршрут и результат. В отчёте нет ссылки на подписку, ключей, идентификаторов пользователя и устройства, сайтов, трафика и журналов."
        : "When you connect manually using an official subscription, VPNRouter may send the format version, VPN server code, protocol, route and outcome to ninitux.com. Reports exclude subscription links, keys, user and device IDs, sites, traffic and logs.";
    internal static string ReportsNetwork => Ru
        ? "Сервер видит IP запроса, по нему определяет примерный регион и сеть (ASN). Иногда видна сеть VPN. Для ограничения частоты запросов временно используется хеш IP. Счётчики хранятся в памяти до конца суток по UTC или перезапуска сервера."
        : "The server sees the request IP and estimates the region and network (ASN). It may see the VPN network. A temporary IP hash limits request rates. Counters stay in memory until midnight UTC or a server restart.";
    internal static string ReportsStop => Ru
        ? "Отключение отменит незавершённую отправку. Уже учтённые отчёты нельзя отозвать."
        : "Turning this off cancels pending and in-flight reports. Reports already counted cannot be withdrawn.";
    internal static string ReportsExample => Ru
        ? "Пример отчёта · прямое подключение, HTTPS-проверка через VPN прошла"
        : "Example report · direct connection, HTTPS check through the VPN passed";
    internal const string ReportsSampleJson = """
        {"schema":1,"node":"37fcff24bf62035b2b08020afc08b4fecd4fcffce57ab23518e3561ff0fe76b9","protocol":"vless","route":"direct","result":"verified"}
        """;
    internal static string ReportsRetryOff => Ru
        ? "Отчёты · Повторите отключение"
        : "Connection reports · Retry turning off";
    internal static string AndroidReportsExample => Ru
        ? "Пример отчёта на Android · VPN подключён, передача данных не проверена"
        : "Example Android report · VPN connected, data transfer unverified";
    internal static string AndroidReportsSampleJson => ReportsSampleJson.Replace(
        "\"verified\"", "\"unverified\"", StringComparison.Ordinal);
    internal static string ReportsResetError => Ru
        ? "Сброс настроек отменён. Не удалось сохранить отключение отчётов. Повторите сброс до перезапуска приложения."
        : "Settings reset cancelled. The app could not save the change to turn reports off. Retry the reset before restarting the app.";
    internal static string ReportsSaveError(bool enabling) => Ru
        ? enabling ? "Не удалось сохранить выбор. Отчёты выключены."
            : "Отправка остановлена. Не удалось сохранить выбор. Повторите отключение до перезапуска приложения."
        : enabling ? "Could not save your choice. Reports are off."
            : "Sending stopped. Could not save your choice. Try turning reports off again before restarting the app.";
    internal static string ReportDataHeading => Ru
        ? "Что получит ninitux.com"
        : "What ninitux.com receives";
    internal static string ReportIpHeading => Ru
        ? "IP-адрес и срок хранения"
        : "IP address and retention";
    internal static string ReportStopHeading => Ru
        ? "Что изменится при отключении"
        : "What happens when you turn this off";
}

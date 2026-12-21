namespace VPNRouter.Core.Localization;

public static partial class Strings
{
    internal static string ReportsTitle => Ru ? "Отчёты о подключении" : "Connection reports";
    internal static string ReportsStatus(bool enabled) => Ru
        ? enabled ? "Отчёты о подключении · Вкл." : "Отчёты о подключении · Выкл."
        : enabled ? "Connection reports · On" : "Connection reports · Off";
    internal static string ReportsAction(bool enabled) => Ru
        ? enabled ? "Выключить отчёты" : "Включить на этом устройстве"
        : enabled ? "Turn off reports" : "Enable on this device";
    internal static string ReportsIntro => Ru
        ? "Помогите понять, где VPN не работает. Отчёты выключены по умолчанию. Выбор не влияет на подключение."
        : "Help identify where VPN connections fail. Reports are off by default. Your choice does not affect your connection.";
    internal static string ReportsScope => Ru
        ? "После ручного подключения по официальной подписке VPNRouter может отправить на ninitux.com код VPN-сервера, протокол, маршрут и результат. Ссылка на подписку, ключи, сайты, трафик и журналы остаются за пределами отчёта."
        : "When you connect manually using an official subscription, VPNRouter may send a VPN server code, protocol, route and outcome to ninitux.com. Reports exclude subscription links, keys, sites, traffic and logs.";
    internal static string ReportsNetwork => Ru
        ? "Сервер видит IP запроса и по нему оценивает регион и сеть. Иногда видна сеть VPN. Счётчики хранятся в памяти до конца суток по UTC или перезапуска сервера."
        : "The server sees the request IP and estimates the region and network. It may see the VPN network. Counters stay in memory until midnight UTC or a server restart.";
    internal static string ReportsStop => Ru
        ? "Отключение отменит незавершённую отправку. Уже учтённые отчёты нельзя отозвать."
        : "Turning this off cancels pending requests. Reports already counted cannot be withdrawn.";
    internal static string ReportsExample => Ru
        ? "Пример отчёта · прямое подключение, HTTPS-проверка через VPN прошла"
        : "Example report · direct connection, HTTPS check through the VPN passed";
    internal const string ReportsSampleJson = """
        {"schema":1,"node":"37fcff24bf62035b2b08020afc08b4fecd4fcffce57ab23518e3561ff0fe76b9","protocol":"vless","route":"direct","result":"verified"}
        """;
    internal static string ReportsSaveError(bool enabling) => Ru
        ? enabling ? "Не удалось сохранить выбор. Отчёты выключены."
            : "Отправка остановлена. Не удалось сохранить выбор. Повторите отключение до перезапуска приложения."
        : enabling ? "Could not save your choice. Reports are off."
            : "Sending stopped. Could not save your choice. Try turning reports off again before restarting the app.";
}

using VPNRouter.Core.Services;

namespace VPNRouter.Core.Localization;

public static partial class Strings
{
    public static string ProbeLabel(ServerProbeStatus status, int latencyMs, string? error) => status switch
    {
        ServerProbeStatus.Ok or ServerProbeStatus.Slow when error == TcpTlsProbe.UdpNoReplyNote => "UDP ?",
        ServerProbeStatus.Ok or ServerProbeStatus.Slow when latencyMs > 0 => SmpAutoPickLatency(latencyMs),
        ServerProbeStatus.Implausible => $"<{TcpTlsProbe.ImplausibleThresholdMs} {FcMsUnit}",
        ServerProbeStatus.TlsFailed => "TLS ×",
        ServerProbeStatus.Unreachable or ServerProbeStatus.Timeout => "×",
        _ => "—",
    };

    public static string ProbeExplanation(ServerProbeStatus status, int latencyMs, string? error) => status switch
    {
        ServerProbeStatus.Ok or ServerProbeStatus.Slow when error == TcpTlsProbe.UdpNoReplyNote =>
            Ru ? "Нет ответа по UDP. Доступность не подтверждена." : "No UDP reply. Reachability is unknown.",
        ServerProbeStatus.Ok or ServerProbeStatus.Slow when latencyMs > 0 =>
            Ru ? $"Время отклика {latencyMs} мс" : $"Response time {latencyMs} ms",
        ServerProbeStatus.Implausible => Ru ? "Слишком быстрый отклик. Замер ненадёжен." : "Response too fast for a reliable measurement.",
        ServerProbeStatus.TlsFailed => Ru ? "Не удалось установить соединение TLS" : "TLS connection failed",
        ServerProbeStatus.Timeout => Ru ? "Время ожидания истекло" : "Timed out",
        ServerProbeStatus.Unreachable => Ru ? "Сервер не ответил на проверку" : "The server did not respond to the check",
        ServerProbeStatus.SkippedNotApplicable => Ru ? "Проверка неприменима" : "Test not applicable",
        _ => Ru ? "Задержка не измерена" : "Latency not measured",
    };

    public static string ProbeTimeWarning => Ru
        ? "У половины серверов или больше отклик слишком быстрый. На замер мог повлиять VPN или прокси. Запустите глубокую проверку."
        : "At least half the responses were unusually fast. A VPN or proxy may affect the timing. Run a deep check.";

    public static string DeepProbeSummary(int verified, int total) => Ru
        ? $"Глубокую проверку прошли {verified} из {total}"
        : $"{verified} of {total} passed the deep check";

    public static string DeepProbeFailed => Ru
        ? "Глубокую проверку не удалось завершить. Повторите попытку."
        : "Could not finish the deep check. Please try again.";

    public static string HealthVerdictLabel(ServerHealthVerdict verdict) => verdict switch
    {
        ServerHealthVerdict.Healthy => Ru
            ? "Работает через VPN"
            : "Works via VPN",
        ServerHealthVerdict.HostUnreachable => Ru
            ? "Хост недоступен"
            : "Host unreachable",
        ServerHealthVerdict.TcpOpenProtocolUntested => Ru
            ? "TCP открыт, VPN-протокол не проверен"
            : "TCP open, VPN protocol untested",
        ServerHealthVerdict.ProtocolHandshakeBlockedLikely => Ru
            ? "Хост доступен, но VPN-протокол не прошёл проверку"
            : "Host reachable, but the VPN protocol failed verification",
        ServerHealthVerdict.ProxyStartedButHttpFailed => Ru
            ? "Прокси стартовал, но HTTP через VPN не прошёл"
            : "Proxy started, but HTTP via VPN failed",
        ServerHealthVerdict.OnlyControlWorks => Ru
            ? "Туннель работает, обход блокировки не подтверждён"
            : "Tunnel up, censorship bypass unproven",
        ServerHealthVerdict.UdpOrAppProfileFailed => Ru
            ? "Веб через VPN работает, UDP/приложения — нет"
            : "Web via VPN works, UDP/apps fail",
        _ => Ru
            ? "Не проверен"
            : "Not verified",
    };

    public static string HealthRuBlockWarning => Ru
        ? "Сервер доступен по сети, но VPN-протокол не проходит.\n"
          + "В России такое бывает при блокировке протокола, IP или подсети хостера через DPI/ТСПУ.\n"
          + "Ping/SSH в этом случае могут работать, но VLESS/Reality/AWG/HY2 — нет.\n"
          + "Попробуйте другой хостинг/ASN, страну или транспорт: XHTTP/gRPC/Naive/HY2/AWG 2.0."
        : "The server is reachable on the network, but the VPN protocol does not get through.\n"
          + "In Russia this happens when the protocol, IP, or the hoster's subnet is blocked via DPI/TSPU.\n"
          + "Ping/SSH may still work while VLESS/Reality/AWG/HY2 do not.\n"
          + "Try another hosting/ASN, country, or transport: XHTTP/gRPC/Naive/HY2/AWG 2.0.";

    public static string HealthCanaryFailedWarning => Ru
        ? "VPN подключился, но проверка заблокированного сервиса не прошла.\n"
          + "Обычный интернет через VPN работает, но этот сервер/транспорт может не обходить блокировку в вашей сети.\n"
          + "Попробуйте другой сервер, ASN/хостинг или транспорт."
        : "The VPN connected, but the blocked-service check did not pass.\n"
          + "Regular internet works through the VPN, but this server/transport may not bypass the block on your network.\n"
          + "Try another server, ASN/hosting, or transport.";

    public static string HealthProviderHighRisk => Ru
        ? "Подсеть хостера под риском блокировки: несколько серверов этой подсети не проходят "
          + "проверку VPN-протокола, при этом другой хостинг работает. Авто-выбор исключает её."
        : "Hoster subnet at block risk: several servers on this subnet fail VPN-protocol "
          + "verification while another hosting works. Auto-select excludes it.";

    public static string HealthCheckedAgo(TimeSpan age)
    {
        if (age < TimeSpan.Zero) age = TimeSpan.Zero;
        if (age.TotalMinutes < 1)
            return Ru ? "Проверено только что" : "Checked just now";
        if (age.TotalHours < 1)
        {
            var m = (int)age.TotalMinutes;
            return Ru ? $"Проверено {m} мин назад" : $"Checked {m} min ago";
        }
        var h = (int)age.TotalHours;
        return Ru ? $"Проверено {h} ч назад" : $"Checked {h} h ago";
    }
}

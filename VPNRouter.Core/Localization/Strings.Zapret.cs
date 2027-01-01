namespace VPNRouter.Core.Localization;

public static partial class Strings
{
    public static string ToolsSection => Ru ? "Инструменты" : "Tools";
    public static string RunDiagnostics => Ru ? "Запустить диагностику" : "Run diagnostics";
    public static string ClearDiscordCache => Ru ? "Очистить кэш Discord" : "Clear Discord cache";
    public static string UpdateHostsFile => Ru ? "Обновить hosts (Flowseal)" : "Update hosts (Flowseal)";
    public static string OpenServiceMenu => Ru
        ? "Обслуживание Zapret"
        : "Zapret maintenance";
    public static string TipOpenServiceMenu => Ru
        ? "Повторно скачать пакет, настроить службу zapret для выбранной стратегии или открыть настройки автозапуска VPNRouter."
        : "Download the package again, apply an installed strategy to the zapret service or open VPNRouter Autostart settings.";

    public static string ZapretSecStatus       => Ru ? "Статус" : "Status";
    public static string ZapretSecStrategy     => Ru ? "Стратегия" : "Strategy";
    public static string ZapretSecHosts        => Ru ? "Хосты" : "Hosts";
    public static string ZapretSecFilters      => Ru ? "Фильтры" : "Filters";
    public static string ZapretSecUpdates      => Ru ? "Обновления" : "Updates";
    public static string ZapretSecDiagnostics  => Ru ? "Диагностика" : "Diagnostics";
    public static string ZapretSecAdvanced     => Ru ? "Сервис" : "Service";

    public static string ZapretSecStrategyDesc => Ru
        ? "Технология обхода DPI. Если одна не работает — попробуйте другую."
        : "DPI bypass technique. If one doesn't work — try another.";

    internal static string ToolVersionLabel(string component, string? version) => version?.Trim() switch
    {
        "Not installed" or "Не установлен" => Ru ? $"Пакет {component} не установлен" : $"{component} is not installed",
        null or "" or "?" => Ru ? $"Версия {component} неизвестна" : $"{component} version unknown",
        var text => Ru ? $"Версия {component} — {text}" : $"{component} version — {text}"
    };

    public static string ZapretSecHostsDesc => Ru
        ? "Правки файла hosts: Discord voice + Flowseal-список."
        : "Hosts-file overrides: Discord voice + Flowseal list.";
    public static string ZapretSecFiltersDesc => Ru
        ? "Какой трафик пропускать через обход DPI."
        : "Which traffic to route through DPI bypass.";
    public static string ZapretSecAdvancedDesc => Ru
        ? "Диагностика и управление службой. Большинству не нужно."
        : "Diagnostics and service controls. Not needed for most users.";

    public static string GameFilter => Ru ? "Игровой фильтр (диапазон 1024-65535)" : "Game filter (port range 1024-65535)";
    public static string GameFilterDefault => Ru ? "По умолчанию при автонастройке (TCP + UDP)" : "One-click default (TCP + UDP)";
    public static string GameFilterOff => Ru ? "Выкл" : "Off";
    public static string GameFilterAll => Ru ? "TCP + UDP" : "TCP + UDP";
    public static string GameFilterTcp => "TCP";
    public static string GameFilterUdp => "UDP";

    public static string IpSetFilter => Ru ? "IPSet фильтр" : "IPSet filter";
    public static string IpSetAny => Ru ? "Все (весь трафик)" : "Any (all traffic)";
    public static string IpSetLoaded => Ru ? "Из файла (список загружен)" : "Loaded (from list file)";
    public static string IpSetNone => Ru ? "Выкл" : "Off";

    public static string YoutubeWsFilter => Ru ? "YouTube WS (googlevideo wssize)" : "YouTube WS (googlevideo wssize)";
    public static string YoutubeWsDisabled => Ru ? "Выкл" : "Disabled";
    public static string YoutubeWsDisorder => Ru ? "ws-disorder (по умолчанию)" : "ws-disorder (default)";
    public static string YoutubeWsDisorder2 => "ws-disorder2";
    public static string YoutubeWsFake => "ws-fake";
    public static string WmZapret2CustomArgs => "--wf-tcp-out=443 --lua-desync=…";

    public static string TipToolZapret => Ru
        ? "Zapret 1 — проверенная классическая версия 1.10.4 (winws)"
        : "Zapret 1 — proven classic 1.10.4 engine (winws)";
    public static string TipToolZapret2 => Ru
        ? "Zapret 2 — новое поколение 2.0 (winws2 + Lua + YouTube WS)"
        : "Zapret 2 — next-gen 2.0 engine (winws2 + Lua + YouTube WS)";

    private static string? NormalizeDisplayVersion(string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) return null;
        var trimmed = version.Trim().TrimStart('v', 'V');
        return trimmed.Length > 0 && char.IsAsciiDigit(trimmed[0]) ? trimmed : null;
    }

    public static string Zapret1EditionBadge(string? version) => NormalizeDisplayVersion(version) is { } v
        ? (Ru ? $"Zapret 1 · Классический · v{v}" : $"Zapret 1 · Classic · v{v}")
        : (Ru ? "Zapret 1 · Классический · 1.10.4" : "Zapret 1 · Classic · 1.10.4");

    public static string Zapret2EditionBadge(string? version) => NormalizeDisplayVersion(version) is { } v
        ? (Ru ? $"Zapret 2 · Новое ядро · v{v}" : $"Zapret 2 · Next-gen · v{v}")
        : (Ru ? "Zapret 2 · Новое ядро · 2.0 (winws2 + Lua)" : "Zapret 2 · Next-gen · 2.0 (winws2 + Lua)");

    public static string Zapret2TitleStopped => "Zapret 2";
    public static string Zapret2TitleProbing => Ru ? "Подбираю стратегию Zapret 2..." : "Picking Zapret 2 strategy...";
    public static string Zapret2TitleRunning(string strategy) => Ru
        ? $"Zapret 2 · {strategy}"
        : $"Zapret 2 · {strategy}";
    public static string Zapret2LedeStoppedNotInstalled => Ru
        ? "VPNRouter скачает пакет с winws2 и Lua и подберёт стратегию автоматически."
        : "VPNRouter will download the winws2 and Lua package and select a strategy automatically.";
    public static string Zapret2LedeStoppedInstalled => Ru
        ? "Пакет с winws2 и Lua установлен. VPNRouter подберёт стратегию автоматически."
        : "The winws2 and Lua package is installed. VPNRouter will select a strategy automatically.";
    public static string Zapret2LedeRunning => Ru ? "Zapret 2 запущен." : "Zapret 2 is running.";
    public static string Zapret2StartButtonNotInstalled => Ru ? "Установить и запустить" : "Install and start";
    public static string Zapret2StartButtonInstalled => Ru ? "Подобрать и запустить" : "Auto-select and start";
    public static string Zapret2StopButton => Ru ? "Остановить Zapret 2" : "Stop Zapret 2";
    public static string ZapretOtherEditionRunningNotice(string otherEdition, string thisEdition) => Ru
        ? $"Сейчас работает {otherEdition}. При запуске {thisEdition} он остановится автоматически."
        : $"{otherEdition} is currently running. Starting {thisEdition} will stop it automatically.";
    public static string Zapret2QuickControlHeader => Ru ? "Быстрое управление" : "Quick control";
    public static string Zapret2AdvancedToggle => Ru ? "Тонкая настройка и диагностика" : "Advanced settings & diagnostics";
    public static string Zapret2TabFiltersHosts => Ru ? "Фильтры и хосты" : "Filters & hosts";
    public static string Zapret2TabPackageService => Ru ? "Пакет и служба" : "Package & service";
    public static string Zapret2TabDiagnostics => Ru ? "Диагностика" : "Diagnostics";
    public static string Zapret2YoutubeWsRestartHint => Ru
        ? "YouTube WS обновлён — перезапустите Zapret 2 для применения."
        : "YouTube WS updated — restart Zapret 2 to apply.";

    public static string ZapretConflictBannerTitle => Ru
        ? "Конфликт с другим обходом DPI"
        : "Conflicting DPI bypass detected";
    public static string ZapretConflictBannerIntro => Ru
        ? "Другая программа уже использует winws или драйвер WinDivert:"
        : "Another application is already using winws or the WinDivert driver:";
    public static string ZapretConflictStopButton => Ru
        ? "Остановить и освободить"
        : "Stop & release";
    public static string ZapretConflictConfirmButton => Ru
        ? "Подтвердить остановку"
        : "Confirm stop";
    public static string ZapretConflictCancelButton => Ru ? "Отмена" : "Cancel";
    public static string ZapretConflictOpenServicesButton => Ru ? "Службы Windows" : "Windows Services";
    public static string ZapretConflictResolving => Ru
        ? "Останавливаю конфликтующий обход и освобождаю WinDivert..."
        : "Stopping conflicting bypass and releasing WinDivert...";
    public static string ZapretConflictCleared => Ru
        ? "Конфликт устранён — теперь можно включать Zapret."
        : "Conflict cleared — you can enable Zapret now.";
    public static string ZapretConflictStillBlocked => Ru
        ? "Не удалось полностью освободить драйвер или процесс — возможно, его держит другая программа или нужна перезагрузка Windows."
        : "Could not fully release the driver or process — another app may still hold it, or a Windows reboot is required.";
    public static string ZapretConflictProtectedNotice => Ru
        ? "Обход запущен другой редакцией VPNRouter. Остановите его в том приложении."
        : "Another VPNRouter edition is running DPI bypass. Stop it in that app first.";
    public static string ZapretConflictConfirmPrompt(string actions) => Ru
        ? $"Будут выполнены действия: {actions}. Продолжить?"
        : $"This will perform: {actions}. Continue?";
    public static string ZapretConflictProcessLine(string name, int pid, string? path, string? service)
    {
        var where = string.IsNullOrWhiteSpace(path) ? $"{name} (PID {pid})" : $"{name} (PID {pid}) — {path}";
        if (string.IsNullOrWhiteSpace(service))
            return Ru ? $"Процесс: {where}" : $"Process: {where}";
        return Ru ? $"Процесс: {where} [служба {service}]" : $"Process: {where} [service {service}]";
    }
    public static string ZapretConflictServiceLine(string name, string? path) => string.IsNullOrWhiteSpace(path)
        ? (Ru ? $"Служба: {name}" : $"Service: {name}")
        : (Ru ? $"Служба: {name} — {path}" : $"Service: {name} — {path}");
    public static string ZapretConflictDriverLine(string name, string? path, bool active)
    {
        var state = active ? (Ru ? "активен" : "running") : (Ru ? "остановлен" : "stopped");
        return string.IsNullOrWhiteSpace(path)
            ? (Ru ? $"Драйвер: {name} ({state})" : $"Driver: {name} ({state})")
            : (Ru ? $"Драйвер: {name} ({state}) — {path}" : $"Driver: {name} ({state}) — {path}");
    }
    public static string ZapretConflictActionStopService(string name) => Ru
        ? $"остановка службы «{name}»"
        : $"stop service '{name}'";
    public static string ZapretConflictActionStopProcess(string name, int pid) => Ru
        ? $"завершение {name} (PID {pid})"
        : $"stop {name} (PID {pid})";
    public static string ZapretConflictActionReleaseDriver(string name) => Ru
        ? $"освобождение драйвера {name}"
        : $"release driver {name}";

    public static string UpdateIpSet => Ru ? "Обновить IPSet список" : "Update IPSet list";
    public static string AutoUpdateCheckLabel => Ru
        ? "Обновлять Zapret при автонастройке"
        : "Update Zapret during one-click setup";

    public static string RunTestsLabel => Ru ? "Проверить HTTPS-соединения" : "Test HTTPS connectivity";
    public static string ZapretApplyServiceStrategy => Ru
        ? "Установить службу zapret или применить стратегию"
        : "Install zapret service or apply strategy";
    internal static string ZapretSelectInstalled => Ru
        ? "Выберите стратегию из установленного пакета на вкладке «Стратегия» и повторите."
        : "Choose an installed strategy in the Strategy tab and try again.";
    internal static string ZapretServiceNeedsAdmin => Ru
        ? "Откройте VPNRouter от имени администратора для настройки службы zapret."
        : "Open VPNRouter as administrator to configure the zapret service.";
    internal static string ZapretStartServiceFailed => Ru
        ? "Стратегия сохранена. Проверьте состояние zapret в оснастке «Службы» Windows и повторите запуск."
        : "Strategy saved. Check zapret in Windows Services and retry starting it.";
    internal static string ZapretOtherHelper => Ru
        ? "Остановите активный обход в приложении, которое его запустило. Для службы zapret откройте «Службы» Windows."
        : "Stop the active bypass in the app that started it. For the zapret service, use Windows Services.";
    internal static string ZapretServiceOutcome(Services.ZapretActions.ServiceApply outcome) => outcome switch
    {
        Services.ZapretActions.ServiceApply.MissingPackage => ZapretRepairPackage,
        Services.ZapretActions.ServiceApply.MissingStrategy => ZapretSelectInstalled,
        Services.ZapretActions.ServiceApply.Created => Ru ? "Служба zapret установлена с автоматическим запуском. Windows получила запрос на запуск." : "Installed zapret for automatic startup. Windows accepted the start request.",
        Services.ZapretActions.ServiceApply.Running => Ru ? "Стратегия применена. Служба zapret запущена." : "Strategy applied. The zapret service is running.",
        Services.ZapretActions.ServiceApply.Disabled => Ru ? "Стратегия сохранена. Служба zapret отключена в настройках Windows." : "Strategy saved. The zapret service is disabled in Windows.",
        Services.ZapretActions.ServiceApply.Stopped => Ru ? "Стратегия сохранена. Запустить zapret можно в оснастке «Службы» Windows." : "Strategy saved. To start zapret, open Windows Services.",
        _ => Ru ? "Не удалось подтвердить владельца службы zapret или WinDivert. Проверьте её в приложении, которое её установило." : "Could not verify ownership of zapret or WinDivert. Manage the registration in the app that installed it.",
    };

    internal static string ZapretStopPending => Ru
        ? "Не удалось подтвердить остановку Zapret. Повторите остановку."
        : "Zapret exit is unconfirmed. Try stopping it again.";

    internal static string ZapretStopPendingTitle => Ru ? "Остановка Zapret не подтверждена" : "Zapret stop pending";

    internal static string ZapretRunningProbeScore(int passed, int total) => Ru
        ? $"HTTPS-проверка: пройдено {passed} из {total} целей."
        : $"HTTPS probe: {passed} of {total} targets passed.";

    internal static string ZapretSummaryVerified(string strategy) => Ru
        ? $"Стратегия «{strategy}» прошла проверку"
        : $"Strategy '{strategy}' passed the probe";

    internal static string ZapretSummaryRecheckFailed => Ru ? "Повторная проверка не пройдена" : "Recheck failed";

    internal static string ZapretSummaryNoWinner => Ru ? "Подходящая стратегия не найдена" : "No usable strategy found";

    internal static string ZapretSummaryAttemptAt(string result, string relativeTime) => Ru
        ? $"{result} · проверено {relativeTime}"
        : $"{result} · checked {relativeTime}";

    internal static string ZapretWinws2PackageRetained => Ru
        ? "Существующий пакет Zapret содержит winws2.exe, который может использоваться службой Windows. Файлы сохранены."
        : "The existing Zapret package contains winws2.exe, which may be used by a Windows service. Its files were retained.";

    internal static string MainServiceOwnerConflict => Ru
        ? "Образ службы не соответствует этой редакции. Для службы в другом каталоге используйте CLI её установки."
        : "The registered service image does not match this edition. Use the CLI from its installation to manage a relocated service.";

    internal static string UpdateInstallNotStarted => Ru
        ? "Не удалось запустить установку обновления. Повторите попытку."
        : "The update installer did not start. Try again.";

    internal static string ZapretRestartPending => Ru
        ? "Дождитесь завершения текущей операции и повторите перезапуск."
        : "Wait for the current operation to finish, then retry the restart.";

    internal static string ZapretQuitPending => Ru
        ? "VPNRouter остаётся открытым. Завершение работы Zapret не подтверждено. Повторите «Выход»."
        : "VPNRouter is staying open. Zapret shutdown is unconfirmed. Choose Quit again.";

    internal static string ZapretRepairPackage => Ru
        ? "Откройте «Прочее» → «Обслуживание Zapret» и скачайте пакет заново."
        : "Open Advanced → Zapret maintenance and download the package again.";

    internal static string ZapretHttpsResult(bool reachable) => reachable
        ? (Ru ? "HTTPS доступен" : "HTTPS reachable")
        : (Ru ? "Ошибка HTTPS" : "HTTPS failed");

    public static string RemoveServiceLabel => Ru ? "Удалить службы Zapret…" : "Remove Zapret services…";

    public static string ApplyChanges => Ru ? "↻  Применить изменения" : "↻  Apply changes";
    public static string ChangesApplied => Ru ? "Изменения применены" : "Changes applied";
    public static string ApplyFailed => Ru ? "Не удалось применить" : "Apply failed";

    public static string AddCategory => Ru ? "+ Новая категория" : "+ New category";
    public static string EnableWholeGroup => Ru ? "Включить всю группу" : "Enable whole group";
    public static string CategoryNamePrompt => Ru ? "Имя категории:" : "Category name:";
    public static string AddAppHint => Ru ? "Discord.exe или путь к .exe" : "Discord.exe or path to .exe";

}

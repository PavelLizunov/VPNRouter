namespace VPNRouter.Core.Localization;

public static partial class Strings
{
    internal static string AndroidProfileSaveFailed => Ru
        ? "Не удалось сохранить изменения. Повторите попытку."
        : "Could not save changes. Try again.";
    internal static string AndroidResetTitle => Ru
        ? "Сбросить выбор сервера и удалить данные?"
        : "Reset the server selection and remove data?";
    internal static string AndroidResetAction => Ru
        ? "Сбросить выбор и удалить данные"
        : "Reset selection and remove data";
    internal static string AndroidDeleteList => Ru ? "Удалить список" : "Delete list";
    internal static string AndroidDeleteListConfirm => Ru
        ? "Все серверы из этого списка исчезнут с устройства. Чтобы добавить их заново, нужны исходные ссылки на серверы."
        : "This removes every server in this list from this device. You will need the original server links to add them again.";
    internal static string AndroidRemoveSubscriptionConfirm => Ru
        ? "Ссылка и серверы этой подписки исчезнут с устройства. Чтобы вернуть подписку, понадобится ссылка от провайдера."
        : "This will remove the link and its servers from this device. You will need the provider’s link to add it again.";
    internal static string AndroidSubscriptionUnavailable => Ru
        ? "Не удалось загрузить серверы. Проверьте ссылку и повторите попытку."
        : "Could not load servers. Check the link and try again.";
    internal static string AndroidSubscriptionRefreshIncomplete(int updated, int total) => Ru
        ? $"Обновлено подписок {updated} из {total}. Повторите попытку."
        : $"Updated {updated} of {total} subscriptions. Try again.";
    internal static string AndroidInvalidSubscriptionUrl => Ru
        ? "Вставьте ссылку на подписку, которая начинается с https:// или http://."
        : "Enter a subscription link starting with https:// or http://.";
    internal static string AndroidLinkExample => Ru ? "vless://… или https://…" : "vless://… or https://…";
    internal static string AndroidServerLinkExample => "vless://…  hy2://…  awg://…";
    internal static string AndroidSubscriptionSummaryHint => Ru
        ? "Число серверов, адрес сайта и время последнего обновления."
        : "Server count, host and last refresh time.";

    internal static string AndroidHomeDisconnecting => Ru ? "Отключение…" : "Disconnecting…";
    internal static string AndroidSubscriptionsOff => Ru ? "Нет активных подписок" : "No active subscriptions";
    internal static string AndroidSubscriptionsOffHint => Ru
        ? "Включите подписку в списке или подключитесь по ссылке."
        : "Enable a saved subscription or connect using a link.";
    internal static string AndroidOpenSavedSubscriptions(int count) => Ru
        ? $"Открыть сохранённые подписки ({count})"
        : $"Open saved subscriptions ({count})";
    internal static string AndroidHomeAutostartConfigured => Ru ? "Постоянная VPN включена" : "Always-on VPN is on";
    internal static string AndroidHomeAutostartMissing => Ru ? "Постоянная VPN выключена" : "Always-on VPN is off";
    internal static string AndroidHomeAutostartUnknown => Ru
        ? "Проверьте состояние в настройках VPN Android"
        : "Check the status in Android VPN settings";
    internal static string AndroidHomeAutostartUnsupported => Ru
        ? "Постоянная VPN доступна с Android 7"
        : "Always-on VPN requires Android 7 or later";
    internal static string AndroidAssistantUnsupported => Ru
        ? "Эта команда недоступна в помощнике на Android."
        : "This command is unavailable in the Android Assistant.";
    internal static string AndroidAssistantChooseApp => Ru
        ? "Выберите приложение и режим в настройках приложений."
        : "Choose the app and routing mode in application settings.";
    internal static string AndroidAssistantVpnBusy => Ru
        ? "Дождитесь завершения подключения или отключения VPN."
        : "Wait for the VPN to finish connecting or disconnecting.";

    internal static string AndroidHomeApps => Ru ? "Приложения" : "Apps";
    internal static string AndroidHomeAllTrafficHint => Ru
        ? "Фильтр приложений VPNRouter выключен. Правила конфига продолжают действовать."
        : "VPNRouter’s app filter is off. Configuration rules still apply.";
    internal static string AndroidHomeChooseAppsHint => Ru
        ? "Выберите хотя бы одно приложение для подключения с этим режимом."
        : "Choose at least one app to connect in this mode.";
    internal static string AndroidHomeManageSubscriptions => Ru ? "Управлять подписками" : "Manage subscriptions";
    internal static string AndroidHomeBrowserUnavailable => Ru ? "Браузер не найден." : "No browser is available.";
    internal static string AndroidHomeMenu => Ru ? "Меню" : "Menu";
    internal static string AndroidMenuDescription => Ru
        ? "Настройки, тема, язык и диагностика"
        : "Settings, theme, language and diagnostics";
    internal static string AndroidUnnamedSubscription => Ru ? "Подписка без названия" : "Unnamed subscription";
    internal static string AndroidChooseServer => Ru ? "Выберите сервер" : "Choose a server";
    internal static string AndroidAssistantScope => Ru
        ? "Попросите открыть настройки или подключить VPN."
        : "Ask to open settings or connect the VPN.";
    internal static string AndroidAssistantSendNotice => Ru
        ? "Передать текст запроса, язык, состояние VPN и список доступных действий онлайн-помощнику ninitux.com? Сервис может передать эти данные поставщику модели. Для проверки подписки используются её учётные данные. Уберите из запроса личные данные и ключи."
        : "Send your request, language, VPN status and available actions to the ninitux.com online assistant? The service may forward those details to its model provider. It uses your subscription credential for authentication. Remove personal data and keys from your request.";
    internal static string AndroidAssistantAppsConfirmation => Ru
        ? "Включить сохранённые правила приложений при следующем подключении?"
        : "Use your saved app rules on the next connection?";
    internal static string AndroidAssistantAllConfirmation => Ru
        ? "Отключить фильтр приложений VPNRouter при следующем подключении?"
        : "Turn off the VPNRouter app filter on the next connection?";
    internal static string AndroidAssistantExportNotice => Ru
        ? "Архив содержит данные об устройстве и VPN, очищенные фрагменты журнала и отчёты о сбоях. Android предложит выбрать, куда его отправить."
        : "The archive contains device and VPN details, redacted log excerpts and crash reports. Android will ask where to share it.";
    internal static string AndroidAssistantChooseShare => Ru ? "Выбрать, куда отправить" : "Choose where to share";

    public static string SettingsSectionReliability => Ru ? "Надёжность" : "Reliability";

    public static string SettingsReliabilityIntro => Ru
        ? "Чтобы VPN держался даже при перезагрузке телефона, в режиме энергосбережения и при смене Wi-Fi на мобильную сеть."
        : "Keep VPN up across reboots, in battery-saver / Doze mode, and when switching Wi-Fi ↔ cellular.";

    public static string ReliabilityAlwaysOnTitle => Ru ? "Постоянный VPN" : "Always-on VPN";

    public static string ReliabilityAlwaysOnHint => Ru
        ? "Откройте настройки VPNRouter в списке VPN и включите «Постоянный VPN». Если приложения ещё нет в списке, подключитесь один раз и разрешите создание VPN."
        : "Open the VPNRouter entry in VPN settings and enable Always-on VPN. If the entry is missing, connect once and allow the VPN request.";

    public static string ReliabilityAlwaysOnButton => Ru
        ? "Открыть настройки VPN"
        : "Open VPN settings";

    public static string ReliabilityBatteryOptTitle => Ru ? "Работа в фоне" : "Background activity";

    public static string ReliabilityBatteryOptStatusExempt => Ru
        ? "VPNRouter исключён из оптимизации батареи."
        : "VPNRouter is exempt from battery optimization.";

    public static string ReliabilityBatteryOptStatusOptimized => Ru
        ? "Android может ограничивать VPNRouter при выключенном экране."
        : "Android may restrict VPNRouter while the screen is off.";

    public static string ReliabilityBatteryOptHint => Ru
        ? "Если соединение обрывается при выключенном экране, разрешите работу в фоне. Это может увеличить расход заряда. Разрешение можно изменить в настройках батареи."
        : "If the connection drops when the screen is off, allow background activity. This can use more battery. You can change it later in battery settings.";

    public static string ReliabilityBatteryOptButtonGrant => Ru ? "Разрешить работу в фоне" : "Allow background activity";

    public static string ReliabilityBatteryOptButtonOpen => Ru ? "Настройки батареи" : "Battery settings";

    public static string AlwaysOnNudgeTitle => Ru
        ? "Включить kill-switch?"
        : "Enable a kill-switch?";
    public static string AlwaysOnNudgeBody => Ru
        ? "Чтобы трафик не утекал, если VPN отвалится, включите VPNRouter как «Always-on VPN» с «Блокировкой» (Lockdown) в системных настройках VPN. Без этого Android не гарантирует блокировку при разрыве туннеля."
        : "To stop traffic from leaking if the VPN drops, set VPNRouter as your Always-on VPN with \"Block connections without VPN\" (Lockdown) in system VPN settings. Without it, Android can't guarantee a block when the tunnel fails.";
    public static string AlwaysOnNudgeOpen => Ru ? "Открыть настройки VPN" : "Open VPN settings";
    public static string AlwaysOnNudgeLater => Ru ? "Позже" : "Not now";

    public static string ReliabilityAutoReconnectTitle => Ru ? "Восстанавливать VPN при смене сети" : "Reconnect on network changes";

    public static string ReliabilityAutoReconnectHint => Ru
        ? "При переходе с Wi-Fi на мобильную сеть или обратно VPNRouter попробует восстановить соединение."
        : "VPNRouter will try to reconnect when switching between Wi-Fi and mobile data.";

    public static string ExternalControlTitle => Ru
        ? "Разрешить внешнее управление (Tasker, виджеты)"
        : "Allow external control (Tasker, widgets)";
    public static string ExternalControlHint => Ru
        ? "Другие приложения смогут включать/выключать VPN через broadcast (EXT_START / EXT_STOP / EXT_TOGGLE). По умолчанию выключено. Включайте только если доверяете автоматизации — при включении управлять туннелем сможет любое приложение."
        : "Lets other apps start/stop the VPN via broadcast (EXT_START / EXT_STOP / EXT_TOGGLE). Off by default. Enable only if you trust your automation — while on, any app can control the tunnel.";

    public static string BlockOnVpnFailHint => Ru
        ? "Чтобы при обрыве VPN остановить передачу данных, включите в Android «Постоянный VPN» и «Блокировать подключения без VPN». При этом приложения, исключённые из VPN, могут остаться без сети."
        : "To stop traffic if the VPN drops, turn on Always-on VPN and Block connections without VPN in Android. Apps excluded from VPN may lose network access.";

    public static string DnsStrategyHeader => Ru ? "Выбор адресов DNS" : "DNS address selection";

    public static string DnsStrategyIpv4Only => Ru ? "Только IPv4" : "IPv4 only";

    public static string DnsStrategyPreferIpv4 => Ru ? "Предпочитать IPv4" : "Prefer IPv4";

    public static string DnsStrategyPreferIpv6 => Ru ? "Предпочитать IPv6" : "Prefer IPv6";

    public static string DnsStrategyHint => Ru
        ? "«Только IPv4» запрашивает адреса IPv4. Если выбрать предпочтительную версию, VPNRouter сможет использовать и IPv4, и IPv6 в зависимости от доступности сети."
        : "IPv4 only requests IPv4 addresses. Choosing a preference lets VPNRouter use both IPv4 and IPv6, depending on network availability.";

    public static string UpdateChannelHeader => Ru ? "Канал обновлений" : "Update channel";

    public static string ReceivePrereleasesLabel => Ru
        ? "Получать пре-релизы (экспериментальный канал)"
        : "Receive prereleases (experimental channel)";

    public static string CurrentVersionLabel => Ru ? "Версия" : "Version";

    public static string CheckForUpdatesButton => Ru ? "Проверить" : "Check for updates";

    public static string AutostartLabelVpn => Ru
        ? "Запускать VPN при старте системы"
        : "Start VPN on system boot";

    public static string AutostartLabelZapret => Ru
        ? "Запускать Zapret при старте системы"
        : "Start Zapret on system boot";

    public static string AutostartLabelTgProxy => Ru
        ? "Запускать TgProxy при старте системы"
        : "Start TgProxy on system boot";

    public static string CcModeSubscription => Ru ? "Подписка" : "Subscription";

    public static string CcModeManual => Ru ? "Сервер" : "Server";

    public static string CcModeCustom => Ru ? "Свой конфиг (JSON)" : "Custom Config (JSON)";

    public static string CcCustomLabel => Ru
        ? "Свой sing-box JSON"
        : "Custom sing-box JSON";

    public static string CcCustomHint => Ru
        ? "Вставьте полный JSON-конфиг sing-box (например Hysteria2 + obfs, цепочки DNS, несколько outbounds). Перед сохранением нажмите «Проверить»."
        : "Paste a full sing-box JSON config (e.g. Hysteria2 + obfs, DNS chains, multiple outbounds). Tap «Validate» before saving.";

    public static string CcCustomWatermark => "{ \"outbounds\": […] }";

    public static string CcValidateButton => Ru ? "Проверить" : "Validate";

    public static string CcSaveButton => Ru ? "Сохранить" : "Save";

    public static string CcClearButton => Ru ? "Очистить" : "Clear";

    public static string CcSourceCustom => Ru ? "свой JSON" : "custom JSON";

    public static string CcValidationOk => Ru
        ? "JSON корректен. Найдено протоколов: {0}. Сервер: {1}."
        : "JSON is valid. Protocols: {0}. Server: {1}.";

    public static string CcValidationFailed => Ru
        ? "Некорректно: {0}"
        : "Invalid: {0}";

    public static string CcValidationParseError => Ru
        ? "Не удалось разобрать JSON: {0}"
        : "Could not parse JSON: {0}";

    public static string CcSaveStatusEmpty => Ru
        ? "Вставьте sing-box JSON или нажмите «Очистить»."
        : "Paste a sing-box JSON or tap «Clear».";

    public static string CcSaveStatusOk => Ru
        ? "Сохранено. Нажмите «Подключить»."
        : "Saved. Tap Connect.";

    internal static string AndroidQuickAddDuplicate => Ru
        ? "Эта ссылка уже сохранена."
        : "This link is already saved.";

    internal static string AndroidQuickAddDisabled => Ru
        ? "Список отключён. Включите его в разделе «Подписки»."
        : "This list is disabled. Enable it in Subscriptions.";

    internal static string AndroidQuickAddConflict => Ru
        ? "Идентификатор узла уже занят другим сервером."
        : "Another server already uses this outbound ID.";

    internal static string AndroidQuickAddPending => Ru
        ? "Подписка сохранена. Загрузить серверы не удалось. Попробуйте обновить список позже."
        : "Subscription saved. Could not load servers. Try refreshing the list later.";

    public static string CcSaveStatusInvalid => Ru
        ? "Ошибка в JSON. Настройки не изменены."
        : "Invalid JSON. Your settings are unchanged.";

    public static string AutostartZapretNotPorted => Ru
        ? "Zapret пока не портирован на Android"
        : "Zapret is not ported to Android yet";

    public static string AutostartTgProxyNotPorted => Ru
        ? "TgProxy пока не портирован на Android"
        : "TgProxy is not ported to Android yet";

    public static string SettingsDpiBypassLabel => Ru
        ? "Обход блокировок (Zapret)"
        : "DPI bypass (Zapret)";

    public static string SettingsDpiBypassHint => Ru
        ? "Дробит TLS-handshake внутри туннеля, чтобы обойти DPI российских провайдеров. Использует встроенный механизм sing-box (tls_fragment), без отдельной службы — в отличие от Windows-версии Zapret."
        : "Splits TLS handshake inside the tunnel to bypass Russian ISP DPI. Uses sing-box's native tls_fragment — no separate service, unlike the Windows Zapret port.";

    public static string SettingsDpiBypassWarning => Ru
        ? "Включайте только если без него сайты не открываются. Может незначительно увеличить задержку соединения."
        : "Turn on only if sites don't open without it. May add a small connection-setup delay.";

    public static string SettingsDpiBypassOff => Ru ? "Выключен" : "Off";

    public static string SettingsDpiBypassStandard => Ru ? "Стандарт" : "Standard";

    public static string SettingsDpiBypassAggressive => Ru ? "Агрессивно" : "Aggressive";

    public static string ProfilesOverlayTitle => Ru ? "Профили маршрутизации" : "Routing profiles";

    public static string ProfilesIntro => Ru
        ? "Готовые наборы приложений, которые пойдут через VPN. Тап по карточке применяет профиль и переключает в режим Split tunnel."
        : "Pre-made app bundles that go through VPN. Tap a card to apply the profile and switch to Split tunnel.";

    public static string ProfilesNoneTitle => Ru ? "Без профиля" : "No profile";

    public static string ProfilesNoneDescription => Ru
        ? "Весь трафик через VPN. Список приложений сохранится для последующих профилей."
        : "All traffic through VPN. App list is preserved for future profiles.";

    public static string ProfilesActiveBadge => Ru ? "✓ Активный" : "✓ Active";

    public static string ProfilesAppsCount => Ru ? "{0} прил." : "{0} apps";

    public static string ProfilesAppsCountOne => Ru ? "1 прил." : "1 app";

    public static string ProfilesDnsModeChip => Ru ? "DNS: {0}" : "DNS: {0}";

    public static string ProfilesBlockOnFailChip => Ru ? "блокировать при сбое" : "block on fail";

    public static string ProfilesAppliedToast => Ru
        ? "Профиль применён: {0}"
        : "Profile applied: {0}";

    public static string ProfilesClearedToast => Ru
        ? "Профиль снят. Весь трафик через VPN."
        : "Profile cleared. All traffic through VPN.";

    public static string MenuItemCheckLeaks => SmpMenuCheckLeaks;
    public static string MenuItemHealthCheck => SmpMenuHealthCheck;
    public static string MenuItemSafeMode => SmpMenuSafeMode;

    public static string MenuItemAddTile => Ru
        ? "Добавить кнопку VPN в шторку"
        : "Add VPN button to the shade";

    public static string TileAddInstruction => Ru
        ? "Проведите вниз от верха экрана двумя пальцами, нажмите значок карандаша (изменить) и перетащите плитку «VPNRouter» в верхнюю часть."
        : "Swipe down from the top of the screen with two fingers, tap the pencil (edit) icon and drag the \"VPNRouter\" tile into the active area.";

    public static string TileAddResultAdded => Ru ? "Кнопка VPN добавлена в шторку." : "The VPN button was added to the shade.";
    public static string TileAddResultAlready => Ru ? "Кнопка VPN уже есть в шторке." : "The VPN button is already in the shade.";
    public static string TileAddResultDeclined => Ru ? "Кнопка не добавлена." : "The button was not added.";

    public static string TileSetupNeeded => Ru
        ? "Сначала настройте подключение в приложении: после этого кнопка в шторке заработает."
        : "Set up a connection in the app first; then the button in the shade works.";
    public static string TipMenuItemHealthCheck => TipSmpMenuHealthCheck;
    public static string TipMenuItemSafeMode => TipSmpMenuSafeMode;
    public static string TipMenuItemResetConfig => TipSmpMenuResetConfig;

    public static string ToolsOverlayTitle => Ru ? "Инструменты" : "Tools";

    public static string DpiBypassOverlayTitle => Ru ? "Обход DPI" : "DPI bypass";

    public static string ToolsTabZapret => Ru ? "Обход DPI" : "DPI bypass";

    public static string ToolsTabTgProxy => Ru ? "Telegram-прокси" : "Telegram proxy";

    public static string AndroidZapretStatusOff => Ru ? "Выключено" : "Off";

    public static string AndroidZapretStatusStandard => Ru ? "Включено: Стандарт" : "On: Standard";

    public static string AndroidZapretStatusAggressive => Ru ? "Включено: Агрессивно" : "On: Aggressive";

    public static string AndroidZapretSectionNotApplicable => Ru
        ? "Эта секция недоступна на Android — порт Zapret использует встроенный механизм sing-box (tls_fragment), без отдельной службы и hosts-файлов."
        : "This section is not applicable on Android — the Zapret port uses sing-box's native tls_fragment with no separate service or hosts files.";

    public static string AndroidTgProxyNotApplicable => Ru
        ? "Telegram-прокси (MTProto) пока не портирован на Android. Используй DPI bypass выше — он обходит блокировку Telegram внутри основного туннеля."
        : "The Telegram MTProto proxy is not ported to Android yet. Use the DPI bypass above — it bypasses Telegram blocking inside the main tunnel.";

    public static string AndroidDpiBypassFooterToggleOn => Ru ? "Включить" : "Turn on";

    public static string AndroidDpiBypassFooterToggleOff => Ru ? "Выключить" : "Turn off";

    public static string AndroidToolsDiagnosticsHeader => Ru ? "Диагностика" : "Diagnostics";

    public static string AndroidToolsRunHealthCheck => Ru ? "Запустить health check" : "Run health check";

    public static string AndroidToolsOpenLog => Ru ? "Открыть лог sing-box" : "Open sing-box log";

    public static string AndroidToolsCheckLeak => Ru ? "Проверить IP-утечку" : "Check IP leak";

    public static string AdvServersSubTabServers => Ru ? "Список серверов" : "Server list";

    public static string AdvServersSubTabCustomJson => Ru ? "Свой конфиг (JSON)" : "Custom Config (JSON)";

    public static string AdvServersTestAll => Ru ? "Проверить все" : "Test all";

    public static string AdvServersDeepVerify => Ru ? "Глубокая проверка" : "Deep verify";

    public static string AdvServersRemove => Ru ? "Удалить сервер…" : "Remove server…";

    public static string AdvServersAddServers => Ru ? "Добавить" : "Add servers";

    public static string AdvSubscribeRefreshAll => Ru ? "Обновить все" : "Refresh all";

    public static string AdvSubscribeAddSubscription => Ru ? "Добавить подписку" : "Add subscription";

    public static string AdvSubscribeNameLabel => Ru ? "Имя" : "Name";

    public static string AdvSubscribeUrlLabel => Ru ? "URL подписки" : "Subscription URL";

    public static string AdvServersCustomJsonExplainer => Ru
        ? "Вставьте JSON для sing-box. При сохранении VPNRouter выберет этот профиль и добавит правила маршрутизации при подключении."
        : "Paste a sing-box JSON profile. Saving selects it for the next connection. VPNRouter adds the routing rules when it connects.";

    public static string AdvServersDeepVerifyAndroidNote => Ru
        ? "На Android Deep verify эквивалентен расширенному TCP+TLS пробу — отдельный sing-box процесс из приложения недоступен."
        : "On Android, Deep verify equals an extended TCP+TLS probe — spawning a separate sing-box process from the app isn't available.";

    public static string AdvSubscribeAggregatedEmpty => Ru
        ? "Серверов пока нет. Обновите подписки."
        : "No servers yet. Refresh your subscriptions.";
    internal static string AndroidEnableSavedSubscription => Ru
        ? "Подписки отключены. Поставьте галочку рядом с нужной подпиской."
        : "Subscriptions are off. Select a checkbox below to enable one.";

    public static string SettingsSectionRules => Ru ? "Правила" : "Rules";

    public static string AdvSettingsRulesAndroidNote => Ru
        ? "Кастомные правила маршрутизации (домен → действие) пока не подключены на Android. Используйте вкладку «Приложения» — там можно выбрать, какие приложения идут через VPN."
        : "Custom routing rules (domain → action) aren't wired into the Android tunnel yet. For now use the Apps tab to choose which apps go through VPN.";

    public static string AdvSettingsAutostartAndroidIntro => Ru
        ? "Чтобы Android запускал VPN после перезагрузки, включите его в системных настройках."
        : "Use Android’s VPN settings to start the VPN automatically after a restart.";

    public static string AdvToolsSubTabZapret => Ru ? "Zapret" : "Zapret";
    public static string AdvToolsSubTabTelegram => Ru ? "Telegram-прокси" : "Telegram proxy";

    public static string AdvToolsZapretAndroidExplainer => Ru
        ? "Android использует встроенный sing-box (tls_fragment) вместо winws.exe. Поэтому секции Status / Strategy / Hosts / Filters / Advanced с десктопа здесь не применимы — управление сводится к выбору режима ниже."
        : "Android uses sing-box's native tls_fragment instead of winws.exe. The desktop Status / Strategy / Hosts / Filters / Advanced sub-sections don't apply — only the mode picker below is meaningful.";

    public static string AdvToolsTelegramAndroidExplainer => Ru
        ? "На Android Telegram-трафик идёт через основной VPN-туннель — отдельный MTProto-демон не нужен. Кнопка ниже открывает приложение Telegram, если оно установлено."
        : "On Android, Telegram traffic is routed through the main VPN tunnel — no separate MTProto daemon is needed. The button below opens the Telegram app if it's installed.";

    public static string AdvToolsOpenTelegram => Ru ? "Открыть Telegram" : "Open Telegram";

    public static string AdvToolsTelegramNotInstalled => Ru
        ? "Telegram не установлен — открываю Play Store."
        : "Telegram is not installed — opening Play Store.";

    public static string AdvPublicSubTabSearch => Ru ? "▶ Поиск" : "▶ Search";
    public static string AdvPublicSubTabSaved  => Ru ? "Сохранённые" : "Saved";

    public static string AdvPublicFindButton => Ru
        ? "✓✓ Найти рабочие конфиги"
        : "✓✓ Find working configs";

    public static string AdvPublicSettingsExpand => Ru ? "▾ Настройки" : "▾ Settings";

    public static string SubsIntroTitle => Ru ? "Подписок пока нет" : "No subscriptions yet";
    public static string SubsIntroBody => Ru
        ? "Подписка — это ссылка от вашего VPN-провайдера со списком серверов. Вставьте её ниже или отсканируйте QR-код и нажмите «Добавить»."
        : "A subscription is a link from your VPN provider with its list of servers. Paste it below or scan its QR code, then tap Add.";

    public static string AdvPublicConnect => Ru ? "Подключить" : "Connect";

    public static string AdvPublicCacheEmpty => Ru
        ? "Нажмите кнопку выше, чтобы найти рабочие публичные конфиги."
        : "Click the button above to find working public configs.";

    public static string AdvPublicSelectRow => Ru
        ? "Выберите конфиг из списка и нажмите «Подключить»."
        : "Select a config from the list and click Connect.";

    public static string ConflictOtherVpnDetectedTitle => Ru
        ? "Обнаружен другой VPN-клиент"
        : "Another VPN client detected";

    public static string ConflictOtherVpnDetectedMessage(string processName, int pid) => Ru
        ? $"Обнаружен другой VPN-клиент: {processName} (PID {pid}). " +
          $"Один VPN держит TUN-адаптер за раз. Остановите {processName} перед запуском VPNRouter."
        : $"Another VPN client detected: {processName} (PID {pid}). " +
          $"Only one VPN can hold the TUN adapter at a time. Stop {processName} before launching VPNRouter.";

    public static string ConflictRefreshButton => Ru ? "Проверить ещё раз" : "Refresh";

    public static string ZapretAvBlockToast => Ru
        ? "Zapret (winws.exe) был остановлен сразу после запуска. Возможно его блокирует антивирус. " +
          "Папка Zapret: " + Services.ZapretUpdater.PackageDisplayPath
        : "Zapret (winws.exe) exited immediately after launch. Likely an antivirus is blocking it. " +
          "Zapret folder: " + Services.ZapretUpdater.PackageDisplayPath;

    public static string ZapretAvBlockCopyPath => Ru ? "Скопировать путь" : "Copy path";

    // Android versions of desktop strings: touch wording, and no text symbols (the Android UI draws icons).
    public static string FcConnectHintTouch => Ru
        ? "Выберите строку и нажмите «Подключить к выбранному»"
        : "Tap a row, then Connect to selected";
    public static string FcConnectNeedsVerifyTouch => Ru
        ? "Дождитесь, пока конфиг пройдёт проверку, и подключайтесь."
        : "Wait until the config is verified, then connect.";

    internal static string AndroidHomeSourceHint => Ru
        ? "Вставьте ссылку или отсканируйте QR-код."
        : "Paste a link or scan a QR code.";
    internal static string AndroidHomeSelectApps => Ru
        ? "Выбрать приложения"
        : "Choose apps";
    internal static string AndroidHomeStrictSummary => Ru
        ? "В суперстрогом режиме сохранённый выбор приложений временно не действует."
        : "Super-strict mode temporarily overrides your saved app selection.";
    internal static string AndroidHomeScanSource => Ru
        ? "Сканировать QR-код сервера или подписки"
        : "Scan a server or subscription QR code";
    internal static string AndroidQuickAddSave => Ru
        ? "Сохранить"
        : "Save";
    internal static string AndroidQuickAddPaste => Ru
        ? "Вставить"
        : "Paste";
    internal static string AndroidQuickAddEmptyClipboard => Ru
        ? "В буфере обмена нет текста. Скопируйте ссылку и попробуйте снова."
        : "No text on the clipboard. Copy a link and try again.";
    internal static string AndroidQuickAddInvalid => Ru
        ? "Нужна ссылка на сервер или подписку."
        : "Enter a server or subscription link.";
    internal static string AndroidVpnPermissionCancelled => Ru
        ? "Нет разрешения на VPN. Повторите подключение и подтвердите запрос Android."
        : "VPN permission was not granted. Connect again and approve the Android prompt.";
    internal static string AndroidVpnPermissionKept => Ru
        ? "Запрос отменён."
        : "Request cancelled.";

    internal static string AndroidLogHeading => Ru
        ? "Журнал подключения"
        : "Connection log";
    internal static string AndroidReloadLog => Ru
        ? "Обновить журнал"
        : "Refresh log";
    internal static string AndroidShowDiagnostics => Ru
        ? "Технические подробности"
        : "Technical details";
    internal static string AndroidHideDiagnostics => Ru
        ? "Скрыть подробности"
        : "Hide details";
    internal static string AndroidChecksScope => Ru
        ? "Проверены файлы и компоненты приложения. Прохождение трафика через VPN здесь не проверяется."
        : "These checks cover app files and components. They do not verify traffic through the VPN.";
    internal static string AndroidCheckRawMissing => Ru
        ? "Не удалось сохранить копию отчёта. Подробности доступны до закрытия окна."
        : "Could not save a copy. Details are available until you close this screen.";
    internal static string AndroidShareUnavailable => Ru
        ? "Архив сохранён. Не удалось открыть меню отправки Android."
        : "The archive was saved. Could not open Android’s share menu.";
    internal static string AndroidRestartFailed => Ru
        ? "Не удалось перезапустить приложение."
        : "Could not restart the app.";
    internal static string AndroidHealthUnknown => Ru
        ? "См. технические подробности."
        : "See technical details.";

    internal static string AndroidDiscardJson => Ru
        ? "Отменить правки"
        : "Discard edits";
    internal static string AndroidClearJson => Ru
        ? "Очистить черновик"
        : "Clear draft";
    internal static string AndroidRemoveJson => Ru
        ? "Удалить профиль"
        : "Delete profile";
    internal static string AndroidDiscardJsonWarning => Ru
        ? "Несохранённые изменения пропадут. Сохранённый профиль останется на устройстве."
        : "Unsaved changes will be lost. The saved profile will remain on this device.";
    internal static string AndroidClearJsonWarning => Ru
        ? "Черновик JSON исчезнет из редактора."
        : "The JSON draft will be removed from the editor.";
    internal static string AndroidDeleteJsonWarning => Ru
        ? "Сохранённый профиль JSON исчезнет с устройства. Чтобы вернуть его, понадобится исходный JSON."
        : "The saved JSON profile will be deleted from this device. You will need the original JSON to restore it.";
    internal static string AndroidJsonSaved => Ru
        ? "Профиль сохранён и выбран для следующего подключения."
        : "Profile saved and selected for the next connection.";
    internal static string AndroidJsonValid => Ru
        ? "Структура JSON подходит для импорта. Подключение не проверялось."
        : "The JSON structure is suitable for import. The connection has not been tested.";
    internal static string AndroidJsonStale => Ru
        ? "Профиль уже изменился. Откройте редактор заново и проверьте данные."
        : "The profile changed. Reopen the editor and review it.";
    internal static string AndroidConfirmRemoveRow => Ru
        ? "Удалить выбранный сервер?"
        : "Remove the selected server?";
    internal static string AndroidRemoveRowWarning => Ru
        ? "Сервер исчезнет из списка на устройстве. После обновления подписки он может появиться снова."
        : "This removes the server from the list on this device. Refreshing a subscription may restore it.";
    internal static string AndroidRemoveRowChanged => Ru
        ? "Выбранный сервер изменился. Проверьте выбор и повторите попытку."
        : "The selected server changed. Check the selection and try again.";
    internal static string AndroidStopProbe => Ru
        ? "Остановить проверку"
        : "Stop testing";
    internal static string AndroidProbeStopped => Ru
        ? "Проверка остановлена."
        : "Testing stopped.";
    internal static string AndroidProbeRunning => Ru
        ? "Идёт проверка отклика"
        : "Checking server response";
    internal static string AndroidServerInputInvalid => Ru
        ? "Не удалось распознать ссылки. Проверьте их формат."
        : "Could not read the server links. Check their format.";
    internal static string AndroidInputNotSaved => Ru
        ? "Часть ссылок не распознана. Исправьте их и повторите добавление. Список не изменён."
        : "Some links could not be read. Check the entries and add them again. The list is unchanged.";
    internal static string AndroidProbesOnly => Ru
        ? "Измеряется отклик сервера. Передача через VPN не проверяется."
        : "This measures server response, without checking VPN traffic.";
    internal static string AndroidRowUnavailable => Ru
        ? "Список изменился. Выберите его заново."
        : "The list has changed. Select it again.";
    internal static string AndroidEditPending => Ru
        ? "Сначала сохраните или отмените текущее изменение."
        : "Save or cancel the current edit first.";
    internal static string AndroidInlineRefreshFailed => Ru
        ? "Не удалось обновить этот источник."
        : "Could not refresh this source.";
    internal static string AndroidInlineRefreshCached => Ru
        ? "Обновление не удалось. Доступен сохранённый список."
        : "Refresh failed. The saved list is still available.";
    internal static string AndroidSubscribeNameHint => Ru
        ? "Название (необязательно)"
        : "Name (optional)";
    internal static string AndroidSubscribeTitle => Ru
        ? "Изменить подписку"
        : "Edit subscription";
    internal static string AndroidSavedRowAvailable => Ru
        ? "Выбрано"
        : "Selected";

    internal static string AndroidSaveNewSource => Ru
        ? "При смене ссылки прежний список серверов этой подписки будет удалён. После сохранения обновите подписку."
        : "Changing the link clears this subscription’s previous servers. Refresh the subscription after saving.";
    internal static string AndroidRemoveManualRow => Ru
        ? "Сервер будет удалён из ручного списка. Чтобы вернуть его, понадобится исходная ссылка."
        : "This removes the server from the manual list. To add it back, you will need the original link.";
    internal static string AndroidDiscardEdits => Ru
        ? "Не сохранять"
        : "Discard changes";
    internal static string AndroidKeepEditing => Ru
        ? "Продолжить редактирование"
        : "Keep editing";
    internal static string AndroidDraftDiscard => Ru
        ? "Закрыть без сохранения?"
        : "Close without saving?";
    internal static string AndroidDraftDiscardBody => Ru
        ? "Несохранённые имя и ссылка будут потеряны. Сохранённая подписка останется без изменений."
        : "The unsaved name and link will be lost. Your saved subscription will stay unchanged.";
    internal static string AndroidDraftReset => Ru
        ? "Подписка изменилась. Откройте её заново, чтобы проверить данные."
        : "This subscription changed. Reopen it and check the details.";
    internal static string AndroidQrForSubscription => Ru
        ? "Сканировать ссылку на подписку"
        : "Scan subscription link";
    internal static string AndroidScanUrlOnly => Ru
        ? "Нужен QR-код подписки. Код отдельного сервера можно добавить на главном экране."
        : "Scan a subscription code here. To add a single server, use the home screen.";
    internal static string AndroidServerAdded => Ru
        ? "Добавлено серверов — {0}."
        : "Servers added: {0}.";
    internal static string AndroidRouteInUse => Ru
        ? "Этот узел нужен другим серверам. Сначала удалите связанные с ним серверы."
        : "Other servers use this hop. Remove the dependent servers first.";
    internal static string AndroidServerDuplicates => Ru
        ? "Такие серверы уже есть в списке."
        : "These servers are already on the list.";
    internal static string AndroidRefreshUnavailable => Ru
        ? "Это обновление не удалось применить. Проверьте ссылку и повторите попытку."
        : "Could not apply this update. Check the link and try again.";

    internal static string AndroidAllApps => Ru
        ? "Все приложения"
        : "All apps";
    internal static string AndroidChooseCategory => Ru
        ? "Категории приложений"
        : "App categories";
    internal static string AndroidCategoryMembers => Ru
        ? "Состав категории"
        : "Category members";
    internal static string AndroidMemberCount => Ru
        ? "В категории: {0}"
        : "In category: {0}";
    internal static string AndroidEditCategoryMembers => Ru
        ? "Отметьте приложения для этой категории. Их маршруты останутся прежними."
        : "Check the apps to group here. Their routing will stay the same.";
    internal static string AndroidCategoryDelete => Ru
        ? "Удалить категорию?"
        : "Delete category?";
    internal static string AndroidCategoryOnly => Ru
        ? "Список категории исчезнет. Выбор приложений для VPN сохранится."
        : "The category will be removed. Your VPN app selection will stay the same.";
    internal static string AndroidDeleteCategory => Ru
        ? "Удалить категорию"
        : "Delete category";
    internal static string AndroidCategoryTotals => Ru
        ? "В категории: {0} · Отмечено: {1}"
        : "In category: {0} · Checked: {1}";
    internal static string AndroidCurrentCategory => Ru
        ? "Текущая категория"
        : "Current category";
    internal static string AndroidCategoryExists => Ru
        ? "Такая категория уже есть. Выберите другое имя."
        : "A category with this name already exists. Choose a different name.";
    internal static string AndroidCategoryFailed => Ru
        ? "Не удалось сохранить категорию. Проверьте её и попробуйте ещё раз."
        : "Could not save this category. Check it and try again.";
    internal static string AndroidPickerChanged => Ru
        ? "Настройки приложений изменились. Показан сохранённый список."
        : "App settings changed. The saved selection is shown.";
    internal static string AndroidPickerStrict => Ru
        ? "В строгом режиме все приложения используют VPN. Выбор ниже сохранится на случай отключения режима."
        : "Strict mode sends all apps through VPN. The selection below applies when strict mode is off.";
    internal static string AndroidPickerNoCategoryApps => Ru
        ? "В этой категории нет приложений. Выберите другую категорию или проверьте список системных приложений."
        : "No apps in this category. Choose another category or include system apps.";
    internal static string AndroidPickerNoMatches => Ru
        ? "В этой категории совпадений нет. Измените запрос или выберите «Все приложения»."
        : "No matches in this category. Change your search or choose All apps.";
    internal static string AndroidPickerEmptyCustom => Ru
        ? "В категории пока нет приложений. Нажмите «Состав категории», чтобы добавить их."
        : "This category is empty. Choose Category members to add apps.";
    internal static string AndroidPickerModeThrough => Ru
        ? "Для отмеченных приложений"
        : "Route checked apps";
    internal static string AndroidPickerMembership => Ru
        ? "Готово"
        : "Done";
    internal static string AndroidPickerCategoryBack => Ru
        ? "К приложениям"
        : "Back to apps";
    internal static string AndroidPickerConfirm => Ru
        ? "Сохранить выбор"
        : "Save selection";
    internal static string AndroidPickerPending => Ru
        ? "Изменения вступят в силу при следующем подключении после сохранения."
        : "Save the changes to apply them on the next connection.";
    internal static string AndroidPickerRetry => Ru
        ? "Повторить загрузку"
        : "Retry loading";

    internal static string AndroidStrictHint => Ru
        ? "Трафик разрешён только через VPN. Исключения и доступ к локальной сети приостановлены. Если Android не подтвердит блокировку соединений без VPN, подключение не запустится."
        : "Only VPN traffic is allowed. Exceptions and local network access are suspended. The connection cannot start until Android confirms that non-VPN traffic is blocked.";
    internal static string AndroidStrictOverride => Ru
        ? "Обычные правила и исключения сохранены. Они снова начнут действовать после отключения суперстрогого режима."
        : "Your routing rules and exceptions are saved. They will apply again when you turn off super-strict mode.";
    internal static string AndroidRouteAllHint => Ru
        ? "VPN для всех приложений. Исключения по направлениям задаются отдельно."
        : "Use VPN for all apps. Destination exceptions are configured separately.";
    internal static string AndroidRouteBypassHint => Ru
        ? "Для российских доменов и IP-адресов используйте прямое соединение. Сайты увидят ваш обычный IP-адрес."
        : "Connect directly to Russian domains and IP addresses. These sites will see your regular IP address.";
    internal static string AndroidSettingsApplying => Ru
        ? "Переподключение…"
        : "Reconnecting…";
    internal static string AndroidSettingsApplied => Ru
        ? "VPN переподключён с новыми настройками."
        : "VPN reconnected with the new settings.";
    internal static string AndroidSettingsNextStart => Ru
        ? "Настройки сохранены. Вступят в силу при следующем подключении."
        : "Settings saved. They will take effect the next time you connect.";
    internal static string AndroidUpdateAvailableHere => Ru
        ? "Доступна версия {0}. Обновить можно на главном экране."
        : "Version {0} is available. Update from the Home screen.";
    internal static string AndroidUpdateTitleOnly => Ru
        ? "Доступна версия {0}"
        : "Version {0} available";
    internal static string AndroidUpdateStarted => Ru
        ? "Загрузка обновления…"
        : "Downloading update…";

    internal static string AndroidPublicWarning => Ru
        ? "Этот публичный сервер станет выбранным для VPN. Его оператор может видеть, какие сайты вы посещаете и когда. Проверка соединения не подтверждает надёжность оператора."
        : "This public server will become your selected VPN server. Its operator may see which sites you visit and when. A connection check does not establish trust.";
    internal static string AndroidPublicClear => Ru
        ? "Удалить все сохранённые публичные серверы?"
        : "Remove all saved public servers?";
    internal static string AndroidPublicRemoval => Ru
        ? "Это изменит только список сохранённых публичных серверов. Активное соединение останется прежним."
        : "This changes only the saved public server list. The active connection will stay the same.";
    internal static string AndroidPublicRemovalFailed => Ru
        ? "Не удалось изменить сохранённый список. Обновите его и повторите попытку."
        : "Could not change the saved list. Refresh it and try again.";
    internal static string AndroidPublicCheckFailed => Ru
        ? "Завершить проверку не удалось. Попробуйте ещё раз."
        : "Could not complete the check. Try again.";
    internal static string AndroidPublicRecheck => Ru
        ? "Сначала проверьте выбранный сервер."
        : "Recheck the selected server first.";
    internal static string AndroidPublicNoReply => Ru
        ? "Сервер не прошёл проверку. Выберите другой или повторите проверку."
        : "This server failed the check. Choose another or try again.";
    internal static string AndroidPublicTarget => Ru
        ? "Число серверов"
        : "Number of servers";
    internal static string AndroidPublicTotal => Ru
        ? "Серверов в списке — {0}"
        : "Servers on the list: {0}";
    internal static string AndroidPublicTargetStep => Ru
        ? "Число серверов, от 1 до 50"
        : "Number of servers, 1 to 50";
    internal static string AndroidPublicLatencyStep => Ru
        ? "Задержка в миллисекундах, от 50 до 2000"
        : "Latency in milliseconds, 50 to 2000";
    internal static string AndroidDecrease => Ru
        ? "Уменьшить"
        : "Decrease";
    internal static string AndroidIncrease => Ru
        ? "Увеличить"
        : "Increase";
    internal static string AndroidPublicUpdated => Ru
        ? "Проверка пройдена."
        : "Check passed.";
    internal static string AndroidPublicSavedUnavailable => Ru
        ? "Не удалось открыть сохранённые серверы. Список не изменён."
        : "Could not read the saved servers. The list has not changed.";
    internal static string AndroidPublicCancelled => Ru
        ? "Поиск остановлен. Проверку прошли {0}."
        : "Search stopped. Verified servers: {0}.";
    internal static string AndroidPublicNoSelection => Ru
        ? "Выберите сервер из списка."
        : "Choose a server from the list.";

    internal static string AndroidPublicVerifyButton => Ru
        ? "Проверить выбранный"
        : "Test selected";
    internal static string AndroidPublicNeedsCheck => Ru
        ? "Нужна проверка"
        : "Check needed";
    internal static string AndroidPublicNotVerified => Ru
        ? "Проверка не пройдена"
        : "Check failed";
    internal static string AndroidPublicRemoveOne => Ru
        ? "Удалить из сохранённых?"
        : "Remove from Saved?";
    internal static string AndroidPublicVerified => Ru
        ? "Проверен"
        : "Verified";
    internal static string AndroidPublicEmpty => Ru
        ? "Здесь появятся серверы, прошедшие проверку."
        : "Servers that pass the checks will appear here.";
    internal static string AndroidPublicSettings => Ru
        ? "Условия поиска"
        : "Search criteria";
    internal static string AndroidPublicLimit => Ru
        ? "Максимальная задержка, мс"
        : "Max. latency, ms";
    internal static string AndroidPublicTestCancel => Ru
        ? "Проверка остановлена. Прошлые результаты сохранены."
        : "Check stopped. Previous results kept.";

    internal static string AndroidCameraUnavailable => Ru
        ? "Камера недоступна. Вставьте ссылку в поле."
        : "The camera is unavailable. Paste a link instead.";
    internal static string AndroidScanReview => Ru
        ? "Проверьте ссылку перед подключением."
        : "Review the link before connecting.";

    internal static string AndroidNotificationTitle => Ru
        ? "Уведомление о VPN"
        : "VPN notification";
    internal static string AndroidNotificationBody => Ru
        ? "В шторке можно увидеть состояние VPN и отключиться, не открывая приложение. VPN работает и без уведомлений."
        : "Check the VPN status and disconnect from the notification shade. The VPN also works without notifications.";
    internal static string AndroidNotificationAction => Ru
        ? "Включить уведомления"
        : "Enable notifications";
    internal static string AndroidNotificationManage => Ru
        ? "Уведомления в настройках Android"
        : "Android notification settings";
    internal static string AndroidNotificationDeclined => Ru
        ? "Уведомления выключены. Управлять VPN можно в приложении."
        : "Notifications are off. You can still control the VPN in the app.";
    internal static string AndroidSettingsUnavailable => Ru
        ? "Не удалось открыть настройки. Откройте настройки Android вручную."
        : "Could not open settings. Open Android settings manually.";
    internal static string AndroidHomeKeepOff => Ru
        ? "Скрыть"
        : "Dismiss";
    internal static string AndroidHomeLockdownBody => Ru
        ? "В настройках Android можно блокировать доступ в интернет без VPN. В этом случае приложения, исключённые из VPN, тоже могут потерять доступ к сети."
        : "Android can block internet access when the VPN is off. Apps excluded from the VPN may also lose network access.";
    internal static string AndroidHomeLockdownTitle => Ru
        ? "Если связь с VPN прервётся"
        : "If the VPN disconnects";
    internal static string AndroidHomeLockdownAction => Ru
        ? "Настройки VPN"
        : "VPN settings";
    internal static string AndroidNoticeStarting => Ru
        ? "Служба запущена. Нажмите, чтобы проверить соединение."
        : "Service running. Tap to check the connection.";
    internal static string AndroidNoticeChannel => Ru
        ? "Состояние VPN"
        : "VPN status";
    internal static string AndroidNoticeChannelDetail => Ru
        ? "Состояние соединения и кнопка отключения"
        : "Connection status and disconnect action";
    internal static string AndroidNoticeLive => Ru
        ? "Туннель активен. Нажмите, чтобы открыть VPNRouter."
        : "Tunnel active. Tap to open VPNRouter.";

    internal static string AndroidUpdateSettings => Ru
        ? "Открыть настройки"
        : "Open settings";
    internal static string AndroidUpdateCheckAccess => Ru
        ? "Вернитесь в VPNRouter после изменения разрешения. Установку нужно подтвердить отдельно."
        : "Return to VPNRouter after changing access. Installation requires a separate confirmation.";
    internal static string AndroidUpdateInstallHandoff => Ru
        ? "Установщик открыт. Завершите установку в Android. Если вы отменили установку, можно повторить попытку."
        : "Installer opened. Finish the installation in Android. If you cancelled, you can try again.";
    internal static string AndroidUpdateLaunch => Ru
        ? "Проверяем файл перед запуском установщика…"
        : "Checking the file before opening the installer…";
    internal static string AndroidUpdateFetchError => Ru
        ? "Не удалось загрузить файл обновления. Проверьте соединение и повторите попытку."
        : "Could not download the update file. Check your connection and try again.";
    internal static string AndroidUpdateFetchHint => Ru
        ? "Сначала скачайте файл. Установку нужно подтвердить отдельно."
        : "Download the file first. You can review it before starting installation.";
    internal static string AndroidUpdateRetryInstall => Ru
        ? "Повторить установку"
        : "Retry installation";

    internal static string AndroidPublicReadRetry => Ru
        ? "Загрузить список ещё раз"
        : "Reload saved servers";
    internal static string AndroidPublicNotSaved => Ru
        ? "Не удалось сохранить новые серверы. Они остались в результатах поиска."
        : "Could not save the new servers. They are still in the search results.";
    internal static string AndroidPublicCheckNotSaved => Ru
        ? "Результат проверки виден здесь, но сохранить его не удалось."
        : "The check result is shown here, but could not be saved.";

    internal static string AndroidQrScanAny => Ru
        ? "Наведите камеру на QR-код сервера или подписки"
        : "Scan a server or subscription QR code";
    internal static string AndroidQrScanSubscription => Ru
        ? "Наведите камеру на QR-код подписки"
        : "Scan a subscription QR code";
}

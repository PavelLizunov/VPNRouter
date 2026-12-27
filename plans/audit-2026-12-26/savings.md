# Что можно сократить

Включены только проверенные варианты с положительной экономией. Имена файлов ведут к первому затрагиваемому диапазону каждого файла. Все диапазоны и доводы обеих сторон есть в [таблице](review.csv). Оценки применимы к исходной версии 9d793080.

## Недостижимый код и лишние проверки · 1287 стр.

### A01-11 · Экраны обмена полными конфигурациями строятся при каждом запуске, но не могут открыться.

**582 стр.** Из 583 вычтено 1 на замену. Риск — средний.

[AndroidApp.Back.cs:26](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.Back.cs#L26-L27) [AndroidApp.ConfigShare.cs:20](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.ConfigShare.cs#L20-L29) [AndroidApp.axaml.cs:388](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.axaml.cs#L388-L389)

Обе панели скрыты (AndroidApp.ConfigShare.cs:164,344), оба пункта меню равны null. MainActivity.cs:905–919 лишь принимает результаты. OPEN-DEFECTS.md:217 подтверждает отсутствие входа. Прекращение поддержки публичных HideExportOverlay и HideImportOverlay не доказано.

Исключить из удаления оба публичных метода и их поля. Сохранить привязку главного ввода, профили, быстрое добавление, выбор файла и QR. Не открывать импорт при сбое резервной копии (AndroidConfigShare.cs:85–98).

### P01-39 · Старый сборщик лицензий NuGet вызывается только собственным тестом.

**108 стр.** Из 108 вычтено 0 на замену. Риск — низкий.

[build_package.py:348](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/build_package.py#L348-L410) [test_build_package.py:597](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_build_package.py#L597)

Уже в fbae13f5 main вызывал collect_license_evidence. В build_package.py:775,790-799 отдельно копируют лицензии проекта и проверяют зависимости по каталогу. У gather_nuget_licenses остались подмена на 597 и тест на 650. В PKGBUILD, обоих импортирующих сценариях CI, business и внешних снимках других вызовов нет.

Удалить только старый поиск, его подмену и прямой тест. Сохранить проверки версий, байтов и целевой платформы из test_license_evidence.py:772-794,850-872. Координировать удаление строки 597 с P01-47.

### A01-05 · Ветка Tools недостижима, старые элементы DPI не создаются.

**82 стр.** Из 82 вычтено 0 на замену. Риск — средний.

[AndroidApp.AdvancedShell.cs:24](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.AdvancedShell.cs#L24) [AndroidApp.DpiBypass.cs:1](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.DpiBypass.cs#L1-L69) [AndroidApp.Tools.cs:394](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.Tools.cs#L394-L397)

Фильтр на AndroidApp.AdvancedShell.cs:66–69 исключает Tools. Явные переходы, включая AndroidApp.SimpleAssistant.cs:431–434, её не выбирают. Вопреки обоснованию, _settingsDpiBypassMode тоже не создаётся. AndroidConfigBuilder.cs:58,72 читает сохранённый режим независимо.

Убрать только указанные ветки, старые поля и ссылки. Сохранить чтение режима и проверку конфигураций. Не учитывать восемь строк Tools повторно.

### A01-13 · Обновление прежнего списка серверов всегда останавливается на первой проверке.

**52 стр.** Из 52 вычтено 0 на замену. Риск — низкий.

[AndroidApp.ConfigShare.cs:626](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.ConfigShare.cs#L626) [AndroidApp.CustomConfig.cs:55](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.CustomConfig.cs#L55) [AndroidApp.SubscribePage.cs:1043](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.SubscribePage.cs#L1043) [AndroidApp.TestHook.cs:154](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.TestHook.cs#L154) [AndroidApp.axaml.cs:62](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.axaml.cs#L62-L63)

UpdateServerListView останавливается на AndroidApp.CustomConfig.cs:60 до чтения выбора. Список на экране строит RebuildServerList из _srvCurrentSub, а AndroidStorage.GetServers на строках 473–478 изолирует повреждённые данные.

Убрать старый шаблон и вызовы, включая оба пути TESTHOOK. Сохранить восстановление данных, обновление подписок и действующего списка.

### T01-01 · Все проверки обращаются к внутреннему поиску сервера, который больше не вызывает приложение.

**36 стр.** Из 36 вычтено 0 на замену. Риск — низкий.

[ActiveServerMatcherTests.cs:1](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/ActiveServerMatcherTests.cs#L1-L36)

В 7b5b2342 убран вызов ActiveServerMatcher.FindName из окна. Теперь MainWindowViewModel.cs:634-660 берёт данные принятого туннеля, участника группы или редактора. В business остались те же три вызова из тестов. У внутреннего класса нет привязки или регистрации.

Убирать тесты только вместе с самим поиском. Сохранить SimpleConnectStatusTests.cs:842-858, где отдельно проверены действующая и ожидающая настройки.

### A01-25 · Поворот правой стрелки на 90 градусов больше нигде не вызывается.

**20 стр.** Из 20 вычтено 0 на замену. Риск — низкий.

[AndroidApp.Icons.cs:4](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.Icons.cs#L4)

SetChevronOpen приватный, регистрации в разметке или обработчиках нет. UpdateFcAdvancedToggle вызывает SetDisclosureChevron с поворотом на 180 градусов. В AddChipTransitions остаются BrushTransition и Transitions.

Снять только старый поворот и два связанных импорта. Проверить разворачивание настроек и переходы при включённой и отключённой анимации.

### A02-20 · Подсказка пустого списка находится внутри скрытого контейнера

**19 стр.** Из 21 вычтено 2 на замену. Риск — низкий.

[AndroidApp.SubscribePage.cs:23](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.SubscribePage.cs#L23)

На SubscribePage.cs:117–134 подсказка создаётся скрытой. Когда на 669 её показывают, UpdateSubscribeEmptyState уже скрыл родительскую прокрутку через массив на 229. При наличии записей строка 673 скрывает саму подсказку. Отдельное вступление остаётся видимым при нуле.

Поместить _subsListStack прямо в прокрутку, упростить защиту на 662. Проверить ноль записей, все отключённые подписки, удаление последней, перевод и высоту редактора. Оставить _subsAggEmptyHint.

### H02-23 · Набор ключей уровня очищается дважды, а первый объект параметров всегда открывает новый уровень

**18 стр.** Из 19 вычтено 1 на замену. Риск — низкий.

[ProtocolParser.cs:71](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Protocol/ProtocolParser.cs#L71-L74)

ProtocolParser.cs:92-95 запрещает второе params. До него остальные допустимые поля корня потребляют скаляры. При вложении на 62-70 набор создаётся до доступа, при закрытии на 80 уже очищается. Массивы не создают ключей.

Добавить набор для params один раз. Сохранить Clear на выходе и сравнение Ordinal. Сверить одинаковые имена в соседних объектах массива, дубликат внутри объекта и повтор params.

### V01-01 · Поиск подписи подключённого сервера остался только в тестах.

**16 стр.** Из 16 вычтено 0 на замену. Риск — средний.

[ActiveServerMatcher.cs:1](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/ActiveServerMatcher.cs#L1-L16)

Коммит 7b5b2342 убрал рабочие вызовы. Теперь MainWindowViewModel.cs:636-651 берёт имя из принятого туннеля или его наблюдаемого участника, без поиска по адресу. В обеих ветках остались только ActiveServerMatcherTests.cs:18,24,34. SimpleConnectStatusTests.cs:842-858 уже отличает работающий выбор от ожидающего.

Удалять внутренний класс вместе с пересмотром T01-01. Проверить принятую запись при общем адресе, неизвестного участника и отсутствие туннеля. Не переносить в рабочий путь устаревшее угадывание по имени хоста.

### A01-29 · Приватный метод записи в буфер обмена остался без вызовов.

**15 стр.** Из 15 вычтено 0 на замену. Риск — низкий.

[AndroidApp.Notifications.cs:310](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.Notifications.cs#L310-L324)

Метод CopyToClipboard с двумя аргументами закрыт в AndroidApp. Вызовов, привязок и регистрации в Android нет. OnMenuExportDiagClicked запускает ShareDiagnosticsZip, настольный метод принимает один аргумент и не подключён к Android.

Убрать только этот метод. Проверить открытие журнала и системную отправку диагностического архива в обеих сборках.

### S01-22 · Два внутренних типа для JSON больше не участвуют в обмене с Clash.

**15 стр.** Из 15 вычтено 0 на замену. Риск — низкий.

[AppJsonContext.cs:22](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Json/AppJsonContext.cs#L22-L23) [ClashSingBoxApi.cs:637](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ClashSingBoxApi.cs#L637-L647)

В 69affadd чтение ConnectionsDto заменено потоком, в 2418c5de прекращена отправка ClashSetConfigDto. В снимке остались объявления и регистрация в AppJsonContext.cs:22–23. Для List<JsonElement> отдельного потребителя не найдено. В business на 2ece93ee ClashSingBoxApi.cs:94 по-прежнему создаёт запрос.

Удалять два внутренних типа и регистрации только в проверяемой версии. Сохранить интерфейс, отказ без запроса и ClashSelectProxyDto. Проверить генерацию для Core и Android, потоковый разбор и отсутствие PUT при перезагрузке.

### H02-30 · Словарь отмены запросов на уровне обработчика всегда пуст

**14 стр.** Из 14 вычтено 0 на замену. Риск — низкий.

[RouterBackend.cs:2](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/RouterBackend.cs#L2)

В словарь из RouterBackend.cs:50 ни одна ветвь не добавляет записей. На 541,667-672 только удаление и очистка, в business то же. Рабочая отмена идёт через ProtocolDispatcher.cs:77-80,158-175 до вызова обработчика.

Убрать словарь, импорт и недостижимые действия. Сохранить проверку прямого вызова и его ответ с id и cancelled=false. Проверить отмену активного запроса по протоколу.

### P01-40 · Резервное определение версии .NET используется лишь при прямом вызове из теста или неполной подмене.

**11 стр.** Из 19 вычтено 8 на замену. Риск — низкий.

[build_package.py:487](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/build_package.py#L487-L493) [test_build_package.py:1303](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_build_package.py#L1303)

В build_package.py:279-301 успешная публикация всегда возвращает версию. На 788 поиск dotnet ещё нужен для каталога SDK, на 835 он повторяется зря. В test_build_package.py:563,670 обе подмены возвращают None. Простая проверка верхней границы на 1304-1305 пропустит даже пустую версию.

Передать фактическую версию и сохранить предел 128 символов. В тесте сверить точный префикс длинной строки. Оценка включает одну оставшуюся подмену после P01-47. При отдельной правке вернуть строку из обеих подмен.

### H02-21 · Второй корневой объект и незаконченный корень уже отвергаются JSON-ридером

**10 стр.** Из 10 вычтено 0 на замену. Риск — низкий.

[ProtocolParser.cs:31](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Protocol/ProtocolParser.cs#L31)

ProtocolParser.cs:35 создаёт Utf8JsonReader на конечном блоке с одним допустимым значением. После закрытия корня новые данные и обрыв объекта приводят к JsonException до ручных проверок. Счётчик на 49 всегда равен единице.

Убрать счётчик и недостижимые отказы. Дочитывать весь буфер, сохранить проверку объекта и обработку исключений. Сверить два корня, хвост, пробелы и обрыв после id.

### S04-04 · Полученная кодировка консоли нигде не читается.

**10 стр.** Из 18 вычтено 8 на замену. Риск — средний.

[FirewallManager.cs:2](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FirewallManager.cs#L2)

ProcessRunner.cs:117-135 не задаёт кодировку вывода, а FindRulesByPrefixes получает строку. История до 1c7f600f прямо объясняет отказ от ConsoleEncoding. Однако RegisterProvider на 60 меняет доступность кодовых страниц во всём процессе.

Убрать только запрос OEM и неиспользуемое значение. В фабрике DefaultRunner оставить защищённую регистрацию на Windows до создания исполнителя. Сверить порядок и локализованный вывод netsh.

### S07-20 · Два отдельных обработчика ошибок системной библиотеки делают то же, что общий.

**10 стр.** Из 10 вычтено 0 на замену. Риск — низкий.

[SingBoxRuntimePolicy.cs:483](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxRuntimePolicy.cs#L483-L492)

В ValidateLinux:483–497 оба специальных исключения наследуют Exception. Все три ветки возвращают false с Untrusted без раздельной диагностики. Ошибка открытия с ENOENT обрабатывается отдельно в 329–338.

Оставить общий отказ и различение отсутствующего файла. Не менять отдельную защиту TryGetCurrentEuid и освобождение SafeFileHandle.

### A01-14 · Поля счётчиков и снимок цели поиска никто не читает, один цвет запрашивается впустую.

**9 стр.** Из 12 вычтено 3 на замену. Риск — низкий.

[AndroidApp.FreeConfigs.cs:36](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.FreeConfigs.cs#L36-L37)

В BuildSpinnerControl ссылка на display копируется для обработчиков, поля только получают результат через out. В FindAsync на строке 909 уходит локальный target. В BuildFcRow свой textP.

Оставить один локальный display для строки 643 и двух обработчиков, убрать лишние поля, снимок и чтение кисти. Проверить оба счётчика после смены темы.

### A01-27 · Построитель меню поддерживает отсутствующий обработчик, пустую иконку и отказ от закрытия без единого такого вызова.

**9 стр.** Из 12 вычтено 3 на замену. Риск — низкий.

[AndroidApp.KebabMenu.cs:53](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.KebabMenu.cs#L53-L55)

У всех девяти вызовов MakeMenuItem в GitHub и восьми в Play есть обработчик и значок. SetMenuItemText заменяет исходный текст сеткой до добавления в меню. Язык и тему создаёт другой метод MakeSegmentButton.

Сделать параметры обязательными, убрать условные ветки и сразу закрывать существующее меню перед вызовом. Сохранить Tag, подписи и имя действия отчётов.

### V01-08 · После общего сетевого теста пакет уже не содержит прежнюю отметку Verified.

**9 стр.** Из 10 вычтено 1 на замену. Риск — низкий.

[FreeConfigsPageViewModel.Verification.cs:129](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/FreeConfigs/FreeConfigsPageViewModel.Verification.cs#L129-L135) [FreeConfigsPageViewModel.cs:244](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/FreeConfigs/FreeConfigsPageViewModel.cs#L244-L245)

FreeConfigPoolFetcher.cs:198-221 создаёт разные объекты, FreeConfigAggregator.cs:104-114,141-181,254-269 переносит отметки до разбиения. RefreshAsync:154-164,195-229 не повторяет объект в срезах. После Verification.cs:68-69 у каждого новый статус по FreeConfigTester.cs:39-109. Ветка Verified перед глубокой проверкой недостижима даже для свежего кэша.

Оставить сортировку кэша, отбор Ok и безусловную глубокую проверку. Сверить одинаковый и сменившийся адрес с тем же Id. OPEN-DEFECTS:882 и FreeConfigAggregatorPreserveTests:293-316 подтверждают перенос даты, но не пропуск проверки.

### A01-06 · Индикатор Zapret в расширенной шапке создаётся и перекрашивается вне дерева интерфейса.

**8 стр.** Из 8 вычтено 0 на замену. Риск — низкий.

[AndroidApp.AdvancedShell.cs:39](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.AdvancedShell.cs#L39) [AndroidApp.VpnLifecycle.cs:389](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.VpnLifecycle.cs#L389-L394)

В chipRow на AndroidApp.AdvancedShell.cs:207 попадает только vpnChip. Для _advZapretChip остаются только присваивания и окраска. SetZapretChipState до строки 389 управляет отдельным объектом и отменяет анимацию.

Ограничиться указанным экземпляром. Проверить индикатор VPN и смену темы. Вывод о видимости второго индикатора из этого не следует.

### H02-22 · Предел глубины перепроверяется после успешного чтения объекта

**8 стр.** Из 8 вычтено 0 на замену. Риск — низкий.

[ProtocolParser.cs:63](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Protocol/ProtocolParser.cs#L63-L66)

ProtocolParser.cs:18-22 задаёт MaxDepth до первого чтения. Счётчик objectDepth видит только объекты, а Utf8JsonReader учитывает ещё и массивы. Читаемый вручную объект params на 153 открывается на уровне два.

Сохранить оба ограничения глубины у библиотечных разборщиков и код ошибки на 181-187. Проверить границу 32 и 33 для объектов и смешанных массивов.

### S07-29 · Четыре пустых блока условной компиляции Windows.

**8 стр.** Из 8 вычтено 0 на замену. Риск — низкий.

[SplitTunnelDriverManager.Device.cs:6](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SplitTunnelDriverManager.Device.cs#L6-L7) [SplitTunnelDriverManager.NetChange.cs:4](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SplitTunnelDriverManager.NetChange.cs#L4-L5) [SplitTunnelDriverManager.Pump.cs:3](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SplitTunnelDriverManager.Pump.cs#L3-L4) [SplitTunnelDriverManager.Wfp.cs:3](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SplitTunnelDriverManager.Wfp.cs#L3-L4)

В Device.cs:6–7, NetChange.cs:4–5, Pump.cs:3–4 и Wfp.cs:3–4 между #if PLATFORM_WINDOWS и #endif нет кода или вложенных директив. Список токенов одинаков при обоих значениях символа.

Убрать лишь четыре пустые пары. Сохранить действующие границы Windows в Service.cs:3–5,211–235 и ограничение платформы на классе.

### S07-38 · Сравнение четырёх адресов вручную повторяет равенство двух однотипных кортежей.

**8 стр.** Из 9 вычтено 1 на замену. Риск — низкий.

[SplitTunnelDriverProtocol.cs:391](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SplitTunnelDriverProtocol.cs#L391-L394)

Порядок и типы четырёх элементов в Protocol.cs:388–389 совпадают. ValueTuple.Equals использует равенство по значению и обрабатывает null так же, как AddrEq для штатных IPAddress. Результат используется в Manager.cs:225 и NetChange.cs:66.

Использовать отрицание Equals кортежей. Оператор != может сравнить ссылки. К случаю IPv4 в SplitTunnelProtocolTests.cs:400–405 добавить разные экземпляры с равными адресами, null, смену зоны IPv6 и каждого поля.

### A01-34 · Список приложений обёрнут в пустой постоянно видимый Border.

**7 стр.** Из 8 вычтено 1 на замену. Риск — низкий.

[AndroidApp.PerAppFilter.cs:441](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.PerAppFilter.cs#L441-L446) [AndroidApp.axaml.cs:205](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.axaml.cs#L205)

BuildAppPickerScopeBody возвращает собственный DockPanel с кнопкой и списком (строки 589–603). Внешний DockPanel заполняется последним элементом. Промежуточная рамка не задаёт отступов, стилей, событий или дополнительного состояния.

Добавить результат построения напрямую последним. Сохранить внешнюю заливку. Проверить высоту списка и доступность кнопки при открытой клавиатуре.

### P01-27 · Типы ссылок и специальных файлов tar сверяются несколько раз с одними константами.

**7 стр.** Из 9 вычтено 2 на замену. Риск — низкий.

[staging_tools.py:358](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/staging_tools.py#L358-L361)

safe_extract получает обычные TarInfo. В Python 3.12 и 3.14 методы issym и islnk сравнивают те же константы, а isdev охватывает FIFO, символьное и блочное устройство. Это видно, например, в tarfile.py:1747-1753,1770-1772 версии 3.14.

Оставить отдельные отказы для ссылок, устройств и разрежённых файлов. Сохранить все пять случаев из test_staging_tools.py:303-347.

### V01-09 · Обёртка фоновой предзагрузки только пробрасывает отмену.

**7 стр.** Из 10 вычтено 3 на замену. Риск — низкий.

[FreeConfigsPageViewModel.cs:231](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/FreeConfigs/FreeConfigsPageViewModel.cs#L231-L240)

RunTcpTlsBatchAsync:45-69 возвращает Task списка. Для такого делегата Task.Run сам ожидает внутреннюю задачу. В RefreshAsync:231-240 нет очистки и преобразования ошибки, а результат разбирается на 195-205 или 285-290.

Передать возвращающий задачу делегат, сохранить фоновый запуск, оба использования токена и параметры следующего среза. Проверить отмену до запуска, в сети и исключение предзагрузки.

### H01-22r · Номера владельца и дочернего процесса повторно проверяются на положительность

**6 стр.** Из 7 вычтено 1 на замену. Риск — низкий.

[LinuxOwnershipGuard.cs:116](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Lifecycle/LinuxOwnershipGuard.cs#L116-L117)

LinuxOwnershipGuard.cs:78 читает запись один раз. ProcessOwnership.cs:317–324,340–354 отсеивает ChildPid ≤ 0 для обеих схем и OwnerPid ≤ 0 для V2. Повторное сравнение чисел не выявляет смену процесса.

Убрать только проверки знака. Сохранить отказ при повреждённой записи, исключение собственного PID в V1, проверку пути и времени запуска в V2.

### S02-27 · Пустое значение идентификатора попытки никогда не используется

**6 стр.** Из 8 вычтено 2 на замену. Риск — низкий.

[ConnectionRollbackHistory.cs:122](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConnectionRollbackHistory.cs#L122-L124)

ConnectionAttemptAssessment в ConnectionAttemptClassifier.cs:23-28 неизменяема, учитывается только Technical. Неучтённое событие уходит на 128-130, не достигая чтения effective. Для остальных effective всегда равен уже проверенному attemptId.

Соединить два ранних выхода, присвоить исходный идентификатор. Сохранить запись смены конфигурации на 125-126 даже для исключённой категории. Сверить повтор попытки и отмену.

### S07-05 · Порт и IP TurnRelay проверяются повторно.

**6 стр.** Из 6 вычтено 0 на замену. Риск — низкий.

[SingBoxJsonSubscription.cs:678](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxJsonSubscription.cs#L678)

В SingBoxJsonSubscription.cs:201–260 для TurnRelay не меняют server и port. Диапазон порта проверен в 241 до обоих вызовов CanChainTurnRelay, IP в 677 совпадает с аргументом MapTurnRelay.

Оставить проверку числового типа server_port в 700, так как Int принимает и строки. Проверить строку, дробь, ноль, 65536 и домен вместо адреса.

### S07-07 · При пустом буфере ошибок два флага сбрасываются отдельной веткой.

**6 стр.** Из 6 вычтено 0 на замену. Риск — низкий.

[SingBoxManager.CrashDetect.cs:135](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxManager.CrashDetect.cs#L135-L140)

В DetectTunOrphanCrashSignature счётчик локальный, снимок взят под блокировкой. Сброс в 142–143 совпадает с 137–138, при нуле Math.Min даёт ноль и цикл пуст. У отдельного выхода нет других действий.

Оставить общий сброс после снятия блокировки. Сверить оба флага на пустом буфере после ошибки и на сигнатурах Windows и Linux.

### S07-24 · Синхронное объявление DeviceIoControl не используется.

**6 стр.** Из 6 вычтено 0 на замену. Риск — низкий.

[SplitTunnelDriverInterop.cs:52](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SplitTunnelDriverInterop.cs#L52-L57)

Класс SplitTunnelDriverInterop внутренний. Device.cs:94 и Pump.cs:86 используют DeviceIoControlOverlapped с нулевым указателем счётчика, затем GetOverlappedResult. Имя системной функции закреплено в 59 независимо от объявления с out uint в 52–57.

Убрать только первый импорт. Сохранить EntryPoint, OVERLAPPED и чтение числа байтов для обоих путей. Первая сигнатура тоже допускает указатель OVERLAPPED.

### P01-22 · Проверка обычного файла с именем корня разбита на два вложенных условия.

**5 стр.** Из 7 вычтено 2 на замену. Риск — низкий.

[staging_tools.py:130](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/staging_tools.py#L130-L136)

В _inspect_raw_tar_headers сравнение на staging_tools.py:135 пропускает только точку и точку с косой чертой. Обе проходят внешнее условие на 130. Обычный путь с префиксом ./ не является корнем.

Сравнить сразу оба имени и три признака обычного файла. Проверить корневой файл, каталог и ./file, оставить независимую проверку разобранного архива.

### S01-09 · Истечение времени кандидата отдельно приводит к тому же переходу к следующему серверу.

**5 стр.** Из 5 вычтено 0 на замену. Риск — низкий.

[BackgroundProbes.cs:439](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/BackgroundProbes.cs#L439-L443)

В RunRoundCoreAsync фильтр на строке 435 завершает весь раунд. После него отмена отдельной проверки и прочие исключения одинаково пропускают узел, а строка 425 заново проверяет разрешение.

Оставить первый фильтр и общий continue. Проверить, что после тайм-аута берётся следующий узел, а после отзыва согласия отправки прекращаются.

### S04-25 · Внутренняя перегрузка разбора из строки не вызывается.

**5 стр.** Из 5 вычтено 0 на замену. Риск — низкий.

[FreeConfigPoolFetcher.cs:186](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigPoolFetcher.cs#L186-L190)

Внутреннюю ParsePool(string) не выбирают потоки FileStream на 107,166 и MemoryStream в FreeConfigPoolFetcherTests.cs:75,91. Оставшийся разбор получает JsonElement. В дружественных сборках, Android, business и инструментах сборки вызова или динамической привязки не найдено.

Удалить только строковую перегрузку. Сохранить потоковый разбор и проверки содержимого старого и нового форматов списка.

### V01-07 · Флаг added перед обновлением интерфейса всегда истинен.

**5 стр.** Из 5 вычтено 0 на замену. Риск — низкий.

[FreeConfigsPageViewModel.Verification.cs:142](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/FreeConfigs/FreeConfigsPageViewModel.Verification.cs#L142)

В VerifyOneAndAppendAsync:142-164 при заполненной квоте return выходит из метода, а исключение ведёт в catch. Единственный путь до условия присваивает true. Локальный флаг другие задачи изменить не могут.

Убрать флаг и условие. Оставить обе блокировки, ранний выход, снимок, вызов диспетчера и освобождение семафора. Сверить одновременные успехи на границе цели.

### P01-08 · Четыре переменные окружения удаляют непосредственно перед безусловной перезаписью.

**4 стр.** Из 4 вычтено 0 на замену. Риск — низкий.

[build_package.py:659](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/build_package.py#L659)

В build_makepkg локальная копия окружения на 655 попадает в subprocess.run только на 683. Все четыре значения из 659,661-663 безусловно заменяются на 676-679, промежуточных читателей нет.

Убрать четыре удаления. Оставить присваивания каталогов и очистку остальных переменных. Сверить все четыре результата с test_build_package.py:1218-1221.

### P01-26 · Нормализация повторно склеивает неизменённые части пути и проверяет недостижимое превышение длины.

**4 стр.** Из 5 вычтено 1 на замену. Риск — низкий.

[staging_tools.py:347](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/staging_tools.py#L347)

На staging_tools.py:321-346 длина исходного имени ограничена 1024. Удаление префикса и конечных разделителей не удлиняет имя, а части после split не меняются. Для корня получается один знак.

После проверки сегментов использовать norm напрямую. Сохранить исходный предел, обработку корня, запреты опасных частей и выявление совпавших путей.

### P01-29 · Набор явных каталогов не участвует в обнаружении новых конфликтов.

**4 стр.** Из 5 вычтено 1 на замену. Риск — низкий.

[staging_tools.py:284](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/staging_tools.py#L284)

В safe_extract каждый явный каталог попадает в seen_paths на 354-356 раньше добавления в seen_dirs. При таком же имени файла раньше сработает проверка дубля. У неявного родителя этой гарантии нет.

Убрать seen_dirs и опустевшую ветвь else. Сохранить seen_dir_ancestors, seen_files и отказы для обоих порядков родителя и потомка в test_staging_tools.py:253-301.

### P01-46 · Каталог с якобы изменённой рабочей копией в тесте копирования лицензий никем не читается.

**4 стр.** Из 4 вычтено 0 на замену. Риск — низкий.

[test_build_package.py:523](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_build_package.py#L523-L524)

В test_build_package.py:523-524,536-539 каталог self.repo_dir только наполняется. В copy_source_licenses на build_package.py:413-424 переданы два других пути, рабочий каталог не меняется. Созданные файлы не могут повлиять на выбор.

Удалить лишний каталог и обе записи. Сохранить сверку содержимого, имён недостающих файлов и передачу экспортированного дерева в main по P01-47.

### S01-10 · Отдельная обработка отмены отправки совпадает с общей обработкой ошибок.

**4 стр.** Из 4 вычтено 0 на замену. Риск — низкий.

[BackgroundProbes.cs:488](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/BackgroundProbes.cs#L488-L491)

В BackgroundProbes.cs:488–496 оба обработчика прекращают отправку без повтора. Фильтр только читает признаки отмены. Блок finally на 497–500 очищает массив при обоих исходах.

Объединить только обработчики отправки. При отмене во время загрузки проверить очистку байтов и отсутствие второго запроса, как в BackgroundProbesTests.cs:373–407.

### S01-14 · Копия маршрута создаётся через лишнюю развилку.

**4 стр.** Из 5 вычтено 1 на замену. Риск — низкий.

[BackgroundProbeTarget.cs:55](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/BackgroundProbeTarget.cs#L55-L59)

В VlessServerEntry.cs:92–100 OriginalRoute возвращает исходную строку либо вызывает CopyRoute и очищает два поля. С учётом BackgroundProbeTarget.cs:58–61 в обоих случаях получится одна неглубокая копия с теми же очищенными полями.

Вызвать CopyRoute один раз. Сохранить запрет обязательного перехода через другой узел и очистить оба поля только на копии. Проверить исходную строку с альтернативой IPv6 и без неё.

### S04-13 · Пустой finally у загрузки каждого источника.

**4 стр.** Из 4 вычтено 0 на замену. Риск — низкий.

[FreeConfigAggregator.cs:92](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigAggregator.cs#L92-L93)

В FreeConfigAggregator.cs:90-101 пустой finally не освобождает ресурсы и не ведёт счётчик. Исключения FetchAsync и обработчика события остаются в той же асинхронной задаче, которую ждёт WhenAll.

Убрать только try и пустой finally. Не переносить инкремент или уведомление на путь отказа и отмены.

### S07-03 · Отказ VMess из-за алгоритма шифрования недостижим после проверки всех полей.

**4 стр.** Из 5 вычтено 1 на замену. Риск — низкий.

[SingBoxJsonSubscription.cs:542](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxJsonSubscription.cs#L542-L546)

IsMappableVmess в строках 599–604 проверяет все вхождения security, в том числе повторные. Str читает последнее, а отсутствие допускает VmessUriParser.cs:205–212. Другого пути к отказу в 542 нет.

Получить нормализованное значение для строки 571 одним вызовом. Сохранить отсев каждого неверного поля. Проверить отсутствие, auto и неверное значение перед допустимым дублем.

### S07-21 · Запрос неположительного числа байтов в цикле чтения недостижим.

**4 стр.** Из 4 вычтено 0 на замену. Риск — низкий.

[SingBoxRuntimePolicy.cs:512](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxRuntimePolicy.cs#L512-L515)

В TryComputeBoundedHash на входе в цикл прочитано от нуля до 256 МиБ, превышение немедленно завершает метод в 522–525. Минимум в 511 находится в пределах 1–65536 и помещается в int.

Убрать только ветку toRead <= 0. Проверить пустой файл, короткие чтения, ровно предел и лишний байт. Сохранить обнаружение роста после первого чтения метаданных.

### S07-25 · После деления класса остались неиспользуемые импорты сети и управления Windows.

**4 стр.** Из 4 вычтено 0 на замену. Риск — низкий.

[SplitTunnelDriverManager.cs:7](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SplitTunnelDriverManager.cs#L7)

Manager.cs:302 обращается к NetworkInterfaceDetector. Тип NetworkChange импортируется в NetChange.cs:3, типы WMI в Service.cs:3–5,214–226. Обычный using действует только в своей части исходника.

Снять два неиспользуемых импорта с парой директив в основном файле. Оставить System.Net для IPAddress и собственные импорты остальных частей для обеих конфигураций сборки.

### T02-11 · Начальный выбор сервера в помощнике всегда перезаписывается.

**4 стр.** Из 4 вычтено 0 на замену. Риск — низкий.

[AppConfigDetourTests.cs:43](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AppConfigDetourTests.cs#L43-L46)

Все пять вызовов CreateSettingsWithServers на 280, 317, 349, 374 и 395 получают непустой набор. Каждый сразу задаёт ActiveServer, причём при цепочке это часто второй узел. Свойство на VlessConfig.cs:37 не вызывает побочных действий.

Убрать начальный выбор в помощнике. Сохранить явное имя во всех пяти случаях, в том числе когда выбран первый узел.

### V01-16 · Сеттер полного туннеля повторяет проверку изменения сгенерированного свойства.

**4 стр.** Из 5 вычтено 1 на замену. Риск — низкий.

[MainWindowViewModel.Apps.cs:20](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/MainWindowViewModel.Apps.cs#L20-L24)

NetworkPage.axaml:211-231 привязывает оба переключателя. ObservableProperty в Apps.cs:10-15 сравнивает bool до вызова OnIsSplitTunnelChanged (SimpleMode.cs:2100-2115) и уведомления IsFullTunnel. Внешнее сравнение не добавляет защиты от повторного сохранения.

Оставить сеттер с присваиванием инверсии. При повторном выборе проверить отсутствие уведомлений, записи и перезапуска, а при смене режима проверить оба переключателя и профиль.

### A01-01 · В оболочке Android трижды запрашиваются неиспользуемые цвета.

**3 стр.** Из 3 вычтено 0 на замену. Риск — низкий.

[AndroidApp.AdvancedShell.cs:59](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.AdvancedShell.cs#L59-L60)

В BuildAdvancedShellOverlay кисти для фона и границы берутся из bg и defaultB. У шапки свой raised. GetBrush (AndroidApp.axaml.cs:413–418) не создаёт привязку и не меняет тему.

Убрать только три чтения. Сверить фон и границы обеих тем при повторном открытии.

### A01-16 · Запасная кисть и обработка ошибки разбора недостижимы для фиксированной палитры.

**3 стр.** Из 6 вычтено 3 на замену. Риск — низкий.

[AndroidApp.FreeConfigs.cs:714](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.FreeConfigs.cs#L714)

В BuildFcRow все восемь вариантов цвета, включая неизвестный статус, заданы корректными литералами. FallbackLatencyBrush уже требует успешного Color.Parse для серого. Данных сервера в разборе цвета нет.

Разобрать фиксированный цвет при промахе кэша и возвращать обязательную кисть. Сохранить кэш и серый цвет для прочих статусов.

### H02-07 · Проверка совпадения номера при освобождении обычного запроса всегда проходит

**3 стр.** Из 3 вычтено 0 на замену. Риск — низкий.

[ProtocolDispatcher.cs:128](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Protocol/ProtocolDispatcher.cs#L128-L129)

ProtocolRequest.cs:15 исключает null. Единственная запись номера в ProtocolDispatcher.cs:98 возможна при пустом месте под той же блокировкой. Ни cancel, ни параллельный snapshot не освобождают его до finally на 124.

Сбрасывать номер и источник вместе под блокировкой, освобождать источник снаружи. Проверить отмену с повторной отправкой до завершения первой задачи.

### H02-12 · Обнуление длины переполненной строки нигде не наблюдается

**3 стр.** Из 3 вычтено 0 на замену. Риск — низкий.

[ProtocolLineReader.cs:141](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Protocol/ProtocolLineReader.cs#L141)

ProtocolLineReader.cs:142,149 возвращают пустой результат Oversized. После 173 признак переполнения обходит чтение длины на 105,136,164 вплоть до возврата. Новая строка начинается со сброса на 58.

Оставить признак и продвижение смещения. Проверить превышение в одном и нескольких блоках, конец потока без перевода строки и следующий запрос.

### H02-25 · Проверка наличия очереди дублирует защиту получателя

**3 стр.** Из 4 вычтено 1 на замену. Риск — низкий.

[ProtocolServer.cs:52](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Protocol/ProtocolServer.cs#L52-L55)

ProtocolServer.cs:37 создаёт очередь до подписки на 59. При завершении обработчик отписывается на 237, поле не очищается. ProtocolDispatcher.cs:53-56 отдельно принимает null.

Оставить один вызов HandleProgress, сохранить подписку, отписку и проверку закрытия самой очереди.

### H02-50 · Флаг захвата именованной блокировки дублирует наличие мьютекса

**3 стр.** Из 6 вычтено 3 на замену. Риск — низкий.

[ConfigStorage.cs:399](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Storage/ConfigStorage.cs#L399)

CooperativeLockReleaser создаётся только на ConfigStorage.cs:399 после проверки acquired. При AbandonedMutexException мьютекс получен, при тайм-ауте объект не создаётся. После Dispose признак уже выражен пустой ссылкой на 425.

Убрать поле и аргумент acquired, сохранить проверку ссылки перед ReleaseMutex, обработку брошенного мьютекса, тайм-аут и освобождение на захватившем потоке.

### P01-17 · Ветки для отсутствующего в каталоге apphost недостижимы.

**3 стр.** Из 16 вычтено 13 на замену. Риск — низкий.

[license_evidence.py:485](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/license_evidence.py#L485)

load_catalog на license_evidence.py:246-253,273-277 требует непустой id и все CANONICAL_REQUIRED_IDS, включая apphost. После возврата в collect_license_evidence словарь не меняется. Наличие версии и хеша этим не гарантируется.

Брать запись по ключу. Сохранить значения по умолчанию для отдельных полей, проверку шаблона, его содержимого и отказ загрузчика при отсутствии обязательной записи.

### P02-01 · Лишний импорт и два повторных назначения тестового модуля.

**3 стр.** Из 3 вычтено 0 на замену. Риск — низкий.

[test_license_evidence.py:9](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_license_evidence.py#L9)

В test_license_evidence.py:277 базовый класс уже задаёт mod. Наследник на 461 получает тот же объект, других назначений для выбора реализации нет. Вызов shutil на 217 относится к license_evidence.py, у которого свой импорт.

Сохранить базовый mod и импорт shutil в сборщике. Проверить обнаружение унаследованных сценариев unittest.

### S02-04 · Повторные присваивания начальных значений выходным параметрам

**3 стр.** Из 3 вычтено 0 на замену. Риск — низкий.

[ConfigGenerator.Outbounds.cs:64](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConfigGenerator.Outbounds.cs#L64-L65)

BuildOutbounds:29-30 инициализирует оба выхода до проверки цепочки и DNSTT. До 89 нет иной записи либо передачи этих переменных по ссылке. ConfigGenerator.cs:110-114 читает именно эти выходы. EqCorpusTests.cs:277 обращается к методу по имени.

Убрать только три присваивания. Оставить сигнатуру и hasUdpProxy на 63,80. Сверить оба ранних возврата и ветвь AmneziaWG.

### S04-03 · Проверка Windows повторяется между двумя этапами поиска программы.

**3 стр.** Из 3 вычтено 0 на замену. Риск — низкий.

[FirewallManager.cs:331](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FirewallManager.cs#L331)

FirewallManager.cs:326-340 сначала ищет запущенный процесс, затем файл в PATH. После выхода при успехе второй раз определяется та же ОС. Переданный на 324 обработчик обходит обе проверки.

Объединить блоки Windows. Сохранить оба поиска в прежнем порядке и возврат null на остальных ОС.

### A01-15 · Ограничения количества и задержки проверяются второй раз после счётчиков.

**2 стр.** Из 4 вычтено 2 на замену. Риск — низкий.

[AndroidApp.FreeConfigs.cs:894](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.FreeConfigs.cs#L894-L895)

Значения ограничены на строках 470,497,628,634. Пределы закреплены в FC.SEARCH.START. Сам FindAsync без дополнительной проверки использует target для остановки и maxPingMs для отбора.

При запуске оставить по одному Math.Clamp для каждого значения. Сверить 1 и 50 записей, 50 и 2000 мс. Отдельное поле снимка не нужно.

### A01-28 · Обработчики языка дважды проверяют, выбран ли он.

**2 стр.** Из 2 вычтено 0 на замену. Риск — низкий.

[AndroidApp.KebabMenu.cs:240](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.KebabMenu.cs#L240)

Localization.Ru только сравнивает Strings.Lang. Для русского и английского ApplyLanguage на строке 262 повторяет ровно то же условие до вызова ToggleLanguageAndRefresh.

Оставить проверку в ApplyLanguage и оба обработчика. Повторный выбор текущего языка не должен пересобирать вкладку.

### G01-05 · Два идентификатора шагов Android остались без потребителей

**2 стр.** Из 2 вычтено 0 на замену. Риск — низкий.

[build-android.yml:120](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/build-android.yml#L120)

В c7e3043b отменили проверки outputs.skip для keystore_decode и libbox_provision. В build-android.yml:119-161 остались сами id, но результаты больше не записываются. PlatformReleaseWorkflowTests.cs:75-97 ищет эти шаги по названиям.

Удалить только id. Сохранить названия, порядок и обязательный отказ при отсутствии ключа, пустом архиве, неверной сумме или неподтверждённом происхождении.

### G01-08 · Более узкий шаблон имён тестов macOS полностью поглощён соседним

**2 стр.** Из 2 вычтено 0 на замену. Риск — низкий.

[macos-privileged.yml:9](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/macos-privileged.yml#L9)

В macos-privileged.yml:8-9,17-18 оба шаблона положительные, с одной директорией. MacPrivilege* уже совпадает и с MacPrivilegePolicyTests.cs, и с MacPrivilegedClientTests.cs. Второй шаблон не добавляет путей.

Оставить широкий шаблон в обоих событиях. Сверить совпадения для пяти существующих файлов тестов и сохранить ограничение push веткой main.

### H01-28r · Для проверки бесплатных конфигураций создаётся лишний объект

**2 стр.** Из 3 вычтено 1 на замену. Риск — низкий.

[FreeConfigFeature.cs:20](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Features/FreeConfigFeature.cs#L20)

FreeConfigFeature.cs:31–33,93,148 не меняет настройки закрытого агрегатора. FreeConfigAggregator.cs:28,52 уже даёт тот же тип с теми же настройками. TestOneAsync читает RequireTlsHandshake и меняет запись.

Использовать Tester агрегатора. Сохранить особую ветку Verified на 138–145 и отдельную настройку Android. Сравнить статусы и задержку обеих веток.

### H02-18 · Локальная ссылка на источник отмены обнуляется после последнего чтения

**2 стр.** Из 2 вычтено 0 на замену. Риск — низкий.

[ProtocolOutputQueue.cs:275](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Protocol/ProtocolOutputQueue.cs#L275)

ProtocolOutputQueue.cs:274 сохраняет отдельную ссылку для продолжения, на 289 цикл прерывается. После Dispose на 293 до следующего создания на 205 обращений к perFrameCts нет. Присваивание null не освобождает ресурс.

Удалить только два присваивания, не затронув отложенный Dispose и обнуление общего поля на 299. Проверить обычную и запоздавшую запись.

### P01-06 · Два импорта в сборщике Arch не используются.

**2 стр.** Из 2 вычтено 0 на замену. Риск — низкий.

[build_package.py:16](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/build_package.py#L16)

В build_package.py:759 вызывается метод Path.stat. Для загрузок на 62,202-203 нужен urllib.request, который сам импортирует исключения. В test.yml:43-48 и android-leak-test.yml:153-158 эти два импорта через модуль не читают.

Убрать stat и urllib.error только из сборщика. Сохранить urllib.request, обработчик перенаправлений и импорты stat в соседних модулях.

### P01-18 · Отдельное условие для partial добавляет тот же текст, что и общее правило.

**2 стр.** Из 3 вычтено 1 на замену. Риск — низкий.

[license_evidence.py:542](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/license_evidence.py#L542-L544)

В license_evidence.py:542-545 для partial и пустого c_unres общий формат выдаёт те же слова. При уже указанных причинах обе ветви пропускаются. Тест test_license_evidence.py:499-513 специально моделирует пустой список.

Оставить одно условие для покрытия, отличного от verified_texts, при пустом списке. Сохранить особую диагностику проверяющего кода на 711-712.

### P01-20 · Верификатор дважды выводит уже установленные свойства записей.

**2 стр.** Из 3 вычтено 1 на замену. Риск — низкий.

[license_evidence.py:711](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/license_evidence.py#L711)

В verify_license_evidence строки 612-622 уже связывают пустой список причин с verified_texts. Обе записи на 708-710 взяты по одинаковому ключу id.lower() из 250-253 и 606-610. Новое сравнение не отличит другие данные.

На 711 сохранить проверку статуса и прежнюю ошибку partial coverage. Удалить вторую сверку id. Оставить отказы при дублях, неверных версиях, источниках и текстах.

### P01-21 · Лишняя обработка старшего байта и хвостовых пробелов в разборе размера tar.

**2 стр.** Из 4 вычтено 2 на замену. Риск — низкий.

[staging_tools.py:87](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/staging_tools.py#L87-L89)

В _parse_raw_tar_size после сравнения с 0x80 маска на 88 даёт нулевой старший байт беззнакового числа. На 95 strip уже удаляет справа тот же набор байтов, что и rstrip.

Читать оставшиеся байты как беззнаковое число и применять один strip в восьмеричной ветви. Сохранить обработку 0xFF, пустого и недопустимого поля.

### P01-28 · Повторный отказ для корня как обычного файла недостижим.

**2 стр.** Из 2 вычтено 0 на замену. Риск — низкий.

[staging_tools.py:423](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/staging_tools.py#L423-L424)

В staging_tools.py:403-405 корневое имя уже разрешено только каталогу. Он попадает в ветвь 407 и не доходит до elif member.isreg() на 422. До второго условия имя не переназначается.

Убрать повторный отказ на 423-424. Оставить проверку корня и в сырых заголовках, и после нормализации, включая имя из PAX.

### P01-35 · Пути манифеста хранятся одновременно в наборе и ключах словаря.

**2 стр.** Из 3 вычтено 1 на замену. Риск — низкий.

[staging_tools.py:756](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/staging_tools.py#L756)

В verify_manifest от 775 до присваивания manifest_map[p] на 804 нет перехода к следующей записи без добавления ключа. Исключение прерывает весь разбор. К следующей итерации набор и ключи словаря совпадают.

Проверять наличие p в manifest_map до присваивания. Сохранить явный отказ при повторном пути из test_staging_tools.py:892-907 и отдельный набор путей архива.

### P01-36 · Финальный успешный выход диспетчера недостижим.

**2 стр.** Из 2 вычтено 0 на замену. Риск — низкий.

[staging_tools.py:856](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/staging_tools.py#L856)

В staging_tools.py:848-855 argparse требует одну подкоманду и знает только validate-tree. При пустом вводе, ошибке или справке он завершает работу сам. При успешном разборе оба выхода уже внутри try и except.

Убрать условие имени и последний return 0. Сохранить синтаксис самостоятельного скрипта, коды 0 и 1 из test_cli_validate_tree и код 2 для ошибочных аргументов.

### S01-01 · Два начальных значения сразу перезаписываются.

**2 стр.** Из 2 вычтено 0 на замену. Риск — низкий.

[AcceptedTunnelInfo.BackgroundProbes.cs:143](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/AcceptedTunnelInfo.BackgroundProbes.cs#L143)

В AcceptedTunnelInfo.BackgroundProbes.cs:145,182 первый операнд всегда передаёт dns или route в TryGetProperty. Метод присваивает значение и при отсутствии поля. До этого чтения нет.

Убрать только две инициализации. Для отсутствующих dns и route проверить отказ фоновой проверки, сохранить начальные значения словаря и имени.

### S01-05 · Перед чтением настроек создаётся и выбрасывается новый комплект настроек.

**2 стр.** Из 2 вычтено 0 на замену. Риск — низкий.

[AndroidStorageSane.cs:1](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/AndroidStorageSane.cs#L1)

В старом комментарии до 1c7f600f вызов задуман на будущее. AppSettingsSane.cs:18–19,40–45 меняет только новый объект и создаёт для него случайное значение. Данные хранилища впервые читаются в AndroidStorageSane.cs:31.

Убрать создание временного объекта и импорт. Сохранить проверку аргументов, карантин и восстановление перечислений. Проверить чистый запуск и повторный проход.

### S04-47 · Повторная проверка остановки в начале закрытого обработчика аварии.

**2 стр.** Из 2 вычтено 0 на замену. Риск — низкий.

[HealthMonitor.cs:593](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/HealthMonitor.cs#L593-L594)

Оба входа в RecoverCrashedProcess на HealthMonitor.cs:584,589 уже отсекают остановку под _settingsWork. StopCore меняет флаг под тем же замком. OwnedProcessHandle на SingBoxManager.cs:81 просто читает поле. Тесты вызывают через отражение внешний обработчик.

Убрать только повторный выход на 593-594. Сохранить проверку поколения, владельца процесса, таймера и остановки на обоих входах.

### S07-17 · Результат вспомогательного вызова остановки нигде не читается.

**2 стр.** Из 5 вычтено 3 на замену. Риск — низкий.

[SingBoxManager.LinuxStop.cs:80](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxManager.LinuxStop.cs#L80)

В LinuxStop.cs:80,103 оба вызова отбрасывают bool. InspectOwnedTarget в 87,115 проверяет, остался ли прежний процесс. Строка 217 лишь читает свойства записи ProcessResult (IProcessRunner.cs:34–39). При активной политике выход происходит раньше, в 62–67.

Убрать результат частного метода и оба присваивания. Оставить оба ожидания, журнал и проверку процесса после ошибки, истечения срока и успешного ответа помощника.

### T03-05 · Два списка программ создаются повторно с тем же содержимым.

**2 стр.** Из 2 вычтено 0 на замену. Риск — низкий.

[AssistantRouteRecipeViewModelTests.cs:264](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AssistantRouteRecipeViewModelTests.cs#L264-L265)

NewSettings на AssistantRouteRecipeViewModelTests.cs:553–565 уже создаёт обе коллекции, затем меняется только RoutingMode. AppConfig.cs:14–15,23–30 задаёт независимые автосвойства. Между инициализациями нет читателя.

Убрать две повторные записи. Оставить режим full и проверки сохранённых списков на 292–297 и отмены.

### T03-11 · Два отдельных случая выбора недоступного сервера совпадают с ответом по умолчанию.

**2 стр.** Из 2 вычтено 0 на замену. Риск — низкий.

[AutoFailoverCandidateProbeTests.cs:53](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AutoFailoverCandidateProbeTests.cs#L53)

В AutoFailoverCandidateProbeTests.cs:51–56,89–93 явный srv-2 подчёркивает место недоступного сервера. В обоих выражениях ветка по умолчанию возвращает такой же Dead() со строки 46 без побочных эффектов.

Убрать два одинаковых исхода, оставить порядок имён в SubscribeWith, задержки для srv-3 и srv-4 и отдельную неподдерживаемую пробу.

### A02-16 · Возвращаемое значение закрытия помощника никто не читает

**1 стр.** Из 4 вычтено 3 на замену. Риск — низкий.

[AndroidApp.SimpleAssistant.cs:253](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.SimpleAssistant.cs#L253) [AndroidTunnelLifecycleTest.java:546](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/Android/AndroidTunnelLifecycleTest.java#L546)

Все девять вызовов CloseHomeAssistant отбрасывают результат, включая обработчик Click и смену владельца черновика. Результат для Back и Escape возвращает HandleHomeAssistantBack на SimpleAssistant.cs:241–251. AndroidTunnelLifecycleTest.java:546 проверяет буквальную сигнатуру в обеих сборочных проверках.

Сменить тип на void, сохранить ранний выход и поправить поиск сигнатуры на 546. Проверить отмену, клавиатуру, подтверждение, возврат фокуса и очистку черновика при смене владельца.

### A02-21 · Вход в подписки дважды перестраивает один и тот же список серверов

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[AndroidApp.SubscribePage.cs:657](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.SubscribePage.cs#L657)

Единственный вход из AdvancedShell.cs:421,434 создаёт страницу до вызова. RebuildSubsList уже обновляет общий список на SubscribePage.cs:670 либо 685. Затем без явного изменения данных на 657 повторяются чтение выбора, сортировка и замена ItemsSource из AndroidServerPickerList.cs:41–44.

Убрать только 657. Проверить пустую и заполненную вкладку, возврат в процессе проверки и повторное создание страницы при смене языка.

### G01-23 · Созданный маркер .nojekyll не попадает в опубликованный пакет

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[publish-pages.yml:207](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/publish-pages.yml#L207)

В publish-pages.yml:297-302 у upload-pages-artifact нет включения скрытых файлов. packaging/apt-repo/README.md:84-86 подтверждает исключение .nojekyll. Публикация из Actions не запускает Jekyll, а migrate-pages.yml:59,74 считает файлы отдельного старого снимка.

Убрать создание пустого маркера только в новой сборке сайта. Сохранить CNAME, открытые файлы и проверку всех 37 файлов при миграции.

### H01-09r · Проверка на null после загрузки пула избыточна

**1 стр.** Из 2 вычтено 1 на замену. Риск — низкий.

[FreeConfigFeature.cs:106](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Features/FreeConfigFeature.cs#L106)

FreeConfigAggregator.cs:71–76,114–124,173–187 возвращает проверенный список либо результат ToList, даже при сбое слияния. Пустой список возможен. Исключения отдельно обработаны на FreeConfigFeature.cs:95–103.

Оставить условие на оба Count. При пустом ответе непустой кэш должен уцелеть, отмена должна выйти наружу.

### H02-08 · При отмене повторно проверяются тип объекта и отсутствие идентификатора

**1 стр.** Из 4 вычтено 3 на замену. Риск — низкий.

[ProtocolDispatcher.cs:146](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Protocol/ProtocolDispatcher.cs#L146-L147)

ProtocolDispatcher.cs:140-144 уже отсекает иной тип и лишние ключи. IsValidId в ProtocolRequest.cs:20-30 отвергает null и пустую строку. После него сравнение с отсутствующим активным номером ложно.

Убрать только три дублирующих условия. Сохранить проверку типа значения, запрет лишних полей и захват источника под блокировкой. Сверить неверный и чужой номер.

### H02-48 · Повторная запись исходной ревизии в конструкторе

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[ConfigStorage.cs:96](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Storage/ConfigStorage.cs#L96)

ConfigStorage.cs:64 присваивает InitialRevision до тела конструктора. На 83-95 меняются только журнал и пути, экземпляр наружу не передаётся. На 275 возможна уже ранее загруженная версия.

Удалить только повтор в конструкторе. Сверить первое чтение и повторное чтение после удаления существующего файла.

### P01-05 · Отдельный вариант Version.props в списке файлов недостижим.

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[build_package.py:132](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/build_package.py#L132)

В export_source файл Version.props уже проходит по суффиксу .props на build_package.py:128. Вторая часть or для него не вычисляется. Это не делает сам файл лишним.

Удалить только строку 132. Оставить проверку аргументов git archive в test_build_package.py:1284-1286.

### P01-13 · Разбор nuspec повторно проверяет невозможное отсутствие metadata.

**1 стр.** Из 2 вычтено 1 на замену. Риск — низкий.

[license_evidence.py:162](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/license_evidence.py#L162-L163)

В license_evidence.py:146-152 при required=True отсутствие metadata уже вызывает ValueError. Но аннотация _find_unique_elem по-прежнему допускает None, а вызов на 164 требует Element.

Заменить второй отказ одной проверкой assert meta is not None для уточнения типа. Реальный отказ при отсутствии и дубликате оставить в _find_unique_elem, в том числе при оптимизации.

### P01-43 · Явный импорт сборщика лицензий и пустая подмена окружения лишние.

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[test_build_package.py:44](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_build_package.py#L44)

В test_build_package.py:44 имя license_evidence не читается как переменная. Строковые patch разрешают модуль сами, его уже загрузил build_package.py:42. Но patch.dict на 396 сохраняет и восстанавливает os.environ даже с пустым словарём, в том числе при исключении.

Убрать лишь явный импорт. Сохранить изоляцию окружения на случай изменения его внутри publish_headless, а также подмену с заданными переменными на 1166-1171.

### P02-42 · Тест присваивает устаревший признак незавершённой установки.

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[installer-transaction.sh:52](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/macos/tests/installer-transaction.sh#L52)

В installer-transaction.sh:52 осталось старое имя policy_pending. После изменения 01192148 установщик читает bundle_pending на 198, устанавливает его на 340 и сбрасывает на 366. Подключаемые фрагменты старое имя не используют.

Убрать присваивание. Сохранить установку признака перед первой заменой и его проверку в обработчике выхода.

### P02-44 · Начальное пустое значение идентификатора запущенного процесса не используется.

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[system-acceptance.sh:47](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/macos/tests/system-acceptance.sh#L47)

В system-acceptance.sh:221 фактический идентификатор присваивается до обоих чтений на 226 и 325. Обработчик выхода на 71-100 останавливает процесс по записи сеанса, поэтому ранний выход при set -u пустого значения не требует.

Удалить начальное присваивание. Сохранить запись идентификатора фонового задания, проверку живого процесса и ожидание завершения.

### S01-02 · Повторно ищутся уже найденные свойства JSON.

**1 стр.** Из 5 вычтено 4 на замену. Риск — низкий.

[AcceptedTunnelInfo.BackgroundProbes.cs:247](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/AcceptedTunnelInfo.BackgroundProbes.cs#L247)

В IsDirectDnsServer проверка HasNonNullProperty (525–526) уже читает тот же JsonElement. В AcceptedTunnelInfo.cs:97–101 документ локальный, повторный поиск даёт то же поле даже при повторе ключа.

Сохранить элемент при первом поиске и оба признака наличия для строк 269 и 274. Проверить null, неверный тип, обход через прокси и цикл резолверов.

### S01-13 · Проверка на null при отмене недостижима.

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[BackgroundProbes.cs:788](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/BackgroundProbes.cs#L788)

В BackgroundProbes.cs:247,278,304 массивы получены под _gate из _activeCts. Там только созданные объекты (314–316,390–398). Между копированием и отменой возможен Dispose, но ссылка остаётся.

Сделать параметр CancelOnly ненулевым и убрать проверку. Сохранить обработку исключений на каждый источник, проверить отзыв согласия одновременно с завершением раунда.

### S02-15 · Перехват отмены паузы только повторно бросает то же исключение

**1 стр.** Из 2 вычтено 1 на замену. Риск — низкий.

[ConfigSanityCheck.cs:269](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConfigSanityCheck.cs#L269-L270)

На ConfigSanityCheck.cs:267-271 задержка находится после обоих обработчиков запроса. Перехват только повторяет исключение без очистки, перевода или изменения потока управления. DNSTT эту паузу пропускает.

Оставить прямое ожидание с тем же токеном и интервалом. При отмене во время паузы второго запроса быть не должно.

### S02-16 · Повторное освобождение документа при ошибке JSON

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[ConfigShareDocument.cs:70](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConfigShareDocument.cs#L70)

В ConfigShareDocument.TryParse:63-77 finally выполняется и при возврате из catch. Если Parse не завершился, doc ещё пуст. После успешного чтения используется отдельный Clone.

Удалить только строку 70. Проверить ошибочный JSON и чтение клонированного корня после освобождения документа.

### S04-24 · Специальная ветка для второго ответа 304 возвращает то же, что следующая строка.

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[FreeConfigPoolFetcher.cs:60](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigPoolFetcher.cs#L60)

Во второй попытке FreeConfigPoolFetcher.cs:59 уже вернул успешный ответ. Для NotModified на 60 и прочих исходов на 62 вызывается LoadFromLocalCache один раз. Первый ответ 304 на 55 влияет на переход к другой загрузке.

Для нынешней логики достаточно удалить строку 60. При исправлении S04-26 заново определить обработку 304 без локальной копии, не считать её дважды.

### S07-02 · Разбор VMess и TurnRelay повторно проверяет весь выход.

**1 стр.** Из 2 вычтено 1 на замену. Риск — низкий.

[SingBoxJsonSubscription.cs:64](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxJsonSubscription.cs#L64-L65)

До ветки 60 доходят только успешные MapVmess и MapTurnRelay. В SingBoxJsonSubscription.cs:534,728 те же предикаты уже прошли на том же JsonElement. Роль узла дополнительно проверяется в SubscriptionFetcher.cs:495–499.

Для двух типов достаточно true. Сохранить CanChainVless и отказ по умолчанию. Проверить неизвестные поля, пропавший узел и неподдерживаемое звено.

### S07-35 · Перед закрытием службы повторно проверяется уже ненулевой дескриптор.

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[SplitTunnelDriverManager.Service.cs:125](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SplitTunnelDriverManager.Service.cs#L125)

В EnsureServiceLocked при нулевом svc есть только выходы в Service.cs:87,93. После входа в try в 95 переменная не меняется и не передаётся по ссылке. Присваивание в 142 относится к другому методу.

Оставить CloseServiceHandle в finally без повторной проверки. Сохранить обработку ошибки открытия, отдельное закрытие диспетчера служб и ровно одно закрытие службы на каждом пути.

### T02-07 · Начальная копия проверенной сети перезаписывается до первого чтения.

**1 стр.** Из 2 вычтено 1 на замену. Риск — низкий.

[AndroidVerifiedNetworkTests.cs:14](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AndroidVerifiedNetworkTests.cs#L14)

AndroidVerifiedNetwork.cs:3 объявляет структуру. Между копированием и присваиванием на 16 меняется только счётчик. Первый доступ к current из функции происходит в TryDispatch на 18. Новое присваивание на 22 уже влияет на второй вызов.

Сразу задать значение из строки 16 при объявлении current с возможностью null. Оставить обе стадии, проверку числа запусков и все три случая смены сети.

### T03-23 · При проверке пределов AmneziaWG включается неиспользуемая поддержка XHTTP.

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[AwgLimitTests.cs:13](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AwgLimitTests.cs#L13)

AwgLimitTests.cs:21–58 использует только Parse для AmneziaWG и ParseWireGuardConf. На ServerUriParser.cs:76–85 нужен AwgAvailable. В SingBoxFeatures.cs:25–42,151–159 настройки независимы, Prewarm здесь не вызывается.

Убрать только OverrideXhttp. Оставить OverrideAwg, сброс настроек, обе формы импорта и проверки причин отказа.

### T03-25 · Закрытый помощник принимает список найденных процессов, который никто не передаёт.

**1 стр.** Из 2 вычтено 1 на замену. Риск — низкий.

[BackgroundProbeRoutingPolicyTests.cs:63](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/BackgroundProbeRoutingPolicyTests.cs#L63)

У закрытого GenerateTunnel в BackgroundProbeRoutingPolicyTests.cs:60–75 все девять вызовов обходят resolvedProcesses. На 164–167 и 237,247 последующие аргументы именованные. ConfigGenerator.cs:43–49 отдельно получает явный список приложений.

Убрать параметр, оставить Array.Empty<string>() при генерации. Проверить пустой и заполненный списки приложений, профиль и оба принудительных режима DNS.

### T03-26 · Параметр системного DNS в подготовке настроек всегда равен true.

**1 стр.** Из 3 вычтено 2 на замену. Риск — низкий.

[BackgroundProbeRoutingPolicyTests.cs:16](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/BackgroundProbeRoutingPolicyTests.cs#L16)

В BackgroundProbeRoutingPolicyTests.cs:11–20,36,137 единственное явное значение resolveLanViaSystemDns совпадает с исходным. В 208–212 меняются другие флаги. ConfigGenerator.Dns.cs:104–105 всё ещё учитывает строгий режим.

Передавать true прямо в AppConfig, убрав лишний аргумент и параметр закрытого метода. Сохранить варианты strictDns, superStrict и dnsLeakLockdown.

### V01-20 · Проверка поддержки платформы дублируется перед сохранением согласия.

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[MainWindowViewModel.BackgroundProbes.cs:201](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/MainWindowViewModel.BackgroundProbes.cs#L201)

BackgroundProbesWindow.axaml:251 вызывает ChangeBackgroundProbesConsentCommand. После 201 сразу вызывается SaveBackgroundProbesConsent с той же проверкой до побочных действий на 214-215. Ссылка:23 и поле BackgroundProbes.cs:50,102,143 неизменны, результат здесь не читается.

Снять только 201. Оставить отказ при включении, сброс Settings.cs:257 и отзыв до проверки платформы в BackgroundProbes.cs:163-170. Сверить BackgroundProbesViewModelTests.cs:181-235.

## Повторяющаяся логика · 1239 стр.

### P01-47 · Два теста main воссоздают один и тот же экспорт, публикацию, фиктивный архив и подмены сборки.

**52 стр.** Из 58 вычтено 6 на замену. Риск — низкий.

[test_build_package.py:555](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_build_package.py#L555-L596)

Тесты main на test_build_package.py:555-613,660-787 подменяют одинаковые стадии. Второй уже проверяет источник сборщика, отсутствие лицензии и манифест. В первом общий список и условие длины больше нуля не выявят пропуск отдельного вызова.

В сохранённом сценарии собирать пути публикации и копирования в два отдельных списка. Каждый сравнить с одноэлементным списком ожидаемого пути. Сохранить проверки collect и результата. Подмена на 597 относится к P01-39.

### T03-10 · Четыре класса одинаково собирают подписку для проверки замены сервера.

**50 стр.** Из 60 вычтено 10 на замену. Риск — низкий.

[AutoFailoverCandidateProbeTests.cs:18](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AutoFailoverCandidateProbeTests.cs#L18-L35) [AutoFailoverReplacementOwnershipTests.cs:13](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AutoFailoverReplacementOwnershipTests.cs#L13-L33) [AutoFailoverUserIntentGuardTests.cs:13](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AutoFailoverUserIntentGuardTests.cs#L13-L33)

У четырёх SubscribeWith после сопоставления локальных имён совпадают построение настроек и все литералы. Основа в AutoFailoverRecoveryAndPersistTests.cs:15–35. В AutoFailoverEngineTests.cs:12–38 адреса задаёт вызывающий код.

Перенести основу в общий тестовый класс. Из перегрузки с числом явно вызвать общий метод с готовыми именами. Проверить независимость списков, выбор первого сервера и все четыре класса.

### A02-25 · Пять кнопок тестирования и обновления повторяют один и тот же набор свойств

**46 стр.** Из 52 вычтено 6 на замену. Риск — низкий.

[AndroidApp.ServerList.cs:374](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.ServerList.cs#L374-L386) [AndroidApp.SubscribePage.cs:394](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.SubscribePage.cs#L394-L406)

В ServerList.cs:358–386 и SubscribePage.cs:394–447 пять конструкторов с одинаковыми настройками размера, шрифта, заливки, рамки и выравнивания. У обновления отличается порядок свойств. Подсказки, Click и последующая локализация назначаются отдельно в том же AndroidApp.

Вынести создание новой кнопки по тексту. В стоимость входят фабрика и пять присваиваний. Проверить независимые доступность, подписи и обработчики обеих вкладок при проверке, отмене и смене языка.

### P01-49 · В десяти сценариях инспектора пакета повторяется одна подмена bsdtar.

**43 стр.** Из 59 вычтено 16 на замену. Риск — низкий.

[test_build_package.py:847](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_build_package.py#L847-L853)

В test_build_package.py:824-830 и девяти повторениях подмена пишет заданные байты в cmd[2] и возвращает код 0. Даже на 1021-1025 меняется только источник данных. На 1043 и 1065-1068 поведение проверки лицензий действительно различается.

Вынести ровно две подмены bsdtar в один контекстный менеджер с параметром байтов. Оставить отдельные сценарии, подмены лицензий, вложенные subTest и проверку отсутствующей программы на 805-810.

### P02-04 · Подготовка нативного и смешанного пакетов дважды создаёт одни и те же файлы описаний.

**36 стр.** Из 55 вычтено 19 на замену. Риск — низкий.

[test_license_evidence.py:196](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_license_evidence.py#L196-L235)

Сопоставление в license_evidence.py:371-372 и 691-695 требует обеих групп файлов. В test_license_evidence.py:135-184 и 196-251 повторяется подготовка каталога, NuGet и двух описаний зависимостей.

Передавать записи с группой, путём и байтами, отдельно задать данные пакета. Оставить независимые ожидания для одной библиотеки, пары файлов и удаления связи на 263-273.

### H02-42 · Восстановление вручную повторяет готовый захват безопасной проверки соединения

**34 стр.** Из 36 вычтено 2 на замену. Риск — низкий.

[RouterSession.cs:872](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/RouterSession.cs#L872-L907)

CaptureGuard на RouterSession.cs:954-967 уже возвращает null при сбое захвата и false при сбое проверки. Это те же исходы, что на 872-907. Подмена не меняет момент захвата относительно проверки процесса и повторной проверки флагов.

Вызвать CaptureGuard и один раз проверить результат. Сохранить повторную проверку под блокировкой на 915. Сверить обе ошибки из LifecycleChecks.cs:1760-1774 и отключение внутри проверки.

### H01-05r · В восьми классах сорок раз проверяется наличие обязательной строки

**31 стр.** Из 78 вычтено 47 на замену. Риск — низкий.

[AppRoutingFeature.cs:58](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Features/AppRoutingFeature.cs#L58-L59) [CustomConfigFeature.cs:56](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Features/CustomConfigFeature.cs#L56-L57) [FreeConfigFeature.cs:128](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Features/FreeConfigFeature.cs#L128-L129) [ProfileFeature.cs:58](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Features/ProfileFeature.cs#L58-L59) [RulesFeature.cs:38](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Features/RulesFeature.cs#L38-L39) [ServerFeature.cs:124](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Features/ServerFeature.cs#L124-L125) [SettingsFeature.cs:118](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Features/SettingsFeature.cs#L118-L119) [SubscriptionFeature.cs:79](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Features/SubscriptionFeature.cs#L79-L80)

У 39 пар помимо AppRoutingFeature.cs:55–56 совпали проверка типа String и шаблон invalid_argument. RouterBackend.cs:625–638 проверяет только объект и допустимые ключи. У cancel другое сообщение.

Общий метод Headless должен брать имя поля из кода. Сохранить порядок ошибок, GetString, Trim, проверку ревизии и необязательный id при обновлении.

### A02-26 · Заголовки колонок серверов и задержки собираются дважды

**28 стр.** Из 34 вычтено 6 на замену. Риск — низкий.

[AndroidApp.SubscribePage.cs:317](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.SubscribePage.cs#L317-L350)

Пары заголовков в ServerList.cs:176–209 и SubscribePage.cs:317–350 используют те же свойства, подсказку и позиции. Различаются ширина последней колонки 40 и 24, верхний отступ 4 и 8. На 1305–1310 и 1158–1163 обновляются разные поля для перевода.

Общая фабрика должна выдавать каждой вкладке собственные элементы и ссылки на оба текста. Сохранить размеры, обновление подсказки и разные контейнеры списков.

### P02-13 · Ветви проверки неверных полей ELF повторяют подготовку и перехват ошибки.

**28 стр.** Из 41 вычтено 13 на замену. Риск — низкий.

[test_staging_tools.py:648](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_staging_tools.py#L648-L688)

_make_elf_header на 77-95 позволяет изменять по одному полю. Для семи отказов validate_elf_x86_64 на 538-567 отличается именно проверяемое поле и сообщение.

Сохранить семь именованных случаев с отдельными ожиданиями, включая две версии в разных смещениях. Короткий файл и ссылку проверять отдельно.

### S01-21 · Тесты отправляют строки в отдельный разборщик сообщений вместо рабочего обработчика UTF-8.

**28 стр.** Из 37 вычтено 9 на замену. Риск — низкий.

[ClashLogStream.cs:176](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ClashLogStream.cs#L176-L183) [ClashLogMessageBufferTests.cs:126](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/ClashLogMessageBufferTests.cs#L126-L128) [ClashLogStreamTests.cs:83](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/ClashLogStreamTests.cs#L83)

Шесть тестовых вызовов используют строковый путь. JsonDocument проверяет весь объект и берёт последний payload, рабочий разбор останавливается на первом. DeepOptimizationRegressionTests.cs:109–146 проверяет байты, но не передачу распознанного события в статистику.

После S01-20 убрать строковые методы. Пять вызовов перевести на байты с импортом System.Text, в тесте буфера передать результат TryGetUtf8Span в HandleMessageUtf8 и сбросить буфер. Проверить повтор ключа.

### A01-26 · Два метода строят одинаковые разделы меню для массивов Control и Button.

**27 стр.** Из 29 вычтено 2 на замену. Риск — низкий.

[AndroidApp.KebabMenu.cs:152](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.KebabMenu.cs#L152-L178) [AndroidApp.axaml.cs:722](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.axaml.cs#L722)

AppendMenuSection и AppendMenuSectionWithControls различаются типом массива. Оба только перечисляют его. Все элементы Button допустимы как Control, включая пункт отчётов в обеих сборках и обновлений только в GitHub.

Перенаправить два вызова к варианту Control[]. Проверить состав и перевод заголовков разделов с обновлениями и без них.

### T02-20 · Пять полностью одинаковых методов поиска корня решения находятся в одной тестовой сборке.

**26 стр.** Из 36 вычтено 10 на замену. Риск — низкий.

[AndroidTestHookGuardTests.cs:154](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AndroidTestHookGuardTests.cs#L154-L162) [DeepVerifyTunnelProbeTests.cs:151](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/DeepVerifyTunnelProbeTests.cs#L151-L159) [RuntimeConfigMemoryTests.cs:54](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/RuntimeConfigMemoryTests.cs#L54-L62) [WindowsInstallerContractTests.cs:243](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/WindowsInstallerContractTests.cs#L243-L251)

Четыре тела совпадают с PostShipVerifierContractTests.cs:633–641, включая поиск от AppContext.BaseDirectory и Assert.NotNull. Все пять классов входят в VPNRouter.Tests. В двух других FindRepoRoot исключение иное, в VpnDnsBootstrapTests.cs:180–190 есть предел глубины и возврат null.

Вынести основу в один внутренний статический класс с пятью явными импортами. Сохранить поиск при каждом вызове и инициализацию WindowsInstallerContractTests.Root. Проверить вложенный каталог и отсутствие решения.

### T03-07 · Пять проверок панели одинаково подменяют и восстанавливают каталог приложения.

**24 стр.** Из 44 вычтено 20 на замену. Риск — низкий.

[AssistantSetupPanelTests.cs:105](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AssistantSetupPanelTests.cs#L105-L109)

В AssistantSetupPanelTests.cs:50–54,81–86 и четырёх других блоках совпадают CreateTempSubdirectory, возврат DataDir и безусловный Delete. На 201,282,344 нужен путь. Scope из тестов рецептов подавляет IOException и здесь неравноценен.

Общий объект должен выдавать путь, возвращать каталог после закрытия окна и модели и не скрывать ошибку удаления. Согласовать с восстановлением языка из T03-08.

### P02-14 · Шесть временных изменений лимитов вручную сохраняют и восстанавливают глобальные значения.

**23 стр.** Из 29 вычтено 6 на замену. Риск — низкий.

[test_staging_tools.py:423](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_staging_tools.py#L423-L425)

Константы staging_tools.py:25-29 читаются при вызове. В test_staging_tools.py:1021 первый лимит восстанавливается до изменения второго. Импорт mock уже есть на 29.

Применить шесть отдельных блоков patch.object, включая последовательные для количества и объёма. Сохранить возврат исходных значений при исключении.

### S01-12 · Для двух видов добровольных отчётов продублированы запись пяти полей и проверка формата идентификатора.

**23 стр.** Из 31 вычтено 8 на замену. Риск — средний.

[BackgroundProbes.cs:719](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/BackgroundProbes.cs#L719-L741)

ConnectionReports.cs:305–337 и BackgroundProbes.cs:719–751 совпадают по формату узла, трём исходам и пяти полям. Разная ёмкость буфера на байты не влияет. Android использует ConnectionReports, а BackgroundProbes исключён директивой на строке 1.

Вынести общую запись в ConnectionReports, доступный и на Android. Сохранить проверки каждого отправителя, отдельные согласия, адреса и очистку. Сверить байты для трёх исходов и отказ при неизвестном результате.

### T02-12 · Успешная генерация цепочки и отказ при потере узла повторяют подготовку одних и тех же серверов.

**23 стр.** Из 33 вычтено 10 на замену. Риск — низкий.

[AppConfigDetourTests.cs:257](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AppConfigDetourTests.cs#L257-L278)

У пары на AppConfigDetourTests.cs:257–278 по сравнению с 158–179 отличаются имена, у цели 305–315 ещё и DetourVia. Проверки действительно разные, на 187 выбирают узлы, на 286 строят конфигурацию, на 323 ждут ошибку.

Вынести только подготовку в две фабрики с именем и ссылкой, оставив пять вызовов. Каждый раз создавать и вложенный Reality заново. Проверки JSON, XHTTP и другого протокола не объединять.

### P01-53 · Девять классов тестов повторяют один жизненный цикл временного каталога.

**22 стр.** Из 38 вычтено 16 на замену. Риск — низкий.

[test_build_package.py:246](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_build_package.py#L246-L247)

В test_build_package.py:61-66 и ещё восьми классах каталог создаётся на метод и очищается одинаково. Пять классов добавляют собственные файлы или пути, три полностью повторяют методы. Класс TestCiPackageVersion временного каталога не требует.

Вынести жизненный цикл в базовый TestCase без тестовых методов. В пяти расширениях сначала вызывать super().setUp(). Оставить новый каталог каждому методу и проверить его очистку после падения самого теста.

### A01-18 · Заголовки четырёх столбцов повторяют одинаковое оформление текста.

**21 стр.** Из 31 вычтено 10 на замену. Риск — низкий.

[AndroidApp.FreeConfigs.cs:564](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.FreeConfigs.cs#L564-L594)

В BuildFcListHeader у четырёх подписей одинаковые шрифт, цвет и вертикальное выравнивание. У адреса на строке 572 задан только левый отступ, у задержки на 582–583 правое выравнивание и отступ.

Свести оформление в функцию с четырьмя вызовами, оставить у адреса исходное растяжение. Размер сетки проверить отдельно по A01-23.

### T01-07 · Два сценария медленного закрытия дублируют часы, ожидание и сравнение результата.

**21 стр.** Из 35 вычтено 14 на замену. Риск — низкий.

[AndroidTunnelCloseTest.java:13](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/Android/AndroidTunnelCloseTest.java#L13-L14)

AndroidTunnelClose.java:71-79 опрашивает переданное условие после каждого шага. В обоих случаях время идёт только вперёд, флаг текущего запуска всегда истинен. Порог даёт тот же результат, что и сохраняемый флаг закрытия.

Вынести только общий ход часов и ожидание. Оставить разные сообщения. При закрытии на 12 530 мс ожидать ответ на 12 600 мс, во втором случае за 100 мс до срока. Сохранить отдельные случаи отмены и закрытия ровно в срок.

### T03-15 · Сценарий замены сервера при пустом списке подписок проверяется дважды.

**21 стр.** Из 21 вычтено 0 на замену. Риск — низкий.

[AutoFailoverEngineTests.cs:373](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AutoFailoverEngineTests.cs#L373-L393)

AutoFailoverEngineTests.cs:235–254 и 373–393 дают одинаковые вход, хранилище и ожидания. AppSettings.cs:17 и AppConfig.cs:80 уже создают пустой список. Изменённый порядок записи обычных свойств не меняет выбора на AutoFailoverEngine.cs:297–319.

Оставить UsesManualPoolWhenNoSubscriptions и отдельный случай с включённой подпиской на 320–371. Точного фильтра для второго имени в проекте не обнаружено.

### A01-17 · Подсказка пустого списка и рамка сохранённых конфигураций повторяют секцию поиска.

**20 стр.** Из 26 вычтено 6 на замену. Риск — низкий.

[AndroidApp.FreeConfigs.cs:319](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.FreeConfigs.cs#L319-L344)

В AndroidApp.FreeConfigs.cs:229–254 и 319–344 совпадают сетка, рамка и оформление подсказок. AlwaysSelected и разные режимы повторного использования находятся вне блоков.

Сделать местную функцию для рамки с готовым списком, текстом и отдельной выходной подсказкой. Сверить каждую вкладку с пустыми и заполненными данными.

### P02-03 · В двух регрессиях совпадает подмена статуса компонента и проверка точной причины отказа.

**20 стр.** Из 28 вычтено 8 на замену. Риск — низкий.

[test_license_evidence.py:104](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_license_evidence.py#L104-L131)

В test_license_evidence.py:39-59,62-67 и 104-131 изменяются одни и те же поля. Разные входы нужны для двух условий license_evidence.py:705, но отказ на 706 и проверка имени одинаковы.

Оставить две подготовки и общий метод с именем, текстом и источником. Сохранить неполный статус, чтобы раньше не сработала проверка на 589.

### P02-12 · Три теста ограничения размера метаданных tar повторяют всю проверку для четырёх типов.

**20 стр.** Из 27 вычтено 7 на замену. Риск — низкий.

[test_staging_tools.py:477](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_staging_tools.py#L477-L489)

В _inspect_raw_tar_headers на 139-143 для x, g, L и K действует один лимит. Заголовки на 465,479,494 отличаются только именем и типом. Отказ из-за обрыва на 156 не заменяет эту проверку.

Четыре отдельных архива и назначения в subTest. Сохранить заявленные 100 МиБ, обе части сообщения и отсутствие каталога для каждого флага.

### P02-23 · Семь проверок изменённой описи лицензий одинаково подготавливают файл и читают JSON.

**20 стр.** Из 30 вычтено 10 на замену. Риск — низкий.

[test_license_evidence.py:731](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_license_evidence.py#L731-L735)

Семь блоков совпадают с test_license_evidence.py:517-521. Сборщик на 573-576 пишет файл и возвращает объект, а проверяющий код на 580-583 читает именно файл.

Вынести сбор и чтение с диска в метод, возвращающий путь и свежий объект. Сохранить семь отдельных изменений и проверок, не затрагивать подмену лицензии и смешанный пакет.

### A02-28 · Проверка отдельной строки и преобразование ответа в запись истории повторяются

**19 стр.** Из 32 вычтено 13 на замену. Риск — средний.

[AndroidApp.SubscribePage.cs:585](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.SubscribePage.cs#L585-L608)

TestSingleAggregatedServerAsync и TestSingleServerAsync одинаково блокируют ключ, вызывают пробу без токена, сохраняют успех или ошибку и очищают ключ в finally. Записи на SubscribePage.cs:612–619 и ServerList.cs:1236–1243 совпадают по четырём полям. Словари меняются при входе и начале общей проверки.

Оставить раздельные наборы занятых ключей и перерисовку. Передать действия применения и сохранения с чтением актуального поля после ожидания, вынести создание записи. Проверить второй клик, ошибку и смену вкладки с учётом A02-12 и A02-13.

### G01-19 · Три независимые копии загрузки и закрепления одного Android-архива

**18 стр.** Из 34 вычтено 16 на замену. Риск — средний.

[android-compile.yml:144](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/android-compile.yml#L144-L160) [android-leak-test.yml:70](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/android-leak-test.yml#L70-L86)

android-compile.yml:144-160 и android-leak-test.yml:70-86 совпадают построчно. build-android.yml:137-161 дополнительно проверяет размер и объясняет ошибки. Помимо tools/native-deps.md:12 тройное обновление требует .github/SECRETS.md:64-70.

Взять более строгий вариант. Учесть три вызова, два фильтра PR, оформление, проверки вызовов и обе инструкции. Сохранить права каждого шага. Проверить отсутствие файла, неверную сумму и отказ подтверждения происхождения.

### P01-25 · Проверка разрешённых ключей PAX и сообщения об ошибках повторены для каждой записи.

**18 стр.** Из 23 вычтено 5 на замену. Риск — низкий.

[staging_tools.py:375](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/staging_tools.py#L375-L397)

У глобальных и локальных заголовков в staging_tools.py:292-311,375-397 один SAFE_PAX_KEYS, те же группы запрещённых ключей и тексты ошибок. Глобальные поля и поля конкретного элемента могут различаться.

В одном модуле вынести проверку ключей и вызвать для обоих наборов на прежних местах. Сверить допустимый comment, расширенные атрибуты, sparse и неизвестный ключ в каждом наборе.

### T01-16 · Перехват HTTP-запроса к отчётам продублирован в тестах Android и рабочего стола.

**18 стр.** Из 23 вычтено 5 на замену. Риск — низкий.

[AndroidConnectionReportAttemptTests.cs:333](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AndroidConnectionReportAttemptTests.cs#L333-L355)

ConnectionReportAttemptTests.cs:603-624 и AndroidConnectionReportAttemptTests.cs:333-355 собираются вместе. Оба обработчика копируют список под блокировкой, читают тело в UTF-8 с отменой и отвечают OK. В ConnectionReportsTests.cs:624-677 нужны заголовки, счётчик и настраиваемый ответ.

Перенести первую пару типов в Fakes с доступом внутри сборки. Оставить отдельные экземпляры во всех сценариях и разные ожидания verified и unverified. Расширенный перехватчик не трогать.

### T03-03 · Отказ от предложения и отмена операции дублируют подготовку и закрытие окна.

**17 стр.** Из 25 вычтено 8 на замену. Риск — низкий.

[AssistantRouteRecipeViewModelTests.cs:107](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AssistantRouteRecipeViewModelTests.cs#L107-L126)

AssistantRouteRecipeViewModelTests.cs:79–105,107–138 совпадают до запроса и после результата. На 127–133 отмена выполняется внутри подтверждения с ответом true. MainWindowViewModel.AssistantRecipes.cs:52–54 отличает её от отказа.

Оставить два случая AvaloniaTheory со своим окном и каталогом. Сохранить обе фразы, исключение при отмене, ответ при отказе, сравнение файла и пустую историю отмены.

### T03-02 · Шесть тестов повторяют установку и восстановление языка.

**16 стр.** Из 30 вычтено 14 на замену. Риск — низкий.

[AssistantRouteRecipeTests.cs:107](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AssistantRouteRecipeTests.cs#L107-L110)

AssistantRouteRecipeTests.cs:72–101 и ещё пять блоков сохраняют и восстанавливают один статический Strings.Lang. Отличается только требуемый язык, на 216 нужен en. Конкретные проверки планов различны.

В каждом тесте временно менять язык через общий объект с Dispose и using. Проверить восстановление после исключения и обе локали.

### T03-34 · Для отзыва согласия повторён почти весь тестовый источник обновлений.

**16 стр.** Из 25 вычтено 9 на замену. Риск — низкий.

[BackgroundProbeShutdownTests.cs:620](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/BackgroundProbeShutdownTests.cs#L620)

FakeUpdateSource.cs:14–43,61–119 позволяет задать источник, выпуск и false, уже даёт те же пустые списки и путь. На BackgroundProbeShutdownTests.cs:1020 нужно отозвать согласие внутри применения до возврата. Обработчик скачивания сработал бы слишком рано.

Добавить необязательное действие при входе в ApplyAsync, настроить fake-revoking, выпуск, отказ и отзыв согласия. Оставить прежнее поведение без действия. Его стоимость учтена здесь один раз.

### G01-20 · Проверка транспорта и архитектуры APK дословно повторяется в выпуске и PR

**15 стр.** Из 26 вычтено 11 на замену. Риск — средний.

[build-android.yml:217](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/build-android.yml#L217-L242)

Цикл build-android.yml:218-242 совпадает со всеми 25 строками android-compile.yml:178-202. Различается выбор входа. В PR проверяются все APK, в выпуске один переименованный файл. Подпись и манифест проверяются отдельно.

Передавать пути общему скрипту как отдельные аргументы. Сохранить отказ при пустом списке, проверку архитектуры, семи возможностей и запрет Cronet. Обновить фильтр PR и ReleaseToolingContractTests.cs:139-144.

### T01-27 · Одинаковая проверка восстановления одной испорченной настройки разбита на два теста.

**14 стр.** Из 30 вычтено 16 на замену. Риск — низкий.

[AndroidStorageSaneTests.cs:76](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AndroidStorageSaneTests.cs#L76-L105)

AndroidStorageSane.cs:28-51 обрабатывает оба ключа одним циклом. Тесты различаются данными и проверкой содержимого сообщения только для routing_mode. Отдельный тест на строках 107-123 проверяет продолжение обработки нескольких ключей.

Сохранить обе тройки входных данных в Theory. Для каждой отдельно проверить значение, карантин, ключ, исходное значение и замену в единственном сообщении. Не выводить реальные пользовательские значения.

### H02-53 · Создание частного каталога повторено для импорта и диагностики

**12 стр.** Из 17 вычтено 5 на замену. Риск — низкий.

[CustomConfigStorage.cs:192](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Storage/CustomConfigStorage.cs#L192-L208)

DiagnosticsFeature.cs:98-114 и CustomConfigStorage.cs:192-208 создают каталог одинаково. Только отказ изменения прав подавляется. Маска на StorageGuards.cs:8-9 совпадает. У ConfigStorage.cs:441-455 обязательна проверка результата.

Вынести общий вариант с допустимым отказом смены прав в StorageGuards. Оставить проверки ссылок у вызывающих сторон. Сверить Linux, macOS, отказ создания каталога и строгий путь YAML.

### P02-08 · Два теста одинаково изменяют версию Serilog и проверяют статус и отсутствие уведомлений.

**12 стр.** Из 13 вычтено 1 на замену. Риск — низкий.

[test_license_evidence.py:772](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_license_evidence.py#L772-L784)

В test_license_evidence.py:774 и 977 одна замена версии каталога. На 984-989 уже проверены статус, отсутствие уведомлений, ревизия, полнота и повторное чтение, но причина на 782 уникальна.

Перенести проверку unknown version к 984. Оставить отдельный сценарий подмены статуса на 31-67.

### T01-15 · Три теста одинаково соединяют реальные отчёты с обработчиком попытки Android.

**12 стр.** Из 18 вычтено 6 на замену. Риск — низкий.

[AndroidConnectionReportAttemptTests.cs:208](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AndroidConnectionReportAttemptTests.cs#L208-L213)

В трёх блоках current не меняется. Сигнатуры AndroidConnectionReportAttempt.cs:7-11 и ConnectionReports.cs:125,143,165 совпадают, объект reports уже создан. Рабочий AndroidApp.ReportAttempt.cs:10-14 получает сервис через свойство и требует отдельной обработки.

В каждом тесте передавать свой экземпляр reports в общий помощник с проверкой команды. Сохранить независимые обработчики, оба using, изменения согласия и ожидание отправки в каждом случае.

### T01-18 · Восемь раз разбирается JSON и выбирается исходящее подключение по метке.

**12 стр.** Из 26 вычтено 14 на замену. Риск — низкий.

[AndroidDpiBypassInjectorTests.cs:33](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AndroidDpiBypassInjectorTests.cs#L33-L37)

Все восемь блоков повторяют выбор первого объекта по точной метке из AndroidDpiBypassInjectorTests.cs:33-37. После строки 102 разбирают результат повторного применения. На 175-183 нужны все объекты указанного типа, включая несколько прокси.

Общий поиск принимает готовый JSON и метку, проверяет корень и массив, завершается ошибкой при отсутствии метки. Оставить независимые ожидания для proxy, direct, dns-direct и ctrl, а также оба вызова смены режима.

### T01-20 · В двух тестах повторяется создание, подключение и удаление временного каталога.

**12 стр.** Из 22 вычтено 10 на замену. Риск — низкий.

[AndroidGeoDataPreparationTests.cs:9](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AndroidGeoDataPreparationTests.cs#L9)

AppPaths.cs:14,24-31,38-41 хранит общий путь процесса. xunit.runner.json:4-5 отключает параллельные коллекции. Отдельный экземпляр на случай оставляет кэш между двумя попытками на строке 26 и пустой каталог для проверки таймаута.

В конструкторе переключать путь на новый каталог каждого случая. В Dispose восстановить предыдущий путь до удаления каталога, в том числе при сбое ожидания. Не использовать общую фикстуру класса.

### H02-26 · Ожидание оставшихся запросов дважды собирает снимок задач и обрабатывает тайм-аут

**11 стр.** Из 17 вычтено 6 на замену. Риск — низкий.

[ProtocolServer.cs:241](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Protocol/ProtocolServer.cs#L241-L257)

ProtocolServer.cs:208-223,242-257 дважды копирует незавершённые задачи под одним замком и ждёт только для --stdio. На 217 срок задаёт константа в две секунды, на 251 срок одна секунда. Второй путь нужен и после исключения.

Выделить локальное ожидание с параметром срока. Каждый раз копировать набор заново и ждать вне блокировки. Сохранить обе точки вызова, отписку между ними и пропуск ожидания при отсоединении.

### P02-11 · Два сценария конфликта родителя и потомка различаются только порядком одной пары записей.

**11 стр.** Из 16 вычтено 5 на замену. Риск — низкий.

[test_staging_tools.py:270](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_staging_tools.py#L270-L285)

В test_staging_tools.py:259 и 276 меняется только порядок пары. В staging_tools.py:426 и 431 работают разные проверки, обе выдают Prefix file conflict.

Оставить два именованных subTest, для каждого заново собрать архив и его хеш, проверить причину и отсутствие собственного каталога. Отдельный конфликт одинаковых имён на 287 сохранить.

### S02-08 · Выбор DNS для правила процесса повторяет обработку доменного правила

**11 стр.** Из 13 вычтено 2 на замену. Риск — низкий.

[ConfigGenerator.Rules.cs:119](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConfigGenerator.Rules.cs#L119)

CustomRulesParser.Normalize:81-106 проверяет тип. BuildCustomRouteRule:209-243 заполняет ProcessName только у process_name. В обоих блоках одинаковы выбор сервера и запрет. VPNConfig.cs:213-245 пропускает незаданные поля, а geoip остаётся вне DNS.

Дополнить условие на 119 проверкой непустого ProcessName и перенести поле в общий DnsRule. Сверить регистр процесса, direct с запасным DNS, proxy, reject, geosite и geoip.

### G01-18 · В двух заданиях Android повторены сборка и запуск четырёх тестов Java

**10 стр.** Из 20 вычтено 10 на замену. Риск — низкий.

[build-android.yml:84](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/build-android.yml#L84-L95)

Все 20 строк совпадают с android-compile.yml:63-74,87-94. В PR шаги разделены двумя нативными проверками, в выпуске каталог восстанавливается на build-android.yml:97. Оба процесса уже используют Ubuntu и JDK 17.

Вынести две группы в общие команды с остановкой при ошибке и изолированной сменой каталога. Сохранить порядок в PR, оба запуска в выпуске, проверку суммы JAR и запуск PR при изменении общего кода.

### S02-03 · Два одинаковых описания HTTPS-сервера VPN различаются только выбором резолвера

**10 стр.** Из 12 вычтено 2 на замену. Риск — низкий.

[ConfigGenerator.Dns.cs:177](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConfigGenerator.Dns.cs#L177)

В BuildVpnDnsServer оба HTTPS-ответа совпадают, кроме DomainResolver. Строка 202 закрывает внешний if и нужна при переносе объявления перед ним. VPNConfig.cs:19,207-210 подтверждает преобразование строки и пропуск null.

Оставить 202, отдельный UDP и создание начального резолвера на 178-190. В общем ответе выбрать resolver для сверхстрогого режима и local-dns для обычного. Сравнить имя, IP и фильтр рекламы.

### S02-09 · Поиск позиции географического правила полностью повторяет существующий метод

**10 стр.** Из 11 вычтено 1 на замену. Риск — низкий.

[ConfigGenerator.Rules.cs:337](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConfigGenerator.Rules.cs#L337-L347)

ConfigGenerator.Rules.cs:168-182 и 337-347 пропускают одинаковый начальный отрезок Route.Rules по четырём признакам. Вставка DNS на 330 этот список не меняет. Иной порядок для сверхстрогих запретов на 149-151 действительно нужен.

В ApplyGeoBypass вызвать FindCustomRulesInsertionPoint. Сравнить порядок при обоих приоритетах, при пустом списке и после служебных правил с фильтром рекламы.

### S07-13 · Обе ветки остановки Windows повторяют очистку адаптера и освобождение туннеля.

**10 стр.** Из 15 вычтено 5 на замену. Риск — низкий.

[SingBoxManager.Lifecycle.cs:465](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxManager.Lifecycle.cs#L465-L479)

После подтверждения выхода в FinishCleanupOnlyStop и KillWindowsProcess (Lifecycle.cs:396–409,465–479) совпадают очередь удаления, ожидание только при releaseLock и обработка ошибки. Различаются диагностические метки. При неподтверждённом выходе в 481–485 блокировка сохраняется.

Вынести общий хвост с меткой и releaseLock, оставить освобождение после перехвата. Проверить обычную остановку, перезапуск с удержанием TUN, уже завершённый процесс и неподтверждённый выход.

### S07-23 · Итоговое сравнение проверяемых файлов и отметка о предыдущем совпадении дублируются.

**10 стр.** Из 15 вычтено 5 на замену. Риск — низкий.

[SingBoxRuntimePolicy.cs:621](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxRuntimePolicy.cs#L621-L635)

В ValidateLinux:467–481 и ValidateWindows:621–635 равны сравнение без учёта регистра и переход _hasEverMatched. Обе ветки вызываются под _validationLock в 259. Проверки изменений файла до сравнения у ОС разные.

Вынести только окончательное сравнение и обновление признака. Оставить вызовы в прежних границах try и блокировки. Проверить несовпадение до первого успеха, успех и последующее изменение.

### T02-19 · Отдельная теория повторяет случай custom из таблицы приоритетов маршрутизации.

**10 стр.** Из 11 вычтено 1 на замену. Риск — низкий.

[AssistantRepairPolicyTests.cs:133](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AssistantRepairPolicyTests.cs#L133-L143)

Значения из Settings на 194–205 сводят custom к строке 156 с тем же вызовом и результатом. Для manual строка 158 использует full, exclude и выключенную автомаршрутизацию. На AssistantRepairPolicy.cs:28–35 тип конфигурации проверяется первым.

Добавить в общую таблицу manual со split, include, включённой автомаршрутизацией и пустым списком. Сохранить строку 158, проверку реальных начальных значений и неизменности настроек.

### T03-04 · Проверка неподдерживаемой платформы выполняется дважды без изменения входа.

**10 стр.** Из 19 вычтено 9 на замену. Риск — низкий.

[AssistantRouteRecipeViewModelTests.cs:169](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AssistantRouteRecipeViewModelTests.cs#L169-L187)

AssistantRouteRecipeViewModelTests.cs:140–168 меняет исход сканирования. На 169–187 второй экземпляр в обеих строках получает одно и то же. MainWindowViewModel.AssistantRecipes.cs:29–37 возвращает отдельный ответ до сканирования.

Выделить третий вход в той же теории, сохранив отказ при сканировании на неподдерживаемой ОС, запрет подтверждения и обращения к провайдеру, контроль файла и истории.

### G01-21 · Два сценария CI одинаково получают проверенное ядро Linux

**9 стр.** Из 15 вычтено 6 на замену. Риск — низкий.

[android-leak-test.yml:147](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/android-leak-test.yml#L147-L161)

В android-leak-test.yml:149-161 с test.yml:39-51 совпадают 11 из 13 строк. Различаются каталог и имя переменной. Оба шага работают в packaging/arch и используют acquire_archive, safe_extract и find_file. При замене тела командой python3 важно убрать shell: python, иначе команда попадёт в интерпретатор как код.

Вызывать общий файл из packaging/arch в каждом задании отдельно. Сохранить LEAK_TEST_SINGBOX и VPNROUTER_TEST_VERIFIER_RUNTIME, права 0700 и проверку суммы. Добавить путь скрипта в фильтр PR проверки утечек.

### H02-41 · Три выхода из операции одинаково освобождают семафор

**9 стр.** Из 16 вычтено 7 на замену. Риск — низкий.

[RouterSession.cs:540](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/RouterSession.cs#L540-L547)

В RouterSession.cs:451-458,540-547,659-666 полностью совпадают Release и перехват ObjectDisposedException. Входы на 268,500,621 находятся до защищаемых блоков. До освобождения у каждого пути своя работа.

Вынести только безопасный Release. Проверить ошибку, занятый вход, отменённое ожидание и закрытие одновременно с выходом. Не освобождать семафор после отказа захвата.

### P02-15 · Проверка записи группой и прочими повторена для четырёх режимов.

**9 стр.** Из 16 вычтено 7 на замену. Риск — низкий.

[test_staging_tools.py:960](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_staging_tools.py#L960-L964)

В staging_tools.py:592-593 и 614-615 проверяются разные типы объектов с одной маской и общей частью ошибки. В test_staging_tools.py:955-980 повторён один порядок действий.

Оставить четыре сочетания объекта и режима в subTest, вернуть файлу 0644 до проверки каталога. Уточнять в ошибке, какой объект отклонён.

### S02-33 · Две ветви заново задают одну стратегию IPv6 и одинаковый начальный запрет HTTPS и SVCB

**9 стр.** Из 17 вычтено 8 на замену. Риск — низкий.

[ConfigGenerator.Dns.cs:40](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConfigGenerator.Dns.cs#L40)

В BuildDns два одинаковых начальных запрета HTTPS и SVCB и одна формула стратегии IPv6. Взаимоисключающие ветви допускают один новый список на вызов. При извлечении локальной функции меняется и конец выражения на 62, в исходный расчёт он не включён.

Оставить общий инициализатор 41-47 и выражение 60-61. Учесть окончание на 62, два вызова функции и переименование списка. Сверить AAAA только в сверхстрогом режиме без IPv6, LAN и правила приложений в обычном.

### S02-34 · Выбор приоритета удваивает одинаковые действия блокировки рекламы и обхода по стране

**9 стр.** Из 11 вычтено 2 на замену. Риск — низкий.

[ConfigGenerator.cs:171](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConfigGenerator.cs#L171-L172)

ConfigGenerator.cs:173-175 и 183-185 совпадают. ApplyAdBlock, ApplyGeoBypass и ApplyCustomRules вставляют правила у начала рабочих списков по Rules.cs:43,49,152-153,330,349. Позиция вызова пользовательских правил относительно общей пары определяет приоритет.

Вызвать пользовательские правила до пары при выключенном customFirst и после неё при включённом. Проверять Count на прежнем этапе. Сравнить порядок DNS и маршрутов для обеих настроек и недоступного набора. Ветвь 157-163 сохранить.

### T03-28 · Три сценария отмены одинаково создают и запускают проверку сервера.

**9 стр.** Из 16 вычтено 7 на замену. Риск — низкий.

[BackgroundProbeShutdownTests.cs:155](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/BackgroundProbeShutdownTests.cs#L155)

BackgroundProbeShutdownTests.cs:103–111,155–163,744–752 одинаково передают сервер, Ethernet, пустой DNS и сроки 10 и 6 секунд. VlessDeepVerifier.cs:155–161 возвращает задачу. На 205–211,813–819 параметры приходят из текущего подключения.

Вынести только создание и запуск с журналом, путём, исполнителем и токеном. Сохранить отдельные источники отмены, сигналы старта, ожидание подключения и сценарий отказа завершить процесс.

### A01-33 · Поиск пользовательской категории по имени написан трижды.

**8 стр.** Из 10 вычтено 2 на замену. Риск — низкий.

[AndroidApp.PerAppFilter.cs:234](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.PerAppFilter.cs#L234-L240)

FindUserDefinedCategory и IsUserDefinedCategory перебирают один список и сравнивают Name через OrdinalIgnoreCase. Проверка нового имени на AndroidApp.PerAppFilter.cs:826–828 совпадает с ними. AndroidCategoryDefaults.Find проверяет другой набор.

Оставить один поиск и проверку его результата. Сверить совпадения по регистру, встроенные имена и создание новой категории.

### S04-02 · Обработчики запуска и остановки процесса повторяют разбор события и защиту от исключений.

**8 стр.** Из 14 вычтено 6 на замену. Риск — низкий.

[EtwProcessMonitor.cs:161](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/EtwProcessMonitor.cs#L161-L174)

В StartTrace обе подписки получают одинаковые поля события ядра и вызывают TranslateProcessEvent под одинаковой защитой. StartupPipeline.cs:1070 подписывает только запуск, но ProcessStopped остаётся частью IProcessMonitor.

Оставить обе подписки. В общий обработчик передавать событие, текущий делегат и вид события. Проверить позднюю отписку, отсутствие слушателей и исключение обработчика.

### T02-14 · Сохранение значения в текущей схеме дважды проверяется одинаковой последовательностью действий.

**8 стр.** Из 14 вычтено 6 на замену. Риск — низкий.

[AppSettingsDnsLeakLockdownTests.cs:109](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AppSettingsDnsLeakLockdownTests.cs#L109-L122)

Оба блока на AppSettingsDnsLeakLockdownTests.cs:96–122 передают текущую версию 8 как исходную и конечную. На SettingsMigrator.cs:10 это один ранний возврат. Название со ссылкой на версию 3 устарело. Различаются проверяемые значения.

Одна параметризованная проверка с true и false. Сохранить чтение свойства через отражение и проверку его имени в YAML на 125–143.

### A01-19 · Обновление строки по идентификатору и восстановление выбора продублированы для двух списков.

**7 стр.** Из 14 вычтено 7 на замену. Риск — низкий.

[AndroidApp.FreeConfigs.cs:1122](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.FreeConfigs.cs#L1122-L1135)

Обе коллекции имеют тип ObservableCollection<FreeConfigEntry>. В OnFcEntryUpgraded совпадают поиск первого Id без учёта регистра, проверка выбора по ссылке до замены и возврат выбора. Автовыбор с 1137 выполняется отдельно.

Передать коллекцию, список и номер вкладки общей функции. Сначала обновлять результаты поиска, затем сохранённые строки. Проверить выбор и доступность подключения.

### G01-22 · Три дословных проверки тега и состояния черновика непосредственно перед загрузкой

**7 стр.** Из 20 вычтено 13 на замену. Риск — средний.

[build-linux.yml:254](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/build-linux.yml#L254-L263) [build-mac.yml:153](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/build-mac.yml#L153-L162)

В build-android.yml:319-328, build-linux.yml:254-263 и build-mac.yml:153-162 совпадают все десять строк. Перед отправкой уже доступна точная ревизия. Ранняя проверка версии не заменяет повторную проверку удалённого тега и черновика.

Передать локальную переменную TAG аргументом Bash-скрипту с обязательным отказом при любой ошибке. Проверить все три вызова до загрузки, смену тега и публикацию черновика. Сохранить запреты PlatformReleaseWorkflowTests.cs:54-69.

### P01-32 · Проверка прав и расширенных атрибутов подкаталога повторяет готовую функцию.

**7 стр.** Из 8 вычтено 1 на замену. Риск — низкий.

[staging_tools.py:587](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/staging_tools.py#L587-L594)

_check_dir_mode_and_xattrs на staging_tools.py:70-78 повторно делает lstat и проверяет тип, те же биты прав и атрибуты. С 587-594 различается только сообщение о неверном типе. Проверку ссылок функция не заменяет.

Вызывать её для каждого dp после отдельного отказа для ссылки. Сохранить повторное чтение свойств корня и проверки unsafe mode и расширенных атрибутов.

### P02-07 · Повторяется проверка пути к sing-box на той же подготовке.

**7 стр.** Из 7 вычтено 0 на замену. Риск — низкий.

[test_license_evidence.py:708](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_license_evidence.py#L708-L714)

В test_license_evidence.py:479 и 714 проверяется один путь после одинакового сбора. На 482-484 ещё проверяется файл и вызывается проверка описи. arch-headless.yml:36 находит тесты без отбора по имени.

Сохранить ожидание runtime/sing-box на 479 и повторную проверку на 484. Удалить только отдельную копию.

### P02-10 · Для удаления единственного атрибута заново выписан весь документ Serilog.

**7 стр.** Из 12 вычтено 5 на замену. Риск — низкий.

[test_license_evidence.py:905](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_license_evidence.py#L905-L916)

В test_license_evidence.py:322-333 и 905-916 совпадают все поля, кроме commit. parse_nuspec на 171 допускает также revision, в исходном примере его нет.

Прочитать подготовленный XML с учётом пространства имён, удалить существующий commit и записать обратно. Сохранить проверку missing repository revision на 922.

### S04-49 · Два последовательных цикла одинаково исключают пустые имена и повторы.

**7 стр.** Из 8 вычтено 1 на замену. Риск — низкий.

[HealthMonitor.cs:1122](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/HealthMonitor.cs#L1122-L1129)

MergeTrackedProcessNames на 1122-1135 дважды фильтрует одинаково через один HashSet. RescanProcesses передаёт сначала прежний список либо null, затем новый. Порядок определяет написание первого совпадения.

Обойти объединённую последовательность одним циклом, заменив null пустой последовательностью. Проверить пробельные строки, разный регистр и сохранение первого написания.

### T03-30 · Два теста одинаково имитируют медленное завершение фоновой пробы.

**7 стр.** Из 14 вычтено 7 на замену. Риск — низкий.

[BackgroundProbeShutdownTests.cs:324](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/BackgroundProbeShutdownTests.cs#L324-L337)

На BackgroundProbeShutdownTests.cs:264–277,324–337 совпадают сигнал входа, ожидание отмены и отложенная запись флага в finally. В одном случае работает цикл, во втором запуск идёт из окна. BackgroundProbes.cs:217–225,309–317 различает эти пути.

Вынести только асинхронное ожидание с передачей сигнала, токена и действия завершения. Сохранить задержку 60 мс без токена, Volatile и режим запуска каждого случая.

### H02-17 · Отложенное освобождение источника отмены при зависшей записи повторяется

**6 стр.** Из 12 вычтено 6 на замену. Риск — низкий.

[ProtocolOutputQueue.cs:274](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Protocol/ProtocolOutputQueue.cs#L274)

В ProtocolOutputQueue.cs:240-251 и 274,276-286 одно и то же продолжение читает Exception и освобождает источник по завершении записи. Обработка уже завершённой задачи на 234 и отмена по тайм-ауту на 260 различаются.

Передавать задачу записи и источник в один метод, сохранить TaskScheduler.Default и отдельные причины выхода. Не освобождать ресурс, пока поток игнорирует отмену.

### H02-40 · Состояние и его код вычисляются одним и тем же набором проверок

**6 стр.** Из 15 вычтено 9 на замену. Риск — низкий.

[RouterSession.cs:118](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/RouterSession.cs#L118-L132)

RouterSession.cs:90-106,118-132 одинаково проверяет готовность, оставшийся процесс и чужое владение. Различаются элементы результата и запасные коды connection_lost и stop_failed. Переход на 1012-1020 сам меняет состояние.

Выделить расчёт пары под _stateLock, заново выполнять его при каждом обращении. Сохранить приоритет _errorCode. Проверить смену процесса между чтениями и чужого владельца.

### P01-23 · Обход предков назначения повторяет уже существующую функцию.

**6 стр.** Из 7 вычтено 1 на замену. Риск — низкий.

[staging_tools.py:210](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/staging_tools.py#L210-L216)

На staging_tools.py:210-216 и в _check_no_symlink_ancestors с 46 обход одинаков, включая начальный путь и корень. Уточнение текста ошибки сохраняет подстроку из test_staging_tools.py:191. PKGBUILD:21 импортирует этот же модуль.

Вызвать существующую функцию от dest.parent с меткой Destination. Сохранить отдельный запрет существующего назначения и висячей ссылки на 207.

### P01-24 · Для несжатого tar повторяется ограниченное копирование потока gzip.

**6 стр.** Из 11 вычтено 5 на замену. Риск — низкий.

[staging_tools.py:253](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/staging_tools.py#L253)

В safe_extract циклы на 235-244 и 255-264 читают блок, увеличивают счётчик и проверяют предел до записи в один временный файл. Различаются открытие потока, сообщение и обработка ошибок gzip.

Вынести только ограниченное копирование с возвратом количества байтов. Оставить отдельную обработку gzip, отказы для bz2 и xz, проверки нуля и кратности 512 для обоих потоков.

### P01-57 · Два локальных цикла повторяют проверку предков пути в staging_tools.

**6 стр.** Из 7 вычтено 1 на замену. Риск — низкий.

[build_package.py:180](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/build_package.py#L180-L186)

В build_package.py:180-186 и staging_tools.py:46-53 совпадает обход с os.path.islink. На 88 стоит Path.is_symlink. В Python 3.12 pathlib.py:909-917 передаёт ошибку доступа вызывающему коду, а genericpath.py:51-57 возвращает False. В 3.14 оба способа совпадают.

Заменить только цикл кэша вызовом _check_no_symlink_ancestors от archive_cache. Сохранить проверку самого каталога и файла. Для рабочего пути оставить прежнее поведение при ошибке доступа и проверку до mkdir.

### T01-05 · Два теста разбора неполной ссылки AmneziaWG отличаются только параметром во входной строке.

**6 стр.** Из 13 вычтено 7 на замену. Риск — низкий.

[AmneziaWgEndpointTests.cs:158](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AmneziaWgEndpointTests.cs#L158-L170)

ServerUriParser.cs:391-396 раздельно отвергает отсутствие ключа и адреса. В обоих случаях проверяется один тип исключения. Фильтров запуска по именам этих методов не обнаружено.

Одна Theory с двумя полными входными строками. Каждый случай должен дойти до своей проверки обязательного поля и ожидать FormatException.

### T03-36 · Две группы тестов VPN повторяют поиск, чтение и запись закрытых полей.

**6 стр.** Из 13 вычтено 7 на замену. Риск — низкий.

[BackgroundProbeShutdownTests.cs:922](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/BackgroundProbeShutdownTests.cs#L922-L934)

BackgroundProbeShutdownTests.cs:922–934 и ConnectionReportAttemptTests.cs:525–536 совпадают по флагам экземпляра, поиску обычного и скрытого поля свойства и ошибке. В обоих случаях State требует второго варианта. Оба класса находятся в VPNRouter.Tests.

Вынести поиск, чтение и запись в общий тестовый класс с двумя статическими импортами. Проверить обычное поле, State и неизвестное имя. Оставить разные настройки сеанса и освобождение ресурсов.

### S01-03 · Дважды проверяются общие поля и действие правила.

**5 стр.** Из 11 вычтено 6 на замену. Риск — низкий.

[AcceptedTunnelInfo.BackgroundProbes.cs:352](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/AcceptedTunnelInfo.BackgroundProbes.cs#L352-L362)

В AcceptedTunnelInfo.BackgroundProbes.cs:302–312 и 352–362 совпадают порядок проверок и умолчание route. Различия начинаются с обработки reject у DNS и sniff у маршрутов.

Объединить только чтение действия, задать выход до раннего отказа. Для DNS и маршрутов проверить invert, type, пустую строку, пропуск поля и null.

### T01-25 · Три теста одинаково сохраняют выбранный сервер в словарь настроек.

**5 стр.** Из 15 вычтено 10 на замену. Риск — низкий.

[AndroidSimpleHomeSourcesTests.cs:34](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AndroidSimpleHomeSourcesTests.cs#L34-L38)

В AndroidSimpleHomeSourcesTests.cs:34-38,52-56,113-117 совпадают чтение, запись всех изменений и проверка успеха. AndroidSubscriptionRefresh.cs:518-528 изменяет Enabled у найденной подписки и сериализует весь список. В третьем случае подписок две.

Вынести только сохранение с передачей словаря, источника, строки, полного списка и признака проверки. Для ручного выбора сохранить false. Оставить повторное чтение JSON в двух случаях и исходную команду в SavedChoice.

### T03-31 · Дважды написана последовательность команд перезапуска или сброса настроек.

**5 стр.** Из 9 вычтено 4 на замену. Риск — низкий.

[BackgroundProbeShutdownTests.cs:496](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/BackgroundProbeShutdownTests.cs#L496-L504)

В BackgroundProbeShutdownTests.cs:412–423 и 496–504 совпадают команды и их порядок. Два вызова ResetConfigCommand нужны. MainWindowViewModel.Settings.cs:293–317 первым включает ожидание подтверждения, вторым запускает сброс.

Перенести ExecuteRestart в класс с аргументами модели и режима. Заменить три места вызова. Сохранить две команды сброса и раздельные проверки повтора и ошибки запуска.

### V01-21 · Две соседние причины отказа фоновой проверки формируют один и тот же результат.

**5 стр.** Из 7 вычтено 2 на замену. Риск — низкий.

[MainWindowViewModel.BackgroundProbes.cs:140](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/MainWindowViewModel.BackgroundProbes.cs#L140-L146)

ReadBackgroundProbeEnvironment:133-151 при запрете отдаёт одинаковые поколение сети, DNS, кандидатов и ревизию. Последовательное короткое замыкание после IsZapretActiveForProbes не запускает детекторы при раннем отказе. Ответ на 130-131 отличается.

Соединить условия через ИЛИ, оставить один возврат на 148-151 и прежний порядок двух проверок процессов. Сверить отсутствие разрешения, пустой кэш, переход, оба вида VPN и допустимую сеть.

### H02-02 · Три сигнала POSIX обрабатываются одинаковым кодом

**4 стр.** Из 10 вычтено 6 на замену. Риск — низкий.

[Program.cs:79](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Program.cs#L79-L88)

Program.cs:74-88 передаёт один тип PosixSignalContext и один источник отмены для трёх сигналов. Значение самого сигнала обработчикам не нужно. Консоль на 60 получает другие аргументы.

Выделить одно тело обработчика. Оставить три регистрации в прежнем порядке и три области освобождения на 96-98, в том числе при частичном успехе.

### S04-42 · Два запроса служб дублируют подготовку и ограниченный запуск sc.exe.

**4 стр.** Из 11 вычтено 7 на замену. Риск — низкий.

[HealthCheck.cs:742](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/HealthCheck.cs#L742-L751)

HealthCheck.cs:742-751,838-847 одинаково запускают системную sc.exe с двумя аргументами. На 752-765 различаются отсутствие процесса, таймаут и код, используются только данные stdout. RunSc на 848-852 объединяет потоки и теряет часть состояний. Ожидание уже общее в BoundedProcessOutput.

Вынести только создание и запуск процесса. Семь строк на атрибут, метод, возврат и два вызова. Оставить using, разбор, отдельные потоки и лимит 3000 мс у вызывающих. Проверить отказ, зависание и сообщение только в stderr.

### T01-10 · Повторно ищутся одни и те же цепочки открытия туннеля и повторного подключения.

**4 стр.** Из 8 вычтено 4 на замену. Риск — низкий.

[AndroidTunnelLifecycleTest.java:218](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/Android/AndroidTunnelLifecycleTest.java#L218-L221)

Обе проверки читают один VpnRouterService.java. На строках 1686-1690 проверка сети идёт перед ветвлением, а на 1797-1803 выдача дескриптора идёт после установки. Строка 466 теста теряет завершающую точку с запятой из строки 219. В MainActivity.cs:1377-1388 прерывание предшествует сбросу сети.

Объединить последовательности. Вставить проверку сети после 464 и прерывание после 309, сохранить точное окончание вызова на 466 и начало блока на 474. Оставить восстановление и выдачу дескриптора.

### T01-12 · Пять тестовых методов одинаково вычисляют каталог Android.

**4 стр.** Из 4 вычтено 0 на замену. Риск — низкий.

[AndroidTunnelLifecycleTest.java:60](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/Android/AndroidTunnelLifecycleTest.java#L60)

AndroidTunnelLifecycleTest.java:15-35 запускает все пять методов в одной JVM. Строки 39,60,86,419,930 строят одинаковый неизменяемый Path. Корень на строке 113 дополнительно нужен для чтения Core.

Перенести выражение из строки 39 в поле static final. Сохранить запасной путь от текущего каталога, отдельное чтение файлов и доступ к соседнему проекту.

### V01-29 · Суммарный лимит двух фаз запуска собирается заново в нескольких местах.

**4 стр.** Из 8 вычтено 4 на замену. Риск — низкий.

[MainWindowViewModel.Assistant.cs:404](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/MainWindowViewModel.Assistant.cs#L404-L405) [MainWindowViewModel.Connection.cs:407](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/MainWindowViewModel.Connection.cs#L407-L409)

TwoPhaseStartCoordinator.cs:25-27 задаёт 60 и 20 секунд. Connection.cs:407-409,972-974 дважды собирает 80 секунд через числа, Assistant.cs:403-406 и FreeConfigs.cs:43-44 складывают те же интервалы напрямую. При текущих целых секундах результат одинаков.

Одно внутреннее свойство с суммой и три обращения. Сохранить связь токенов с отменой, отдельный срок каждой повторной попытки и раздельную диагностику фаз. Не затрагивать самостоятельный координатор Headless.

### H02-11 · Состояние и прогресс сериализуются одинаково

**3 стр.** Из 9 вычтено 6 на замену. Риск — низкий.

[ProtocolFrame.cs:133](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Protocol/ProtocolFrame.cs#L133-L141)

ProtocolFrame.cs:110-118,133-141 совпадают по версии, формату data, определению типа и запасному ответу с null. ProtocolOutputQueue.cs:47,111 различает типы кадров для вытеснения и замены.

Вынести запись события в доступный только внутри сборки метод базового класса. Оставить классы, имена событий и SerializeWithLimit. Сверить оба формата, превышение размера и ошибку сериализации.

### T02-10 · Конструктор и завершение теста дублируют сброс одного глобального драйвера.

**3 стр.** Из 6 вычтено 3 на замену. Риск — низкий.

[AppAutomationDriverTests.cs:28](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AppAutomationDriverTests.cs#L28-L33)

AppAutomationDriverTests.cs:22–26 и 29–33 выполняют одинаковые действия на разных границах жизни экземпляра xUnit. Сам Stop на AppAutomationDriver.cs:97–105 обе настройки не очищает. Остановка перед закрытием окна на 144 нужна отдельно.

Перенести тело в закрытый статический метод. Сохранить вызовы в конструкторе и Dispose и порядок действий. Проверить последовательность двух тестов после сбоя первого.

### V01-23 · Принятие работающего туннеля в двух обработчиках повторяет пять действий.

**3 стр.** Из 6 вычтено 3 на замену. Риск — низкий.

[MainWindowViewModel.Connection.cs:159](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/MainWindowViewModel.Connection.cs#L159-L163)

Connection.cs:159-163 и 201-205 совпадают по действиям и порядку. Диагностика на 200 верна для восстановления из RuntimeStatus.cs:268, SimpleMode.cs:857 и Connection.cs:256, но не для каждого события готовности на 139. Внешний туннель обрабатывается отдельно на RuntimeStatus.cs:285-293. Для необязательного параметра меняется и объявление на 198.

Вызвать AdoptRunningEngine с отключённым сообщением только для события. Цена включает вызов, объявление и условие перед строкой 200. Сохранить проверку готовности, отката и перехода до вызова. Сверить таймер, подпись и число сообщений.

### P01-30 · Файлы и каталоги дважды реализуют проверку предка-файла.

**2 стр.** Из 6 вычтено 4 на замену. Риск — низкий.

[staging_tools.py:425](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/staging_tools.py#L425-L430)

В staging_tools.py:413-418 и 425-430 одинаковы проверка предков по seen_files и заполнение seen_dir_ancestors. Вынос перед разбором типа мог бы изменить первую ошибку для недопустимых элементов.

Определить локальную функцию один раз до цикла и вызвать в двух прежних ветвях. Корень пропускать у каталогов, сохранить порядок проверки типов, размеров и конфликтов.

### S02-07 · Два соседних условия выбирают один и тот же конечный маршрут

**2 стр.** Из 3 вычтено 1 на замену. Риск — низкий.

[ConfigGenerator.Route.cs:79](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConfigGenerator.Route.cs#L79)

ConfigGenerator.Route.cs:13,75-84 выбирает proxy при полном режиме, включая сверхстрогий, и при исключениях. Обе проверки читают готовые bool, а direct остаётся только у включения приложений.

Объединить условия логическим ИЛИ, не менять порядок правил на 62-76. Сверить Final и отдельный UDP для всех режимов.

### S02-26 · Отмена, освобождение и отзыв согласия одинаково отделяют ожидающую и отправляемую работу

**2 стр.** Из 8 вычтено 6 на замену. Риск — низкий.

[ConnectionReports.cs:170](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConnectionReports.cs#L170-L173)

Cancel, Dispose и Revoke под _gate одинаково очищают ожидающую попытку и забирают _inFlight на 170-173,204-207,221-224. Отличия касаются согласия и прекращения работы. Begin:132-137 назначает новую попытку, Complete:153-161 готовит отправку.

Вынести строки 221-224 в закрытый метод с out и вызвать под _gate в трёх местах. Не переносить отмену под _gate, не менять поколения согласия и очистку данных на 261. Проверить поздний ответ после отзыва.

### S04-35 · Диагностика повторяет список восьми групп и порог карантина каталога.

**2 стр.** Из 10 вычтено 8 на замену. Риск — низкий.

[HealthCheck.cs:142](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/HealthCheck.cs#L142-L148) [VpnEngine.ProfileSources.cs:258](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/VpnEngine.ProfileSources.cs#L258)

StartupPipeline.cs:494 вызывает карантин. VpnEngine.ProfileSources.cs:226-230,254-258 и HealthCheck.cs:142-148 совпадают по восьми группам, регистру и порогу. Первый отдельно выявляет пустой список и перемещает файл. Исходная цена не учитывает замену expected.Length и второго условия.

Оставить список и подсчёт в Core. Возвращать пару чисел только при достижении порога. Четыре строки на метод и возврат, по две на условие и сообщение в каждом месте. Сверить 2 и 3 пропуска, разный регистр и пустой список без перемещения при диагностике.

### S07-04 · Проверка полей uTLS повторяется у двух протоколов.

**2 стр.** Из 5 вычтено 3 на замену. Риск — низкий.

[SingBoxJsonSubscription.cs:637](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxJsonSubscription.cs#L637-L641)

SingBoxJsonSubscription.cs:185–188,637–641 совпадают по типу объекта, каждому полю и связи enabled с fingerprint. У соседних проверок Reality, insecure и alpn правила различаются.

Вынести только проверку объекта uTLS в один предикат с двумя вызовами. Сравнить оба протокола при пустом отпечатке, несовместимом флаге и лишнем поле.

### S07-22 · Проверки дополнительных условий одинаковы на Windows и Linux.

**2 стр.** Из 10 вычтено 8 на замену. Риск — низкий.

[SingBoxRuntimePolicy.cs:574](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxRuntimePolicy.cs#L574-L583)

В SingBoxRuntimePolicy.cs:414–423,574–583 один и тот же необязательный вызов с отказом PrerequisiteUnavailable при false или исключении. Для пакета Linux исполнение уже закончено в 397–411. Под блокировкой остаётся защита от повторного входа.

Вынести проверку с единым присваиванием причины. Вызывать после проверки пути и до чтения содержимого в обеих ветках. Проверить отсутствие условия, успех, отказ, исключение и повторный вход.

### V01-02 · Обе команды второй раз обходят все приложения при смене флага группы.

**2 стр.** Из 6 вычтено 4 на замену. Риск — низкий.

[AppGroupViewModel.cs:45](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/AppGroupViewModel.cs#L45-L47)

ApplicationsPage.axaml:308-324 обращается к сгенерированным командам группы. При смене IsChecked генератор вызывает OnIsCheckedChanged:35-40. Повторный обход открывает ещё один пакет, а Apps.cs:233-239 сохраняет его даже без изменённых строк. При прежнем значении флага обработчик не вызывается.

При равенстве явно выполнить общий обход, иначе присвоить флаг. Сверить частичную группу, пустой список и обе команды. Учесть отдельное сохранение группы в Profiles.cs:356-364, поэтому один обход не гарантирует одну запись.

### V01-17 · Смена режима редактирования дважды уведомляет о списке групп и текущей группе.

**2 стр.** Из 2 вычтено 0 на замену. Риск — низкий.

[MainWindowViewModel.Apps.cs:77](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/MainWindowViewModel.Apps.cs#L77-L78)

Apps.cs:38-39 и 77-78 уведомляют об одних свойствах. Toolkit после OnAppsListEditorModeChanged публикует зависимые свойства самостоятельно. ApplicationsPage.axaml:264-265,308 читает их. Отдельные уведомления при смене самой выбранной группы в MainWindowViewModel.cs:462,477 нужны.

Снять только два ручных уведомления. Проверить число событий и сохранность выбора в обеих группах. При недопустимом режиме нормализация создаёт вложенную установку, поэтому единственное событие в таком случае не гарантировано.

### A01-20 · Одна ошибка поиска дважды выводится в один и тот же элемент.

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[AndroidFreeConfigsOrchestrator.cs:210](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidFreeConfigsOrchestrator.cs#L210)

Оба события пишут в _fcStatusText. На AndroidFreeConfigsOrchestrator.cs:210 текст переводится до отправки, а OnFcFailed на строке 1152 выбирает язык уже в очереди интерфейса. У каждого события один подписчик.

Убрать раннюю отправку OnStatus только в этой ветке ошибки. Оставить OnFailed с переводом при выводе. Проверить единичное сообщение, смену языка и отдельный статус отмены.

### S02-28 · Шесть операций сброса после успешного соединения повторены при смене конфигурации

**1 стр.** Из 6 вычтено 5 на замену. Риск — низкий.

[ConnectionRollbackHistory.cs:178](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConnectionRollbackHistory.cs#L178-L183)

ObserveSuccess:178-183 и EnsureCurrent:618-623 целиком сбрасывают шесть полей, включая отказ от подсказки. Это один и тот же переход для текущего ключа. ClearFailuresAfterConnection:159-161 намеренно сохраняет отказ.

Вынести полный сброс в один закрытый метод и оставить два вызова внутри блокировки. Проверить успех без смены ключа, смену сборки или настроек и отдельную очистку только ошибок.

### T01-23 · Один и тот же импорт пространства имён записан дважды.

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[AndroidSimpleHomeSourcesTests.cs:5](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AndroidSimpleHomeSourcesTests.cs#L5)

AndroidSimpleHomeSourcesTests.cs:4-5 дважды импортирует VPNRouter.Core.Services в одной области. Между директивами нет условия, псевдонима или смены пространства имён.

Оставить импорт на строке 4 и удалить только повтор на строке 5.

### T02-17 · Один и тот же контракт развёртывания Pages выполняется дважды для одной публикации.

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[AptReleaseWorkflowTests.cs:84](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AptReleaseWorkflowTests.cs#L84)

На AptReleaseWorkflowTests.cs:84 и 98,106 читается один publish-pages.yml с одним и тем же аргументом publish. Проверка на 186–206 не использует промежуточное состояние теста. Оба случая входят в фильтры test.yml:56,180. Для snapshot на 183 требуется ещё и единственный шаг.

Оставить вызовы на 106 и 183, убрать только 84. Сохранить порядок, проверки индексов и файлов сайта. Смена прав развёртывания должна нарушать проверку своей схемы.

## Повторяющиеся и устаревшие комментарии · 104 стр.

### P01-42 · Список замечаний координатора в заголовке устарел, многие подписи дословно повторяют следующие проверки.

**36 стр.** Из 36 вычтено 0 на замену. Риск — низкий.

[test_build_package.py:2](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_build_package.py#L2-L18)

В test_build_package.py:3-18 историческая сводка смешивает цели и старые детали. Версия 10.0.301 ещё нужна в образце на 375, но global.json:3-4 задаёт 10.0.404 и latestPatch. Заголовки 742-785 разделяют большой сценарий, а 97,194,212 поясняют устройство образцов.

Убрать сводку и прямые повторы. Сохранить пояснения makepkg, группировку проверок и границы изоляции на 1205,1211. Обещание порядка на 785 подкрепить проверкой из P01-48.

### P02-24 · Перечень проверок в начале устаревает, а подписи повторяют соседние операции.

**26 стр.** Из 26 вычтено 0 на замену. Риск — низкий.

[test_staging_tools.py:2](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_staging_tools.py#L2-L12)

В test_staging_tools.py:7 заявлено больше, чем установлено на 419. На 142,422,441,630,838 подписи дублируют код. Метки разных ссылок, форматов архива и этапов длинных тестов помогают различать случаи.

Сократить вводный перечень и удалить буквальные повторы. Сохранить разграничение сценариев и пояснение требования до первой записи на 418.

### P02-02 · Старые пояснения обещают больше проверок, чем содержат примеры, и повторяют подготовку данных.

**8 стр.** Из 10 вычтено 2 на замену. Риск — низкий.

[test_license_evidence.py:29](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_license_evidence.py#L29)

В test_license_evidence.py:445-455 неполным остаётся только sing-box. На 638-641 проверена сама ссылка, на 997-998 повторён только id. Заголовки подготовки на 317-395 и метки двоичных примеров помогают навигации.

Убрать старое упоминание Cronet и подписи, дословно повторяющие имена переменных. Уточнить два описания, сохранить причину на 34 и разметку крупных блоков.

### S07-18 · Комментарии повторяют порядок выбора политики и названия соседних действий.

**8 стр.** Из 8 вычтено 0 на замену. Риск — низкий.

[SingBoxRuntimePolicy.cs:71](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxRuntimePolicy.cs#L71)

Приоритет политики и удержание первого значения уже описаны в Capture:55–62. Строка 413 лишь называет следующую проверку. В 434 есть важная граница времени жизни дескриптора, переданного FileStream в 426.

Оставить пояснение в 434. Повторный LinuxStatx.Read должен выполняться до выхода из using. Остальные указанные повторы можно убрать, сохранив описание правил и ограничений.

### H02-13 · Комментарии пересказывают поиск разделителя и отбрасывание байтов

**5 стр.** Из 5 вычтено 0 на замену. Риск — низкий.

[ProtocolLineReader.cs:104](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Protocol/ProtocolLineReader.cs#L104)

ProtocolLineReader.cs:45-47 уже описывает отбрасывание хвоста. Пять подписей повторяют проверки конца потока, разделителя и флага на 102,122-132,136,164.

Снять только эти подписи. Сохранить объяснение единственного незавершённого чтения и запрета повторного использования буфера на 70-72,93-96.

### T03-27 · Часть комментариев к изменениям JSON повторяет имена полей и присваиваемые значения.

**5 стр.** Из 5 вычтено 0 на замену. Риск — низкий.

[BackgroundProbeRoutingPolicyTests.cs:352](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/BackgroundProbeRoutingPolicyTests.cs#L352)

В BackgroundProbeRoutingPolicyTests.cs:352–358,409–416,422–424 подписи повторяют соседние ключи. Строка 349 выделяет положительный контроль, 418 поясняет случай с входом другого типа, 457,466,501 помогают различать похожие многострочные правила.

Убрать пять подписей к коротким изменениям. Сохранить ориентиры для длинных блоков, объяснения циклов, переходов и все проверки.

### H02-45 · Нумерованные подписи пересказывают условия запуска и восстановления

**4 стр.** Из 6 вычтено 2 на замену. Риск — низкий.

[RouterSession.cs:350](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/RouterSession.cs#L350)

Удаление всех указанных заголовков оставит одинокие номера на RouterSession.cs:329,826. Строка 820 пропускает случай планового перезапуска на 821, список 862-865 повторяет условие 866. Подпись 350 повторяет имя исхода.

Удалить строку 350, уточнить первый пункт про плановый перезапуск и сократить шестой до одной строки. Сохранить последовательность этапов и причину повторной проверки на 910-911.

### P01-41 · Часть заголовков повторяет ближайшее условие или имя операции.

**3 стр.** Из 3 вычтено 0 на замену. Риск — низкий.

[staging_tools.py:186](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/staging_tools.py#L186)

На staging_tools.py:186,231,290 подписи повторяют описание safe_extract и ближайшие вызовы. Строки 94,116,252 поясняют формат числа, смысл нулевого блока и трактовку ветви else как несжатого tar.

Убрать три повторяющиеся подписи. Оставить пояснения формата, нумерацию этапов и причины проверки сырых заголовков до разбора архива.

### H02-24 · Подписи повторяют уже проверенный уровень корня

**2 стр.** Из 2 вычтено 0 на замену. Риск — низкий.

[ProtocolParser.cs:47](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Protocol/ProtocolParser.cs#L47)

ProtocolParser.cs:42-48 уже проверяет и устанавливает корневой уровень. На 97 перед вторым комментарием явно проверено objectDepth == 1.

Удалить только подписи, сохранив отдельный разбор полей корня и запрет неизвестных имён.

### H02-54 · Подписи этапов валидации и очистки повторяют код

**2 стр.** Из 2 вычтено 0 на замену. Риск — низкий.

[CustomConfigStorage.cs:55](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Storage/CustomConfigStorage.cs#L55)

Заголовки на CustomConfigStorage.cs:55,73 повторяют условия на 15-18 и вызовы JsonDocument.Parse и CustomConfigInjector.Validate. Строка 126 поясняет намеренное подавление ошибки при удалении временного файла.

Снять только две подписи к проверкам. Сохранить оба этапа, предел глубины, поведение при комментариях в JSON и пояснение пустого catch.

### A02-22 · Комментарий про две строки формы не совпадает с её тремя строками

**1 стр.** Из 2 вычтено 1 на замену. Риск — низкий.

[AndroidApp.SubscribePage.cs:141](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.SubscribePage.cs#L141-L142)

В SubscribePage.cs:211–215 три элемента идут по вертикали. Вторая строка включает адрес и сканер, кнопка добавления занимает третью. Указание про две строки неверно, но минимальная высота 44 и растяжение кнопки на 147–189 действительны.

Заменить две строки одной о месте для адреса и минимальной высоте элементов. Убрать устаревшее число строк и сравнение с прежней сеткой.

### H02-03 · Комментарий в обработчике исключения повторяет его тип

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[Program.cs:92](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Program.cs#L92)

Program.cs:90 уже называет PlatformNotSupportedException. Подпись на 92 не объясняет, почему запуск можно продолжить после частичной регистрации.

Убрать только подпись. Сохранить узкий перехват и освобождение созданных регистраций.

### H02-35 · Подпись обещает атомарную сверку версии и замену

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[RouterBackend.cs:470](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/RouterBackend.cs#L470)

RouterBackend.cs:470 обещает атомарную сверку и замену. ConfigStorage.cs:203-213 разделяет эти действия, а на 23-33 ограничивает гарантии участниками общего мьютекса.

Убрать одиночный пункт. Сохранить оговорки о сторонних писателях, моменте отмены и пределах отката.

### P02-30 · Комментарий приписывает установку правила скрипту после установки DEB.

**1 стр.** Из 3 вычтено 2 на замену. Риск — низкий.

[com.vpnrouter.update.policy:8](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/linux/com.vpnrouter.update.policy#L8-L10)

build-linux.yml:159-164 кладёт правило в дерево DEB до сборки. postinst:5-19 назначает права и обновляет кэши. ReleaseToolingContractTests.cs:539-545 проверяет auth_admin и exec.path, без привязки к комментарию.

Исправить только описание поставки правила. Сохранить путь помощника, привязку действия и требование прав администратора.

### S04-05 · Комментарий утверждает, что для каждого незапущенного приложения стартует where.exe.

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[FirewallManager.cs:150](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FirewallManager.cs#L150)

PlatformServices.cs:29 создаёт FirewallManager без исполнителя. На Windows даже при недоступном COM устанавливается _resolveInProcess, и ResolveNameOnPath ищет файл без where.exe. При подмене исполнителя возможен старый путь.

Удалить неточную строку. Сохранить параллельный поиск и оба способа разрешения пути.

## Лишние обёртки · 40 стр.

### T01-02 · Два теста вызывают закрытый метод по имени через отражение, хотя есть доступная команда интерфейса.

**8 стр.** Из 10 вычтено 2 на замену. Риск — низкий.

[AddServerDuplicateDetectionTests.cs:3](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AddServerDuplicateDetectionTests.cs#L3)

MainWindowViewModel.ServerList.cs:67-68 создаёт синхронную команду без условия доступности. Её вызывает ServersPage.axaml:283, а SimpleConnectStatusTests.cs:89,103 уже обходится без отражения. Здесь исключение от Invoke не проверяют.

В двух случаях выполнить AddServerCommand.Execute(null). Сохранить разные порты и точный дубликат, удалить только помощник и импорт отражения.

### H02-31 · Обработчик смены сеанса только вызывает метод с той же сигнатурой

**4 стр.** Из 6 вычтено 2 на замену. Риск — низкий.

[RouterBackend.cs:80](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/RouterBackend.cs#L80)

IRouterSession.cs:82 объявляет Changed как Action. RouterBackend.cs:557-560 лишь вызывает EmitStateChanged, который сам защищает построение снимка на 613-623. Отдельная подписка AutomaticExitChanged имеет другую сигнатуру.

Подписать и отписать метод EmitStateChanged на том же экземпляре. Сверить одно уведомление при переходе и отсутствие вызова после освобождения.

### S02-23 · Единственный вызов закрытого ранжирования передаёт фиксированное сравнение по ссылке

**4 стр.** Из 7 вычтено 3 на замену. Риск — низкий.

[ConnectionIntentScorer.cs:27](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConnectionIntentScorer.cs#L27-L31)

У закрытого PickLiveServer только одна передаваемая функция, ReferenceEquals на строке 28. SimpleMode.cs:626,1474,1633 вызывает PickRegisteredServer, а на 631 сопоставляет именно экземпляр. Публичный Pick:19 использует сравнение имени и решает другую задачу.

Встроить тело в PickRegisteredServer. Дважды сравнить по ссылке, сохранить выбор по задержке и запасной PickBest. Сравнить одноимённые объекты, недоступный выбор и null.

### S02-25 · Обёртка отмены работы лишь вызывает метод при ненулевом объекте

**4 стр.** Из 8 вычтено 4 на замену. Риск — низкий.

[ConnectionReports.cs:139](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConnectionReports.cs#L139)

CancelWork:289-292 выполняет единственный условный вызов для локальной ссылки. На 139,175,209,226 блокировка _gate уже снята. Обработка исключения гонки с Dispose остаётся внутри InFlight.Cancel:367-371. Revoke может по-прежнему выполняться под _consentGate.

Оставить четыре прямых вызова через ?. за пределами _gate. Проверить отмену при замене, отзыве согласия, Dispose и одновременном завершении по ConnectionReportsTests.cs:250,410,440,466,546.

### S07-01 · Две внутренние перегрузки разбора подписки только отбрасывают результаты.

**4 стр.** Из 5 вычтено 1 на замену. Риск — низкий.

[SingBoxJsonSubscription.cs:20](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxJsonSubscription.cs#L20-L21) [SingBoxJsonSubscriptionTests.cs:603](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/SingBoxJsonSubscriptionTests.cs#L603)

ParseOutboundsToUris внутренний. В основном проекте SubscriptionFetcher.cs:194 и тесты с диагностикой передают оба out. Только SingBoxJsonSubscriptionTests.cs:603 вызывает обе обёртки и использует лишь список ссылок.

Вызвать метод с двумя out _ и оставить проверки числа, порядка и схем ссылок. В business 2ece93ee у SubscriptionFetcher.cs:153 используется перегрузка с одним out.

### S01-15 · Вспомогательный переход от настроек к списку подписок нужен только тестам.

**3 стр.** Из 13 вычтено 10 на замену. Риск — низкий.

[BackgroundProbeTarget.cs:66](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/BackgroundProbeTarget.cs#L66-L68) [BackgroundProbeSubscriptionTests.cs:125](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/BackgroundProbeSubscriptionTests.cs#L125) [BackgroundProbeTargetTests.cs:142](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/BackgroundProbeTargetTests.cs#L142-L143) [ReportSubscriptionOriginTests.cs:87](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/ReportSubscriptionOriginTests.cs#L87)

Реальный выбор списка при отложенном применении идёт в MainWindowViewModel.BackgroundProbes.cs:98–104. Все восемь вызовов CollectFromSettings в тестах обходят этот выбор. После прямой передачи списка ручная строка из BackgroundProbeTargetTests.cs:143 уже не участвует.

Передать список и журнал либо null в восьми вызовах. Две строки подготовки ручного сервера перенести в BackgroundProbeSubscriptionTests.cs перед 299, где строка 302 проверяет реальный список. Сохранить проверки отзыва и происхождения.

### S01-23 · Две внутренние перегрузки отбрасывают сведения о пропущенных цепочках и параметрах.

**3 стр.** Из 4 вычтено 1 на замену. Риск — низкий.

[ClashYamlParser.cs:32](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ClashYamlParser.cs#L32-L35)

В SubscriptionFetcher.cs:225 и ClashYamlParserTests.cs:218 нужны оба результата. У пяти тестов простой перегрузки предмет проверки только список. Промежуточный вариант со skippedChains вызывает лишь строка 32. В business на 2ece93ee у него есть отдельный клиент.

Оставить простой вызов для пяти тестов. Из него обратиться сразу к полной версии с двумя out _ и передачей logger. Убрать среднюю перегрузку только здесь. Сохранить проверки причин отказа и неподдерживаемых цепочек.

### S02-05 · Одноразовая обёртка вокруг фильтра доступности серверов

**2 стр.** Из 3 вычтено 1 на замену. Риск — низкий.

[ConfigGenerator.Outbounds.cs:34](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConfigGenerator.Outbounds.cs#L34)

В этой версии FilterUnavailableServers закрыт и на 227-228 лишь материализует результат фильтра. Единственный вызов на 34 расположен между фиксацией цепочки и отбором по здоровью. В business его отдельно вызывает ConfigGenerator.BusinessPortal.cs:66.

Подставить Where с IsServerRuntimeAvailable и ToList на прежнем месте только в Standard. Сохранить сам предикат для ServerViewModel.cs:550 и проверки выбора подписки.

### S02-13 · Внутренний поиск первого прокси только пересылает аргумент

**2 стр.** Из 4 вычтено 2 на замену. Риск — низкий.

[ConfigSanityCheck.cs:45](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConfigSanityCheck.cs#L45) [CustomConfigInjector.cs:186](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/CustomConfigInjector.cs#L186)

До 1c7f600f метод описывался как переходная обёртка. Сейчас он внутренний. В доступных дружественных сборках и вызовах через отражение дополнительных ссылок нет. Оба пути на ConfigSanityCheck.cs:45 и CustomConfigInjector.cs:186 могут обращаться к одной реализации PlaceholderDefense.cs:106-125.

Заменить оба вызова одновременно в Standard. Сохранить публичный InspectOutbound, порядок выбора первого прокси и распознавание связки SSH с DNSTT. Сверить оба способа загрузки.

### S07-37 · Одно сравнение режима исключений вынесено в однократно используемую обёртку.

**2 стр.** Из 3 вычтено 1 на замену. Риск — низкий.

[SplitTunnelDriverProtocol.cs:378](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SplitTunnelDriverProtocol.cs#L378)

Единственный вызов частного IsExcludeMode в Protocol.cs:378 сводится к тому же виду сравнения строки, что и в 377,380. Вход из VpnEngine.TrueSplit.cs:19 передаёт RoutingAppsMode напрямую. Дополнительных вариантов или нормализации нет.

Встроить string.Equals с OrdinalIgnoreCase. Сохранить остальные условия ShouldEngage. Сверить разный регистр, пробелы, пустой режим, отсутствие приложений и выключенную настройку.

### A01-04 · Единственный вызов BuildSettingsTabContent передаётся напрямую в BuildNetworkTabContent.

**1 стр.** Из 2 вычтено 1 на замену. Риск — низкий.

[AndroidApp.AdvancedShell.cs:453](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.AdvancedShell.cs#L453)

Ветка Settings вызывает единственный private-посредник. BuildNetworkTabContent уже строит все разделы, включая условный раздел обновлений (AndroidApp.UiBindings.cs:133–141). Повторный вход вызывает ReseedNetworkTabState.

Вызывать построитель напрямую. Сверить набор разделов в Play и GitHub и восстановление выбранного раздела.

### A02-15 · Метод оформления переключателя только присваивает IsChecked

**1 стр.** Из 5 вычтено 4 на замену. Риск — низкий.

[AndroidApp.SimpleAssistant.cs:327](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.SimpleAssistant.cs#L327-L328) [AndroidApp.SimpleHome.cs:205](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.SimpleHome.cs#L205-L206)

StyleHomeSegment на SimpleHome.cs:361 меняет только IsChecked. Обе пары получают готовые противоположные значения. Группы и класс задаёт HomeSegment, оформление определяют селекторы AndroidApp.axaml:16–39. Строки Java-теста 512–513 относятся к другим методам.

Присвоить значения в исходном порядке. Проверить обе группы, видимость правил приложений и вкладок помощника. Оставить SetHomeSegmentLabel и StyleSegment.

### A02-19 · Глубокая проверка подписок обёрнута в лишнее ожидание

**1 стр.** Из 2 вычтено 1 на замену. Риск — низкий.

[AndroidApp.SubscribePage.cs:424](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.SubscribePage.cs#L424)

В SubscribePage.cs:424 единственная ссылка на OnSubsAggDeepVerifyClicked. На 583 он только ждёт тот же OnSubsAggTestAllClicked, что и кнопка на 408. Отмена, отбор строк и проверка владельца находятся в самом общем обработчике.

На 424 ожидать OnSubsAggTestAllClicked напрямую. Оставить обе кнопки, их подсказки, отдельный прогресс подписок и проверку публичных конфигураций.

### H02-36 · Промежуточная фабрика создаёт только стандартный адаптер

**1 стр.** Из 2 вычтено 1 на замену. Риск — низкий.

[RouterSession.cs:50](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/RouterSession.cs#L50)

В этой версии RouterSession.cs:54 только создаёт VpnEngineAdapter. Политика и журнал настраиваются в VpnEngineAdapter.cs:30-36. В business 2ece93ee одноимённая фабрика RouterSession.cs:55-60 сама устанавливает политику.

Создать адаптер прямо в вызове конструктора только в проверяемой версии. Сохранить внедрение ILifecycleEngine и самостоятельную фабрику адаптера.

## Слабые тесты и проверки · 32 стр.

### P02-40 · Четыре проверки написания ключей могут сработать из-за структуры конфигурации.

**6 стр.** Из 16 вычтено 10 на замену. Риск — низкий.

[contract-tests.c:527](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/macos/tests/contract-tests.c#L527-L531)

Для трёх ключей отсутствие точного inbounds само даёт отказ на 1090-1093, для пустого хватит списка на 1140-1158. request_is_invalid на 41-42 обходит validate_config, а экранирование уже проверено на 522.

Сохранить вход через config_is_valid. В корректном объекте tun менять один дополнительный вложенный ключ при неизменном type. Проверить разрешённое имя и четыре недопустимых, по две строки. Сохранить примеры дубликатов.

### G01-11 · Ошибка проверки конфигурации sing-box не останавливает передачу сборки macOS

**4 стр.** Из 9 вычтено 5 на замену. Риск — средний.

[build-mac.yml:81](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/build-mac.yml#L81-L89)

В 1c7f600f:.github/workflows/build-mac.yml:108-122 намеренно разрешили выгрузить архив для диагностики даже при сбое. Сейчас build-mac.sh:47-49,114 оставляет приложение на месте. Из-за continue-on-error отказ check на строке 104 не мешает передаче в черновик.

Сохранить выгрузку для диагностики на строках 130-139. Добавить id, требовать исполнимый файл по штатному пути, при неуспешном outcome завершать шаг отправки в черновик ошибкой до загрузки. Проверить сбой check и отсутствие файла в обоих режимах.

### T01-21 · Повторный разбор константы выдаётся за проверку повторного открытия приложения.

**3 стр.** Из 8 вычтено 5 на замену. Риск — низкий.

[AndroidPerAppPolicyTests.cs:62](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AndroidPerAppPolicyTests.cs#L62-L64)

Strings.cs:1460-1489 не меняет снимок. Строки 59 и 63 читают одну константу. Реальное восстановление требует записи VpnRouterService.java:757, проверки живого туннеля и чтения через AndroidStorage.cs:117-131. Второй разбор этот путь не вызывает.

Использовать active в пяти вызовах OnServiceUpdate. Оставить обе локали, сочетания состояния и живого туннеля и новый снимок после подключения. Проверку реального восстановления проводить со сменой и чтением сохранённой записи.

### T02-02 · Проверяется отсутствие записи через интерфейс, который умеет только читать.

**3 стр.** Из 3 вычтено 0 на замену. Риск — низкий.

[AndroidSubscriptionRefreshTests.cs:613](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AndroidSubscriptionRefreshTests.cs#L613)

На 615 HasActiveSubscription получает чтение и заново собранный список, без пути и функции записи. Даже изменение этой копии не повлияет на Contents и CommitCount на 2222–2225. В AndroidSubscriptionRefresh.cs:1003–1027 независимой записи нет.

Оставить все семь сочетаний режима, доступности и сохранённого адреса. Для проверки неизменности объекта выдавать один список и сравнивать его содержимое до и после.

### T02-08 · Три утверждения о правиле DNS повторяют обязательные условия его поиска.

**3 стр.** Из 3 вычтено 0 на замену. Риск — низкий.

[AntiCensorshipDnsTests.cs:58](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AntiCensorshipDnsTests.cs#L58-L60)

FirstOrDefault на 51–55 уже отбирает одно правило с reject и обоими типами запросов. После Assert.NotNull те же свойства на VPNConfig.cs:219–224 не меняются. Ни одно из трёх повторных сравнений не отличит новый случай.

Оставить поиск и проверку наличия правила. Сохранить проверку сериализации на 62–65. Для усиления проверять все три условия у одного правила в JSON.

### T03-13 · Тест первых восьми кандидатов допускает девятого, пропуски и повторы.

**2 стр.** Из 4 вычтено 2 на замену. Риск — низкий.

[AutoFailoverCandidateProbeTests.cs:126](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AutoFailoverCandidateProbeTests.cs#L126-L129)

В AutoFailoverCandidateProbeTests.cs:117–129 при лимите 9 вместо 8 попадёт srv-10, а запрет касается srv-11. Число взято с AutoFailoverEngine.cs:31,333. Замена одного имени повтором другого тоже пройдёт.

Сравнить отсортированный список со всеми восемью именами srv-2…srv-9, независимо от константы и порядка завершения. Не устранять повторы.

### P02-09 · Проверка пути из nuspec вообще не читает подготовленный nuspec.

**1 стр.** Из 13 вычтено 12 на замену. Риск — средний.

[test_license_evidence.py:798](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_license_evidence.py#L798-L810)

BadPkg из test_license_evidence.py:798-808 не входит в _find_deps_packages. Строка 810 проверяет только путь. Для известного Serilog сборщик читает nuspec на 361 и разрешает путь на 458-461.

Для Serilog указать тип file и отдельный файл лицензии. Подтвердить его копирование и статус unresolved по строке 463. Изменить только путь и проверить точную причину из license_evidence.py:84. Учтены оба вызова.

### T01-04 · После проверки успешной валидации поиск отдельной ошибки всегда даёт пустой результат.

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[AmneziaWgEndpointTests.cs:251](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AmneziaWgEndpointTests.cs#L251)

LeakProtection.cs:8-12 вычисляет IsValid по пустоте Errors. После успешной строки 250 список тот же, а при любой ошибке эта строка уже прерывает тест с полным сообщением.

Сохранить генерацию и ValidateConfig с проверкой IsValid. Убрать только поиск фрагмента в пустом списке.

### T01-08 · Тест срока в 30 секунд проверяет написание числа в исходнике.

**1 стр.** Из 3 вычтено 2 на замену. Риск — низкий.

[AndroidTunnelLifecycleTest.java:288](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/Android/AndroidTunnelLifecycleTest.java#L288-L290)

AndroidTunnelClose.java:14 задаёт доступную в пакете константу. Оба процесса CI компилируют её с тестом. Поиск текста пропустит деление срока пополам и отклонит равнозначное написание числа. AndroidTunnelCloseTest.java:132-135 берёт границу из самой константы.

Сравнить значение REPORT_STUCK_AFTER_MILLIS с 30 000 мс напрямую. Не смешивать его с запасным ожиданием старта в 20 секунд.

### T01-09 · Проверка передачи обработчика в пользовательский конфиг повторена внутри составного условия.

**1 стр.** Из 2 вычтено 1 на замену. Риск — низкий.

[AndroidTunnelLifecycleTest.java:161](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/Android/AndroidTunnelLifecycleTest.java#L161-L162)

AndroidTunnelLifecycleTest.java:156-158,558-564 уже требует точный вызов Inject в подстроке того же builder. Сбой останавливает тест. Вызов генератора на AndroidConfigBuilder.cs:40 независим от пользовательского пути на строке 69.

Оставить проверку передачи onMissingRuleSet генератору и первоначальное сообщение. Сохранить порядок создания настроек и Inject для пользовательского ввода.

### T01-14 · Пустой журнал попыток при отключённом согласии гарантирован заглушкой.

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[AndroidConnectionReportAttemptTests.cs:49](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AndroidConnectionReportAttemptTests.cs#L49)

AndroidConnectionReportAttempt.cs:18-23 вызывает begin и при отключённом согласии. В Harness на строках 310-312 возврат null предшествует Begins.Add, поэтому пустой список ничего не говорит о числе вызовов. Устаревшая команда проверяется с другой, включённой заглушкой.

Удалить только строку 49. Сохранить HasActiveAttempt, проверку устаревшей команды и отсутствие отправки при позднем согласии на строках 234-255.

### T01-22 · Проверки наличия ключа согласия после импорта и сброса заранее обеспечены самим Commit.

**1 стр.** Из 2 вычтено 1 на замену. Риск — низкий.

[AndroidReportConsentTests.cs:107](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AndroidReportConsentTests.cs#L107)

В AndroidReportConsentTests.cs:85-96 только Commit меняет словарь и до записи запрещает ключ согласия. AndroidSubscriptionRefresh.cs:423,738 вызывает его синхронно. Обе проверки пройдут, даже если сброс вообще пропустить.

Оставить запрет ключа, проверку экспорта и обе исходные настройки согласия. После сброса потребовать отсутствия ConfigMode, который строка 106 уже подтвердила как manual. В этой фикстуре нет подписок для перехода на subscribe.

### T01-24 · В первой строке параметров результат выбора указан, но проверка до него не доходит.

**1 стр.** Из 2 вычтено 1 на замену. Риск — низкий.

[AndroidSimpleHomeSourcesTests.cs:12](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AndroidSimpleHomeSourcesTests.cs#L12)

Из-за раннего выхода первая строка не проверяет verified и expectedAuto. Однако AndroidStorage.cs:273-283,302-303,535-538 при сохранении записывает старый флаг как false, поэтому после него legacyPin становится true. Явный режим auto имеет приоритет по AndroidSubscriptionRefresh.cs:1034-1045.

Убрать ранний выход и ожидать true в первой строке после подтверждённого выбора. На 41 оставить legacyPin: true, до сохранения передавать исходный флаг. Сверить точную строку среди одноимённых серверов после загрузки.

### T02-01 · После ошибки записи тест повторно проверяет пустую фиктивную базу.

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[AndroidSubscriptionRefreshTests.cs:328](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AndroidSubscriptionRefreshTests.cs#L328)

PreferenceFile на 2146–2152 изначально содержит служебный ключ, но ни одной подписки. В FailedCommitCannotReportASavedDraft переданы чтение и обработчик, который на 325 бросает исключение без вызова Commit из 2227. Пустой список задан самой подменой.

Убрать только строку 328. Сохранить проверку состава изменений, IOException и отдельное обращение к RetryInput.

### T02-03 · В ветке отказа неизменность файла гарантирует сам тест.

**1 стр.** Из 4 вычтено 3 на замену. Риск — низкий.

[AndroidSubscriptionRefreshTests.cs:1797](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AndroidSubscriptionRefreshTests.cs#L1797)

В TrySaveFeedSelection единственный способ записи передан тестом. При отказе на 1805 каждый вызов завершается до Commit. Поэтому даже два вызова пройдут проверки флага и файла. Ветка успеха на 1812 уже считает записи.

Заменить три строки с флагом на объявление, увеличение и проверку счётчика вызовов. Удалить 1813. Сохранить состав изменений, проверку до публикации, результат и проверку строки после повторного чтения.

### T02-18 · Категория сценария сверяется с той же записью, из которой получена.

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[AssistantApplicationTargetTests.cs:18](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AssistantApplicationTargetTests.cs#L18)

У встроенного ресурса из VPNRouter.Tests.csproj:75 все 337 ключей различны. CaseNames берёт категорию у той же записи, что Cases[id] на 17. На 102 используется Add, повтор ключа прервёт загрузку раньше. Вызов ResolveRequested идёт после сравнения.

Убрать только сравнение на 18. Сохранить оба параметра MemberData и 16 случаев generic-default с отдельной проверкой без подсказки и распознаванием браузера.

### T03-16 · Запрет второго протокола уже следует из проверки всех элементов.

**1 стр.** Из 1 вычтено 0 на замену. Риск — низкий.

[AutoSelectServerPoolTests.cs:32](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AutoSelectServerPoolTests.cs#L32)

AutoSelectServerPoolTests.cs:29–32 работает с одним списком. После проверки длины и точного vless у каждого элемента обычное свойство Protocol из VlessServerEntry.cs:24 не может одновременно равняться hysteria2.

Убрать только последнюю проверку. Сохранить смешанный вход, размер результата и Assert.All.

## Устаревшая совместимость · 0 стр.

Подтверждённых удалений нет. Сведения о старых установках и других потребителях неполны.

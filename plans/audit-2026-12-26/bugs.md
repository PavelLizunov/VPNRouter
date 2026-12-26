# Ошибки и условия возникновения

Разбор кода на версии 9d793080. Исполнение приложения и частота сбоев не проверялись. Включены и ошибки самих тестов и выпуска. Близкие проявления собраны рядом. Уровень отражает последствия при выполнении указанных условий. Номера связывают наблюдения с таблицей проверки.

## Высокий риск

### A01-35 · После повторного открытия страницы обычное нажатие может незаметно удалить категорию.

[AndroidApp.PerAppFilter.cs:37](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.PerAppFilter.cs#L37-L53)

После «Удалить?» (строки 784–788) переход на другую вкладку и возврат через AndroidApp.AdvancedShell.cs:436 восстанавливают обычную подпись. _pendingDeleteCategoryId остаётся в AndroidApp. Следующий PointerPressed по тому же имени вызывает RemoveAll и сохранение вместо выбора.

Сбрасывать запрос при уходе и перестроении. Проверить повторный вход, тему, язык и явное подтверждение. Нажатие без видимого вопроса должно только выбрать категорию. Установленные приложения не удаляются.

### A01-41 · При сбое сохранения запрета внешнего управления переключатель может показывать ложное отключение.

[AndroidApp.Permissions.cs:156](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.Permissions.cs#L156-L160)

Пусть управление было разрешено. Карточка снимает отметку до записи (AndroidApp.UiBindings.cs:845–848). Если запись сорвалась до Apply, OnExternalControlChanged игнорирует false. Если старое true читается, VpnControlReceiver.cs:32–37 пропускает команды. При ошибке чтения доступ закрыт.

Подтверждать запись запрета и явно показывать сбой. Apply меняет память без подтверждения записи на диск. Проверить отказ до изменения, отказ на диске, повторное чтение и перезапуск.

### A02-06 · «Применить» оставляет работающий VPN отключённым

[AndroidApp.SettingsHandlers.cs:191](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.SettingsHandlers.cs#L191-L201) [AndroidApp.UiBindings.cs:218](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.UiBindings.cs#L218-L230) [MainActivity.cs:890](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/MainActivity.cs#L890-L899) [VpnRouterService.java:593](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/VpnRouterService.java#L593-L602)

Когда VPN включён, смена DNS на UiBindings.cs:448 открывает «Применить». SettingsHandlers.cs:193–200 снимает признак изменений. MainActivity.cs:890–899 отправляет STOP. VpnRouterService.java:593–602,1457–1467 отменяет перезапуск и закрывает туннель. OnIntentChanged обновляет экран без запуска.

Применять через штатное подключение с учётом текущего запроса, согласия и строгого режима. Проверить активный и выключенный VPN, отказ и второй клик. Без системной блокировки возможен трафик вне VPN. Подсказка ApplyNowHint к кнопке Android не привязана.

### A02-23 · Изменение адреса ручного списка без предупреждения удаляет добавленные вручную серверы

[AndroidApp.ServerList.cs:628](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.ServerList.cs#L628-L646) [AndroidApp.SubscribePage.cs:643](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.SubscribePage.cs#L643) [AndroidSubscriptionRefresh.cs:621](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidSubscriptionRefresh.cs#L621-L631)

ServerList.cs:637–641 хранит ручные строки в записи Manual без адреса. StartEditUrl на SubscribePage.cs:945 доступен и ей. При сохранении нового адреса идентификатор остаётся прежним. AndroidSubscriptionRefresh.cs:599–605,621–631,681–682 очищает и записывает список до загрузки. Для обычной подписки очистку требует AndroidSubscriptionRefreshTests.cs:1240.

Исключить изменение адреса и обновление ручной записи. Новую подписку добавлять отдельно. Проверить сохранность ручных строк после перезапуска и сбоя загрузки, а также очистку кэша при смене адреса настоящей подписки.

### G02-01 · Любая строка библиотеки с ожидаемой версией засчитывается как версия приложения

[verify-release-integrity.yml:196](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/verify-release-integrity.yml#L196-L199)

verify-release-integrity.yml:196-199,313 ищет версию среди всех строк UTF-16. В AppVersion.cs:5 указана 2.52.0-r4, но Strings.RollbackAssistance.cs:65-66 содержит 2.53.3-r2. Библиотека может пройти сверку для чужого тега даже с верной контрольной суммой.

Сверять однозначную метку, связанную при сборке с AppVersion.Version, без запуска DLL. Проверить ложное совпадение только в локализации и различие кандидата со стабильной версией. Заменить фиктивную DLL из одной строки в ReleaseIntegrityWorkflowTests.cs:281-305.

### G02-05 · Сбой инструмента проверки может снять исправный выпуск с публикации

[verify-release-integrity.yml:4](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/verify-release-integrity.yml#L4-L6)

При публикации отказ 7zz из-за нехватки памяти попадает в общий обработчик verify-release-integrity.yml:306-317. finish записывает FAILED=1. При неизменном снимке строки 346-375 позволяют снять исправный выпуск с публикации. Ошибка скачивания до проверки такого признака не ставит.

Разделить подтверждённую порчу и невозможность проверки. Обе должны останавливать процесс, отзыв разрешать только при подтверждённой порче. Отдельно проверить сбой инструмента, повреждённый архив, изменение снимка и запрет правок при ручной проверке.

### S02-10 · Предварительная проверка отвергает AmneziaWG в сверхстрогом режиме

[ConfigSanityCheck.cs:42](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConfigSanityCheck.cs#L42)

При активном AmneziaWG в сверхстрогом режиме Outbounds.cs:87-91,183-190 оставляет пустой массив и endpoint proxy. LeakProtection.cs:216-225,242-267,710-714 принимает его. PinUnderlayHostnames не добавляет выход. Отказ на 42 предшествует проверке endpoint, а StartupPipeline.cs:261-265,787-812 отклоняет запуск или меняет сервер.

Разрешить пустой массив только при проверенном WireGuard endpoint. Обход пустого массива в PlaceholderDefense.cs:110-124 безопасен. Одного тега на 144 мало. Сравнить валидный WireGuard в обоих режимах с пустой конфигурацией и неполным endpoint. AndroidConfigBuilder.cs:43-58 этот этап не вызывает.

### S02-11 · Рабочий профиль Mieru всегда признаётся недоступным, если его проверяют первым

[ConfigSanityCheck.cs:63](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConfigSanityCheck.cs#L63-L69)

На ядре с поддержкой Mieru генератор OutboundBuilders.cs:141-155 задаёт port_bindings. VPNConfig.cs:306-308,490-492 опускает server_port. LeakProtection.cs:326-331 принимает профиль. PlaceholderDefense.cs:114-116 выбирает его, и проверка до чтения типа трактует пропуск как ноль. StartupPipeline.cs:787-812 отклоняет выбор.

Сначала прочитать тип, для Mieru сверить единственную привязку, диапазон порта и TCP или UDP. Проверить одиночный профиль и иной первый протокол в группе. Формат генерации сохранить.

### V01-10 · Результаты нового поиска пропадают из сохранённых после перезапуска.

[FreeConfigsPageViewModel.Saved.cs:19](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/FreeConfigs/FreeConfigsPageViewModel.Saved.cs#L19-L35) [FreeConfigsPageViewModel.Verification.cs:155](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/FreeConfigs/FreeConfigsPageViewModel.Verification.cs#L155-L160) [FreeConfigsPageViewModel.cs:42](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/FreeConfigs/FreeConfigsPageViewModel.cs#L42)

FreeConfigsPageViewModel.cs:42-43 и FreeConfigCache.cs:16-24 задают два файла. Verification.cs:155-160 пополняет сохранённые в памяти. Обе записи RefreshAsync:307-310,334-337 идут в кэш пула, Dispose:52-72 не дописывает список. При существующем даже пустом отдельном файле Saved.cs:20-39 пропускает перенос. Без файла перенос маскирует сбой.

Сохранять обновлённый список при завершении и отмене, дождавшись уже полученных результатов. Сверить FC-public-configs.md:48-52 при повторном открытии с отсутствующим, пустым и непустым файлом без промежуточного удаления или перепроверки.

### V01-24 · Отказ остановки службы Windows не мешает показать, что VPN отключён.

[MainWindowViewModel.Connection.cs:270](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/MainWindowViewModel.Connection.cs#L270-L290)

Для внешнего туннеля RuntimeStatus.cs:285-292 ставит IsConnected, а ConnectionSyncPolicy.cs:59-61 выбирает Stop. У локального VpnEngine.cs:1132-1137 может не быть своего процесса. При отказе доступа к дочернему процессу и службе OrphanCleanup.cs:49-63 подавляет ошибку, WindowsServiceHelper.cs:78-87 возвращает отказ. Connection.cs:287,299-305 всё равно показывает отключение.

Проверить отказ прав, тайм-аут и отсутствие службы отдельно. Дождаться подтверждения остановки внешнего туннеля, иначе сохранить предупреждение и возможность повтора. Поздний опрос может исправить статус, но не подтверждает остановку в момент нажатия.

### V01-25 · Ошибка сохранения перед ручным подключением оставляет окно в состоянии запуска.

[MainWindowViewModel.Connection.cs:326](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/MainWindowViewModel.Connection.cs#L326-L331)

Ручной запуск без автовыбора проходит Connection.cs:226-228,329-351 до try на 381. Settings.cs:1051-1060 и ISettingsStore.cs:44-45 пропускают ошибку записи из SettingsLoader.cs:388-403. DropConnectionReportAttempt:44-49 не сбрасывает IsConnecting. При обработке исключения UiExceptionGuard.cs:32-45 окно остаётся, а MainWindow.axaml:1076-1077 блокирует кнопку.

Охватить подготовку обработкой ошибок, восстановить кнопку и статус только для текущей попытки. Проверить запрет замены файла, полный диск и повтор. При сбое чтения SettingsLoader.cs:22-36,90-106 обычно возвращает настройки по умолчанию.

### V01-27 · Кнопка завершения конфликтующего VPN может закрыть постороннюю программу.

[MainWindowViewModel.Connection.cs:524](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/MainWindowViewModel.Connection.cs#L524-L528)

В Windows ConflictingVpnDetector.cs:92-110,122-125 отдаёт данные и освобождает объекты процессов. Список из StartupPipeline.cs:336-344 хранится до команды MainWindow.axaml:382-384. Если старый процесс вышел, а его номер получила другая доступная программа, Connection.cs:711-725 без повторной проверки завершит её. Обновление на 743 запоздает.

Связать решение с конкретным экземпляром, проверить время запуска и образ по удерживаемому дескриптору. При несовпадении или нехватке данных пропускать и обновлять список. Проверить повторное использование номера на подменённых данных без завершения процессов.

### V01-28 · После неудачной смены сервера кнопка предлагает подключить VPN, хотя следующий щелчок его отключит.

[MainWindowViewModel.Connection.cs:250](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/MainWindowViewModel.Connection.cs#L250-L255)

ServerList.cs:404-409 запускает переключение при активном локальном туннеле. Ошибка записи Connection.cs:879 до 931 оставляет туннель, но 1034-1044 ставит IsConnected=true и текст запуска. MainWindow.axaml:1073-1077 показывает этот текст, нажатие по ConnectionSyncPolicy.cs:59-61 остановит VPN. RestoreConnectedStatus:792-814 подпись не правит.

В расширенном режиме сверить отказ записи до смены сервера, очередной опрос и следующее нажатие. Брать подпись из фактического состояния, отдельно сообщать о сбое. В простом режиме SimpleCtaText:307-313 уже зависит от IsConnected.

### S04-06 · Две разные программы могут разделить имя правила, из-за чего вторая останется без блокировки.

[FirewallManager.cs:159](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FirewallManager.cs#L159)

ProcessScanner.cs:47-55,202-208 учитывает разные имена a.b.exe и a.exe.b.exe даже до запуска. В обычном профиле с BlockOnVpnFail оба дают VPNRouter_Block_a.b. При позднем запуске второго файла проверка на FirewallManager.cs:189 пропускает его до поиска пути.

Удалять только конечное расширение, сверять программу и путь. Проверить поздний запуск и оба порядка имён. Оставить очистку старого префикса.

### S04-07 · При отказе создать блокировку программа объявляет защиту активной даже с нулём правил.

[FirewallManager.cs:185](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FirewallManager.cs#L185-L212)

Если путь известен, но COM и netsh отказали и при старте, и при аварии, CreateBlockRule вернёт false. На FirewallManager.cs:197-209 счётчик пропусков не растёт, а успешное включение нуля из нуля выдаётся за активную защиту. То же возможно для части списка.

Сверять результат с запросом профиля. Различать отсутствие программы, отказ создания и отказ включения. Проверить полный и частичный отказ при вызове из HealthMonitor.cs:603.

### S04-08 · При неудачном удалении правил брандмауэра заявляется полная очистка.

[FirewallManager.cs:257](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FirewallManager.cs#L257-L258)

ComFirewallRuleStore.Remove ловит ошибку отдельного имени на 122-129. FirewallManager.cs:257,615 теряет результат, а на 269,625 игнорирует отказ netsh. Очистка может объявить успех и забыть правило. Два имени TunAllow действительно могут отсутствовать.

Сверять оставшиеся правила своего набора, различать пустой результат и сбой перечисления. Повторять снятие в пределах владения. Проверить один отказ, отсутствие старых правил и следующую очистку.

**S02-01** [ComFirewallRuleStore.cs:117](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ComFirewallRuleStore.cs#L117-L131)

При отказе удаления существующего правила ComFirewallRuleStore.Remove:124-131 глотает исключение. FirewallManager.cs:257-258,276-279,615-629 пропускает netsh и пишет об успехе даже при остатке. WindowsDnsHardening.cs:161 вызывает этот путь. FakeStore:44-49 изображает лишь полный успех или общий сбой.

Сверять остаток по именам, повторить удаление оставшихся и сообщить о неподтверждённом результате. Проверить частичный отказ, повтор и уже отсутствующее правило.

**S04-45** [HealthMonitor.cs:374](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/HealthMonitor.cs#L374-L397)

В полном туннеле LinuxFirewallManager.cs:119-132 при ошибке удаления таблицы оставляет _loaded. На Windows FirewallManager.cs:215-223 лишь предупреждает о частичном успехе. HealthMonitor.cs:1007-1008 в обоих случаях возвращает true, и повтор теряется. Для macOS есть проверка результата.

Передавать подтверждение снятия. При отказе или исключении сохранять повтор до успеха. Проверить немедленное снятие, отложенное снятие и повтор после восстановления. Сверить также VpnEngine.cs:646-673.

### S04-09 · Ошибка установки DNS-правила превращается в успешное включение блокировки.

[FirewallManager.cs:565](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FirewallManager.cs#L565-L566)

Реальный ComFirewallRuleStore.AddRule возвращает true либо бросает. При переходе на netsh сбой одного из шести запретов на FirewallManager.cs:575 не препятствует сообщению об успехе. WindowsDnsHardening.cs:96 уже выставил флаг, DnsLockdownPolicy.cs:16-19 повтор не запрашивает.

Разделить требуемое и подтверждённое состояние. Проверить отказ одного запрета, повтор при неизменном состоянии и снятие после частичной установки в той же очереди.

### S04-43 · Отключение автоматического перезапуска не действует после очередной проверки.

[HealthMonitor.cs:150](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/HealthMonitor.cs#L150)

После ChildExit путь HealthMonitor.cs:584,598,621 при restart_on_failure=false сбрасывает _vpnWasRunning, но сохраняет намерение запуска. Если нет запрета TUN на Linux, следующая проверка на 410-414 ставит попытку в очередь. Ветка 408 тоже обходит настройку.

Проверять настройку при всех автоматических попытках восстановления. Сохранить защиту при аварии. Проверить выход процесса, две проверки по таймеру, отсутствие отложенного старта и ручное включение.

### S04-44 · На Linux зависший контроллер может не запустить восстановление работающего процесса.

[HealthMonitor.cs:340](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/HealthMonitor.cs#L340-L351)

При прямом запуске в Linux на SingBoxManager.Lifecycle.cs:778-783 живой процесс с доступным снимком проходит IsHealthy. При недоступном контроллере IsRunning возвращает false. На HealthMonitor.cs:345 счётчик WedgeKillPolicy не вызывается, а на 402-415 требуется провал IsHealthy. На Windows IsRunning проверяет сам процесс.

Проверить Linux с собственным процессом после прогрева и отказом обоих запросов контроллера. Разделить идентичность процесса и ответ API. Не завершать неподтверждённый процесс.

### H02-28 · Повреждённый файл настроек лишает клиента службы доступа даже к диагностике и отключению

[ProtocolServer.cs:69](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Protocol/ProtocolServer.cs#L69-L73) [UnixSocketServer.cs:60](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Protocol/UnixSocketServer.cs#L60) [RouterBackend.cs:152](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/RouterBackend.cs#L152-L155) [ConfigStorage.cs:285](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Storage/ConfigStorage.cs#L285-L296)

После повреждения YAML новый клиент --service попадает в ProtocolServer.cs:71 до чтения команд. ConfigStorage.cs:287-295 выдаёт RouterException, который не входит в фильтр UnixSocketServer.cs:95. Закрывается канал клиента. StorageChecks.cs:173-187 проверяет только прямой отказ снимка.

Передать безопасную ошибку без подмены настроек и продолжить приём команд. Проверить диагностику, отключение и повторный вход после исправления. Учесть, что RouterBackend.cs:553-554 заново строит снимок уже после остановки.

### H02-32 · Снимок может связать старые настройки с новой ревизией

[RouterBackend.cs:155](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/RouterBackend.cs#L155) [ConfigStorage.cs:69](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Storage/ConfigStorage.cs#L69-L77)

RouterBackend.cs:155 копирует настройки A под блокировкой, на 172-181 проверяет сеанс, на 198 читает файл повторно. UnixSocketServer.cs:32 разрешает снимок во время записи B. Клиент получит режим из A с версией B, которую AppRoutingFeature.cs:137 примет для правки.

Вернуть копию и соответствующую ей ревизию из одного ограниченного чтения. Между получением данных и построением снимка записать B, затем проверить, что правка по снимку A отклоняется.

### H02-33 · Откат обычного изменения может стереть более позднюю правку другого процесса

[RouterBackend.cs:462](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/RouterBackend.cs#L462) [ConfigStorage.cs:69](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Storage/ConfigStorage.cs#L69-L77)

SettingsFeature.cs:329 через ConfigStorage.cs:142-145 теряет версию записи B. После выхода из мьютекса другой писатель сохраняет C. RouterBackend.cs:472,477 принимает C и при отказе на 508 заменяет её на A. StorageChecks.cs:574 меняет файл позже, внутри применения.

Передать версию B из SaveSettingsAndGetRevision через результат операции. Сверять её при применении и откате по примеру RouterBackend.cs:398-407. Вставить запись C сразу после возврата сохранения и проверить, что C остаётся.

### H02-52 · Чтение и проверка настроек могут сами менять файл до фиксации изменений

[ConfigStorage.cs:172](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Storage/ConfigStorage.cs#L172-L178)

Чтение старого файла уже учтено в T02-15. Дополнительно проверка кандидата на ConfigStorage.cs:178 и клонирование на 512 вызывают Parse с записью. При схеме 7 и выключенном SafeMode SettingsLoader.cs:305-315,369,396-397 может заменить доступный файл до сверки на 206.

Разбирать без записи по образцу SettingsLoader.cs:208, сохранив преобразования в памяти и прежнюю обработку ошибок. Проверить неизменность файла после клонирования и отказа сохранения. Миграцию фиксировать явно с проверкой версии.

**S04-34** [HealthCheck.cs:27](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/HealthCheck.cs#L27-L28)

DoctorCommand.cs:17 запускает RunAll без предварительной загрузки настроек. Для схемы 7 SettingsLoader.cs:246,305-315 вызывает Save, а SettingsMigrator.cs:35 уже поставил 8. Даже в безопасном режиме или при отказе записи предупреждение на HealthCheck.cs:68 теряется. В Linux файл может обновиться ещё до DiagnosticsFeature.cs:33. Android пропускает проверку YAML.

Запоминать исходную версию, разбирать без записи как на SettingsLoader.cs:208, сохраняя ошибки. Проверить doctor и экспорт со старой схемой, очисткой заглушек и параллельным сохранением. Сверить содержимое и дату файла.

**T02-15** [SettingsLoader.cs:41](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SettingsLoader.cs#L41) [ConfigStorage.cs:99](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Storage/ConfigStorage.cs#L99-L107)

Повтор S06-18 и H02-52. StartCommand.cs:18–24,45 читает файл B через RealSettingsStore ещё до проверки --dry-run. Для схемы 5 SettingsLoader.cs:55,246,305–315 вызывает Save без пути до проверки на 62. При выключенном SafeMode и доступной записи строки 369,396–397 заменят основной A. В Headless GetSettings может изменить свой файл и на ConfigStorage.cs:289 запомнить прежнюю ревизию.

Разделить чтение, миграцию и запись. Сохранять по исходному пути после проверки. На двух временных файлах проверить неизменность A при загрузке B и очистке шаблонов. В Headless сравнить байты и ревизию до и после чтения. CurrentRevision сам перечитывает файл.

### S07-08 · Перезапуск при применении настроек пропускает проверку разрешения на запуск ядра.

[SingBoxManager.Lifecycle.cs:557](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxManager.Lifecycle.cs#L557-L565) [SingBoxManager.cs:220](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxManager.cs#L220-L223)

В Headless после старта могут измениться права каталога ядра при сохранённой CAP_NET_ADMIN. TryRestart в Lifecycle.cs:561 проверяет политику, включая SingBoxRuntimePolicy.cs:371–395. Путь HealthMonitor.cs:525–527,993 → RestartWithConfig → Lifecycle.cs:618,636 эту проверку пропускает. Выбор пути в политике на строке 223 ничего не проверяет.

Проверять разрешение Restart до первой попытки остановки, включая SingBoxManager.cs:239. Проверить отказ после успешного старта и сохранение процесса при применении, откате и восстановлении. В VpnEngine.cs:721 проверка кандидата условна, в 876,989 вызывается тот же путь замены.

### S07-12 · После сбоя запуска туннель освобождается без подтверждения остановки процесса.

[ProcessRunner.cs:163](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ProcessRunner.cs#L163-L168) [SingBoxManager.Lifecycle.cs:106](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxManager.Lifecycle.cs#L106-L109)

При исключении подписчика Started в Lifecycle.cs:884 отказ Kill скрывается в ProcessRunner.cs:218–224, неизвестный статус трактуется как выход в 163. В обоих случаях Lifecycle.cs:128–138,151–156 освобождает TUN. На Linux повторный StopUnix прерывается в 213–217. Вопреки закрытию NIGHT-FOLLOWUP-01 выход не подтверждается.

Подтвердить выход созданного процесса до освобождения, остановить монитор. При неопределённости сохранить дескриптор и TUN. К успешному случаю в SingBoxManagerRestartTunLockTests.cs:135–156 добавить RefuseKill, ExitQueryUnavailable, задержку и повторный Stop. Учесть macOS и удержание при откате.

### S07-27 · При долгой операции Dispose уничтожает используемый семафор и пропускает остановку драйвера.

[SplitTunnelDriverManager.Device.cs:94](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SplitTunnelDriverManager.Device.cs#L94-L104) [SplitTunnelDriverManager.cs:158](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SplitTunnelDriverManager.cs#L158-L182)

GetOverlappedResult в Device.cs:101 ждёт без ограничения, в том числе из NetChange.cs:61–71. Отмена таймера не прервёт текущий вызов. При истечении пяти секунд в Manager.cs:174 очистка пропущена, в 182 семафор уничтожен, Release может бросить исключение. Флаг в 161 исключает повторную очистку.

Закрыть приём операций, завершить очистку после всех пользователей семафора. Проверить долгий ввод-вывод, ожидающий вызов и повторный Dispose. При Dispose движка учесть также предшествующее ожидание до пяти секунд в VpnEngine.cs:1144,1235–1239.

### S07-28 · Повторное включение может оставить старые исключения при заявленном переходе на обычный режим.

[SplitTunnelDriverManager.cs:185](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SplitTunnelDriverManager.cs#L185-L209) [VpnEngine.TrueSplit.cs:49](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/VpnEngine.TrueSplit.cs#L49-L58)

При замене списка через VpnEngine.cs:971 используется тот же драйвер. Отказ OpenSCManager в Service.cs:71–78 даёт возврат в Manager.cs:205 до сброса. Старые _engaged и _lastRequest остаются, а VpnEngine.TrueSplit.cs:53–58 объявляет Fallback. При более поздних отказах в 217,246 сброс предусмотрен.

Сменить список исключений при активном драйвере и отказать в доступе к диспетчеру служб. Перед сообщением об обычном режиме подтвердить снятие своих правил либо явно сообщить о старых правилах или неизвестном состоянии. Проверить также пропажу файла в TrueSplit.cs:26–29.

## Средний риск

### S01-04 · Помощник отвергает верное исключение приложения из VPN при включённом IPv6.

[AcceptedTunnelInfo.cs:63](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/AcceptedTunnelInfo.cs#L63)

При активном VPN в Windows PlanGames сохраняет настройки туннеля. Если разрешён IPv6 и выключены ForceIpv4Only и сверхстрогий режим, ConfigGenerator.Route.cs:25 ставит два адреса до исключения. AcceptedTunnelInfo.cs:213–219 требует один, VpnEngine.cs:793 отклоняет замену.

Сверять точный список адресов сгенерированного туннеля. Проверить игру и региональные правила с одним, двумя и посторонним адресом. При отключённом VPN сохранение идёт отдельно (MainWindowViewModel.Assistant.cs:415–418).

### S01-06 · Android сообщает об успешном исправлении настройки после отказа записи.

[AndroidStorage.cs:1068](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidStorage.cs#L1068-L1088) [AndroidStorageSane.cs:49](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/AndroidStorageSane.cs#L49-L51)

При неизвестной теме AndroidStorage.cs:1246 игнорирует false от SetString. В AndroidStorageSane.cs:49–51 даже исключение не мешает пополнить Changes. При запуске AndroidApp.Notifications.cs:20–46 выводит сохранённое уведомление.

Сохранить публичную сигнатуру с Action. В адаптере преобразовать false в исключение, в обработчике перейти к следующему ключу без записи об успехе. Проверить отказ, исключение и повторное чтение темы.

**T01-28** [AndroidStorage.cs:1205](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidStorage.cs#L1205-L1207)

Пакетное восстановление дублирует S01-06. Независимо от него GetTheme на AndroidStorage.cs:705-706 вызывает ValidateOrDefault. При неизвестном значении сообщение об исправлении ставится до SetString, который может вернуть false. На старте AndroidApp.axaml.cs:236,297 и AndroidApp.Notifications.cs:19-46 передают его в интерфейс, даже если старое значение осталось в хранилище.

Для обычного чтения сообщать о применении значения по умолчанию. Подтверждать сохранение только после успешной записи. Apply не возвращает результат записи на диск. Проверить отказ, исключение и повторное чтение после перезапуска. Сохранить публичный контракт RepairAllOnLoad.

### S01-16 · При одновременном обновлении восстановление может убрать исправный файл кэша.

[CacheRecovery.cs:34](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/CacheRecovery.cs#L34)

При настроенном источнике GitHub две команды profiles update работают с одним profiles.json (ProfilesCommand.cs:162–163, ProfileManager.cs:237,260,267). После ошибки сети первая читает повреждённый файл, вторая записывает исправный. CacheRecovery.cs:129 перемещает уже новую версию.

Согласовать чтение, карантин и замену по пути между процессами. У FreeConfigCache.cs:14 блокировка своя у каждого объекта, у StateFile другой файл. Проверить замену после чтения и исключить удаление по имени при ошибке.

### S01-18 · У обеих встроенных целей истёк срок проверки доступности.

[CanaryPolicy.cs:57](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/CanaryPolicy.cs#L57-L61) [CanaryTargets.cs:11](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/CanaryTargets.cs#L11-L13)

После 23.08.2026 00:00 UTC обе встроенные цели старше 45 дней. Без замены списка обычная глубокая проверка после успешного контроля всё равно опрашивает обе (VlessDeepVerifier.cs:496,670–682). Никакой ответ не меняет Unknown. Автовыбор эту стадию пропускает.

Сохранить Unknown и совместимость Healthy при неизвестном результате (ServerHealthPhaseMapperTests.cs:136–140). Пропускать просроченные адреса до отправки, обновлять дату лишь после проверки целей. Сравнить границу срока и следующий момент.

### S01-19 · Контрольный адрес из файла переопределений засчитывается как подтверждение обхода блокировки.

[CanaryPolicy.cs:59](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/CanaryPolicy.cs#L59-L60) [CanaryTargets.cs:42](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/CanaryTargets.cs#L42-L44) [VlessDeepVerifier.cs:672](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/VlessDeepVerifier.cs#L672-L679)

Числовой Tier=0 означает Control и допустим в ListCanaryTarget (AppJsonContext.cs:46). VlessDeepVerifier.cs:672–682 смешивает его с проверяемыми целями. Даже при отказе единственной свежей заблокированной цели доступный контроль даёт Pass, а признак неоднозначности теряется.

Разделить контроль и цели до подсчёта. При успешной базовой проверке один Control должен дать Unknown, а при единственной недоступной свежей цели нужен Fail. Проверить оба случая через файл переопределений.

### S01-25 · При импорте TUIC пропускаются узлы с IPv6 без скобок.

[ClashYamlParser.cs:541](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ClashYamlParser.cs#L541)

Для одиночного TUIC с IPv6 без скобок MapTuic склеивает адрес с портом. SubscriptionFetcher.cs:513–514 передаёт ссылку без исправления, HTTPS-разбор в ServerUriParser.cs:599–602 отклоняет её, строка пропускается. Уже оформленный адрес проходит (ServerUriParserTests.cs:311–318).

Оформлять адрес IPv6 в скобках один раз при построении ссылки, сохраняя исходное имя и SNI. Через ParseBody проверить обе формы IPv6, IPv4 и домен с нестандартным портом, а также соседнюю строку.

### S01-26 · Для TUIC теряется настройка проверки сертификата из Clash.

[ClashYamlParser.cs:553](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ClashYamlParser.cs#L553) [ServerUriParser.cs:646](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ServerUriParser.cs#L646-L649)

При skip-cert-verify=true MapTuic пишет allow_insecure=1. ServerUriParser.cs:646–649 для этого ключа принимает только true. Поэтому проверка сертификата остаётся включённой (ConfigGenerator.OutboundBuilders.cs:387). Самоподписанный сертификат без доверия приведёт к отказу.

Сохранить безопасное умолчание. Если требование TLS не поддерживается, отклонять с объяснением. Проверить true, false, пропуск поля и привязку сертификата. Сравнить с импортом TUIC из JSON в SingBoxJsonSubscriptionTests.cs:455–471.

### A01-08 · Приложение сообщает о разрешении на установку APK до ответа Android.

[AndroidApp.AutoUpdate.cs:201](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.AutoUpdate.cs#L201-L219)

GitHub, API 26+. При запрете RequestInstallPermission (AndroidUpdater.cs:180–198) лишь запускает настройки или возвращает false. В обоих случаях строка 216 сообщает об успехе. OnResume право не сверяет. Повторное нажатие всё же проверяет право.

Различать ошибку запуска и ожидание ответа. При возврате проверить право и актуальность предложения. Сверить отказ, согласие и подпись кнопки.

### A01-09 · Смена языка может превратить кнопку установки или запроса разрешения в повторную загрузку APK.

[AndroidApp.AutoUpdate.cs:198](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.AutoUpdate.cs#L198-L201)

GitHub. При вводе баннер скрыт, сам запрос сохранён (AndroidApp.axaml.cs:369). Смена языка обновляет кнопку «Позже» и подзаголовок, но оставляет прежнее «Разрешить». Оно не совпадает с Allow, и строки 228,235 запускают новую загрузку со сбросом пути.

Выбирать действие по состоянию загрузки и праву, заново отображать весь баннер. Проверить обе смены языка после скачивания без повторного запроса файла.

### A01-22 · Во время первого поиска найденные серверы остаются скрыты до его завершения.

[AndroidApp.FreeConfigs.cs:217](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.FreeConfigs.cs#L217-L227)

После начального ReloadFreeConfigsLists список скрыт, подсказка видна. OnFound вызывается до VerifyOneAsync (AndroidFreeConfigsOrchestrator.cs:155–168). OnFcFound добавляет и выбирает строку. Видимость не меняется до обновления списков.

Обновлять видимость после очистки и первого добавления. Проверить медленный поиск без навигации, повтор и запрет подключения до завершения.

### A01-36 · При ошибке записи изменение категории выглядит сохранённым.

[AndroidApp.PerAppFilter.cs:286](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.PerAppFilter.cs#L286-L305)

При вызовах на строках 305,806,836 локальный список уже изменён. SetCustomCategories возвращает false при отказе до записи. Например, форма очищается и показывает новую категорию до перечитывания. SavePicker подтверждает только правила VPN.

Подтверждать запись до показа результата либо восстанавливать снимок со списками приложений и показывать ошибку. Проверить добавление, удаление и состав при отказе и после перезапуска.

### A01-38 · После сброса в открытом редакторе остаётся удалённая JSON-конфигурация.

[AndroidApp.ConfigShare.cs:599](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.ConfigShare.cs#L599-L612) [AndroidApp.PerAppFilter.cs:854](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.PerAppFilter.cs#L854-L863)

После подтверждения сброса через меню вкладка «Серверы» остаётся открытой. SelectionReset удаляет CustomJson (AndroidSubscriptionRefresh.cs:96). Строка 860 чистит неинициализированное _ccCustomInput. Сохранение читает другой элемент на AndroidApp.ServerList.cs:552 и может вернуть старый JSON.

После успешного сброса вызвать ReseedCustomJsonSubPanel для рабочего текста и статуса. Проверить отмену, ошибку, открытый и закрытый редактор. Не стирать черновик при обычном обновлении статуса.

### A01-39 · Статус исключения из энергосбережения устаревает после возвращения из системных настроек.

[AndroidApp.Permissions.cs:11](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.Permissions.cs#L11-L26)

С главного экрана «Автозапуск» ведёт в настройки. При возврате без пересоздания страницы MainActivity.cs:527–535 обновляет состояние автозапуска и приложений. UpdateBatteryOptimizationStatus не вызывается. При новом нажатии строка 69 уже читает новое состояние.

При возобновлении обновлять подпись, значок и действие открытой страницы. Сверить выдачу, отмену и отзыв исключения без повторного входа.

### A01-42 · Смена темы или языка удаляет несохранённый текст из открытого редактора JSON.

[AndroidApp.AdvancedShell.cs:411](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.AdvancedShell.cs#L411-L421) [AndroidApp.KebabMenu.cs:260](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.KebabMenu.cs#L260-L264)

У открытого редактора нет отдельной копии текста. Смена языка очищает страницы и повторяет выбор (AndroidApp.AdvancedShell.cs:612–617), смена темы заменяет оболочку (AndroidApp.KebabMenu.cs:314–325). Оба пути через ReseedServersTabState загружают сохранённый JSON вместо правки.

Сохранять черновик в памяти для того же профиля при смене оформления или языка. Проверить оба перехода, отсутствие автосохранения, смену профиля, явную очистку и сброс из A01-38.

### A02-08 · При сбое удаления своего JSON поле очищается, а конфигурация может остаться

[AndroidApp.ServerList.cs:589](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.ServerList.cs#L589-L595) [AndroidStorage.cs:139](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidStorage.cs#L139)

Кнопка ServerList.cs:325 очищает поле и скрывает статус до SetCustomConfigJson(null). Если Edit недоступен на AndroidStorage.cs:277, метод на 264 возвращает false и старый JSON остаётся. После смены вкладки 498–507 читают его снова.

Очищать поле после подтверждения записи. При сбое сохранить ввод и показать ошибку. Проверить отказ до Commit и отдельно отказ Commit с повторным чтением после перезапуска.

### A02-11 · Молчание UDP показывает зелёную задержку и увеличивает число рабочих серверов

[AndroidApp.ServerList.cs:838](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.ServerList.cs#L838-L840) [AndroidApp.SubscribePage.cs:561](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.SubscribePage.cs#L561-L568) [TcpTlsProbe.cs:36](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/TcpTlsProbe.cs#L36-L39)

При молчании UDP у Hysteria2 и TUIC возможен IsReachable без IsVerified по ServerHealthProbeVerifiedTests.cs:35–42. TcpTlsProbe.cs:575–578 возвращает время ожидания как Ok с пометкой. ServerList.cs:1049,1193 и SubscribePage.cs:565 дают зелёный пинг и считают сервер рабочим. SimpleServerPicker.cs:240 различает эти случаи.

В обоих списках и счётчиках отличить молчание от ответа и отказа. Проверить повторное чтение истории. Сохранить смысл IsReachable для других потребителей, оставить статус молчащего узла неопределённым.

### A02-12 · Возврат на вкладку сбрасывает уже полученные результаты ещё идущей проверки

[AndroidApp.AdvancedShell.cs:411](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.AdvancedShell.cs#L411-L434) [AndroidApp.ServerList.cs:654](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.ServerList.cs#L654-L657)

Во время проверки списка первый ApplyResult меняет только память. SelectAdvancedTab в AdvancedShell.cs:411–434 отменяет автовыбор, но не проверку. При возврате ServerList.cs:674–675 заменяет словарь и очищает занятые ключи. На 1201 сохраняется уже неполный набор.

Привязать результаты и занятые строки к запуску или дождаться его отмены до перечитывания. Проверить быстрый и медленный ответы, возврат через настройки, открытие другой подписки и повторный клик.

### A02-18 · Сканер отклоняет допустимую ссылку DNSTT, которую принимает вставка

[AndroidApp.QrScanApply.cs:35](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.QrScanApply.cs#L35-L53) [AndroidApp.axaml.cs:223](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.axaml.cs#L223) [NativeTransportUriParser.cs:8](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/NativeTransportUriParser.cs#L8-L13) [ServerUriParser.cs:52](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ServerUriParser.cs#L52-L53)

QrScanLauncher.java:26–30 передаёт текст без фильтра. Если JNI вернул версию из build-android.yml:138, вставка проходит axaml.cs:1284–1302 и DnsttUriParser.cs:16,61–67. QrScanApply.cs:35–53 не пропускает DNSTT, а NativeTransportUriParser.HasScheme знает лишь TrustTunnel и Mieru.

Согласовать обработку одиночных ссылок с доступными возможностями ядра. Сравнить компактный фиктивный профиль при вставке и сканировании, проверить неизвестную версию ядра, старый DNS-транспорт и запрет одиночного TurnRelay.

### T02-04 · Два защитных теста Android могут пройти, не просмотрев ни одного файла.

[AndroidTestHookGuardTests.cs:82](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AndroidTestHookGuardTests.cs#L82)

FindRepoRoot возвращает полный путь. В AndroidTestHookGuardTests.cs:149–152 исключение проверяется по всем его компонентам. Достаточно родительской папки bin, чтобы оба цикла на 82 и 116 получили ноль файлов. Прямые проверки проекта и манифеста других исходников не охватывают.

Фильтровать относительные пути. Проверять присутствие известных файлов в каждой выборке. Сравнить обычное размещение и копию под bin или obj, сохранив исключения внутри дерева.

### T02-05 · Проверка полного ограждения тестовых исходников допускает альтернативную ветку компиляции.

[AndroidTestHookGuardTests.cs:99](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AndroidTestHookGuardTests.cs#L99-L107)

HookSources_AreWhollyInsideTheCompileGate на 104–107 допускает #else или #elif между первой и последней директивами. Другой обход пропускает эти файлы на 119. В обоих текущих исходниках по одной правильной паре, факта выпуска тестового кода нет.

Отдельно запретить альтернативные ветки, включая пробелы в директивах. Добавить отрицательный пример с безобидным содержимым. Оставить проверки включения в проект и манифеста.

### T02-16 · Сравнение позиций допускает отсутствие проверяемого первого шага.

[AptReleaseWorkflowTests.cs:68](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AptReleaseWorkflowTests.cs#L68-L71)

В migrate-pages.yml:57,62 отказ предшествует распаковке. При замене отказа на pass индекс сообщения станет −1 и AptReleaseWorkflowTests.cs:169 пропустит ошибку. На 71 так же пройдёт отсутствие загрузки, хотя на 37,208 его выявит отдельный тест через Single, а на 120 проверяется идентификатор.

Проверять первый индекс на неотрицательность, как на 126. Связать условие с действительным отказом. Проверить отсутствие шага, отсутствие отказа и перестановку действий.

### G01-01 · Повтор подготовки черновика теряет прежнюю сборку Windows после обычного теста того же тега

[prepare_release.py:189](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/scripts/prepare_release.py#L189-L204)

prepare_release.py:189-201,341 видит только последний запуск. После частичной выгрузки и обычного теста на том же теге и SHA пакеты без SignPath собираются заново. При отличии хеша на строке 271 продолжить нельзя. Перезаписи нет.

Для продолжения проверить успешные попытки сборки пакетов и хеши уже загруженных файлов. Если был только обычный тест, новая сборка нужна, как в test_release_preparation.py:121-126.

### G01-03 · Повтор только упавшей проверки эмулятора не находит уже собранные APK

[android-leak-test.yml:107](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/android-leak-test.yml#L107-L116)

android-leak-test.yml:110,116,119,142 привязывает оба имени к текущей попытке. При повторе только сбойного эмулятора успешный build-apks не запускается снова. Даже в пределах трёх дней хранения архива с новым номером нет.

Передать идентификатор или точное имя результата через выход build-apks. Проверить повтор одного эмулятора, повтор всего процесса с новым архивом и явный отказ после истечения срока хранения.

### G01-10 · Ошибка обхода файлов превращается в успешное отсутствие совпадений

[grep-placeholder-fingerprints.yml:31](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/grep-placeholder-fingerprints.yml#L31)

grep-placeholder-fingerprints.yml:31,38-40 скрывает диагностику и завершает конвейер через || true. При ошибке чтения и отсутствии иных запрещённых совпадений HITS пуст и строки 52,56 сообщают об успехе. set -e здесь не помогает.

Проверять статусы поиска и фильтра отдельно. Код 1 разрешить как пустой результат, ошибку чтения или фильтра считать сбоем. Сохранить вывод только имён файлов. Учесть совместную правку с G01-09.

### G01-12 · Корректный экспорт ключа APT с завершающим переносом отклоняется как обрезанный

[publish-pages.yml:81](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/publish-pages.yml#L81-L94)

В publish-pages.yml:82,92 к значению с конечным LF добавляется второй LF. tail видит пустую строку и проверка отклоняет корректный экспорт до импорта. Шаг общий для кандидата и стабильного выпуска. Формат в .github/SECRETS.md:19 не запрещает LF.

Писать значение без лишнего переноса. Проверить начало и последнюю непустую строку без их печати, затем результат импорта. Сверить искусственные границы без LF, с LF, CRLF и с отсутствующим концом.

### G01-15 · Повтор публикации со старого тега смешивает свежий APT и старые установщики

[publish-pages.yml:35](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/publish-pages.yml#L35-L45)

publish-pages.yml:54-64,171-181,210-233 берёт сайт из ревизии запуска, а DEB из последнего опубликованного стабильного выпуска. Вручную старый тег без -r проходит строку 342. У v2.51.2 и v2.53.2 различаются установщик Windows и страница Android. Проверка 345-365 видит только DEB.

Сравнивать тег запуска с текущим опубликованным стабильным тегом до развёртывания. Для остальных оставить проверку без публикации. Проверить старый тег, черновик, кандидата и стабильный выпуск, включая скрипты восстановления. Старые теги сохраняют свой сценарий.

### G02-02 · Проверка ZIP и tar принимает библиотеку из произвольной подпапки

[verify-release-integrity.yml:209](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/verify-release-integrity.yml#L209-L219)

inspect_zip и inspect_tar на verify-release-integrity.yml:209-219 отбрасывают каталог. Копии только в посторонней подпапке достаточно. Даже тесты ReleaseIntegrityWorkflowTests.cs:212-232 читают такой файл. У Windows есть отдельная проверка раскладки, у AppImage и DMG заданы точные пути.

Требовать единственный штатный файл в app, _bootstrap, VPNRouter.app/Contents/MacOS, VPNRouter или opt/vpnrouter по типу пакета. Проверить лишнюю папку, дубликат, разделители Windows и начальное ./ в DEB. Читать без распаковки на диск.

### G02-03 · Установщик Windows проверяется по началу MZ и любому тексту версии

[verify-release-integrity.yml:274](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/verify-release-integrity.yml#L274-L282)

verify-release-integrity.yml:274-282 проверяет только MZ и совпадение текста. Если повреждение произошло до расчёта суммы в build-installer.ps1:106-107, повреждённая структура PE с оставшейся строкой версии пройдёт. WindowsInstallerContractTests.cs:231-240 проверяет только исходники.

Без запуска разобрать заголовки PE и ресурс версии из vpnrouter.iss:31-33. Сверить обе текстовые версии с тегом, числовую с правилом build-installer.ps1:63-65. Проверить неверный заголовок и лишнее совпадение вне ресурса.

### G02-04 · Для подписанного Android-пакета достаточно любого положительного кода версии

[verify-release-integrity.yml:236](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/verify-release-integrity.yml#L236-L250)

В inspect_apk на verify-release-integrity.yml:247-250 сравнивается только versionName, для versionCode достаточно положительного числа. Сборка проверяет точный код дважды, но независимая проверка такого APK его пропустит. AndroidUpdatePackage.cs:29-36 отклонит код не выше установленного.

Сверять код по формуле verify_android_distribution.py:40-56, а versionCodeMajor по строкам 76-78. Проверить верное имя с чужим кодом, кандидатов 1 и 98, стабильный выпуск с окончанием 99. Сохранить проверку подписи и DEX.

### G02-07 · Повторное добавление предупреждения может стереть исходное описание выпуска

[verify-release-integrity.yml:369](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/verify-release-integrity.yml#L369-L386)

В verify-release-integrity.yml:376-386 при повторной пометке awk отбрасывает всё до точной строки из трёх дефисов. При CRLF или удалённой границе без следующего разделителя текст исчезает. Затем --notes-file заменяет описание. При первом предупреждении эта ветка не выполняется.

Выделить собственный блок явными границами, учитывать LF и CRLF. При неясной границе сохранить исходный текст целиком. Проверить повтор с удалённым разделителем и обычной горизонтальной чертой внутри авторского текста.

### P01-02 · Установщик принимает Debian ARM и Raspbian, хотя пакет доступен только для amd64.

[install.sh:31](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/apt-repo/install.sh#L31-L33)

Публичный install.sh:31-45 разрешает Debian и Raspbian по названию ОС. На arm64 без дополнительной архитектуры скрипт успеет добавить источник, хотя опубликованный индекс APT и publish-pages.yml:180,199 допускают лишь amd64. Пакета для установки нет.

До первого apt-get и записи файлов проверить основную архитектуру через dpkg. Для arm64 и armhf ожидать понятный отказ без изменений, для amd64 сохранить установку.

### P01-03 · При повторной установке оборванная загрузка может испортить рабочий ключ APT.

[install.sh:62](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/apt-repo/install.sh#L62)

При повторном запуске install.sh:68 curl пишет прямо в действующий ключ из signed-by на 73. Обрыв после первых байтов оставляет неполный ключ. Выход через die его не возвращает. Ошибка до начала записи этого не доказывает.

Проверить обрыв посреди ответа при уже настроенном APT. Сохранить прежний ключ до успешной проверки временного файла и атомарной замены в том же каталоге с правами 0644.

### P01-10 · Проверка готового Arch-пакета пропускает отсутствие пользовательской службы или установочного сценария.

[build_package.py:577](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/build_package.py#L577-L582)

inspect_package на build_package.py:577,597 сравнивает только встреченные файлы. Корень на 610 не включает ни .INSTALL, ни службу. В test_build_package.py:996-1010 служба отсутствует. CI проверяет права, но installed_smoke.py:22 запускает --stdio. По VPNRouter.Headless/README.md:32-34 в этом режиме перезапуск оболочки разрывает VPN.

После распаковки требовать оба обычных файла и по-прежнему сверять их содержимое. Дополнить исправный образец службой и поочерёдно исключить каждый файл. Это пробел проверки, потеря файлов в выпущенном пакете не установлена.

### P01-16 · Известный компонент может получить статус проверенной лицензии при отсутствии указанного в nuspec файла.

[license_evidence.py:458](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/license_evidence.py#L458)

Для Serilog 4.4.0 из notices/catalog.json:5-18 при совпадении источника и файлов ссылка nuspec на отсутствующую лицензию проходит мимо license_evidence.py:461-463. На 465,477 остаются тексты каталога и verified_texts. Проверка на 723-749 исходный файл не читает. При наличии файла статус строже.

На отсутствующий файл или каталог выдавать причину unresolved либо прерывать сборку. Сравнить существующий, пропавший и недопустимый путь при совпадающих остальных данных. Частичное покрытие sing-box сохраняет общий признак неполноты.

### P01-33 · Проверяющий дерево может сообщить об успехе при недоступном подкаталоге.

[staging_tools.py:583](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/staging_tools.py#L583)

В inventory на staging_tools.py:583 нет onerror. По контракту os.walk ошибка scandir пропускает поддерево. Чужой каталог 0700 с дополнительным файлом проходит проверку ссылки на 598, но обход внутрь не входит. Если остальные файлы совпадают, validate-tree выводит OK на 859.

Прерывать обход при ошибке чтения. Проверить от обычного пользователя дерево с недоступным ранее пустым подкаталогом. Ожидать отказ записи и проверки манифеста. Если в нём уже указан недоступный файл, проверка и сейчас обнаружит пропажу.

### P01-55 · Установка DEB зависит от setcap, но обязательная утилита не заявлена.

[build-linux.yml:188](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/build-linux.yml#L188)

В .github/workflows/build-linux.yml:173,188 DEB получает обязательный postinst, но не зависимость libcap2-bin. Если setcap не установлен косвенно, packaging/linux/postinst:8-11 завершает настройку с кодом 1. То же в исходниках v2.53.2. В business на 2ece93ee шаг был необязательным.

Добавить libcap2-bin в Depends самого DEB. Проверить чистую установку без рекомендаций и повторную настройку. Для локального файла использовать APT с разрешением зависимостей. Сам dpkg -i их не скачивает.

### S02-14 · Отмена во время второго запроса даёт ложный результат о недоступности

[ConfigSanityCheck.cs:193](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConfigSanityCheck.cs#L193-L197)

При отмене вызвавшим кодом во втором SendAsync фильтр на 252 ложен. Общий catch на 257 превращает отмену в RequestFailed. После второй итерации проверка на 195 уже не повторится, и ProbeAsync вернёт IsDead. VpnEngine.Failover.cs:10-12 и AssistantRepair.cs:44-45 перепроверяют отмену.

Пропустить внешнюю отмену наружу. Различать её, внутренний тайм-аут и два ответа шлюза. Проверить обе попытки и DNSTT. Автоматическая смена сервера из одной этой ошибки не следует.

### S02-17 · Дробная или слишком большая версия файла приводит к исключению при импорте

[ConfigShareDocument.cs:93](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConfigShareDocument.cs#L93-L99)

Числа 1.5 и 2147483648 проходят проверку Number, но GetInt32 на 95 бросает FormatException между блоками try. В AndroidApp.ConfigShare.cs:460-463,491-496 вызов перенесён в очередь интерфейса и внешний catch выбора файла уже завершён.

Через TryGetInt32 вернуть понятный отказ. Проверить дробь, переполнение, отсутствие поля и отдельное сообщение для целой будущей версии по ConfigShareDocumentTests.cs:199-205.

### S02-18 · Из импортированного документа может вернуться иная версия или схема, чем прошла проверку

[ConfigShareDocument.cs:83](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConfigShareDocument.cs#L83-L91)

TryGetProperty на 84,94 ищет точное написание. AppJsonContext.cs:14-19,26 сопоставляет имена без учёта регистра. При version=1 и следующем Version=2 свойство Version перезаписывается после проверки. На 144 документ успешно уходит в предпросмотр AndroidApp.ConfigShare.cs:499-501.

Отклонить дубли schema и version с учётом вариантов регистра и сверить результат десериализации. Проверить оба порядка, точные дубли и экспорт версии 1. Предпросмотр ещё не означает применение.

### S02-19 · Linux принимает один маршрут на половину IPv4 за полный туннель

[ConflictingVpnDetector.cs:52](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConflictingVpnDetector.cs#L52-L55)

На Linux ParseFullTunnelDevices:72-77 выдаёт устройство уже по одной половине IPv4. Проверка на 54 исключает собственный интерфейс и требует tun_flags, но не ищет вторую половину. Без пропуска проверки StartupPipeline.cs:334,358-365 блокирует запуск вопреки описанию на 27-30.

Различать default, /0 и пару разных /1 на одном устройстве в одной таблице. Проверить одну половину, дубли, разные таблицы и собственный TUN. Наличие записи само по себе не доказывает применение политики маршрутизации.

### S02-30 · Частично повреждённая история восстановления ломает обработку подключения

[ConnectionRollbackHistory.cs:185](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConnectionRollbackHistory.cs#L185-L187)

Load:634-640 нормализует списки, но десериализация допускает null внутри массива ссылок. В ObserveSuccess:185-187 первый пустой элемент verified_builds вызывает исключение. При наличии доверенной цели то же возможно в Evaluate:500-502 для attestations. У Windows Standard x64 эти методы вызываются из RollbackAssistance.cs:57,87.

Проверить элементы при чтении и безопасно отбросить негодные сведения, не выдавая положительного подтверждения. Проверить успех, третью ошибку, запись ответа и повторный запуск. Сбой истории не должен менять итог соединения.

### S02-31 · Повторное создание окна Android накапливает обработчики сбоев на весь процесс

[CrashReporter.cs:9](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/CrashReporter.cs#L9-L23)

MainActivity.cs:130-140 вызывает Install при каждом создании с доступным каталогом, а OnDestroy:481-498 не снимает три подписки уровня процесса. SingleTask и обработка поворота на 18-31 не исключают уничтожение и повторное создание Activity в живом процессе. Одно событие вызовет несколько обработчиков.

Сделать установку однократной в процессе. Проверить последовательный и параллельный вызовы и повторное создание Activity. Считать обращения к обработчику, поскольку файлы с одинаковым временем могут совпасть.

### V01-04 · Уже удалённый сервер возвращается после завершения одиночной перепроверки.

[FreeConfigsPageViewModel.Saved.cs:168](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/FreeConfigs/FreeConfigsPageViewModel.Saved.cs#L168-L190)

FreeConfigsPage.axaml:294-316,348-352,391-408 блокирует общую очистку, но оставляет отдельную команду удаления без условия. Во время ожидания Saved.cs:187-189 она удаляет и сохраняет запись. После успешной проверки строки 199-201 через UpsertSavedConfig:107 возвращают её и записывают снова.

Проверить удаление до ответа и повторное открытие. Запретить конфликтующее удаление и в команде либо обновлять только оставшийся исходный объект. Вставку новых результатов поиска сохранить.

### V01-11 · Поиск молча ограничивает число результатов и повышает выбранный предел задержки.

[FreeConfigsPageViewModel.Verification.cs:139](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/FreeConfigs/FreeConfigsPageViewModel.Verification.cs#L139-L140) [FreeConfigsPageViewModel.cs:133](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/FreeConfigs/FreeConfigsPageViewModel.cs#L133-L136)

FreeConfigsPage.axaml:150-165 допускает 5–500 и 20–1000 мс. При включённой по умолчанию цели (Verification.cs:15) ввод 100 и 20 превращается в 50 и 50 мс по RefreshAsync:133-136. Verification.cs:139-145 допускает 40 мс, фильтр:530-532 тоже.

Согласовать поля с FC-public-configs.md:38,47 и текущими ограничениями поиска в 1–50 и 50–2000 мс. Сверить ручной ввод, шаг кнопок, прогресс и пограничные результаты.

### V01-19 · Автозапуск может проигнорировать уже работающую службу Windows.

[MainWindowViewModel.AutostartBootstrap.cs:16](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/MainWindowViewModel.AutostartBootstrap.cs#L16-L29)

MainWindowViewModel.cs:575,607-617 создаёт ServiceVm без опроса. AutostartBootstrap.cs:16-20 продолжает работу в фоновом потоке с ConfigureAwait(false), а ServiceViewModel.cs:45-56 только ставит запись в очередь интерфейса. Пока служба ждёт сеть и VPN (VPNRouterService.cs:97-116), порт свободен. При настроенном прокси приложение может первым вызвать Start:109.

Принимать решение по результату запроса либо ждать применения состояния. Задержать очередь интерфейса при работающей службе и свободном порте. Проверить также занятый порт и уже запущенный помощник. Два успешно работающих процесса не доказаны.

### V01-26 · Движок стартует прежде, чем установлены оба обработчика готовности.

[TwoPhaseStartCoordinator.cs:49](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/Internals/TwoPhaseStartCoordinator.cs#L49-L50) [MainWindowViewModel.Connection.cs:617](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/MainWindowViewModel.Connection.cs#L617-L637)

В Connection.cs:617-635 запуск планируется до подписок. Если вызывающий поток задержан дольше запуска и прогрева, но менее 20 с из общего бюджета 80 с, StartupPipeline.cs:898-906,954-964,1004-1023 выдаёт оба события без повторной доставки. OnEngineConnected:139-157 лишь ставит обработку в очередь интерфейса и не сигнализирует координатору. Даже успешная задача без событий приводит к тайм-ауту A (MvmTwoPhaseStartTimerTests.cs:335-363) и остановке на 468,659.

Установить обе подписки до разрешения запуска. Смоделировать паузу вызывающего потока при продолжении рабочего, проверить снятие подписок и отмену. В штатном пути есть задержки 500 и 1000 мс. Пропуск только первого события при получении второго не вызывает этот сбой.

### V01-30 · При отказе записи удалённые серверы без предупреждения возвращаются после перезапуска.

[FreeConfigsPageViewModel.Saved.cs:145](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/FreeConfigs/FreeConfigsPageViewModel.Saved.cs#L145-L159)

Saved.cs:328-345 меняет список до записи. Даже при запрете замены читаемого старого файла FreeConfigCache.cs:163-172 только журналирует отказ, SaveSavedConfigsToCache:145-159 не узнаёт о сбое. При новом открытии Saved.cs:20-25 возвращает старые записи в пределах срока хранения.

Передавать результат записи, при отказе восстановить список либо явно отметить несохранённое изменение и дать повторить. Проверить удаление одной и всех записей, отказ при замене и повторное открытие после успешной записи.

### S04-01 · Оценка недоступности двух путей переносится между сетями.

[DualStackMonitor.cs:14](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/DualStackMonitor.cs#L14-L17)

DualStackMonitor.cs:143-152 создаёт пары один раз и при смене сети сбрасывает только общий флаг. Два отказа на разных сетях суммируются на 61. Для выбранной категории с парой proxy HealthMonitor.cs:443-448 может запросить замену. При ручном выборе эта ветка закрыта.

Привязать счётчики и публикацию к поколению сети. Проверить по одному отказу до и после переключения и смену сети между строками 178 и 180.

### S04-10 · Объявленный пятисекундный предел установки и снятия DNS-правил не ограничивает уже начатую работу.

[FirewallManager.cs:552](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FirewallManager.cs#L552-L557)

Известная запись OPEN-DEFECTS.md:582. После старта Task.Run его токен не попадает в ProcessRunner.RunAsync. Семь добавлений либо девять удалений по секунде превысят пять секунд. WindowsDnsHardening.cs:170 ограничивает только ожидание очереди при выходе.

Задать единый срок, передавать остаток и отмену исполнителю. Проверить задержки, частично применённые правила и порядок снятия. Для зависшего вызова COM отдельно учитывать незавершённую работу.

### S04-14 · При успешной загрузке общего списка пропускаются все пользовательские источники.

[FreeConfigAggregator.cs:42](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigAggregator.cs#L42) [FreeConfigSources.cs:9](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigSources.cs#L9-L14)

MainWindowViewModel.cs:576 передаёт настройки, FreeConfigsPageViewModel.cs:145-148 использует GetAll. При 1001 записи ранний возврат обходит user_free_sources из YAML, при 1000 адреса опрашиваются. Это нарушает решение 9 в FC-public-configs.md. Для Android предусмотрен только общий список.

Объединять общий список с включёнными пользовательскими источниками. Проверить 1000 и 1001 запись, отключённый адрес, сохранённые настройки и недоступный общий список.

### S04-15 · Разные профили могут исчезать при чтении отдельных источников.

[FreeConfigAggregator.cs:109](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigAggregator.cs#L109-L111) [FreeConfigFetcher.cs:95](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigFetcher.cs#L95)

В ServerUriParser.cs:218,266 регистр пароля Hysteria2 сохраняется. Внутри источника FreeConfigFetcher.cs:95 его игнорирует, между источниками BuildId на 241 меняет регистр и не учитывает транспорт. Проверка точной ссылки при объединении с кэшем выполняется уже после отбрасывания записей.

Различать параметры соединения и регистр чувствительных полей. Проверить две записи внутри источника и в разных источниках. Сохранить совместимость старых идентификаторов и защиту от переноса проверки между разными ссылками.

### S04-16 · Кэш перезаписывает свежие сведения о стране и адресе пустыми или устаревшими значениями.

[FreeConfigAggregator.cs:116](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigAggregator.cs#L116-L124)

FreeConfigPoolFetcher.cs:213-214 получает страну и IP, при запасном пути их определяет EnrichAsync. При том же идентификаторе и ссылке MergeWithCache на 148-149 заменяет даже свежую страну пустой. Фильтр FreeConfigsPageViewModel.cs:150-163 пропустит такой сервер.

Оставить свежие значения. Дополнять из кэша только при совместимом адресе. Проверить новую страну RU при пустой старой, смену IP домена и сохранение истории проверок.

### S04-18 · Один null в списке кэша срывает загрузку всех сохранённых профилей.

[FreeConfigCache.cs:74](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigCache.cs#L74-L76)

AppJsonContext.cs:29 допускает null в списке ссылочных элементов. На FreeConfigCache.cs:99 проверяется только сам список. Нормализация падает на 117 для схемы 1 и на 131 для схемы 2. Повторное чтение это не устраняет, а EnsureCacheLoaded уже выставил флаг.

Пропускать повреждённые элементы до нормализации. Проверить оба способа чтения, сохранность исправных записей и обязательную повторную проверку старой схемы.

### S04-19 · При ошибке замены кэша остаётся временная копия профилей.

[FreeConfigCache.cs:150](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigCache.cs#L150-L171)

После успешной сериализации и отказа File.Move на FreeConfigCache.cs:163 остаётся уникальный временный файл с RawUri. Save поглощает ошибку, поэтому FreeConfigFeature.cs:114-120 сообщает об обновлении. Закрытый каталог на Unix уменьшает риск разглашения, но файл не удаляет.

Создавать файл с ограниченными правами, в finally удалять только свою копию. Проверить отказ замены с сохранением старого файла и передачу неуспеха вызывающему коду без разрыва контракта Save.

### S04-22 · Отмена поиска страны не всегда отменяет загрузку списка.

[FreeConfigAggregator.cs:120](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigAggregator.cs#L120-L124) [FreeConfigGeoIp.cs:65](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigGeoIp.cs#L65-L81)

FreeConfigGeoIp.cs:79 поглощает отмену последнего DNS-запроса. Отмену QueryBatchAsync ловит FreeConfigAggregator.cs:121. Экран повторно проверяет токен, но Headless в FreeConfigFeature.cs:93-120 может сохранить результат. ProtocolDispatcher.cs:107-109 тогда вернёт успех по free.refresh.

Передавать отмену вызывающего кода на обоих уровнях, отличать её от таймаута. Проверить отмену при последнем имени и последней партии, отсутствие записи и успешного ответа после неё.

### S04-23 · При переполнении кэша теряются страны уже обработанных серверов текущей загрузки.

[FreeConfigGeoIp.cs:111](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigGeoIp.cs#L111-L118)

FreeConfigGeoIp.cs:115 исключает известные адреса из запроса. При 20000 значений первый новый успешный ответ очищает словарь на 189-191, и строка 133 не находит старую страну. Это возможно за один вызов. При наличии локальной базы действует отдельная ветка 99-108.

Фиксировать результаты текущего запроса независимо от вытеснения общего кэша. Проверить один известный и один новый адрес на границе, несколько партий и локальную базу.

### S04-26 · Ответ 304 не гарантирует наличие соответствующего списка в локальном кэше.

[FreeConfigPoolFetcher.cs:32](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigPoolFetcher.cs#L32-L34)

После повторных сбоев MainActivity.cs:181-183,1466 удаляет pool.json без файлов ETag. При 304 на FreeConfigPoolFetcher.cs:55,158-161 возвращается null, а AndroidFreeConfigsOrchestrator.cs:93-97 завершает поиск. Два ETag также делят один файл данных.

Привязать валидатор к проверенной копии. После 304 без пригодных данных повторить запрос один раз без условия. Проверить восстановление Android, пустой список и смену gzip на обычный JSON.

### S04-27 · Таймаут получения общего списка либо отменяет весь поиск, либо не ограничивает чтение тела.

[FreeConfigPoolFetcher.cs:37](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigPoolFetcher.cs#L37)

HttpClient.Timeout ограничивает SendAsync с ResponseHeadersRead только до заголовков. При задержке заголовков FreeConfigPoolFetcher.cs:124 передаёт таймаут как отмену и пропускает резервную загрузку. Затем ReadAsync на 141 получает лишь внешний токен. AndroidFreeConfigsOrchestrator.cs:200 считает такой таймаут отменой.

Ограничить всю попытку до конца тела. Отличать отмену владельца от таймаута. Проверить зависание до и после заголовков, запасной JSON и локальную копию.

### S04-28 · Предел входного размера зависит от наличия заголовка длины.

[FreeConfigPoolFetcher.cs:16](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigPoolFetcher.cs#L16-L17)

FreeConfigPoolFetcher.cs:89 применяет 32 МиБ к обоим форматам только при объявленной длине. Обычный JSON в 40 МиБ без неё попадает под предел 128 МиБ. Для gzip счётчик на 141-147 видит только распакованные байты. Ограничение на выходе реально действует.

Раздельно задать предел входного потока и распакованных данных. Проверить одинаковый ответ с длиной и без неё в обоих форматах, в том числе на самой границе.

### S04-29 · Одновременные загрузки используют и удаляют один временный файл.

[FreeConfigPoolFetcher.cs:96](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigPoolFetcher.cs#L96-L107)

На Linux два сеанса Headless с --stdio и одним явным --data-dir без файла блокировки допустимы по Program.cs:109-116,147-159 и UnixSocketSecurity.cs:36-42. После закрытия потока на FreeConfigPoolFetcher.cs:103 второй вызов может перезаписать общий pool.json.tmp до чтения на 106. Оба удаляют его в finally.

Использовать уникальные временные файлы и согласовать запись данных с ETag. Проверить два обновления с паузой после записи одного. Блокировка службы и ограничение одного запроса на сеанс этот случай не закрывают.

### S04-36 · Живой процесс с повторно выданным номером выдаётся за работающий VPN или владельца блокировки.

[HealthCheck.cs:256](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/HealthCheck.cs#L256-L277)

На Windows StartCommand.cs:238-249 сохраняет PID, путь и время запуска, но HealthCheck.cs:271-273 доверяет и чужому процессу с повторно выданным PID. Отдельная перепись на 332 это не исправляет. LockFile.cs:39-49 пишет PID до захвата. При FileShare.None на Windows прочитать как раз удерживаемый файл обычно нельзя.

Сопоставить путь и время как в ProcessOwnership.IsSameProcessIdentity. Для старого формата сообщать только о живом PID. Проверить оставшийся после сбоя файл, отказ чтения и отпускание блокировки. Время записи блокировки не равно времени запуска.

### S04-38 · Повреждённая структура текущей конфигурации прерывает диагностику вместо выдачи отчёта.

[HealthCheck.cs:397](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/HealthCheck.cs#L397)

Даже без журнала при корневом массиве либо null в outbounds вызов TryGetProperty на HealthCheck.cs:494,500 выбросит InvalidOperationException. На 388 обработчик ошибок чтения уже не действует. DiagnosticsExporter.cs:155-159 оставит архив без отчёта проверки. ProblemDetector.cs:60-66 тоже прерывается при непустом журнале и таком JSON.

Проверять тип корня и элементов в обоих разборах. Сверить смешанный массив, ошибку структуры без потери остального отчёта и фоновую проверку. Тест с оборванным JSON покрывает другое исключение.

### S04-39 · Диагностика смешивает похожие адреса и пропускает таймауты IPv6.

[HealthCheck.cs:572](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/HealthCheck.cs#L572-L575)

HealthCheck.cs:598 ищет совпадение во всей строке. Для одного узла порт 443 совпадёт с 4430 и даже с адресом назначения перед dial tcp. NativeTransportUriParser.cs:39-48 сохраняет IPv6 без скобок, так что строка на 575 не совпадёт с записью в скобках. ProblemDetector.cs:63-66 использует тот же счётчик для текущего сеанса.

Сравнивать полные адрес и порт после dial tcp. Проверить соседние порты, адрес назначения в той же строке, IPv6 с разным написанием и три совпадения после последнего запуска.

### S04-40 · Ошибка запроса службы Windows считается подтверждением её отсутствия.

[HealthCheck.cs:759](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/HealthCheck.cs#L759-L762)

Проверка вызывается только на Windows через HealthCheck.cs:349-352. После завершившегося sc query код отказа 5 попадает на 759-762 и даёт тот же Ok, что 1060. WindowsServiceRegistration.cs:41-46 различает отсутствие и прочие ошибки. Таймаут обработан раньше.

Различать отсутствие, отказ и неизвестное состояние. Проверить 5, 1060, успешный запрос, таймаут и невозможность запуска. Не делать вывода о владельце по ошибке.

### S04-46 · При запуске старой конфигурации монитор запоминает сканирование и проверяет документ от новой попытки.

[HealthMonitor.cs:721](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/HealthMonitor.cs#L721-L722)

Через 12 часов оценка сервера устаревает. В режиме автовыбора его метка может вернуться в новый документ по ServerHealthStore.cs:28,142 и ConfigGenerator.Outbounds.cs:36-37,230-240. При сбое второго сканирования TryRestart берёт старый файл, а HealthMonitor.cs:777,944 требует новую метку и не подтверждает замену в Headless.

При резервном запуске сверять метки с фактическим документом. Проверить возврат ранее исключённого сервера. Смена только списка программ метки не меняет, а на 1062-1079 монитор намеренно хранит и ещё не применённые имена. Не отбрасывать их без проверки.

### H02-01 · В Windows принимается путь к каталогу данных, зависящий от текущей папки

[Program.cs:35](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Program.cs#L35-L39)

Program.cs:51-52 требует Linux лишь для --service и --attach. В Windows режим --stdio пропускает C:profiles и \profiles через IsPathRooted. На 112 и в ConfigStorage.cs:87 результат зависит от текущего каталога или диска, вопреки README.md:57.

Проверять IsPathFullyQualified до изменения AppPaths. Сверить оба неполных пути, полный путь диска и UNC из разных рабочих каталогов.

### H02-29 · Клиент подключения возвращает код успеха после ошибки пересылки

[UnixSocketClient.cs:19](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Protocol/UnixSocketClient.cs#L19-L28)

В UnixSocketClient.cs:21-28 завершение CopyToAsync с ошибкой, например при заполнении диска с перенаправленным выводом и открытом вводе, даёт тот же код 0, что и EOF. WhenAny не передаёт исключение первой завершившейся задачи. Program.cs:106 возвращает этот код.

Разобрать исход завершившейся передачи и вернуть ошибку при сбое. Не ждать блокирующий ввод, наблюдать вторую задачу, оставить EOF и штатную отмену успешными. Сверить оба направления и отказ второго контроллера.

### H02-34 · Отказ проверки после замены файла может оставить новые настройки без применения

[RouterBackend.cs:471](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/RouterBackend.cs#L471-L481) [ConfigStorage.cs:211](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Storage/ConfigStorage.cs#L211-L240)

ConfigStorage.cs:213 уже заменил YAML, когда на 219-232 возможен отказ изменения или чтения прав, например из-за ошибки ввода-вывода. Очистка на 251 удаляет только временный файл. Исключение из RouterBackend.cs:471 возникает до блока отката.

Различать отказ до и после переименования. Смоделировать ошибку проверки прав после записи, проверить содержимое, кэш и применённый режим. Восстанавливать лишь свою версию с сохранением строгих прав.

### H02-37 · После временной недоступности окружения обычное повторное подключение блокируется

[RouterBackend.cs:181](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/RouterBackend.cs#L181-L183) [RouterSession.cs:192](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/RouterSession.cs#L192-L194)

LinuxOwnershipGuard.cs:85-88 может вернуть Unavailable при повреждённой записи владельца. После её исправления RouterSession.cs:192-194 всё ещё исключает это состояние, на 323 повторный запуск снова отклоняется. RouterBackend.cs:375 отклоняет и автоматический запуск.

Повторно проверять окружение из unavailable только без собственного сеанса. Проверить отказ, восстановление и запуск без перезапуска службы. Сохранить отказ при чужом владельце. Явный disconnect сейчас сбрасывает состояние на 606.

### H02-38 · Отмена завершившегося запуска может сорвать освобождение сеанса

[RouterSession.cs:339](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/RouterSession.cs#L339-L340)

У using на RouterSession.cs:339 срок заканчивается при выходе из try до очистки поля в finally на 450. Параллельный Cancel на 595 или 684 может увидеть уже освобождённый источник. На 748 обработка пропускает отписку и остановку, а на 676 повтор закрытия отклонён.

Согласовать снятие ссылки и освобождение, локально обработать ObjectDisposedException при отмене. Проверить совмещение конца запуска с отключением и освобождением, в том числе фактическую остановку и отписку.

### H02-47 · Запоздалый отказ восстановления может сменить успешное отключение на ошибку

[RouterSession.cs:912](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/RouterSession.cs#L912-L939)

После перехода на резервный сервер StartupPipeline.cs:319,954,1006 уведомляет из отдельной задачи. Если процесс пропал после RouterSession.cs:866, проверка может отказать. Между 931 и 939 отключение успевает завершиться на 640, а проверка на 1022 защищает лишь connected.

Фиксировать результат проверки и состояние вместе под блокировкой, уведомлять снаружи. Задержать отказ после проверки флагов, завершить отключение и убедиться, что поздний connect_failed не меняет disconnected.

### H02-55 · После повторного импорта с другим регистром удаление оставляет последний файл на диске

[CustomConfigStorage.cs:85](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Storage/CustomConfigStorage.cs#L85)

На файловой системе Linux с учётом регистра GetProgramDataPath в CustomConfigInjector.Compat.cs:183-187 даёт разные файлы Home и home. CustomConfigFeature.cs:86-90 сохраняет имя Home с новым путём. При удалении CustomConfigStorage.cs:181-186 выводит путь из старого имени. ForgetAcceptedImport удаляет иную копию.

До записи повторно использовать согласованное имя управляемого файла. Проверить импорт Home, затем home и удаление с повторным открытием каталога. Учесть общие ссылки и не удалять произвольный путь из настроек.

### S07-06 · Недопустимое число соединений TurnRelay заменяется значением по умолчанию.

[SingBoxJsonSubscription.cs:693](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxJsonSubscription.cs#L693)

Если остальные поля допустимы, при connections 1.5 или 2147483648 Int возвращает null, в 693 нет отказа, а 700 принимает Number. В 739–740,763 записывается 2, поэтому строгая проверка TurnRelayUriParser.cs:85–95 уже не видит ошибку.

В CanChainTurnRelay проверить каждое явно заданное значение по типу Number, TryGetInt32 и диапазону 0–60. Проверить цепочку при отсутствии поля, нуле, 1, 60, 61, дроби, переполнении и дубле.

### S07-10 · Подтверждение применения пропускает транспорт DNSTT.

[ConfigGenerator.Outbounds.cs:15](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConfigGenerator.Outbounds.cs#L15-L18) [SingBoxManager.HotReload.cs:47](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxManager.HotReload.cs#L47-L52)

В поставляемом sing-box-vpnctl 1.14.10-vpnctl.2 (fb52f9a0) protocol/dnstt/outbound.go:98 сохраняет тег, experimental/clashapi/proxies.go:93–100,128–138 возвращает его в /proxies. HotReload.cs:137,171–173 принимает один proxy, хотя BuildDnsttProxyPair объявил ещё dnstt-transport.

Учитывать тип dnstt при сборе ожидаемых тегов. Проверить, что один SSH не подтверждает замену, оба тега подтверждают. Наличие тегов само по себе не доказывает передачу трафика.

### S07-16 · Быстро завершившийся процесс может быть объявлен запущенным.

[ProcessRunner.cs:101](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ProcessRunner.cs#L101-L108) [SingBoxManager.Lifecycle.cs:837](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxManager.Lifecycle.cs#L837-L848)

ProcessRunner.cs:94,106–108,158,182–209,262 может передать stderr и выход до возврата из Start. Подписка в Lifecycle.cs:861–878 запаздывает, затем 880–884 публикуют Running и Started. Блокировка RecordExit не восстановит пропущенное событие. При перезапуске есть поздняя проверка в 644–648, при старте — в StartupPipeline.cs:904–913.

Подключить наблюдение до Begin, согласовать один переход при мгновенном выходе. Проверить раннюю ошибку и отсутствие повторного события. Учитывать поздний обратный вызов по умолчанию в IProcessRunner.cs:13–18 и отдельную идентичность запуска macOS.

### S07-26 · Одновременные включение и выключение могут потерять уведомление о смене режима.

[SplitTunnelDriverManager.cs:121](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SplitTunnelDriverManager.cs#L121-L140)

Повтор из MainWindowViewModel.Connection.cs:167–193 через VpnEngine.TrueSplit.cs:61–62 проходит без блокировки сеанса и может пересечься с VpnEngine.cs:1144. Если оба вызова запомнили false в Manager.cs:121,148, включение успеет сообщить true в 140, а выключение в 151 сравнит false с прежним false и пропустит событие в 155.

Снимать оба состояния и порядок переходов под семафором, доставлять события по очереди снаружи. Проверить перекрытие операций и повторный вход подписчика, включая вызов под семафором в NetChange.cs:84–88. Отдельные сообщения интерфейсу могут скрыть пропуск.

### S07-31 · После превышения срока остановки потока закреплённый буфер остаётся занятым.

[SplitTunnelDriverManager.Pump.cs:39](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SplitTunnelDriverManager.Pump.cs#L39-L66)

После последнего неудачного Join в Pump.cs:48–57 основной GCHandle из 31 остаётся закреплённым. В 105 освобождается лишь временный ovH. Исправление 3cac6f43 помогает при следующем запуске, которого после Dispose может не быть. Удержание до завершения ввода необходимо.

Освобождать буфер и событие один раз после завершения ввода конкретного потока. Не ждать семафор из потока во время Join под тем же семафором. Проверить поздний выход после последнего Dispose и повторный старт. Утечку отличать от ошибки индикации S07-30.

### S07-32 · Очистка при старте может сбросить устройство другой установки.

[SplitTunnelDriverManager.Service.cs:13](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SplitTunnelDriverManager.Service.cs#L13-L32) [VpnEngine.cs:405](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/VpnEngine.cs#L405-L409)

Резерв в VpnEngine.cs:407–409 относится к семафору VPNRouter (TunOwnershipLock.cs:16,108). Если после аварии другого клиента общее устройство доступно и состояние выше Started, Service.cs:21–29 посылает RESET без сверки пути. Занятый эксклюзивный дескриптор препятствует открытию в Device.cs:19–28.

Проверять владельца загруженного драйвера и путь службы до сброса. При неопределённости пропускать. Сравнить свой остаток после аварии, постороннюю службу и отказ открытия. Доказан выбор команды при этих условиях. Сохранение состояния после закрытия и действие RESET зависят от драйвера.

### S07-33 · При одновременном создании службы проверка принадлежности пропускается.

[SplitTunnelDriverManager.Service.cs:82](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SplitTunnelDriverManager.Service.cs#L82-L106)

OpenService вернул 1060, другая установка создала службу, CreateService вернул 1073. После успешного открытия в Service.cs:142 вызов 159,166 запрашивает запуск без проверки 97–106. Предыдущий поиск работающих драйверов не защищает от новой службы, а Protocol.cs:420–421 исключает одноимённую.

Сверять путь у повторно открытой службы тем же способом на том же дескрипторе. Проверить отказ при чужом и неизвестном пути, перенос своей установки, исчезновение службы и однократное закрытие. Успех запуска системой не гарантирован.

### S07-36 · У подуровней сетевого фильтра нет раздельного учёта создания и владения.

[SplitTunnelDriverManager.Wfp.cs:22](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SplitTunnelDriverManager.Wfp.cs#L22-L29)

Wfp.cs:15 открывает обычный сеанс WFP. Закрытие сеанса не откатывает первое добавление, если второе не удалось, а 53 пропускает очистку. Код FWP_E_ALREADY_EXISTS в 40–46 приравнен к созданию. Строки 59–63 запрашивают удаление обоих объектов и теряют признак даже при ошибке.

Различать созданные, найденные и оставшиеся после отказа объекты по каждому ключу. Откатывать только свои добавления. Проверить частичный отказ, повтор, уже занятый объект и отказ удаления. Фактическое удаление зависит от прав и использования.

### P02-20 · При ручной временной маске работающая служба может пережить замену файлов.

[vpnrouter-headless.install:29](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/vpnrouter-headless.install#L29-L35)

По systemctl(1) маска без --now запрещает старт, но не обязана останавливать процесс. В vpnrouter-headless.install:32-33 пропущена и остановка. OPEN-DEFECTS.md:798 защищает маску, test_user_service_upgrade.py:24-28 моделирует её только для неактивной службы.

При обновлении и удалении остановить действующую службу под чужой маской и подтвердить остановку. Не присваивать эту маску установщику, не снимать её и не запускать службу.

### P02-21 · Ошибка назначения прав при обновлении может скрыться за успешным возобновлением службы.

[vpnrouter-headless.install:72](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/vpnrouter-headless.install#L72-L79)

При обычном вызове libalpm в Bash без errexit отказ setcap в post_upgrade на 77-78 перекрывается успехом _vpnrouter_resume даже без служб. SingBoxRuntimePolicy.cs:397-403 отклонит файл без CAP_NET_ADMIN. В test_user_service_upgrade.py:17,30 включён errexit и setcap успешен.

Явно вернуть ошибку назначения прав до запуска, сохранить состояние для повторной попытки и объяснить восстановление. Проверить отказ без errexit и последующее успешное обновление.

### P02-22 · Сбой перезапуска оставляет старую запись, которая на следующем обновлении может снять уже пользовательскую маску.

[vpnrouter-headless.install:49](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/vpnrouter-headless.install#L49-L60)

В vpnrouter-headless.install:52-60 успешный unmask и отказ start оставляют маркер при успешном результате функции. До перезагрузки новая ручная маска при следующем обновлении обойдёт проверку на 29 и будет снята на 52.

Разделить владение маской и повтор запуска. Сохранить восстановление после неудачного unmask и старых пустых маркеров по test_user_service_upgrade.py:63-67. Проверить новую ручную маску между попытками.

### P02-31 · Удаление DEB может завершить процессы независимой установки.

[postrm:7](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/linux/postrm#L7-L10)

При remove или purge по postrm:6-10 достаточно совпадения pkill -f в аргументах постороннего процесса. Возможна потеря связи. DEB ставится в /opt по build-linux.yml:145-155. OPEN-DEFECTS.md:937 и тест на 553-556 закрепили два префикса без проверки принадлежности.

До удаления проверять принадлежность процесса этому пакету и его идентичность. Обновить LinuxPostrm_ScopesProcessTermination_NoBarePkill. Проверить отдельную ручную копию, посторонний аргумент и повторный purge.

### P02-32 · Ярлык из архива tar.gz не запускает программу после рекомендированного копирования в меню.

[vpnrouter.desktop:5](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/linux/vpnrouter.desktop#L5)

В README.txt:16-19 копируется ярлык с Exec=VPNRouter.sh %U. Для распаковки вне PATH меню не найдёт команду. build-linux.yml:211-212 оставляет её как есть, а на 109-110 и 178 меняет для AppImage и DEB. Автозапуск создаёт другой файл.

При установке ярлыка для архива подставить абсолютный путь с экранированием по правилам Desktop Entry. Сохранить %U. Проверить каталог с пробелом вне PATH и прямой запуск.

### P02-33 · При сбое ручного обновления Linux рабочая установка остаётся частично заменённой.

[vpnrouter-update-helper:57](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/linux/vpnrouter-update-helper#L57)

Для разрешённой установки вне dpkg помощник на 57 копирует поверх действующих файлов. При исчерпании места возможна смесь версий, при ошибке setcap на 64-66 замена уже произошла. UpdateChecker.Apply.cs:232-249 сообщает об ошибке без отката.

Подготовить и проверить отдельный комплект на том же разделе, сохранить прежний до успешной замены. Проверить сбои копирования и прав, повтор операции и запрет для dpkg. Учесть проверки LinuxInstallerUpdateTests.cs:34-54.

### P02-34 · Неполное обновление с одной DLL может считаться успешно установленным без программы запуска.

[vpnrouter-update-helper:40](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/linux/vpnrouter-update-helper#L40-L43)

При двух аргументах и разрешённой цели одной DLL достаточно для vpnrouter-update-helper:40-43,59-62,70. Успех ограничен помощником. При отсутствии старой программы перезапуск на UpdateChecker.Apply.cs:314 откажет, что может обнаружить проверка на 287-290. Штатный архив полон.

До копирования согласовать состав с реально выбранным запуском. Проверить неполную поставку с прежним файлом и без него. Учитывать примеры только с DLL в UpdateCheckerStagingTests.cs:23 и проверку архива на этапе подготовки.

### H01-33 · Выбранный профиль с запятой в имени распадается на два других профиля

[ProfileFeature.cs:38](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Features/ProfileFeature.cs#L38-L47)

ProfileFeature.cs:208–213,311–314 принимает локальный JSON с именем «А,Б». На 88–98 один такой выбор сохраняется как пара «А» и «Б». На 38–47 меняются отметки, а StartupPipeline.cs:545–558 объединяет другие правила либо отклоняет запуск без совпадений.

Пока active_profile хранится строкой, исключить неоднозначные имена при выдаче и выборе либо ввести совместимое хранение. Проверить один профиль, два отдельных, старые настройки и запуск.

**H01-34** [LinuxRunningApps.cs:183](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Features/LinuxRunningApps.cs#L183)

LinuxRunningApps.cs:183,235–236 обрабатывает вторую из двух обратных косых черт вместе с n до разбора пары. Вместо черты и буквы получаются черта и перенос. Match на 93–96 передаёт результат в displayName, имя процесса сохраняется.

Разбирать экранирование за один проход. Сравнить одиночную и удвоенную черту перед n, s, t и r, обычную строку и фильтр путей значка.

### T03-19 · На Linux путь с пробелом портит команду автозапуска.

[AutostartHelper.cs:37](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Platform/AutostartHelper.cs#L37-L39)

Через NetworkPage.axaml:2027 и MainWindowViewModel.Settings.cs:505–513 путь процесса попадает в Enable. AutostartHelper.cs:204,213 вставляет его без кавычек в Exec. Пробел в каталоге разделит аргументы. На 128–129 та же ошибочная строка считается актуальной.

Кодировать путь как один аргумент Desktop Entry отдельно от --minimized. В изолированном XDG_CONFIG_HOME сверить разбор пути с пробелом, кавычкой и процентом и повторную сверку без записи.

### T03-21 · Тест выключенного автозапуска способен изменить настоящую запись пользователя.

[AutostartHelperShapeTests.cs:10](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AutostartHelperShapeTests.cs#L10-L14)

AutostartHelperShapeTests.cs:10–14 пропускает включённый автозапуск. Если после проверки приложение вызовет Enable на Linux, EnsureCurrentPath на AutostartHelper.cs:125–131 увидит новую запись и заменит путь тестовым до падения Assert.False. TestEnvironmentSafety.cs:26 не меняет XDG_CONFIG_HOME.

Изолировать файлы и реестр. Проверить отключённое состояние и случай появления записи с другим путём. Для пустого ввода сравнить содержимое. Без одновременной записи описанной перезаписи нет.

### T03-24 · Импорт AmneziaWG превращает недопустимое число пакетов в ноль до проверки.

[ServerUriParser.cs:332](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ServerUriParser.cs#L332-L337)

На ServerUriParser.cs:332–336,415,544–546 у Jc=-1 нет начальных цифр, а 2147483648 не помещается в int. В обоих форматах получается допустимый ноль до FindLimitViolation на 428,566. ConfigGenerator.OutboundBuilders.cs:342 получает этот ноль.

Различать отсутствие и ошибку, разбирать Jc, Jmin и Jmax целиком. Не менять остальные вызовы ParseMbps без проверки. Для ссылки и файла проверить пропуск, −1, 0, 128, 129, переполнение и хвост после числа.

## Низкий риск

### S01-20 · Оборванное сообщение журнала может попасть в статистику ошибок.

[ClashLogStream.cs:161](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ClashLogStream.cs#L161-L173)

При включённой телеметрии завершённое сообщение WebSocket с распознаваемой строкой payload без закрывающей скобки объекта принимается на ClashLogStream.cs:211. Маркер RelayFail ведёт к счётчику ошибок (ConnectionHealthState.cs:111). Разрыв до EndOfMessage или превышение лимита этот путь не проходят.

До записи события проверить конец объекта и отсутствие лишних данных. На входе HandleMessageUtf8 сравнить корректное сообщение, пропущенную скобку и посторонний хвост. Проверить, что счётчики меняются только в первом случае.

### T01-03 · Тест импорта сохраняет фиктивные серверы для других тестов и оставляет обе модели окна открытыми.

[AddServerDuplicateDetectionTests.cs:35](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AddServerDuplicateDetectionTests.cs#L35)

После успешного импорта MainWindowViewModel.ServerList.cs:117-121 вызывает сохранение. MainWindowViewModel.Settings.cs:1055-1059,1202-1205 переносит строки в общий файл через RealSettingsStore. TestEnvironmentSafety.cs:13-34 изолирует процесс. Следующая модель может прочесть их даже при последовательном запуске. Обе модели остаются без Dispose.

Обе модели создавать через using с отдельным Fakes.InMemorySettingsStore. Сохранить восстановление OverrideXhttp и все ожидания. Проверить исходный список до и после импорта. Для проверки файлов отдельно изолировать каталог, поскольку BackupConfigFile всё ещё вызывается.

### T01-13 · На загруженном исполнителе тест таймаута может не дождаться начала активации.

[NativeEngineSlotTest.java:5](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/Android/NativeEngineSlotTest.java#L5-L6)

NativeEngineSlot.java:23-39,64-82,94-103 допускает отмену до activate. Если рабочий поток не запустился за 500 мс, awaitReady вызывает cancel. Тогда первая проверка stop может исключить активацию. Защёлка на строке 74 не сработает и за пять секунд. Частота неизвестна.

Начать сеанс через begin, дождаться activating и проверить TimeoutException от awaitReady при заблокированном finishStart. Убрать два лишних импорта. Сохранить проверки занятости, позднего закрытия и start на строках 90 и 102.

### A01-10 · После закрытия предложения или повтора загрузки проверенные APK накапливаются в кэше.

[AndroidApp.AutoUpdate.cs:233](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.AutoUpdate.cs#L233-L235)

GitHub. После успешного TryStage и отказа от установки кнопка «Позже» вызывает AndroidUpdateSession.Dismiss, который сбрасывает только ссылку. Повтор после ошибки запуска обнуляет путь. AndroidUpdatePackage.cs:16–19 создаёт каждый раз новый файл.

Чистить оставленные файлы при замене предложения, закрытии и повторе. Не удалять файл, пока его может читать установщик. Проверить несколько циклов без расчёта на очистку ОС.

### A01-23 · В сохранённых конфигурациях заголовки задержки и транспорта сдвинуты относительно значений.

[AndroidApp.FreeConfigs.cs:215](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.FreeConfigs.cs#L215)

Заголовки обеих вкладок в BuildFcListHeader заканчиваются столбцами шириной 72 и 68. В сохранённой строке после них отведено ещё 48 под удаление (AndroidApp.FreeConfigs.cs:760–762,795). При той же ширине строки это сдвигает значения влево.

Зарезервировать место для удаления в заголовке сохранённых. Сверить также отступы строки и рамки на узком и широком экране.

### A01-30 · Первый таймер скрывает повторное уведомление с таким же текстом раньше срока.

[AndroidApp.Notifications.cs:326](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.Notifications.cs#L326-L338)

Дважды нажать добавление с тем же неверным адресом подписки (AndroidApp.SubscribePage.cs:1004–1012). Оба вызова ставят задержку 3000 мс. Через 3 с от первого вызова сравнение текста на строке 334 скрывает и более новое сообщение.

Перезапускать один таймер либо проверять номер показа. Проверить одинаковые сообщения подряд и последовательность А, Б, А.

### A01-31 · Просмотр журнала может показать пустое состояние для непустого файла.

[AndroidApp.Notifications.cs:253](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.Notifications.cs#L253-L269)

В LoadLogContent при размере свыше 50 000 байт ReadLine безусловно отбрасывает первую строку хвоста. Если позиция попала сразу после перевода строки, теряется целая запись. Если до конца одна строка, ShowLogEmptyState ошибочно сообщает о пустом журнале.

Проверить границу строки и UTF-8. При единственной длинной записи показывать ограниченный конец с пометкой. Сверить размеры на границе и оба варианта переноса строк.

### A01-37 · После установки и снятия флажков строки и счётчики разделов приложений остаются в прежних группах.

[AndroidApp.PerAppFilter.cs:183](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.PerAppFilter.cs#L183-L206)

AndroidAppPickerDraft.SetChecked меняет набор пакетов. BuildPickerSectionHeader записывает число как разовый текст. После отметки уже найденного пакета меняются общий итог и числа категорий, но условие на AndroidApp.PerAppFilter.cs:312–314 не обновляет группы.

Обновлять положение строк и числа в разделах, сохраняя поиск, прокрутку и фокус. Сверить обе операции после окончания сканирования и отдельно пакет вне сканирования.

### A01-40 · На Android 6 предлагается включить неподдерживаемый постоянный VPN.

[AndroidApp.Permissions.cs:126](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.Permissions.cs#L126-L140)

На API 23 установка предусмотрена (VPNRouter.Android.csproj:21), AndroidSimpleHomeStateTests.cs:43 ожидает Unsupported, настройки скрывают эту опцию. При сохранённом флаге запроса по батарее AndroidApp.VpnLifecycle.cs:270–272 вызывает совет об Always-on VPN без проверки версии.

До установки флага показа проверить поддержку постоянного VPN. Сверить API 23 и 24+, включая случай уже выданного исключения из энергосбережения.

### A02-10 · Запоздалый счётчик затирает итог теста серверов

[AndroidApp.ServerList.cs:1164](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.ServerList.cs#L1164-L1187) [TcpTlsProbe.cs:427](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/TcpTlsProbe.cs#L427-L428)

VlessUriParser.cs:51 и ServerList.cs:618–641 допускают один выход с DetourVia. TcpTlsProbe.cs:427–428 пропускает его до первого ожидания. WhenAll уже завершён, и строка 1196 выводит итог до выполнения Post с 1184. Отложенный UpdateProgressText затирает итог.

Проверять владельца запуска и списка внутри отложенного действия, как на SubscribePage.cs:552–556. Проверить одни пропуски, смешанный список и быстрый повторный старт.

### A02-24 · Ручное добавление сервера сообщает, что распознан QR

[AndroidApp.QuickAdd.cs:321](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Android/AndroidApp.QuickAdd.cs#L321-L326) [Strings.SimpleMode.cs:92](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Localization/Strings.SimpleMode.cs#L92-L94)

После ручного ввода или вставки на QuickAdd.cs:326 сохранение на 398 вызывает показ сообщения на 409. Strings.SimpleMode.cs:92–94 утверждает, что распознан QR. Камеру открывает отдельная кнопка на 125–129. Для адреса подписки обработчик завершается раньше.

Для ручного добавления использовать нейтральный ButtonConnecting, как в QrScanApply.cs:198. Проверить набор, вставку, отказ сохранения и настоящий QR в обоих языках.

### T02-09 · Тест неверного порта зависит от переменной среды запускающего процесса.

[AppAutomationDriverTests.cs:21](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AppAutomationDriverTests.cs#L21-L26)

В AppAutomationDriver.cs:38–54 неверное значение аргумента не мешает прочитать допустимый порт из VPNROUTER_AUTOMATION_PORT. Конструктор и TestEnvironmentSafety окружение для порта не очищают. Тогда все четыре ожидания null на 57 ошибочны. На 61–81 проверяется только отсутствие аргумента.

Временно очистить переменную и восстановить в finally. Отдельно проверить неверный аргумент при заданном запасном порте. Сохранить последовательное выполнение тестов с общей средой.

### G01-04 · Проверка наличия компилятора Android не достигает каталога NDK

[android-leak-test.yml:55](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/android-leak-test.yml#L55-L62)

android-leak-test.yml:60 ограничивает глубину шестью. Для путей build_probes.py:49-68 нужно восемь уровней в ndk и семь в ndk-bundle. Даже с установленным NDK вызывается sdkmanager. Повторное скачивание из этого не следует.

Согласовать поиск с find_sdk_tools, включая переменные окружения NDK. Проверить оба штатных пути, внешний каталог и установку при отсутствии компилятора.

### G01-07 · Ответ с HTTP-ошибкой принимается за загруженную базу стран

[build-free-pool.yml:42](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/build-free-pool.yml#L42-L53)

В build-free-pool.yml:45 HTTP 404 с телом может завершить curl успешно. Program.cs:28-35 выбирает файл по наличию. В MmdbCountryLookup.cs:11-25 обработка ошибок охватывает поиск страны, но не открытие невалидной базы. Обновление обрывается до выгрузки.

Проверять статус HTTP и чтение временного файла до передачи агрегатору. Сравнить 404, HTML с кодом 200 и рабочую базу. При отказе сохранить прежний пул, не включать сетевой резерв молча.

### G01-09 · Контрольные строки ищутся как регулярные выражения с другим правилом регистра

[grep-placeholder-fingerprints.yml:26](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/grep-placeholder-fingerprints.yml#L26-L31)

В grep-placeholder-fingerprints.yml:31-39 первый grep трактует точки адреса как метасимволы и различает регистр. В PlaceholderDefense.cs:44-60,81-88 ключ и короткий идентификатор сравниваются без учёта регистра. Возможны и ложный запрет, и пропуск копии.

Искать константы буквально, для ключа и короткого идентификатора игнорировать регистр. Проверить другой разделитель между числами, смену регистра и разрешённые пути. Шаблон путей оставить регулярным.

### G01-13 · Инструкции ручной установки APT предполагают готовый каталог ключей

[publish-pages.yml:153](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/publish-pages.yml#L153-L158)

В publish-pages.yml:153-158,313-319 tee не создаёт родительский каталог. На системе без keyrings ручная запись ключа не удаётся, а следующая команда может оставить источник без ключа. Опубликованный install.sh:66-74 и README.md:18 каталог создают.

Добавить создание каталога в обе ручные инструкции, обеспечить доступ для чтения ключа и не добавлять источник при ошибке. Сверить чистую систему и повторную установку.

### G01-14 · Shell исполняет названия команд в пояснении к инструкции APT

[publish-pages.yml:306](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/publish-pages.yml#L306)

В publish-pages.yml:306,318 Bash выполняет подстановки в тексте до EOF, включая обратные кавычки в строке с #. Вызовы tee и gpg меняют печатаемую подсказку. Успех cat не подтверждает их успех. В HTML на строке 146 этой ошибки нет.

Заключить открывающий разделитель в одинарные кавычки. Проверить буквальный вывод названий команд, обратных кавычек и переносов без запуска этих команд. Веб-страница от этого шага не зависит.

### G01-16 · Ручной тест обновления Windows игнорирует заданную метку версии

[test-windows-update.yml:8](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/test-windows-update.yml#L8)

Обещание version_label в test-windows-update.yml:8 неверно. Строки 79-92,101,286 берут версию тега или исходника. В 1c7f600f:.github/workflows/test-windows-update.yml:100-105 поле намеренно оставили про запас. build.ps1:63-77 отвергает произвольную версию.

Исправить описание поля, сохранив совместимость ручного вызова. Не подменять версию пакетов. Проверить ветку и тег с пустым и произвольным значением, при расхождении явно сообщать выбранную версию.

### G02-06 · Сводка объявляет полный успех до последней проверки тега и состава релиза

[verify-release-integrity.yml:153](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/.github/workflows/verify-release-integrity.yml#L153-L160)

finish на verify-release-integrity.yml:153-160,317 пишет All checks passed в сводку. Даже отказ API на строке 326 оставляет этот текст при неуспешном задании. Смена идентификатора файла с тем же именем также прервёт сравнение на строке 344.

До финальной сверки сообщать лишь об успехе локальной проверки. Полный успех вывести после последнего diff. Обновить ReleaseIntegrityWorkflowTests.cs:301. При изменении снимка без доказанной порчи не отзывать выпуск.

### P01-04 · После установки предложено искать в меню другое имя.

[install.sh:88](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/apt-repo/install.sh#L88)

В packaging/linux/vpnrouter.desktop:3-4 меню получает Name=VPNRouter. Текст из install.sh:88 попадает лишь в Comment. В DEB меняют только Exec на build-linux.yml:177-178. Поиск по описанию работает не во всех меню.

Указать VPNRouter и сверить подсказку с отображаемым именем установленной записи. Проверить меню с поиском только по имени.

### P01-11 · Ошибка проверки минимальных прав оставляет изменённые права sing-box.

[installed_smoke.py:176](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/installed_smoke.py#L176-L183)

В installed_smoke.py:176-183 права уже сокращены, когда могут завершиться ошибкой snapshot или создание Backend. На 206 ошибка close также отменяет восстановление на 207. В arch-headless.yml:58,78-80 при ошибке повторная установка не выполнится.

Обернуть обе ветви внешним finally с восстановлением штатных прав. Закрывать процесс во внутреннем finally. Проверить сбои снимка, запуска и закрытия, включая --offline.

### P01-34 · В JSON-манифесте логические значения проходят как числа.

[staging_tools.py:746](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/staging_tools.py#L746)

В verify_manifest сравнение на 746 принимает JSON true за версию 1. На 780 bool проходит isinstance с int, а на 829 true совпадает с длиной 1, false с 0. Корректные хеши и режимы оставляют ошибку типа незамеченной.

Требовать именно int для обоих полей до сравнения. Проверить true и 1.0 как версию, true и false как размеры файлов из одного и нуля байтов. Целые 1 и 0 должны оставаться допустимыми размерами.

### P01-38 · Тест TUN прекращает ожидание после первых 200 мс тишины вместо отведённой секунды.

[super_strict_netns.py:98](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/super_strict_netns.py#L98-L104)

В expect_tunnel_packet на super_strict_netns.py:99-104 первый пустой select через 0,2 с сразу завершает while. Пакет через 0,3 с уже не будет прочитан. Оба вызова на 175,178 проверяют поступление после отправки. Фактические сбои CI по этой причине не установлены.

Вычислять остаток до общего срока в одну секунду, повторять опрос после пустого ответа и ограничивать ожидание остатком. Проверить пустой ответ с последующим пакетом, посторонний пакет и полную тишину.

### P01-52 · С оптимизацией Python проверка установленного пакета может сообщить об успехе без ключевых проверок.

[installed_smoke.py:111](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/installed_smoke.py#L111-L112)

При -O или PYTHONOPTIMIZE=1 в installed_smoke.py:117 исчезает сверка SHA, на 77-85,106-107 пропадают проверки ответов и на 65 сам wait. При успехе остальных вызовов --offline может сообщить об успехе на 180 с чужой ревизией. В arch-headless.yml:78 оптимизация явно не включена.

Отказать при sys.flags.optimize до запуска процессов и изменения установленных файлов. Вызов wait выполнять отдельно от assert. Проверить неверную ревизию в обычном режиме и ранний отказ при оптимизации. Это дефект проверки, экономии строк нет.

### S02-12 · Предварительная проверка принимает порт за пределами допустимого диапазона

[ConfigSanityCheck.cs:63](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConfigSanityCheck.cs#L63-L67)

Самостоятельный CheckBeforeStart принимает обычный VLESS с портом 65536 и остальными верными полями. StjNodeHelpers.AsInt:26-28 также сужает long до int. У VLESS в LeakProtection.cs:354 нет верхней границы. Выбор из подписки может отсечь порт раньше по SubscriptionServerPreference.cs:61.

Проверять диапазон 1–65535 до сужения числа. Сравнить 65535, 65536 и длинное число, которое после приведения даёт допустимый порт. Успешный запуск ядра из этого не следует.

### S02-21 · Разбор адреса назначения обрезает IPv6 на первом двоеточии

[ConnectionHealthClassifier.cs:147](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConnectionHealthClassifier.cs#L147-L164)

Для обращения к [2001:db8::1]:443 ExtractDestination:156-164 захватывает только [2001: и останавливается перед буквой d. Classify:90-91 публикует обрезанное Destination. ConnectionHealthState.cs:65 сохраняет лишь категорию, поэтому текущий счётчик от этого не меняется.

Разбирать заключённый в скобки адрес до закрывающей скобки, затем порт. Сравнить IPv6 с буквами и цифрами, IPv4 и домен по образцу ConnectionHealthClassifierTests.cs:44-50.

### S02-22 · Чужое соединение засчитывается как ошибка прокси по совпадению части адреса

[ConnectionHealthClassifier.cs:105](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConnectionHealthClassifier.cs#L105-L106)

ReferencesProxy:126-132 ищет подстроку. При закрытии без raw-read адрес с портом 443 совпадает и с портом 4430 того же узла. Тестовый потребитель передаёт набор на ConnectionHealthFixtureCountsTests.cs:26-31. У рабочего VpnEngine.cs:1284 он пуст.

Сравнивать целый адрес и порт, проверить отличающиеся префиксы IP и порты, сохранить преимущество LocalClose. Не приписывать ошибку штатной статистике без набора адресов.

### S02-29 · Недавняя успешная версия скрывает подтверждённую версию для восстановления

[ConnectionRollbackHistory.cs:483](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/ConnectionRollbackHistory.cs#L483-L488)

Публичный Evaluate:215 вызывает внутреннюю проверку, где на 483-488,507 выбирается наиболее свежая запись B до сравнения с доверенной A. После трёх сбоев и без иных сведений получается insufficient-history вопреки наличию A. SignedRecoveryManifest.cs:46 закрепляет 2.50.5, а эта версия ещё не вела историю успехов по плану восстановления от 24.11, строки 112-114.

Проверить на истории, созданной через ObserveSuccess для двух версий в обоих порядках. Фильтровать по доверенной цели до сортировки, сохранить отрицательное подтверждение и несовместимость. Для штатного отката на 2.50.5 такой сценарий не доказан.

### S02-32 · Два отчёта за одну миллисекунду могут затереть друг друга

[CrashReporter.cs:52](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/CrashReporter.cs#L52-L53)

CrashReporter.cs:52-53 выбирает имя с точностью до миллисекунды до сборки текста. При двух одинаковых метках WriteAllText на 98 может перезаписать готовый файл. Кроме событий процесса запись вызывает UiExceptionGuard.cs:44. Исключение открытия превращается в null.

Создавать без перезаписи с повтором при совпадении и упорядоченным суффиксом. Сохранить формат crash-*.txt и сортировку по имени в AssistantCrashEvidence.cs:26-27,46-49. Проверить конкурентную запись и чтение обоих отчётов.

### V01-05 · При отмене одиночной перепроверки надпись о проверке остаётся на экране.

[FreeConfigsPageViewModel.Saved.cs:178](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/FreeConfigs/FreeConfigsPageViewModel.Saved.cs#L178-L182)

Вкладки FreeConfigsPage.axaml:69-82 доступны, «Стоп» на 107-109 вызывает Cancel:395-398 с общим токеном. После начала проверки отмена до Saved.cs:189 восстанавливает снимок на 193-196, но 211-222 не меняют общий текст на экране (axaml:432). Проверка сама не публикует события агрегатора.

Показать FcStatusCancelled, как на Saved.cs:304. Отменять на обоих этапах, сверить надпись, прежнюю запись без отметки неудачи и возможность повтора.

### V01-31 · Редактор источников считает одинаковыми разные пути, отличающиеся регистром.

[FreeConfigsPageViewModel.UserSources.cs:25](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.App/ViewModels/FreeConfigs/FreeConfigsPageViewModel.UserSources.cs#L25-L35)

Дефект публичных команд подтверждён. docs/guide/ru/features.md:13 описывает добавление, UrlValidationSecurityTests.cs:47,78 вызывает команду. UserSources.cs:41-45 приравнивает /List и /list, хотя FreeConfigSources.cs:12-18 передаёт исходные пути. Обе записи допустимы в YAML по AppConfig.cs:110-111 и AppSettingsSane.cs:55-62. RemoveAll:70-73 удаляет обе.

Сравнивать схему и хост без учёта регистра, путь и запрос точно. Удалять выбранную запись. Проверить команды на двух путях и разных параметрах с повторным чтением настроек. Доступ через штатный экран в обеих ветках не подтверждён.

### S04-17 · Отмена чтения кэша запускает повторное синхронное чтение.

[FreeConfigCache.cs:53](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigCache.cs#L53)

Отмена в DeserializeAsync после захвата семафора попадает на FreeConfigCache.cs:80-85, затем CacheRecovery.cs:34 читает файл целиком без токена. Отмена до захвата проходит штатно. В AndroidFreeConfigsOrchestrator.cs:54 токен не передан, подтверждён сценарий открытого метода.

Отдельно пробрасывать отмену вызывающей стороны. Проверить прерывание во время чтения и следующий успешный захват семафора, оставить восстановление повреждённого файла.

### S04-30 · Короткий список в Base64 теряется по произвольной границе длины.

[FreeConfigFetcher.cs:90](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigFetcher.cs#L90-L92)

ServerUriParser.cs:191-225,266 принимает краткую запись hy2 с непустыми полями. Для 24 байт ASCII получается 32 знака Base64. Открытый текст проходит минимум 15, а TryDecodeBase64 на 140 даже не пробует декодировать эквивалентную запись. Существующий тест использует длинный VLESS.

Снять произвольный порог, сохранить проверку схемы и лимит ответа. Сопоставить короткую запись в обычном виде, Base64 с дополнением и без него.

### S04-31 · Ошибка остановки проверки может пропустить освобождение объекта процесса.

[FreeConfigDeepVerifier.cs:122](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigDeepVerifier.cs#L122-L136)

В FreeConfigDeepVerifier.cs:197-205 исключение при проверке HasExited, остановке или ожидании минует Dispose. Например, после неудачного Start у Process может не быть связанного процесса. Сам по себе выход дочернего процесса не гарантирует исключения. Удаление файла выполняется отдельно.

Гарантировать Dispose независимо от результата остановки и удаление файла независимо от Dispose. Снять обработчик Exited до остановки. Проверить отказ запуска и исключение при завершении.

### S04-33 · Явная отмена обновления геоданных превращается в обычный результат.

[GeoDataDownloader.cs:40](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/GeoDataDownloader.cs#L40-L43)

Отмена при чтении на GeoDataDownloader.cs:108 проходит через удаление временного файла и попадает в общий catch на 91. Он возвращает прежнюю пригодность, затем начинается проверка второго файла. StartupPipeline.cs:410 и MainWindowViewModel.AssistantRecipes.cs:63 заново проверяют токен. Android отдельно ограничивает время.

Пробрасывать отмену владельца до обычного восстановления. Проверить прерывание первого файла, отсутствие запуска второго, сохранность прежних данных и очистку временного файла.

### S04-37 · Одна серия таймаутов учитывается в отчёте как две проблемы.

[HealthCheck.cs:38](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/HealthCheck.cs#L38)

При неизменном журнале три совпадения дают Warn на HealthCheck.cs:545-549. Повторное чтение тех же последних 2000 строк на 382 даёт Warning на 431-438. MapAdviceLevel, FormatReport и DoctorCommand.cs:27-30 учитывают оба. Код выхода остаётся 1 при отсутствии ошибок.

Объединить число, причину и совет по одному снимку. Сохранить отдельный RunAdvice и сообщение о сбое чтения. Сверить отчёт и ответ diagnostics.check при двух и трёх совпадениях.

### S04-50 · Крайние значения префикса дают неверный диапазон исключения из блокировки DNS.

[FirewallManager.cs:649](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FirewallManager.cs#L649)

При /0 в ComputeBlockExclusionRange на 699 максимум uint плюс один даёт ноль и диапазон всего IPv4. При /33 сдвиг маски на −1 фактически равен сдвигу на 31. WindowsDnsHardening.cs:100 передаёт параметр из YAML. Приём такой сети самой ОС не доказан.

Отсеивать недопустимые префиксы до вычислений, явно определить допустимость /0. Проверить /0, /1, /32, /33, отсутствие префикса и попадание диапазона в правила. Не считать исправление экономией строк.

### S04-51 · Нулевая параллельность оставляет непустую проверку в бесконечном ожидании.

[FreeConfigDeepVerifier.cs:23](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigDeepVerifier.cs#L23) [FreeConfigTester.cs:11](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/FreeConfigs/FreeConfigTester.cs#L11)

MaxConcurrency можно установить в ноль. SemaphoreSlim(0) допустим, но в TestAllAsync и VerifyBatchAsync первый Release возможен лишь после успешного WaitAsync. Непустой набор без отмены зависнет. При недоступном движке глубокая проверка выходит раньше. Штатные значения 80 и 5.

Отклонять неположительное значение до запуска задач. Проверить ноль, единицу, пустой набор и отмену. В приложении присваивания нуля этим двум свойствам не найдено.

### S04-52 · Допустимый в настройках большой интервал может сорвать запуск монитора.

[HealthMonitor.cs:157](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/HealthMonitor.cs#L157-L166)

EngineSettings.cs:38-39 принимает секунды из YAML, SettingsValidator.cs:223 проверяет только нижнюю границу. В обычном режиме 2592000 секунд на HealthMonitor.cs:163 дают отрицательный int для Timer. ResumeAfterApply на 193-197 пробрасывает сбой запуска.

Согласовать предел секунд с перегрузкой Timer. Проверить 2147483 и 2147484 секунды, строгий режим с интервалом 5 секунд и автоматический выбор при наличии обработчика с ограничением 12 секунд.

### H02-19 · Последнее состояние сеанса может потеряться без следующего события

[ProtocolOutputQueue.cs:45](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Headless/Protocol/ProtocolOutputQueue.cs#L45-L52)

ProtocolOutputQueue.cs:118-126 сообщает успех при восьми ответах или событиях прогресса без места для state. На 47-52 ответ вытесняет и уже принятое состояние. ProtocolServer.cs:49 не повторяет его после освобождения. Клиент Marketplace в Service.qml:189-195 опрашивает активный сеанс, что ограничивает последствия для этого клиента.

Проверить последнюю фоновую смену при временно задержанной записи с живым клиентом без опроса. Обеспечить доставку последнего состояния в пределах восьми кадров либо явно определить потерю и повторный запрос. Ответы сохранять.

### S07-09 · При проверке состояния можно обратиться к уже очищенной ссылке на процесс.

[SingBoxManager.Health.cs:25](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxManager.Health.cs#L25-L28) [SingBoxManager.Lifecycle.cs:265](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxManager.Lifecycle.cs#L265-L269)

При прямых параллельных вызовах IsHealthy и Stop после HasExited=false остановка может обнулить поле в Lifecycle.cs:268,455. В Health.cs:28 поле читается заново перед вызовом TryGetSnapshot. Штатный таймер согласован с остановкой и заменой через HealthMonitor.cs:224–260,331–340.

Взять один дескриптор, при смене поколения отклонить устаревший снимок. Проверить паузой перед чтением снимка и прямым Stop либо Restart. Для macOS работает другая ветка.

### S07-11 · Корректный JSON с корнем другого типа прерывает проверку вместо отрицательного результата.

[SingBoxManager.HotReload.cs:55](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxManager.HotReload.cs#L55-L66)

При передаче [] или null в VerifyAppliedConfigTags разбор успешен, но TryGetProperty в HotReload.cs:152 бросает InvalidOperationException вне перехвата JsonException. ReloadConfigJson проверяет после старта, а откат в VpnEngine.cs:823,989 читает сохранённый текст. Штатная генерация даёт объект.

Отклонять корень другого типа до проверки пустого набора тегов. Проверить массив, число и null при живом подменном процессе, отдельно корректный объект без прокси. Не считать запуск такого документа гарантированным.

### S07-15 · Подготовка библиотеки Cronet сообщает об успехе для несовпадающих файлов.

[SingBoxManager.Lifecycle.cs:705](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxManager.Lifecycle.cs#L705-L720)

В TryColocateCronet сравнение без учёта регистра на Linux может признать отсутствующий файл тем же, а равная длина скрывает другую версию. Оба вызова игнорируют результат. По OPEN-DEFECTS.md:516 штатное ядро без Cronet, но build.ps1:235–244 допускает локальный комплект с DLL.

Проверить отдельные каталоги с разным регистром, одинаковый размер при разных байтах и совпадение исходника с целью. Учитывать правила файловой системы. Не приписывать сбой обычной поставке без библиотеки.

### S07-19 · На Windows проверка доступности может выбросить исключение вместо явного отказа.

[SingBoxRuntimePolicy.cs:257](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SingBoxRuntimePolicy.cs#L257-L276)

В SingBoxRuntimePolicy.cs:548–571 чтение LinkTarget и Attributes файла и родителей идёт до try в 586. Отказ доступа при запросе метаданных может выйти через TryAuthorize:269–276, где есть только finally. Исчезновение само по себе не гарантирует исключения. На Windows значим прежде всего ForTestFile.

Включить получение метаданных в обработку файловых ошибок. Проверить недоступность родителя, потерю доступа и удаление между проверками. Сохранить различие Missing и Untrusted и сброс признака проверки.

### S07-30 · Прерванный поток событий может остаться отмеченным как исправный.

[SplitTunnelDriverManager.Pump.cs:12](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SplitTunnelDriverManager.Pump.cs#L12-L16) [SplitTunnelDriverManager.cs:113](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Services/SplitTunnelDriverManager.cs#L113-L115)

Если DispatchEvent задержался дольше Join и всё ещё выполняется при новом включении, старый поток жив. Pump.cs:14 пропустит запуск, в 78 старый поток выйдет с _pumpStop=true и прежним IsPumpHealthy=true. Выход по ошибке 995 в 118–119 тоже не меняет признак. Это диагностика.

Удержать обработчик события за пределами двух секунд и повторно включить драйвер до выхода потока. Проверить восстановление чтения либо признак отказа у активного поколения. Отделить ожидаемую остановку от неожиданной отмены.

### P02-17 · Два теста выходят в общий временный каталог с фиксированными именами.

[test_staging_tools.py:770](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/tests/test_staging_tools.py#L770-L775)

test_staging_tools.py:701-706 изолирует только self.root. Занятое имя sym_root в его родителе мешает созданию на 771. Существующая внешняя цель ломает ожидание на 1079 даже при правильном отказе. Оба пути вне области очистки.

Внутри личной временной папки создать корень дерева и соседние пути. Проверить одновременные прогоны и заранее занятые имена во внешнем каталоге.

### P02-25 · При неудачной записи служебного файла остаётся временная копия.

[vpnrouter-super-strict:31](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/arch/vpnrouter-super-strict#L31-L37)

В vpnrouter-super-strict:32-37 файл с delete=False остаётся после ошибки записи, fsync файла или os.replace. process на 199,209 и обработчик на 237 не знают временного имени. После успешной замены отдельного файла уже нет.

При сбое до замены убрать только созданный временный файл, сохранить исходную ошибку. Различать отказ замены и сбой sync_dir уже после неё. Проверить прежнее содержимое и отсутствие остатков.

### P02-26 · После перехода к другому разделу смена языка возвращает читателя к старому разделу.

[index.html:112](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/help-page/index.html#L112)

HelpVideosLink в Strings.Problems.cs:52-54 задаёт начальный раздел. В index.html:48-51 переход с #games на #diagnostics меняет фрагмент без повторного вызова строки 112. Переключатель сохраняет ссылку на игры.

Обновлять ссылку при загрузке и hashchange. Проверить оба направления смены языка, возврат по истории и вход без фрагмента.

### P02-27 · Справка об играх указывает устаревший заголовок блока на двух языках.

[index.html:59](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/help-page/index.html#L59)

SimplePage.axaml:493 через MainWindowViewModel.Localization.cs:235 и Strings.SimpleMode.cs:33 показывает «Что направлять через VPN» и «Route through VPN». Оба текста на index.html:59 отличаются. В business на 28 русский вариант ещё совпадает со справкой.

Уточнить обе подсказки и текст без сценариев. Для общей страницы учесть старый русский заголовок или описать блок по кнопке «Приложения», совпадающей на 314.

### P02-28 · Справка обещает архив на рабочем столе даже при его отсутствии.

[index.html:94](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/help-page/index.html#L94)

ExportDiagnosticsAsync на 346 не передаёт каталог. При пустом пути рабочего стола DiagnosticsExporter.cs:857-863 выбирает домашнюю или временную папку. Уведомление на 348-350 всё равно обещает рабочий стол, а открытие папки может не удаться на 376.

Сверить справку на двух языках и уведомление с фактическим ZipPath. Различать отсутствие пути и ошибку записи. Проверить обе запасные папки и отказ файлового менеджера.

### P02-45 · При неудачном создании тестовой службы DNS очистка может удалить чужую одноимённую службу.

[system-acceptance.sh:66](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/packaging/macos/tests/system-acceptance.sh#L66-L69)

При занятом имени разовый сбой чтения списка в system-acceptance.sh:66-69,184 допускает установку флага на 190. Создатель под блокировкой откажет на isolated-dns-service.c:36-39,47-49. Если список снова доступен, очистка на 86-89 попытается удалить чужую службу по имени. Только одноразовая машина CI.

Различать ошибку списка и свободное имя. Подтвердить создание и сверять идентичность службы при удалении. Проверить отказ до записи и после успешной записи на 56 при сбое применения на 57.

### T03-08 · Тесты панели оставляют следующему тесту другой язык приложения.

[AssistantSetupPanelTests.cs:112](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Tests/AssistantSetupPanelTests.cs#L112)

MainWindowViewModel.cs:562,603 и MainWindowViewModel.Settings.cs:677,700–711 загружают en и записывают общий Strings.Lang. В AssistantSetupPanelTests.cs:183–187,264–268,321–325,374–378 восстанавливается лишь каталог. При исходном ru следующий тест увидит en.

Сохранить язык до создания модели, вернуть после Dispose даже при исключении по примеру 712,816. Проверить исходный ru при обычных и старых настройках подписки.

### T03-20 · На macOS проверка пути может постоянно переписывать правильную запись или оставить устаревшую.

[AutostartHelper.cs:111](https://github.com/PavelLizunov/VPNRouter/blob/9d793080844c41e57e8fc11c47f86974e0081336/VPNRouter.Core/Platform/AutostartHelper.cs#L111-L116)

AutostartHelper.cs:149–160 экранирует амперсанд в XML, а на 114 ищет исходный путь подстрокой. Program.cs:135–136 при каждом запуске перепишет такую запись. Старый путь с лишним суффиксом, наоборот, совпадёт.

Сравнить декодированный первый аргумент ProgramArguments целиком без загрузки внешней DTD. На временных данных проверить амперсанд, удаление суффикса и неизменный путь.

# Карта кода Relative Proxy

[Пример](#путь-запроса) · [Windows](#windows) · [Android](#android) · [Chrome](#chrome) · [Где искать код](#где-искать-код) · [Подробная архитектура](architecture.md)

**Почему в одном и том же приложении видео идёт через VPN, а рабочий сайт расходует пакет прокси?** У каждого соединения есть группа. Правила определяют группу, а контроллер выбирает для неё доступный выход. Разберём режим «По правилам» на одном устройстве.

![Windows запускает sing-box.exe в отдельном процессе, Android использует libbox. В каждой системе ядро получает правила и команды контроллера, направляет трафик и сообщает о расходе.](architecture-overview.png)

**Сплошные стрелки** показывают путь трафика через виртуальный сетевой интерфейс TUN. **Пунктир** показывает, как клиент настраивает ядро и получает от него события. Windows и Android могут работать независимо. При [переносе по QR](transfer.md) телефон получает выбранные настройки, затем строит собственный сеанс.

## Путь запроса

В тестовом профиле плеер входит в группу «Видео», а домен `chatgpt.com` относится к группе «Работа». Проследим запрос плеера к этому домену.

1. **При подключении** `SessionPlan` берёт снимок настроек. `RuleIndex` раскрывает выбранные сервисы в условия для доменов и приложений. Конфигурацию sing-box формирует код из `ManagedConfig.cs` или `ManagedConfig.kt`.
2. **При проверке выходов** `ManagedRuntime` учитывает доступность серверов, закрепления и лимиты. Допустим, для «Видео» доступен VPN, для «Работы» — платный прокси.
3. **При новом соединении** ядро видит имя `chatgpt.com`. Доменное правило имеет приоритет над обычным правилом плеера. Соединение попадает в «Работу» и идёт через прокси.
4. **При передаче данных** ядро сообщает о соединении. `TrafficMeter` относит расход к выбранному профилю. При достижении лимита с включённой остановкой контроллер закрывает профиль сразу для всех связанных групп.

Поменяем адрес или приложение в [общих тестах маршрутизации](../shared/tests/routes.json). Для примера все выходы доступны.

| Приложение | Домен | Какое условие сработало | Выход |
| --- | --- | --- | --- |
| Плеер | `chatgpt.com` | Домен «Работы» важнее обычного правила плеера | Платный прокси |
| Плеер | `other.test` | Для домена нет правила, действует группа плеера «Видео» | VPN |
| Банк | `chatgpt.com` | «Всегда напрямую» имеет наивысший приоритет | Обычная сеть |

Пример можно проследить в [тестах Windows](../desktop/tests/GroupTests.cs) и [тестах Android](../android/tests/GroupTests.kt). Плеер в них обозначен как `player.exe` и `example.player`, банк — как `bank.exe` и `example.bank`.

## Windows

[MainViewModel](../desktop/src/Desktop/ViewModels/MainConnection.cs) получает подтверждение пользователя. [ConnectionService](../desktop/src/Infrastructure/Networking/ConnectionService.cs) управляет запуском, отключением и восстановлением сети. Сервис работает без WPF. Отдельный сетевой процесс требует повышенных прав. [SessionProtocol](../desktop/src/Infrastructure/Networking/SessionProtocol.cs) передаёт ему снимок нужных настроек и сведения о расходе. Ссылки обновления подписок остаются в пользовательском процессе.

```mermaid
sequenceDiagram
    participant UI as WPF / MainViewModel
    participant S as ConnectionService
    participant A as TrafficArchive
    participant W as Сетевой процесс
    participant K as sing-box.exe
    UI->>S: Подтверждённый план
    S->>A: Восстановить счётчики и проверить запись
    A-->>S: Расход и доступность учёта
    S->>W: Настройки и расход
    W->>K: Проверить конфигурацию
    K-->>W: Проверка пройдена
    W->>W: Включить фильтры WFP
    W->>K: Запустить ядро
    W->>W: Дождаться адаптера TUN
    W->>K: Выбрать выход группы
    K-->>W: Команда выполнена
    W-->>S: Подтверждённое назначение
    S-->>UI: Обновить группу
    W-->>S: Приращения расхода
    S->>A: Записать порции по порядку
    UI->>S: Отключить
    S->>W: Завершить сеанс
    W-->>S: Последние порции и остановка
    S->>A: Завершить запись и повторить неудачные попытки
    S-->>UI: Сеанс завершён
```

[Session](../desktop/src/Infrastructure/Networking/Session.cs) проверяет конфигурацию и включает [сетевые фильтры Windows](../desktop/src/Infrastructure/Security/Guard.cs). [ManagedSession](../desktop/src/Infrastructure/Networking/ManagedSession.cs) запускает ядро и ждёт виртуальный адаптер TUN. [EngineControl](../desktop/src/Infrastructure/Networking/EngineControl.cs) передаёт команды ядру через локальный канал gRPC-Web.

Если не открывается сайт, начните с **Ctrl+K**. Если после сбоя пропала сеть целиком, откройте [восстановление сети](../desktop/README.md#восстановление-сети).

## Android

[Main](../android/src/ui/Main.kt) проверяет разрешение Android на VPN. [Модель представления](../android/src/ui/Client.kt) передаёт активное состояние в [экраны Compose](../android/src/ui/Navigation.kt) и отделяет его от редактируемых правил. Служба [Tunnel](../android/src/vpn/Tunnel.kt) читает настройки из [Vault](../android/src/storage/Vault.kt) и запускает ядро через библиотеку libbox. Системный интерфейс TUN создаёт сама служба по запросу ядра.

```mermaid
sequenceDiagram
    participant UI as Main
    participant T as Tunnel
    participant K as libbox
    participant OS as Android
    UI->>OS: Проверить разрешение VPN
    OS-->>UI: Доступ разрешён
    UI->>T: Запустить службу
    T->>T: Прочитать настройки и собрать план
    T->>K: Проверить и запустить конфигурацию
    K->>T: Запросить TUN через Platform
    T->>OS: Создать интерфейс с исключениями
    OS-->>T: Интерфейс готов
    T-->>K: Передать дескриптор TUN
    T->>K: Выбрать выход группы
    K-->>T: Команда выполнена
    UI->>T: Прочитать состояние
    T-->>UI: Текущий выход группы
```

[Platform](../android/src/vpn/Platform.kt) связывает libbox с Android. [EngineControl](../android/src/vpn/EngineControl.kt) передаёт команды ядру. При выборе **«Всегда напрямую»** соединение проходит через ядро и может попасть в статистику. Если добавить приложение в **системные исключения**, Android оставит его трафик за пределами VPN. [Как различить эти два случая](../android/README.md#прямой-выход-и-исключения-android).

## Где искать код

Начните с `Match` в Windows или `match` в Android. Посмотрите, какая группа вернулась для плеера и `chatgpt.com`. Затем найдите `Choose` или `choose` и проследите, как `ManagedRuntime` передаёт решение ядру. При реальном соединении sing-box уже располагает готовыми правилами и применяет их самостоятельно.

| Вопрос | Windows · C# | Android · Kotlin |
| --- | --- | --- |
| Какие настройки действуют в сеансе? | [SessionPlan.cs](../desktop/src/Domain/Routing/SessionPlan.cs) | [SessionPlan.kt](../android/src/routing/SessionPlan.kt) |
| Что важнее, домен или приложение? | [RuleIndex.cs](../desktop/src/Domain/Routing/RuleIndex.cs) | [RuleIndex.kt](../android/src/routing/RuleIndex.kt) |
| Где создаются правила sing-box? | [ManagedConfig.cs](../desktop/src/Infrastructure/Routing/ManagedConfig.cs) | [ManagedConfig.kt](../android/src/routing/ManagedConfig.kt) |
| Как выбирается сервер при отказе? | [ExitSelection.cs](../desktop/src/Domain/Routing/ExitSelection.cs) | [RouteDecision.kt](../android/src/routing/RouteDecision.kt) |
| Кто меняет выход во время работы? | [ManagedRuntime.cs](../desktop/src/Infrastructure/Networking/ManagedRuntime.cs) | [ManagedRuntime.kt](../android/src/vpn/ManagedRuntime.kt) |
| Кто считает расход профиля? | [TrafficMeter.cs](../desktop/src/Domain/Traffic/TrafficMeter.cs) | [TrafficMeter.kt](../android/src/traffic/TrafficMeter.kt) |
| Откуда берутся «Сейчас» и прогноз? | [RouteInspector.cs](../desktop/src/Desktop/ViewModels/Routes/RouteInspector.cs) | [RouteInspector.kt](../android/src/ui/RouteInspector.kt) |
| Как обновление V2Fly повлияет на маршруты? | [CatalogImpact.cs](../desktop/src/Application/Catalog/CatalogImpact.cs) | [CatalogImpact.kt](../android/src/catalog/CatalogImpact.kt) |
| Где клиент сохраняет настройки? | [SettingsStore.cs](../desktop/src/Application/Storage/SettingsStore.cs) | [Vault.kt](../android/src/storage/Vault.kt) |

### Если VPN перестал отвечать

Допустим, группе «Видео» разрешены только два VPN-сервера. Если разрешено переключение между ними, при отказе первого контроллер попробует второй. Если оба недоступны, группа остановится. Рабочий прокси по-прежнему обслуживает «Работу». Перевести на него видео можно только при явном разрешении в настройках.

Сравните метки из [ExitRoute.cs](../desktop/src/Domain/Routing/ExitRoute.cs) и [ExitRoute.kt](../android/src/routing/ExitRoute.kt). Для группы `video` с выбранным для неё сервером `a` путь проходит через `via-video` → `cap-a` → `out-a`.

| Метка | Роль |
| --- | --- |
| `via-video` | Выбор для группы «Видео». При переключении на профиль `b` группа будет указывать на `cap-b`. |
| `cap-a` | Общий переключатель профиля `a`. При остановке по лимиту он закрывает профиль сразу для всех связанных групп. |
| `out-a` | Само подключение к серверу профиля `a`. |

Для прямого соединения группа указывает на `direct`, для остановки — на `stopped`. [Поведение при отказе](routes.md#отказы-и-восстановление) и [остановка по лимиту](traffic.md#что-происходит-при-исчерпании) разбираются отдельно.

### Если прогноз отличается от текущего выхода

Инспектор может сопоставить домен с группой без запроса к сайту. **«Сейчас»** показывает подтверждённое назначение активного сеанса для новых соединений. **«После переподключения»** использует сохранённые изменения. **«Последний ответ»** относится к уже распознанному соединению. Если изменить группу при работающем туннеле, эти три значения могут различаться.

## Chrome

В режиме **«С Desktop»** трафик браузера проходит по правилам Windows. [BrowserProjection](../desktop/src/Infrastructure/Chrome/BrowserProjection.cs) выбирает применимые к браузеру правила. [RegionHost](../desktop/bridge/RegionHost.cs) передаёт сведения расширению через Native Messaging. [Обработчик правил](../desktop/extension/routes.js) и [фоновая служба](../desktop/extension/worker.js) используют их для отображения маршрута и настройки региона вкладок. По команде **«Проверить в Desktop»** в обратную сторону передаётся только домен текущей вкладки. [Проверка Windows](../desktop/src/Desktop/ViewModels/Routes/RouteInspector.cs) учитывает и его, и правило программы `chrome.exe`.

В режиме **«Самостоятельно»** расширение задаёт [собственные правила прокси](../desktop/extension/solo.js) для профиля Chrome. В этом режиме браузеру не требуется запущенный Desktop.

[К проекту](../README.md) · [Режимы Chrome](../desktop/extension/README.md) · [Проверка маршрута](routes.md#проверить-маршрут) · [Сетевые проверки](network-validation.md) · [Каталог V2Fly](architecture.md#источник-правил-v2fly)

# Сетевые проверки

[Архитектура](architecture.md) · [Модель и интерфейсы](testing.md) · [Эмулятор Android](../android/tests/device/README.md)

Стенды запускают локальные адресаты с вымышленными профилями и временными сертификатами. Для проверки выбора маршрута важна метка приёмника, который фактически получил запрос. Проверки доступности сервисов с реальными аккаунтами проводятся отдельно.

## Подготовка

Выполняйте команды из корня репозитория. Подготовьте .NET SDK 10, Python 3 и OpenSSL. Для сценариев с ядром нужен [sing-box 1.14.10](../desktop/engine/README.md) для вашей системы. В примерах Windows он находится в `desktop/engine/sing-box.exe`.

~~~powershell
dotnet build desktop/tests/Tests.csproj -c Release
dotnet build desktop/tests/Client/ClientTests.csproj -c Release
~~~

Второй проект нужен для проверок .NET Framework 4.8 в Windows. Для .NET 10 на Linux достаточно первого проекта и ядра для Linux. На Windows некоторые сценарии также находят OpenSSL из стандартной установки Git.

## HTTP, HTTPS и DNS

Для клиентских запросов на Linux без запуска ядра выполните

~~~bash
python3 desktop/tests/loopback.py --client-only
~~~

Для проверки конфигураций и раздельной маршрутизации в Windows выполните

~~~powershell
python desktop/tests/loopback.py desktop/engine/sing-box.exe --probes
python desktop/tests/split_loopback.py desktop/engine/sing-box.exe
~~~

Сценарий `loopback.py` передаёт временный сертификат через `SSL_CERT_FILE`. Если на Windows он отклонён в `trace_checks`, выполните проверку TLS на Linux. Не устанавливайте тестовый сертификат в системное хранилище доверия.

[split_loopback.py](../desktop/tests/split_loopback.py) поднимает локальный DNS и приёмники CONNECT. Он проверяет IPv4, IPv6, прямое исключение, общий адрес, закешированный IP, запрос страницы и иконки и обработку ошибки 502.

## Несколько выходов

~~~powershell
python desktop/tests/managed_loopback.py desktop/engine/sing-box.exe --net48
python desktop/tests/business_loopback.py desktop/engine/sing-box.exe
python desktop/tests/site_loopback.py desktop/engine/sing-box.exe
python desktop/tests/transport_loopback.py desktop/engine/sing-box.exe
~~~

| Сценарий | Что проверить |
| --- | --- |
| [managed_loopback.py](../desktop/tests/managed_loopback.py) | Контроллер меняет селекторы ядра. Недопустимый выход отклоняется. Новый прямой сайт доступен и при отказе прокси. Без `--net48` используется .NET 10. |
| [business_loopback.py](../desktop/tests/business_loopback.py) | В режиме немедленной остановки видео ждёт возврата прежнего сервера при доступной альтернативе. Отдельная группа с явным резервом возвращается на основной VPN после исчерпания резерва. Прямой выход сохраняется. По достижении лимита закрываются обе рабочие передачи. Начало нового периода открывает профиль заново. При ошибке записи архива ограничение действует и ниже порога. |
| [site_loopback.py](../desktop/tests/site_loopback.py) | Локальные HTTPS-страницы запрашивают обложку и диапазоны видео. Отдельно проверяются прямой поток, WebSocket-чат и рабочий POST. При повторном подключении запросы должны прийти через те же разрешённые выходы. |
| [transport_loopback.py](../desktop/tests/transport_loopback.py) | Сверяется ответ конечного сервера при обмене через VLESS TCP REALITY, VLESS gRPC REALITY и Hysteria2. |

После [JVM-тестов](testing.md#android-и-обмен-с-desktop) можно проверить конфигурации Android тем же локальным ядром.

~~~powershell
python desktop/tests/managed_loopback.py desktop/engine/sing-box.exe --android-configs android/.cache
python desktop/tests/site_loopback.py desktop/engine/sing-box.exe --android-configs android/.cache
python desktop/tests/split_loopback.py desktop/engine/sing-box.exe --android-configs android/.cache
~~~

Для проверки самого libbox используйте [тестовый APK](../android/tests/device/README.md#проверка-транспортов). При работе в WSL2 и Windows обе среды должны видеть одну рабочую копию или одинаковые файлы конфигурации.

## Внешняя проверка и системные фильтры

Команда ниже обращается к Cloudflare через прямой выход локального ядра без TUN и WFP. Нужен проверенный файл `desktop/engine/sing-box.exe`. Внешний адрес не печатается.

~~~powershell
dotnet run --project desktop/tests/Client/ClientTests.csproj -c Release -- --probe
~~~

Для проверки регистрации WFP с откатом транзакций существует `desktop/CheckGuard.cmd`. Реальную фильтрацию, запрос прав, потерю адаптера, сон и аварийное завершение проверяйте на отдельном ПК с локальным доступом. Закройте программы с важными соединениями и заранее найдите `RestoreNetwork.cmd`.

При проверке сайтов на настоящих серверах укажите в **«Проверить маршрут»** домен и приложение, откройте новое соединение и сравните прогноз с наблюдаемым ответом. Повторите после смены сети. Проверьте обычное отключение и [восстановление сети](../desktop/README.md#восстановление-сети).

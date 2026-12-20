# Сборка Relative Proxy Desktop

[Установка и подключение](../README.md) · [Сеть и диагностика](network.md) · [Компоненты](../THIRD_PARTY.txt)

## Windows x64

Для сборки нужны .NET SDK 10 и эталонные сборки .NET Framework 4.8 из Developer Pack. Интерфейс использует WinForms и C# 7.3. Сетевой модуль запускается отдельным процессом.

Проверьте наличие [сетевого модуля](../engine/README.md) в папке `engine`. Закройте Desktop и Chrome. Из папки с `RelativeProxy.csproj` выполните

~~~powershell
.\Build.cmd
~~~

Сценарий собирает `RelativeProxy.exe` и `bridge\RelativeProxy.RegionHost.exe` в режиме Release и копирует их вместе с конфигурацией в рабочую папку. Для запуска нужны `zxing.dll`, `engine\sing-box.exe`, каталог `extension` и файлы из `bridge`. При работе с исходниками используйте отдельную копию проекта.

При запуске клиент сверяет SHA-256 сетевого модуля с ожидаемым значением из `src/Networking/Engine.cs`. Контрольные суммы внешних компонентов приведены в [THIRD_PARTY.txt](../THIRD_PARTY.txt). В готовой сборке файл `SHA256SUMS.txt` относится к поставляемым файлам до локальной пересборки.

## Карта проекта

| Исходники | Назначение |
| --- | --- |
| [src/Application](../src/Application/) | Точка входа и состояния сеанса |
| [src/UI/Windows](../src/UI/Windows/) | Окна, раскладка и управление подключением из WinForms |
| [src/UI/Controls](../src/UI/Controls/) | Отрисовка элементов и тема |
| [src/Models](../src/Models/) | Профиль прокси и его идентификатор |
| [src/Routing](../src/Routing/) | Правила, черновик редактора и конфигурация sing-box |
| [src/Networking](../src/Networking/) | Сеанс, сетевой процесс, проверки подключения и показателей |
| [src/Security](../src/Security/) | Фильтры Windows и блокировка при обрыве |
| [src/Storage](../src/Storage/) | Учётные данные, параметры Windows и бинарная запись маршрутов |
| [src/Diagnostics](../src/Diagnostics/) | События журнала |
| [src/Chrome](../src/Chrome/), [bridge](../bridge/) | Регион и локальный обмен с браузером |
| [src/Pairing](../src/Pairing/) | Подготовка пакета и подтверждение передачи на Android |
| [extension](../extension/) | Расширение Chrome для обоих режимов |

## Автоматические проверки

Из папки с `RelativeProxy.csproj` выполните в PowerShell

~~~powershell
dotnet run --project tests/Tests.csproj -c Release
dotnet run --project tests/WinForms/EditorTests.csproj -c Release
~~~

Проверки на .NET 10 охватывают профили, приоритеты маршрутов, сериализацию, журнал, обмен с Android, протокол сетевого процесса и состояния соединения. Проект `EditorTests` проверяет действия на форме редактора под .NET Framework 4.8 с настройками в памяти. Системные фильтры и сохранённые профили при этом не меняются.

Для тестов расширения требуется Node.js 24. После сборки проекта Tests выполните

~~~powershell
$env:REGION_TEST_DLL = (Resolve-Path .\tests\bin\Release\net10.0\Tests.dll).Path
node tests/data.js
node --test tests/bridge.test.js tests/page.test.js tests/solo.test.js
~~~

Для проверки языка, часового пояса, заголовка `Accept-Language` и геолокации на локальной странице запустите `node tests/check-region.js`. Откройте выведенный адрес в профиле Chrome с расширением. Доступ к координатам запрашивается отдельно.

Для локальной проверки CONNECT и TLS нужны Python 3, OpenSSL и собранный проект Tests. Для Linux и WSL2 доступен режим проверки клиента без sing-box. Запускайте его из каталога `desktop` после сборки Tests в том же окружении.

~~~bash
python3 tests/loopback.py --client-only
~~~

Для проверки конфигураций дополнительно нужен sing-box 1.14.10 для текущей системы. Пример для Windows

~~~powershell
python tests/loopback.py .\engine\sing-box.exe --probes
~~~

Скрипт использует локальные тестовые серверы и временный сертификат. Он передаёт путь к сертификату через `SSL_CERT_FILE`. Если среда Windows отклоняет этот сертификат на шаге `trace_checks`, используйте Linux для проверки TLS. Системное хранилище доверия менять не нужно. Флаг `--probes` ограничивает проверку клиентскими запросами и валидацией конфигураций ядра.

После сборки Tests выполните `python tests/split_loopback.py` из каталога `desktop`. Тесту нужен OpenSSL в PATH или в стандартной установке Git для Windows. Он запускает sing-box, локальный DNS и два приёмника CONNECT, проверяет IPv4, IPv6, прямое исключение, общий адрес, кешированный IP и HTTPS-загрузку страницы и иконки для случайного имени. Одноразовый сертификат используется только тестовым процессом. Он не меняет сетевые настройки Windows.

## Проверка на компьютере

Работа Wintun, правила Windows Filtering Platform, хранилище учётных данных и Native Messaging требуют отдельной проверки на Windows.

- Используйте ПК с локальным доступом. Закройте программы с важными соединениями и заранее найдите `RestoreNetwork.cmd`.
- Проверьте подключение без исключений. Сравните показания клиента с IP, который видит сайт, учитывая возможную ротацию.
- Настройте разные маршруты для двух тестовых доменов. Сравните их с результатом **«Проверить правило»**. Повторите проверку после перезапуска браузера.
- Проверьте работу после обычного отключения. Если сеть не восстановилась, следуйте [инструкции по восстановлению](../README.md#восстановление-сети).

# Сборка Relative Proxy Desktop

[Установка и подключение](../README.md) · [Сеть и диагностика](network.md) · [Компоненты](../THIRD_PARTY.txt)

## Windows x64

Для сборки нужны .NET SDK 10 и эталонные сборки .NET Framework 4.8 из Developer Pack. Интерфейс использует WinForms и C# 7.3. Сетевой модуль запускается отдельным процессом.

Проверьте наличие [сетевого модуля](../engine/README.md) в папке `engine`. Закройте Desktop и Chrome. Из папки с `RelativeProxy.csproj` выполните

~~~powershell
.\Build.cmd
~~~

Сценарий собирает `RelativeProxy.exe` и `bridge\RelativeProxy.RegionHost.exe` в режиме Release и копирует их вместе с конфигурацией в рабочую папку. Для запуска нужны `zxing.dll`, `engine\sing-box.exe`, каталог `extension` и файлы из `bridge`. При работе с исходниками используйте отдельную копию проекта.

При запуске клиент сверяет SHA-256 сетевого модуля с ожидаемым значением из `src/Engine.cs`. Контрольные суммы внешних компонентов приведены в [THIRD_PARTY.txt](../THIRD_PARTY.txt). В готовой сборке файл `SHA256SUMS.txt` относится к поставляемым файлам до локальной пересборки.

## Карта проекта

| Исходники | Назначение |
| --- | --- |
| `src/Program.cs`, `MainWindow.cs`, `MainSettings.cs` | Запуск, основное окно и выбор профиля |
| `src/Theme.cs`, `Controls.cs`, `Dialogs.cs` | Отрисовка элементов и диалогов |
| `src/Core.cs`, `Routes.cs`, `RoutesWindow.cs` | Проверка параметров, построение конфигурации и редактор маршрутов |
| `src/Engine.cs`, `Session.cs`, `Guard.cs`, `SplitGuard.cs` | Управление процессом, TUN и WFP |
| `src/ConnectionHealth.cs`, `ConnectionInfo.cs`, `Journal.cs` | Контроль соединения, показатели и журнал |
| `src/Credentials.cs`, `ProfileSlot.cs`, `UserSettings.cs` | Данные входа, имена профилей и маршруты |
| `src/ChromeRegion.cs`, `RegionPublisher.cs`, `RegionWire.cs`, `bridge/` | Регион и локальный обмен с браузером |
| `src/PairServer.cs`, `PairWindow.cs` | Формирование пакета и подтверждение передачи на Android |
| `extension/` | Расширение Chrome для обоих режимов |

Имена файлов без каталога в таблице относятся к `src/`.

## Автоматические проверки

Из папки с `RelativeProxy.csproj` выполните в PowerShell

~~~powershell
dotnet run --project tests/Tests.csproj -c Release
~~~

Проверки на .NET 10 охватывают профили, приоритеты маршрутов, сериализацию, журнал, обмен с Android и состояния соединения. Они не устанавливают системные фильтры.

Для тестов расширения требуется Node.js 24. После сборки проекта Tests выполните

~~~powershell
$env:REGION_TEST_DLL = (Resolve-Path .\tests\bin\Release\net10.0\Tests.dll).Path
node tests/data.js
node --test tests/bridge.test.js tests/page.test.js tests/solo.test.js
~~~

Для проверки языка, часового пояса, заголовка `Accept-Language` и геолокации на локальной странице запустите `node tests/check-region.js`. Откройте выведенный адрес в профиле Chrome с расширением. Доступ к координатам запрашивается отдельно.

Для локальной проверки CONNECT и TLS нужны Python 3, OpenSSL, собранный проект Tests и sing-box 1.14.10 для текущей системы. В Windows выполните

~~~powershell
python tests/loopback.py .\engine\sing-box.exe --probes
~~~

Скрипт использует локальные тестовые серверы и временный сертификат. Флаг `--probes` ограничивает проверку клиентскими запросами и валидацией конфигураций ядра.

## Проверка на компьютере

Работа Wintun, правила Windows Filtering Platform, хранилище учётных данных и Native Messaging требуют отдельной проверки на Windows.

- Используйте ПК с локальным доступом. Закройте программы с важными соединениями и заранее найдите `RestoreNetwork.cmd`.
- Проверьте подключение без исключений. Сравните показания клиента с IP, который видит сайт, учитывая возможную ротацию.
- Настройте разные маршруты для двух тестовых доменов. Сравните их с результатом **«Проверить правило»**. Повторите проверку после перезапуска браузера.
- Проверьте работу после обычного отключения. Если сеть не восстановилась, следуйте [инструкции по восстановлению](../README.md#восстановление-сети).

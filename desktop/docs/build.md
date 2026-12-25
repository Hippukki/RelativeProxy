# Сборка Desktop для Windows

[Руководство пользователя](../README.md) · [Сетевой модуль](../engine/README.md) · [Компоненты](../THIRD_PARTY.txt) · [Репозиторий](https://github.com/Hippukki/RelativeProxy)

## Окружение

- Windows x64, .NET SDK 10 и .NET Framework 4.8 Developer Pack.
- Git с полной рабочей копией. Каталоги `desktop` и `shared` должны находиться рядом.
- PowerShell 7 для упаковки. Для сетевых проверок нужны Python 3 и OpenSSL, для установщика — Inno Setup.

Клиент и мост используют .NET Framework 4.8. Интерфейс реализован на WinForms. Код Desktop компилируется с C# 7.3. Тесты модели рассчитаны на .NET 10.

## Запуск из рабочей копии

Подготовьте [проверенный sing-box](../engine/README.md). Закройте запущенные Desktop и Chrome, чтобы сборка могла заменить файлы приложения и моста. В PowerShell из корня репозитория выполните

~~~powershell
.\desktop\Build.cmd
.\desktop\CheckFiles.cmd
.\desktop\RelativeProxy.exe
~~~

`Build.cmd` собирает оба проекта в Release и копирует исполняемые файлы, конфигурации и библиотеки из `desktop/packaging/runtime-files.txt`. При переносе комплекта сохраните библиотеки и каталоги `bridge`, `engine` и `extension`.

## Автоматические проверки

Для сборки без запуска интерфейса и проверки комментариев используйте

~~~powershell
dotnet run --project desktop/tests/Documentation/Documentation.csproj -c Release -- desktop
dotnet build desktop/RelativeProxy.csproj -c Release -p:GenerateDocumentationFile=true -warnaserror
dotnet build desktop/bridge/RegionHost.csproj -c Release
dotnet build desktop/tests/Tests.csproj -c Release
~~~

Команды проверки WinForms, обмена с Android и расширения приведены в `docs/testing.md` в корне исходников. Для проверки локальных соединений откройте `docs/network-validation.md`. Оба руководства доступны в [репозитории проекта](https://github.com/Hippukki/RelativeProxy).

## Переносимая сборка и установщик

Команды выполняются из корня репозитория после сборки трёх проектов в Release.

~~~powershell
.\desktop\packaging\Package.ps1 -PortableOnly
~~~

Сценарий формирует ZIP и `SHA256SUMS.txt` в `desktop/build/packages`. Для сборки установщика запустите тот же сценарий без `-PortableOnly`. Если локального ядра нет, упаковщик скачивает закреплённый архив и проверяет контрольные суммы архива и исполняемого файла.

Внутри переносимого комплекта есть собственный список сумм файлов. После локальной пересборки он больше не описывает изменённые файлы. Сверяйте его до внесения изменений.

## Проверка готового комплекта

`CheckFiles.cmd` проверяет ядро, конфигурации маршрутов, каталог, библиотеки управления и файлы моста. Для проверки без диалога упаковщик использует `RelativeProxy.exe --verify-package`. Код завершения 0 означает успех. Для этой проверки не нужны пользовательские профили, адаптер TUN или установка фильтров.

`CheckGuard.cmd` требует повышения прав. Он проверяет политики Windows Filtering Platform в транзакциях с откатом. Для проверки подключения с действующим Wintun, смены сети и восстановления используйте машину с локальным доступом. Заранее найдите [инструкцию по восстановлению](../README.md#восстановление-сети).

## Связанные материалы

[Сеть и диагностика Windows](network.md) · [Расширение Chrome](../extension/README.md)

# Сборка Desktop для Windows

[Руководство пользователя](../README.md) · [Сетевой модуль](../engine/README.md) · [Компоненты](../THIRD_PARTY.txt) · [Репозиторий](https://github.com/Hippukki/RelativeProxy)

## Окружение

- Windows 10 или 11 x64, .NET SDK 10 для Windows с поддержкой WPF.
- Git с полной рабочей копией. Каталоги `desktop` и `shared` должны находиться рядом.
- PowerShell 7 для упаковки. Для сетевых проверок нужны Python 3 и OpenSSL, для установщика — Inno Setup 6 с доступным `ISCC.exe`.

Откройте `desktop/RelativeProxy.slnx` в среде с поддержкой .NET 10 либо используйте команды ниже. WPF-клиент и мост Chrome работают на .NET 10. Пакеты NuGet фиксируются по проектам в `packages.lock.json`. При обновлении SDK проверьте изменение версии компоновщика моста в lock-файле.

## Запуск из рабочей копии

Подготовьте [проверенный sing-box](../engine/README.md). Закройте запущенные Desktop и Chrome, чтобы сборка могла заменить файлы приложения и моста. В PowerShell из корня репозитория выполните

~~~powershell
.\desktop\Build.cmd
.\desktop\CheckFiles.cmd
.\desktop\RelativeProxy.exe
~~~

`Build.cmd` собирает клиент и мост в Release для разработки. Рядом с `desktop/RelativeProxy.exe` появляются библиотеки, `.deps.json` и `.runtimeconfig.json`. Локальная сборка использует установленную среду .NET 10 Desktop. Для распространения используйте автономные пакеты ниже.

## Автоматические проверки

Для сборки, проверки комментариев и прогона тестов со скрытыми окнами WPF выполните

~~~powershell
dotnet run --project desktop/tests/Documentation/Documentation.csproj -c Release -- desktop
dotnet restore desktop/RelativeProxy.slnx --locked-mode
dotnet build desktop/RelativeProxy.slnx --no-restore -c Release -p:GenerateDocumentationFile=true -warnaserror
dotnet run --project desktop/tests/RelativeProxy.Tests.csproj -c Release --no-build
dotnet run --project desktop/tests/UI/RelativeProxy.UITests.csproj -c Release --no-build -- desktop/build/screens
~~~

Команды проверки WPF, обмена с Android и расширения приведены в `docs/testing.md` в корне исходников. Для проверки локальных соединений откройте `docs/network-validation.md`. Оба руководства доступны в [репозитории проекта](https://github.com/Hippukki/RelativeProxy).

## Переносимая сборка и установщик

Запустите из корня рабочей копии. Скрипт публикует клиент и мост в новую папку с включённым .NET 10 для `win-x64`. WPF публикуется без обрезки сборок, для моста удаляются неиспользуемые компоненты. Затем скрипт собирает исполнитель тестов и проверяет комплект.

~~~powershell
.\desktop\packaging\Package.ps1 -PortableOnly
~~~

Сценарий формирует ZIP и `SHA256SUMS.txt` в `desktop/build/packages`. Для сборки установщика запустите тот же сценарий без `-PortableOnly`. Если локального ядра нет, упаковщик скачивает закреплённый архив и проверяет контрольные суммы архива и исполняемого файла.

Внутри переносимого комплекта есть собственный список сумм файлов. После локальной пересборки он больше не описывает изменённые файлы. Сверяйте его до внесения изменений.

## Проверка готового комплекта

В PowerShell 7 запустите `./desktop/packaging/Test-Package.ps1`. Скрипт проверит суммы, распакует ZIP во временную папку, сверит файлы и запустит оба EXE в режимах проверки. В CI ключ `-Install` дополнительно проверяет установку и удаление на одноразовом агенте Windows. Запускайте этот режим только на отдельной машине без установленного Relative Proxy.

`CheckFiles.cmd` проверяет ядро, конфигурации маршрутов, каталог, библиотеки управления и файлы моста. Для проверки без диалога упаковщик использует `RelativeProxy.exe --verify-package`. Код завершения 0 означает успех. Для этой проверки не нужны пользовательские профили, адаптер TUN или установка фильтров.

`CheckGuard.cmd` требует повышения прав. Он проверяет политики Windows Filtering Platform в транзакциях с откатом. Для проверки подключения с действующим Wintun, смены сети и восстановления используйте машину с локальным доступом. Заранее найдите [инструкцию по восстановлению](../README.md#восстановление-сети).

## Связанные материалы

[Сеть и диагностика Windows](network.md) · [Расширение Chrome](../extension/README.md)

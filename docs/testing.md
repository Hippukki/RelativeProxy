# Тестирование

[Архитектура](architecture.md) · [Сетевые проверки](network-validation.md) · [GitHub Actions](../.github/workflows/checks.yml)

Команды ниже выполняются из корня репозитория. Используйте вымышленные профили. Для проверки реальных системных настроек нужны отдельная машина с локальным доступом или пустой эмулятор.

| Изменение | Что запускать |
| --- | --- |
| Настройки, маршруты, подписки или расход | Модель .NET, модель JVM, общие примеры и сетевые проверки |
| WPF | Сборка с XML-документацией, редакторы, главное окно и проверка масштабов |
| Android | Компиляция с SDK 35, JVM и [тестовый APK](../android/tests/device/README.md) |
| Chrome и мост | Node.js, сообщения из .NET и отдельный Chromium |
| Передача настроек | .NET и JVM с одним файлом `RelativeProxy.Tests.dll`, проверка подтверждения импорта на эмуляторе |
| Документация | Относительные ссылки, заголовки, изображения и локальная [демонстрация](demo/README.md) |

## Windows и модель .NET

Установите .NET SDK 10. Для сборки всего решения и тестов WPF нужна Windows x64. [Подготовка Desktop](../desktop/docs/build.md).

~~~powershell
dotnet run --project desktop/tests/Documentation/Documentation.csproj -c Release -- desktop
dotnet restore desktop/RelativeProxy.slnx --locked-mode
dotnet build desktop/RelativeProxy.slnx --no-restore -c Release -p:GenerateDocumentationFile=true -warnaserror
dotnet run --project desktop/tests/RelativeProxy.Tests.csproj -c Release
dotnet run --project desktop/tests/UI/RelativeProxy.UITests.csproj -c Release
~~~

Проверка Roslyn включает закрытые поля, свойства, методы и тестовые проекты. Сборка с генерацией XML дополнительно проверяет имена параметров и ссылки. Оба исполнителя тестов используют те же сборки, что и приложение.

Для снимков запустите `dotnet run --project desktop/tests/UI/RelativeProxy.UITests.csproj -c Release -- build/screens`. Клиент открывает скрытые окна WPF, использует тестовые профили в памяти и проверяет чтение синтетических снимков из .NET Framework 4.8. Проверки не включают TUN или WFP. Артефакт `WPF-screens` в Actions содержит результаты рендера в нескольких разрешениях. Смена физического монитора и показ UAC требуют отдельной проверки. Проверьте разделы при 100%, 125%, 150% и 200%, длинные подписи, смену выхода, пустые списки и ошибки. Переходы по клавиатуре и фокус должны оставаться видимыми. Дополнительно перенесите окно между мониторами, проверьте F11, запуск с `--tray`, восстановление из трея повторным запуском и отмену входа. Прогон печатает время смены страниц и объём памяти управляемой кучи. Сравнивайте замеры на одной машине и в одинаковой конфигурации.

При наличии проверенного `desktop/engine/sing-box.exe` до сборки тесты WPF дополнительно проходят применение и отмену группы с проверкой реальной конфигурации ядра. Сценарий большой подписки создаёт 4096 серверов и проверяет, сколько строк создал WPF. В тесте отложенной записи отказ хранилища и завершение сеанса воспроизводятся без пользовательских данных.

## Android и обмен с Desktop

В Linux x86_64 или WSL2 подготовьте [окружение Android](../android/docs/build.md) и .NET SDK 10. Пути к `RelativeProxy.Tests.dll` и QR передаются абсолютными, поскольку сценарий меняет рабочий каталог.

~~~bash
python3 android/prepare.py --tests-only
dotnet build desktop/tests/RelativeProxy.Tests.csproj -c Release
bash android/test.sh "$PWD/desktop/tests/bin/Release/net10.0/RelativeProxy.Tests.dll" "$PWD/android/tests/test-qr.png"
~~~

Без аргументов `bash android/test.sh` запускает проверки модели. С аргументами также проверяются RP1 и RP2, одноразовое приглашение, отмена, согласие, доступ к ссылкам, сопоставление профилей и приложений. Используются временные сертификаты и локальные соединения. При наличии `sing-box` в `PATH` сценарий проверяет конфигурации ядра.

Для проверки интерфейса без подписи APK добавьте Build Tools 35 в `PATH` и выполните

~~~bash
export PATH="$ANDROID_HOME/build-tools/35.0.0:$PATH"
bash android/compile.sh "$ANDROID_HOME/platforms/android-35/android.jar"
~~~

[Инструкция для эмулятора](../android/tests/device/README.md) охватывает Keystore, реальный TUN, переключение сети, блокировку Android, проверку импортируемых правил и клавиатуру.

## Chrome и Native Messaging

Нужны Node.js 24 и проект Tests в Release. В PowerShell выполните

~~~powershell
dotnet build desktop/tests/RelativeProxy.Tests.csproj -c Release
$env:REGION_TEST_DLL = (Resolve-Path .\desktop\tests\bin\Release\net10.0\RelativeProxy.Tests.dll).Path
node desktop/tests/data.js
node --test desktop/tests/bridge.test.js desktop/tests/page.test.js desktop/tests/solo.test.js
~~~

Для запуска Chromium с отдельным профилем установите Playwright в каталог сборки. Продолжайте в том же окне PowerShell, чтобы `REGION_TEST_DLL` указывала на сборку .NET.

~~~powershell
$env:PLAYWRIGHT_BROWSERS_PATH = "$PWD\build\feature\browser\engines"
$env:NODE_PATH = "$PWD\build\feature\browser\node_modules"
npm.cmd install --prefix ./build/feature/browser --ignore-scripts --no-save playwright@1.66.1
node ./build/feature/browser/node_modules/playwright/cli.js install chromium --no-shell
node desktop/tests/extension-browser.js
~~~

Стенд запускает временную копию расширения с тестовым именем канала и локальные HTTP-страницы. Он передаёт сообщения прямо обработчику расширения. Сравните заголовок `Accept-Language`, язык и часовой пояс на прямом и проксируемом сайте. До получения последней части сообщения регион не применяется. При разрыве связи должны исчезнуть временные правила и подмены на открытых страницах.

Для ручной проверки выполните `node desktop/tests/check-region.js` и откройте указанный адрес в профиле с расширением. Доступ к координатам запрашивается отдельно. Полную [связь с Desktop](../desktop/extension/README.md#с-desktop) проверяйте на Windows с установленным мостом.

## Общие данные

- [Выпуск A](../shared/tests/v2fly-a.yml) и [выпуск B](../shared/tests/v2fly-b.yml) подаются через локальные ответы API. В B появился `new-player`, изменились адреса доставки, пропал один сервис и появился неподдерживаемый тип. В `partial-video` оба выпуска содержат одно и то же выражение `regexp`, а в B добавлен обычный домен. Проверка должна предложить его отдельно и сохранить A до подтверждения. Оба комплекта тестов проверяют закрепление, откат, повреждение и прерывание записи. Замеры встроенного выпуска показывают время построения индекса и изменение занятой управляемой памяти после сборки мусора.
- [Прежний формат](../shared/tests/catalog-v1.json) используется только в испытаниях совместимости. При проверке RP2 компьютер передаёт выбранные адреса из B на телефон со старой копией.

- [Списки подключений](../shared/tests/subscription.txt) и [примеры JSON](../shared/tests/subscription.json) содержат вымышленные данные. Они подходят для парсера, но не предоставляют доступа к серверу.
- [Примеры маршрутов](../shared/tests/routes.json) задают домены, поддомены и исключения для обоих клиентов.
- [Сетевые стенды](network-validation.md) позволяют проверить выбор выхода, остановку активных передач и поведение после восстановления. Доступность реального сервиса и полнота его каталога требуют проверки с разрешённым доступом к сервису.

В `site_loopback.py` сравните получателей для `only.edge.test` и `child.only.edge.test`. Второй адрес наследует маршрут `edge.test`. Для `old.delivery.test` сравните прогноз A и B при платном правиле Chrome и прямом общем выходе. Проверьте и программу без отдельного правила, и безусловное исключение банка.

В Chromium проверяются заголовок языка, язык страницы, часовой пояс и прогноз для точных имён и поддоменов при 1000 и 1001 хосте. С заданной `REGION_TEST_DLL` браузер также получает из Desktop наборы `category-game-platforms-download`, `category-stun` и `category-public-tracker` с последующим возвратом к малой группе. Для проверки расписания и отказов не нужны токены GitHub или подписки.

## Ручная проверка

При изменении редактора убедитесь, что отмена оставляет данные прежними. Измените один общий набор серверов, проверьте список зависимых маршрутов и сравните действующий сеанс с сохранённой версией. Закройте окно, запустите клиент заново и проверьте активный выбор и расход.

Не публикуйте реальные ссылки, пароли, QR или полный журнал. Для отчёта достаточно обезличенного сообщения об ошибке и описания условий воспроизведения.

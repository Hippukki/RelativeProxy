# Разработка Relative Proxy

[Обзор проекта](README.md) · [Сборка Windows](desktop/docs/build.md) · [Расширение](desktop/extension/README.md) · [Сборка Android](android/docs/build.md)

## Структура репозитория

| Каталог | Содержимое |
| --- | --- |
| [desktop/src](desktop/src/) | Клиент WinForms, управление туннелем и правила Windows |
| [desktop/extension](desktop/extension/) | Расширение Chrome для обоих режимов, Manifest V3 |
| [desktop/bridge](desktop/bridge/) | Native Messaging между Windows и Chrome |
| [desktop/engine](desktop/engine/) | Версия, источник и контрольная сумма sing-box для Windows x64 |
| [desktop/tests](desktop/tests/) | Тесты на C#, JavaScript и Python |
| [android/src](android/src/) | Android-клиент на Kotlin, VpnService и импорт с ПК |
| [android/tests](android/tests/) | Проверки формата пакета, тестовый QR-код и локальный обмен |

## Сборка

| Компонент | Рабочая папка | Команда |
| --- | --- | --- |
| Desktop | `desktop/` на Windows x64 с .NET SDK 10 и .NET Framework 4.8 Developer Pack | `.\Build.cmd` |
| Chrome | `desktop/extension/` | Загрузите папку в `chrome://extensions` в режиме разработчика. Сборка не требуется. |
| Android ARM64 | `android/` в Linux x86_64 или WSL2 с JDK 21 | `bash build.sh` |
| Android x86_64 | `android/` в том же окружении | `bash build.sh x86_64` |

Локальный архив содержит `desktop/engine/sing-box.exe` и `desktop/zxing.dll`. Исполняемый файл sing-box исключён из Git. После клонирования [подготовьте сетевой модуль](desktop/engine/README.md) перед первым запуском Desktop. Для Android включены привязки `libs/box.jar`. Исходники и лицензии сторонних компонентов находятся в каталогах `licenses/` соответствующих клиентов. Подробности и контрольные суммы указаны в [THIRD_PARTY.txt](desktop/THIRD_PARTY.txt) и [описании сборки Android](android/docs/build.md).

## Доступ к репозиторию

Пользователи предлагают изменения через [pull request из форка](CONTRIBUTING.md). Для обычных ошибок предусмотрена [форма Issues](.github/ISSUE_TEMPLATE/bug_report.yml), для уязвимостей — [закрытый отчёт](SECURITY.md).

Файл [CODEOWNERS](.github/CODEOWNERS) назначает `@Hippukki` ревьюером всех файлов, включая настройки GitHub. Чтобы одобрение стало обязательным, дополнительно нужны [правила GitHub](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-rulesets/about-rulesets).

### Настройка после открытия

Из корня репозитория запустите `python .github/scripts/configure-access.py` для просмотра правил. Команда без параметров работает локально. После открытия репозитория владелец может применить настройки через GitHub CLI из проверенной копии `main`

~~~bash
python .github/scripts/configure-access.py --apply
~~~

[Скрипт](.github/scripts/configure-access.py) не меняет видимость. Он проверяет владельца, права администратора и `CODEOWNERS` в `main`, создаёт недостающие наборы правил и сверяет их с ответом GitHub. При расхождении существующего набора с проектом скрипт останавливается. После проверки в **Settings → Rules → Rulesets** команду можно повторить.

| Правило | Что оно ограничивает |
| --- | --- |
| `main` | Все изменения проходят через PR с актуальной базой и успешными проверками `desktop` и `android`. Прямой push, принудительная перезапись и удаление ветки запрещены для всех. |
| `owner review` | Чужие изменения требуют одобрения `@Hippukki`. Новый коммит с изменениями сбрасывает одобрение. |
| `release tags` | Создавать, изменять и удалять теги `v*.*.*` может только владелец. |

GitHub запрещает одобрять собственный PR. Для своего PR владелец может при слиянии явно обойти только требование ревью. Технически GitHub разрешает владельцу этот обход и в чужом PR. Для чужих изменений используйте **Approve**. Проверки сборки остаются обязательными в обоих случаях.

Скрипт также включает закрытые отчёты об уязвимостях, поиск секретов, защиту при отправке изменений и согласование запуска Actions для внешних участников. Перед запуском проверяйте изменения в workflow и вызываемых сценариях сборки. Не запускайте код из чужого PR с доступом к окружению `release`.

## Выпуск в GitHub Releases

[Client checks and packages](.github/workflows/checks.yml) запускает проверки при изменениях в ветках и pull request. Пуш в `main`, ветки `release/*` и ручной запуск оставляют пакеты в Actions на 14 дней. APK из этих запусков подписаны временным ключом.

Для [публикации](https://github.com/Hippukki/RelativeProxy/releases) создайте новый тег вида `vX.Y.Z` на проверенном коммите из `main`. Номер выпуска относится ко всему комплекту. У каждого клиента своя версия. При обновлении Desktop проверьте версии в `desktop/src/Application/Program.cs`, для Chrome — `version` в манифесте расширения, для Android — `versionName` и возрастающий `versionCode` в `android/AndroidManifest.xml`.

Например, для выпуска `v0.7.1` после успешной сборки нужного коммита выполните

~~~bash
git fetch origin main
git tag -a v0.7.1 origin/main
git push origin refs/tags/v0.7.1
~~~

В редакторе укажите, что изменилось для пользователей. Текст аннотации попадёт в описание релиза. После отправки тега Actions повторно проверит клиенты, соберёт установщик и ZIP для Windows, ZIP для Chrome и два APK, сверит подписи и опубликует комплект с общим `SHA256SUMS.txt`. При сбое внешнего сервиса повторите неудачные задания в Actions. Для исправления кода используйте новый тег. Опубликованные файлы повторный запуск не заменяет.

### Лицензия в сборках

Текст [GPLv3](LICENSE) и [условия раздела 7](NOTICE.txt) берутся из корня репозитория. `Package.ps1` включает оба файла в переносимую сборку, установщик и папку расширения. Из этой же папки Actions готовит самостоятельный ZIP для Chrome. В APK файлы находятся в `assets/licenses/`. Перед публикацией скрипт сверяет оба документа в ZIP и APK с исходниками тега.

В новых файлах собственного кода указывайте `SPDX-License-Identifier: GPL-3.0-or-later` и сохраняйте сведения об авторстве. Условия в `NOTICE.txt` относятся к указанным там материалам. Сохраняйте отдельные лицензии сторонних компонентов.

### Подпись Android

Для подписания используется окружение GitHub Actions `release` с правилом доступа только для тегов `v*.*.*`. В нём нужны два секрета — `RP_ANDROID_KEYSTORE_BASE64` с содержимым файла PKCS#12 в Base64 и `RP_ANDROID_KEYSTORE_PASSWORD` с его паролем. Для восстановления используйте резервную копию того же ключа. Новый ключ нарушит совместимость обновлений.

На время сборки Actions передаёт пути к ключу и паролю в [build.sh](android/build.sh) через `RP_KEYSTORE` и `RP_PASSFILE`. Без секретов выпуск остановится. Перед публикацией [скрипт подготовки](.github/scripts/prepare-release.py) сверяет подписи обоих APK с [отпечатком сертификата выпуска](android/docs/build.md#сборка-apk).

## Быстрые проверки

Из корня репозитория в PowerShell с .NET SDK 10 и Node.js 24

~~~powershell
dotnet run --project desktop/tests/Tests.csproj -c Release
$env:REGION_TEST_DLL = (Resolve-Path .\desktop\tests\bin\Release\net10.0\Tests.dll).Path
node desktop/tests/data.js
node --test desktop/tests/bridge.test.js desktop/tests/page.test.js desktop/tests/solo.test.js
~~~

На Windows с .NET Framework 4.8 Developer Pack дополнительно проверьте редактор маршрутов и фильтры журнала.
Тесты работают с настоящей формой, заменяя диалоги подтверждения и запись в реестр объектами в памяти.

~~~powershell
dotnet run --project desktop/tests/WinForms/EditorTests.csproj -c Release
~~~

Для проверки модели Android и совместимости QR в Linux или WSL2 нужны JDK 21, .NET SDK 10,
Python 3, curl и unzip. Из корня репозитория в Bash выполните

~~~bash
python3 android/prepare.py --tests-only
dotnet build desktop/tests/Tests.csproj -c Release
bash android/test.sh "$PWD/desktop/tests/bin/Release/net10.0/Tests.dll" "$PWD/android/tests/test-qr.png"
~~~

[Проверка передачи данных между Windows и Android](android/docs/build.md#тесты) использует демонстрационные профили. Для проверки с телефона нужен ПК и Android-устройство в одной частной сети.

После подготовки конфигураций Android можно проверить оба клиента с локальным sing-box, Python и OpenSSL. Передайте путь к сетевому модулю для текущей системы и к каталогу с `config0.json` … `config4.json`.

~~~powershell
python desktop/tests/split_loopback.py desktop/engine/sing-box.exe --android-configs android/.cache
~~~

## Читаемость кода

Для самостоятельного класса используйте отдельный файл с его именем. У связанных частей `partial` в C# общее описание типа помещайте в основной файл. В остальных частях можно пояснить назначение группы методов в `remarks`.

Пишите комментарии по-русски. У типа кратко укажите его роль, у метода начните с действия, например «Проверить маршрут». Для параметров указывайте смысл, единицы измерения и особые значения. Для результата поясняйте, как отличить отказ, отсутствие данных и успешное завершение.

- В C# используйте [XML-документацию](https://learn.microsoft.com/ru-ru/dotnet/csharp/language-reference/xmldoc/recommended-tags). Проверить имена параметров и ссылки можно командой `dotnet build desktop/RelativeProxy.csproj -p:GenerateDocumentationFile=true -warnaserror`.
- В Kotlin используйте [KDoc](https://kotlinlang.org/docs/kotlin-doc.html). Свойства первичного конструктора описывайте через `@property`.
- В JavaScript используйте [JSDoc](https://jsdoc.app/tags-param). Для асинхронных функций указывайте, с каким значением завершится `Promise`.
- В Python используйте [строки документации](https://peps.python.org/pep-0257/) у модулей, классов и функций.

## Форматирование

Базовые настройки отступов и перевода строк находятся в [`.editorconfig`](.editorconfig). Форматирование удобно проверять отдельно от изменений логики.

- Для C# используйте `dotnet format whitespace` из SDK 10. Указывайте проект и проверяйте только файлы, которые планируете менять.
- Для JavaScript используйте Prettier 3.6.2 с шириной строки 110. Обрабатывайте `desktop/extension/*.js` и `desktop/tests/*.js`. Сгенерированные файлы стран и часовых поясов проверяет `node desktop/tests/data.js`.
- Для Kotlin используйте ktfmt 0.54 с параметрами `--kotlinlang-style --do-not-remove-unused-imports`.

## Что проверять при изменениях

- **Маршруты.** Более точный домен имеет приоритет над родительским и приложением. Проверьте оба варианта маршрута по умолчанию, кешированные IP, общий адрес у нескольких доменов и явные прямые исключения.
- **Windows.** Проверьте, как интерфейс выглядит при масштабах 100%, 125%, 150% и 200%. Проверьте блокировку при обрыве, выход из трея и [восстановление сети](desktop/README.md#восстановление-сети) на машине с локальным доступом.
- **Chrome.** При переходе из самостоятельного режима в «С Desktop» расширение освобождает настройки прокси. В режиме «С Desktop» сохранённые в Windows пароли не передаются браузеру. Идентификатор расширения должен совпадать с разрешённым источником в `bridge/host.json`.
- **Android.** Проверьте импорт с правилами и без них, отказ от сохранения, смену сети и остановку VPN. Схема данных описана в [протоколе RP1](android/docs/transfer.md).

Для отчёта об ошибке достаточно указать ОС, клиент, версию, последовательность действий и ожидаемый результат. Удалите из вложений адреса реальных серверов, логины, пароли и QR-коды. Не добавляйте в репозиторий файлы подписи, личные профили и журналы.

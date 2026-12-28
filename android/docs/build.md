# Сборка Android

[Руководство](../README.md) · [Архитектура](../../docs/architecture.md#клиент-android) · [Обмен с ПК](transfer.md) · [Тестирование](../../docs/testing.md)

## Окружение

Откройте каталог `android` в Android Studio или используйте Gradle Wrapper из той же папки. Нужна полная рабочая копия проекта. Вне папки Android находятся общий каталог сервисов, атлас, шрифты Inter и лицензии.

- Для проверенной конфигурации используйте JDK 21, Android SDK Platform 36, Build Tools 35.0.0, Platform Tools, Python 3 и `curl`. Задайте `JAVA_HOME` и `ANDROID_HOME`. В Android Studio SDK также можно указать в локальном `local.properties`.
- [Gradle Wrapper](../gradle/wrapper/gradle-wrapper.properties) фиксирует Gradle 8.13 и SHA-256 дистрибутива. В [проекте](../build.gradle.kts) указаны [Android Gradle Plugin 8.13.2](https://developer.android.com/build/releases/agp-8-13-0-release-notes), Kotlin и Compose Compiler 2.2.21, Compose BOM 2025.10.01 и Material 3. Системный Gradle и отдельный компилятор Kotlin не нужны.
- На Windows используется `python`, в Linux и macOS — `python3`. Переменная `PYTHON` позволяет выбрать исполняемый файл. Перед сборкой [prepare.py](../prepare.py) проверяет `libs/box.jar`, загружает недостающие APK SFA и сверяет SHA-256, в том числе у ранее скачанных файлов. В сборку попадает `libbox.so` выбранной архитектуры.

Для установки SDK с уже принятыми лицензиями используйте `sdkmanager "platforms;android-36" "build-tools;35.0.0" "platform-tools"`. Интернет нужен при первой загрузке зависимостей.

## Сборка APK

Из каталога `android` выполните

~~~bash
./gradlew -PrpAbi=x86_64 assembleDebug assembleDebugAndroidTest assembleDeviceCheck
./gradlew -PrpAbi=arm64-v8a assembleRelease
~~~

В PowerShell вместо `./gradlew` используйте `.\gradlew.bat`. Без `-PrpAbi` включаются ARM64 и x86_64. Выходные файлы находятся в `android/build/outputs/apk/`.

| Вариант | Пакет | Назначение |
| --- | --- | --- |
| `debug` | `app.relativeproxy.debug` | Отладка Compose и [тесты экранов](../uiTests/ClientScreenTest.kt) |
| `deviceCheck` | `app.relativeproxy.checks` | Отдельный [стенд](../tests/device/README.md) для Keystore, libbox и TUN |
| `release` | `app.relativeproxy` | Обновление установленного клиента с прежней подписью |

Для подписанных APK из корня репозитория выполните в Linux или WSL2 с Linux SDK

~~~bash
bash android/build.sh arm64-v8a
bash android/build.sh x86_64
~~~

Сценарий использует Bash, OpenSSL, `keytool` и `sha256sum`. Он собирает `release`, проверяет выравнивание, имя пакета и состав архитектур, подписывает APK через `apksigner` и выводит контрольную сумму. По умолчанию выбирается ARM64. Результаты — `android/build/RelativeProxyAndroid-0.4.0-arm64-v8a.apk` и `android/build/RelativeProxyAndroid-0.4.0-x86_64.apk`.

## Подпись и обновления

По умолчанию [build.sh](../build.sh) создаёт локальный тестовый ключ и файл пароля в `android/.cache`. Для собственной подписи задайте абсолютные пути в переменных `RP_KEYSTORE` и `RP_PASSFILE`. Нужен PKCS#12 с одним ключом. Храните его и пароль вне репозитория.

Для обновления приложения используйте тот же ключ. У сборок из обычных запусков Actions временная подпись. Переход на несовместимую подпись требует удаления установленного приложения вместе с его локальными профилями, правилами и историей. Сохраните данные для подключения заранее.

Для APK из [GitHub Releases](https://github.com/Hippukki/RelativeProxy/releases) выполните `apksigner verify --print-certs` с путём к файлу. Сверьте SHA-256 сертификата с отпечатком из [проверки официального выпуска](../../.github/scripts/prepare-release.py).

~~~text
40888050f10bac6489f0acdaab88fd2a4829f4c7b35b0987dd0c0414c5a0df2c
~~~

Отпечаток сертификата и контрольная сумма самого APK — разные значения. Сумма файла опубликована в `SHA256SUMS.txt` соответствующего выпуска.

## Тесты

~~~bash
cd android
./gradlew -PrpAbi=x86_64 testDebugUnitTest lintDebug
bash tests/device/ui.sh emulator-5554
~~~

Сценарий `ui.sh` требует запущенного тестового эмулятора x86_64. [Прогон с Desktop](../../docs/testing.md#android-и-обмен-с-desktop) дополнительно проверяет RP1 и RP2, одноразовые приглашения и QR.

## Зависимости и лицензии

Программа распространяется по [GPL-3.0-or-later](../../LICENSE) с [дополнительными условиями](../../NOTICE.txt). В APK тексты помещаются в `assets/licenses/`.

- **[V2Fly Domain List Community](https://github.com/v2fly/domain-list-community)** — MIT. Снимок, метаданные и [уведомление об авторских правах](../../shared/catalog/V2Fly-LICENSE.txt) включаются из `shared/catalog` в корень `assets`.
- **[sing-box 1.14.10](https://github.com/SagerNet/sing-box/releases/tag/v1.14.10)** — GPL-3.0-or-later. В [licenses](../licenses/) находятся уведомление и архив исходников модуля с `go.mod`, `go.sum` и `cmd/internal/build_libbox`. Для самостоятельной сборки ядра предусмотрена цель `make lib_android` с Android NDK и Go.
- **Нативная библиотека.** Из официального APK SFA под выбранную архитектуру извлекается `libbox.so`. Интерфейс SFA не включается в приложение.
- **Привязки GoMobile.** Файл `libs/box.jar` получен из `classes.jar` архива [libbox.aar 1.14.10](https://github.com/singbox-android/libbox/releases/tag/1.14.10). SHA-256 AAR — `31151e3600f6a5844d50cde7b8e5c0b45a45aa0cb4592532898f23f76b0b2326`. Нативные библиотеки из этого архива не используются.
- **ZXing Core 3.5.3, Kotlin Stdlib 2.2.21 и библиотеки AndroidX, включая Jetpack Compose** — Apache 2.0. Уведомления находятся в [licenses](../licenses/). В [AndroidX](https://android.googlesource.com/platform/frameworks/support/+/androidx-main/LICENSE.txt) входят Activity, Lifecycle и Compose. Для тестов JVM используются `org.json` и JUnit.
- **Inter Regular и Bold** из [общих ресурсов](../../shared/fonts/) — [SIL Open Font License 1.1](../../desktop/licenses/Inter.txt). В APK файл `Inter.txt` находится рядом с лицензиями приложения.

Обновляйте нативный модуль и Java-привязки вместе. Проверяйте соответствие JNI-символов и обработку аварийных отчётов. Для libbox 1.14.10 приложение резервирует путь `configuration.json` каталогом, чтобы модуль не записал туда конфигурацию с паролем.

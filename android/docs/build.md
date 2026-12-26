# Сборка Android

[Руководство приложения](../README.md) · [Устройство клиентов](../../docs/architecture.md) · [Протокол обмена](transfer.md) · [Тестирование](../../docs/testing.md)

## Окружение

Сценарии рассчитаны на Linux x86_64 или WSL2. Установите JDK 21 с `javac` и `keytool`, Bash, Python 3, `curl`, `unzip`, OpenSSL и `sha256sum`. Сохраните структуру рабочей копии с каталогом `shared` и файлами `LICENSE` и `NOTICE.txt` в корне.

Сборка использует Android SDK Platform 35, Build Tools 35, Kotlin 2.2.21 и D8 из R8 8.13.17. Учитывайте условия использования Android SDK. [prepare.py](../prepare.py) скачивает зависимости в `android/.cache` и проверяет SHA-256 как новых, так и ранее загруженных файлов.

## Сборка APK

Из корня репозитория выполните одну или обе команды

~~~bash
bash android/build.sh arm64-v8a
bash android/build.sh x86_64
~~~

Если аргумент опущен, выбирается ARM64. В `android/build` появится `RelativeProxyAndroid-0.3.0-arm64-v8a.apk` или `RelativeProxyAndroid-0.3.0-x86_64.apk`. Сценарий упаковывает байт-код, нативную библиотеку для выбранной архитектуры и лицензии. Затем он выравнивает APK, подписывает его, проверяет подпись и выводит SHA-256.

Для компиляции без подписи можно использовать установленный SDK. Укажите `ANDROID_HOME` и выполните

~~~bash
python3 android/prepare.py --tests-only
export PATH="$ANDROID_HOME/build-tools/35.0.0:$PATH"
bash android/compile.sh "$ANDROID_HOME/platforms/android-35/android.jar"
~~~

## Подпись и обновления

По умолчанию [build.sh](../build.sh) создаёт локальный тестовый ключ и файл пароля в `android/.cache`. Для собственной подписи задайте абсолютные пути в переменных `RP_KEYSTORE` и `RP_PASSFILE`. Нужен PKCS#12 с одним ключом. Храните его и пароль вне репозитория.

Для обновления приложения используйте тот же ключ. У сборок из обычных запусков Actions временная подпись. Переход на несовместимую подпись требует удаления установленного приложения вместе с его локальными профилями, правилами и историей. Сохраните данные для подключения заранее.

Для APK из [GitHub Releases](https://github.com/Hippukki/RelativeProxy/releases) выполните `apksigner verify --print-certs` с путём к файлу. Сверьте SHA-256 сертификата с отпечатком из [проверки официального выпуска](../../.github/scripts/prepare-release.py).

~~~text
40888050f10bac6489f0acdaab88fd2a4829f4c7b35b0987dd0c0414c5a0df2c
~~~

Отпечаток сертификата и контрольная сумма самого APK — разные значения. Сумма файла опубликована в `SHA256SUMS.txt` соответствующего выпуска.

## Тесты

- `bash android/test.sh` после подготовки зависимостей проверяет модель на JVM.
- [Обмен с Desktop](../../docs/testing.md#android-и-обмен-с-desktop) использует проект .NET 10, тестовый QR и временные сертификаты.
- [Тестовый APK](../tests/device/README.md) предназначен для пустого эмулятора x86_64. Он позволяет проверить Keystore, реальный TUN, остановку профиля по лимиту и импорт.

## Зависимости и лицензии

Программа распространяется по [GPL-3.0-or-later](../../LICENSE) с [дополнительными условиями](../../NOTICE.txt). В APK тексты помещаются в `assets/licenses/`.

- **[V2Fly Domain List Community](https://github.com/v2fly/domain-list-community)** — MIT. Снимок, метаданные и [уведомление об авторских правах](../../shared/catalog/V2Fly-LICENSE.txt) включаются из `shared/catalog` в корень `assets`.
- **[sing-box 1.14.10](https://github.com/SagerNet/sing-box/releases/tag/v1.14.10)** — GPL-3.0-or-later. В [licenses](../licenses/) находятся уведомление и архив исходников модуля с `go.mod`, `go.sum` и `cmd/internal/build_libbox`. Для самостоятельной сборки ядра предусмотрена цель `make lib_android` с Android NDK и Go.
- **Нативная библиотека.** Из официального APK SFA под выбранную архитектуру извлекается `libbox.so`. Интерфейс SFA не включается в приложение.
- **Привязки GoMobile.** Файл `libs/box.jar` получен из `classes.jar` архива [libbox.aar 1.14.10](https://github.com/singbox-android/libbox/releases/tag/1.14.10). SHA-256 AAR — `31151e3600f6a5844d50cde7b8e5c0b45a45aa0cb4592532898f23f76b0b2326`. Нативные библиотеки из этого архива не используются.
- **ZXing Core 3.5.3, Kotlin Stdlib 2.2.21 и JetBrains Annotations 24.1.0** — Apache 2.0. Уведомления находятся в [licenses](../licenses/). Для тестов JVM используется `org.json`.

Обновляйте нативный модуль и Java-привязки вместе. Проверяйте соответствие JNI-символов и обработку аварийных отчётов. Для libbox 1.14.10 приложение резервирует путь `configuration.json` каталогом, чтобы модуль не записал туда конфигурацию с паролем.

# Сетевой модуль Windows

Desktop запускает **sing-box 1.14.10 для Windows x64** из `desktop/engine/sing-box.exe`. Исполняемый файл включён в установщик и переносимый архив. В репозитории хранятся лицензия и закреплённые контрольные суммы.

## Подготовка после клонирования

Распакуйте `sing-box.exe` из [архива SagerNet для Windows amd64](https://github.com/SagerNet/sing-box/releases/download/v1.14.10/sing-box-1.14.10-windows-amd64.zip) и поместите его рядом с этим README. Также можно взять файл из комплекта Desktop с той же версией ядра.

В PowerShell из корня репозитория выполните

~~~powershell
Get-FileHash .\desktop\engine\sing-box.exe -Algorithm SHA256
~~~

| Файл | SHA-256 |
| --- | --- |
| `sing-box-1.14.10-windows-amd64.zip` | `d7511909646e200c4e37ca518755d9c111d890eb41db7314e88c92c5f8005a77` |
| `sing-box.exe` | `60b7336156e510111d69ebe58a82d3cef4f96450ee1c4aa65927bd2c4bf4f663` |

При несовпадении проверьте версию, архитектуру и источник загрузки. Упаковщик сверяет файл перед включением в комплект, клиент — перед запуском. Обновляйте ядро вместе с конфигурацией и проверками совместимости.

[Сборка Desktop](../docs/build.md) · [Сведения о компонентах](../THIRD_PARTY.txt) · [Уведомление sing-box](LICENSE) · [GPLv3](../licenses/GPL-3.txt)

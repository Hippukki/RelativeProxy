# Сетевой модуль Windows

Relative Proxy Desktop использует **sing-box 1.14.10 для Windows x64**. Программа запускает `engine\sing-box.exe` отдельным процессом и сверяет его SHA-256 перед запуском. В готовой сборке Desktop нужный файл уже есть.

Если вы клонировали репозиторий и в этом каталоге нет `sing-box.exe`, скопируйте его из папки `engine` готовой сборки Desktop или распакуйте из [архива SagerNet для Windows amd64](https://github.com/SagerNet/sing-box/releases/download/v1.14.10/sing-box-1.14.10-windows-amd64.zip). Поместите файл рядом с этим README.

Из папки с `RelativeProxy.csproj` проверьте контрольную сумму

~~~powershell
Get-FileHash .\engine\sing-box.exe -Algorithm SHA256
~~~

Ожидаемый SHA-256 файла — `60b7336156e510111d69ebe58a82d3cef4f96450ee1c4aa65927bd2c4bf4f663`. Если хеш отличается, проверьте версию и архитектуру до запуска.

[Источник и контрольные суммы](../THIRD_PARTY.txt) · [Уведомление об авторских правах](LICENSE) · [Лицензия GPLv3](../licenses/GPL-3.txt)

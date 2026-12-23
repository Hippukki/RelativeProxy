@echo off
rem Проверить файлы и конфигурацию без изменения сетевых настроек.
start "" "%~dp0RelativeProxy.exe" --check

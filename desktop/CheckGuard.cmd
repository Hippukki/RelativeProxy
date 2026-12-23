@echo off
rem Проверить фильтры Windows и отменить тестовые изменения.
start "" "%~dp0RelativeProxy.exe" --check-guard

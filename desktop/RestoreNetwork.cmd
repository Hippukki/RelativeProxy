@echo off
rem Запросить подтверждение и снять блокировку Relative Proxy.
start "" "%~dp0RelativeProxy.exe" --recover
